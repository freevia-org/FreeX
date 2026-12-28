using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public class InlineBidiRoundTripTests
{
    [Fact]
    public void InlineBidiContainers_PreserveVisibleContentAndNormalizeRtlRuns()
    {
        using var input = BuildPackage();
        var paragraph = DocxReader.Read(input).Paragraphs.Single();

        paragraph.PlainText.Should().Be("Before אבג forced مرحبا after");
        paragraph.Runs.Single(run => run.Text == "אבג ").Formatting.Rtl.Should().BeTrue();
        paragraph.Runs.Single(run => run.Text == "forced ").Formatting.Rtl.Should().BeTrue();
        paragraph.Runs.Single(run => run.Text == "مرحبا").Formatting.Rtl.Should().BeTrue();
        paragraph.Runs.Single(run => run.Text == "Before ").Formatting.Rtl.Should().BeFalse();
        paragraph.Runs.Single(run => run.Text == " after").Formatting.Rtl.Should().BeFalse();

        byte[] rewritten;
        using (var output = new MemoryStream())
        {
            DocxWriter.Write(new TextDocument { Blocks = { paragraph } }, output);
            rewritten = output.ToArray();
        }

        using (var zip = new ZipArchive(new MemoryStream(rewritten), ZipArchiveMode.Read))
        using (var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open()))
        {
            var documentXml = reader.ReadToEnd();
            documentXml.Should().Contain("אבג").And.Contain("forced").And.Contain("مرحبا");
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var root = XDocument.Parse(documentXml);
            root.Descendants(w + "dir").Single().Attribute(w + "val")!.Value.Should().Be("rtl");
            root.Descendants(w + "bdo").Single().Attribute(w + "val")!.Value.Should().Be("rtl");
        }

        var reread = DocxReader.Read(new MemoryStream(rewritten)).Paragraphs.Single();
        reread.PlainText.Should().Be("Before אבג forced مرحبا after");
        reread.Runs.Single(run => run.Text == "אבג ").Formatting.Rtl.Should().BeTrue();
        reread.Runs.Single(run => run.Text == "forced ").Formatting.Rtl.Should().BeTrue();
        reread.Runs.Single(run => run.Text == "مرحبا").Formatting.Rtl.Should().BeTrue();
    }

    [Fact]
    public void DirectionAndOverridePreserveScopesAcrossCloneAndRepeatedSave()
    {
        using var input = BuildPackage("""
            <w:dir w:val="rtl"><w:r><w:rPr><w:b/></w:rPr><w:t>One</w:t></w:r>
              <w:hyperlink w:anchor="mark"><w:r><w:rPr><w:i/></w:rPr><w:t>Two</w:t></w:r></w:hyperlink>
            </w:dir>
            <w:bdo w:val="ltr"><w:r><w:t>Three</w:t></w:r></w:bdo>
            <w:bdo w:val="rtl"><w:r><w:rPr><w:rtl/></w:rPr><w:t>Four</w:t></w:r></w:bdo>
            <w:dir w:val="ltr"><w:r><w:t>Five</w:t></w:r></w:dir>
            <w:dir w:val="ltr"><w:r><w:t>Six</w:t></w:r></w:dir>
            """);
        var document = DocxReader.Read(input);
        var runs = document.Paragraphs.Single().Runs;
        runs[0].BidiScope.Should().BeSameAs(runs[1].BidiScope);
        runs[4].BidiScope.Should().NotBeSameAs(runs[5].BidiScope);
        runs[0].Formatting.Rtl.Should().BeTrue();
        runs[2].Formatting.Rtl.Should().BeFalse();
        var clone = TextDocument.CreateEmpty();
        clone.Blocks.Clear();
        clone.Blocks.AddRange(DocumentModelCloner.CloneBlocks(document, RevisionClonePolicy.Preserve));
        for (var pass = 0; pass < 2; pass++)
        {
            using var output = new MemoryStream();
            DocxWriter.Write(clone, output);
            output.Position = 0;
            using (var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true))
            using (var stream = zip.GetEntry("word/document.xml")!.Open())
            {
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                var scopes = XDocument.Load(stream).Descendants().Where(e => e.Name == w + "dir" || e.Name == w + "bdo").ToArray();
                scopes.Select(e => e.Name.LocalName).Should().Equal("dir", "bdo", "bdo", "dir", "dir");
                scopes.Select(e => (string?)e.Attribute(w + "val")).Should().Equal("rtl", "ltr", "rtl", "ltr", "ltr");
                scopes[0].Descendants(w + "rtl").Should().BeEmpty("the visual fallback is not an authored run property");
                scopes[0].Descendants(w + "hyperlink").Should().HaveCount(1);
                scopes[2].Descendants(w + "rtl").Should().HaveCount(1);
            }
            output.Position = 0;
            clone = DocxReader.Read(output);
            runs = clone.Paragraphs.Single().Runs;
            runs.Select(r => r.Text).Should().Equal("One", "Two", "Three", "Four", "Five", "Six");
            runs[0].Formatting.Bold.Should().BeTrue();
            runs[1].Formatting.Italic.Should().BeTrue();
            runs[1].BidiScope.Should().BeSameAs(runs[0].BidiScope);
        }
    }

    [Theory]
    [InlineData("<w:dir w:val='rtl'><w:bdo w:val='ltr'><w:r><w:t>x</w:t></w:r></w:bdo></w:dir>")]
    [InlineData("<w:dir w:val='invalid'><w:r><w:t>x</w:t></w:r></w:dir>")]
    [InlineData("<w:hyperlink w:anchor='mark'><w:dir w:val='rtl'><w:r><w:t>x</w:t></w:r></w:dir></w:hyperlink>")]
    public void UnsupportedScopesAreRejected(string markup)
    {
        using var input = BuildPackage(markup);
        var read = () => DocxReader.Read(input);
        read.Should().Throw<NotSupportedException>();
    }

    private static MemoryStream BuildPackage(string? markup = null)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(zip, "[Content_Types].xml", """
                <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                  <Default Extension="xml" ContentType="application/xml"/>
                  <Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>
                </Types>
                """);
            Add(zip, "_rels/.rels", """
                <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                  <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>
                </Relationships>
                """);
            markup ??= """
                    <w:r><w:t>Before </w:t></w:r>
                    <w:dir w:val="rtl"><w:r><w:t>אבג </w:t></w:r><w:hyperlink w:anchor="bookmark"><w:r><w:t>forced </w:t></w:r></w:hyperlink></w:dir>
                    <w:bdo w:val="rtl"><w:r><w:t>مرحبا</w:t></w:r></w:bdo>
                    <w:r><w:t> after</w:t></w:r>
                """;
            Add(zip, "word/document.xml", $"""
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:body><w:p>
                    {markup}
                  </w:p><w:sectPr/></w:body>
                </w:document>
                """);
        }
        stream.Position = 0;
        return stream;
    }

    private static void Add(ZipArchive zip, string path, string xml)
    {
        var entry = zip.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(xml);
    }
}
