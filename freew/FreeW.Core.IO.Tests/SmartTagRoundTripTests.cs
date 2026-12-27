using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public class SmartTagRoundTripTests
{
    [Fact]
    public void SmartTagContent_PreservesWrapperAndFormattedRuns()
    {
        using var input = BuildPackage();
        var read = DocxReader.Read(input);
        var paragraph = read.Paragraphs.Single();

        paragraph.PlainText.Should().Be("23 July 2026");
        paragraph.Runs.Single().Formatting.Bold.Should().BeTrue();

        byte[] rewritten;
        using (var output = new MemoryStream())
        {
            DocxWriter.Write(read, output);
            rewritten = output.ToArray();
        }

        using (var zip = new ZipArchive(new MemoryStream(rewritten), ZipArchiveMode.Read))
        using (var reader = new StreamReader(zip.GetEntry("word/document.xml")!.Open()))
        {
            var documentXml = reader.ReadToEnd();
            documentXml.Should().Contain("23 July 2026");
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var tag = XDocument.Parse(documentXml).Descendants(w + "smartTag").Single();
            ((string?)tag.Attribute(w + "element")).Should().Be("date");
            ((string?)tag.Attribute(w + "uri")).Should().Be("urn:schemas-microsoft-com:office:smarttags");
        }

        var reread = DocxReader.Read(new MemoryStream(rewritten)).Paragraphs.Single();
        reread.PlainText.Should().Be("23 July 2026");
        reread.Runs.Single().Formatting.Bold.Should().BeTrue();
    }

    [Fact]
    public void AdjacentTagsPreserveIdentityPropertiesAndFormattingAcrossCloneAndSave()
    {
        using var input = BuildPackage("""
            <w:smartTag w:uri="urn:test" w:element="date">
              <w:smartTagPr><w:attr w:name="kind" w:val="calendar"/></w:smartTagPr>
              <w:r><w:rPr><w:b/></w:rPr><w:t>First</w:t></w:r>
              <w:r><w:rPr><w:i/></w:rPr><w:t>Second</w:t></w:r>
            </w:smartTag>
            <w:smartTag w:uri="urn:test" w:element="date"><w:r><w:t>Third</w:t></w:r></w:smartTag>
            """);
        var document = DocxReader.Read(input);
        var runs = document.Paragraphs.Single().Runs;
        runs[0].SmartTag.Should().NotBeNull();
        runs[1].SmartTag.Should().BeSameAs(runs[0].SmartTag);
        runs[2].SmartTag.Should().NotBeSameAs(runs[0].SmartTag);
        var clone = TextDocument.CreateEmpty();
        clone.Blocks.Clear();
        clone.Blocks.AddRange(DocumentModelCloner.CloneBlocks(document, RevisionClonePolicy.Preserve));
        for (var pass = 0; pass < 2; pass++)
        {
            using var output = new MemoryStream();
            DocxWriter.Write(clone, output);
            output.Position = 0;
            using (var zip = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true))
            using (var xml = zip.GetEntry("word/document.xml")!.Open())
            {
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                var tags = XDocument.Load(xml).Descendants(w + "smartTag").ToArray();
                tags.Should().HaveCount(2);
                tags[0].Elements(w + "r").Should().HaveCount(2);
                ((string?)tags[0].Element(w + "smartTagPr")?.Element(w + "attr")?.Attribute(w + "val"))
                    .Should().Be("calendar");
            }
            output.Position = 0;
            clone = DocxReader.Read(output);
            runs = clone.Paragraphs.Single().Runs;
            runs.Select(run => run.Text).Should().Equal("First", "Second", "Third");
            runs[0].Formatting.Bold.Should().BeTrue();
            runs[1].Formatting.Italic.Should().BeTrue();
            runs[1].SmartTag.Should().BeSameAs(runs[0].SmartTag);
            runs[2].SmartTag.Should().NotBeSameAs(runs[0].SmartTag);
        }
    }

    [Theory]
    [InlineData("<w:smartTag><w:smartTag><w:r><w:t>x</w:t></w:r></w:smartTag></w:smartTag>")]
    [InlineData("<w:smartTag><w:customXml><w:r><w:t>x</w:t></w:r></w:customXml></w:smartTag>")]
    [InlineData("<w:hyperlink w:anchor='target'><w:smartTag><w:r><w:t>x</w:t></w:r></w:smartTag></w:hyperlink>")]
    public void UnsupportedNestingIsRejected(string markup)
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
            markup ??= """<w:smartTag w:uri="urn:schemas-microsoft-com:office:smarttags" w:element="date"><w:r><w:rPr><w:b/></w:rPr><w:t>23 July 2026</w:t></w:r></w:smartTag>""";
            Add(zip, "word/document.xml", $"""
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:body>
                    <w:p>{markup}</w:p>
                    <w:sectPr/>
                  </w:body>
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
