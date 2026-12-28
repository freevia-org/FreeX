using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class InlineCustomXmlRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Fact]
    public void FormattedAdjacentWrappersSurviveCloneAndRepeatedSave()
    {
        using var package = CreatePackage("""
            <w:p>
              <w:r><w:t>outside</w:t></w:r>
              <w:customXml w:element="customer" w:uri="urn:example">
                <w:customXmlPr><w:attr w:name="key" w:val="value"/></w:customXmlPr>
                <w:r><w:rPr><w:b/></w:rPr><w:t>Bold</w:t></w:r>
                <w:r><w:rPr><w:i/></w:rPr><w:t>Italic</w:t></w:r>
              </w:customXml>
              <w:customXml w:element="customer" w:uri="urn:example">
                <w:r><w:t>Other</w:t></w:r>
              </w:customXml>
              <w:r><w:t>after</w:t></w:r>
            </w:p>
            """);
        var document = DocxReader.Read(package);
        var runs = document.Paragraphs.Single().Runs;
        runs.Select(run => run.Text).Should().Equal("outside", "Bold", "Italic", "Other", "after");
        runs[0].InlineCustomXml.Should().BeNull();
        runs[1].InlineCustomXml.Should().NotBeNull();
        runs[2].InlineCustomXml.Should().BeSameAs(runs[1].InlineCustomXml);
        runs[3].InlineCustomXml.Should().NotBeSameAs(runs[1].InlineCustomXml);
        runs[1].Formatting.Bold.Should().BeTrue();
        runs[2].Formatting.Italic.Should().BeTrue();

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
                var root = XDocument.Load(xml);
                var wrappers = root.Descendants(W + "customXml").ToArray();
                wrappers.Should().HaveCount(2);
                ((string?)wrappers[0].Attribute(W + "element")).Should().Be("customer");
                ((string?)wrappers[0].Attribute(W + "uri")).Should().Be("urn:example");
                ((string?)wrappers[0].Element(W + "customXmlPr")?.Element(W + "attr")?.Attribute(W + "val"))
                    .Should().Be("value");
                wrappers[0].Elements(W + "r").Should().HaveCount(2);
                wrappers[1].Elements(W + "r").Should().HaveCount(1);
            }
            output.Position = 0;
            clone = DocxReader.Read(output);
            var reread = clone.Paragraphs.Single().Runs;
            reread.Select(run => run.Text).Should().Equal("outside", "Bold", "Italic", "Other", "after");
            reread[1].Formatting.Bold.Should().BeTrue();
            reread[2].Formatting.Italic.Should().BeTrue();
            reread[1].InlineCustomXml.Should().BeSameAs(reread[2].InlineCustomXml);
            reread[3].InlineCustomXml.Should().NotBeSameAs(reread[1].InlineCustomXml);
        }
    }

    [Fact]
    public void NestedWrappersAreRejectedInsteadOfFlattened()
    {
        using var package = CreatePackage("""
            <w:p><w:customXml w:element="outer"><w:customXml w:element="inner">
              <w:r><w:t>text</w:t></w:r>
            </w:customXml></w:customXml></w:p>
            """);
        var read = () => DocxReader.Read(package);
        read.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void WrapperInsideHyperlinkIsRejectedInsteadOfChangingOwnership()
    {
        using var package = CreatePackage("""
            <w:p><w:hyperlink w:anchor="target"><w:customXml w:element="customer">
              <w:r><w:t>text</w:t></w:r>
            </w:customXml></w:hyperlink></w:p>
            """);
        var read = () => DocxReader.Read(package);
        read.Should().Throw<NotSupportedException>();
    }

    private static MemoryStream CreatePackage(string body)
    {
        var package = new MemoryStream();
        DocxWriter.Write(TextDocument.CreateEmpty(), package);
        package.Position = 0;
        using (var zip = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry("word/document.xml")!.Delete();
            using var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open());
            writer.Write($"""<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>{body}</w:body></w:document>""");
        }
        package.Position = 0;
        return package;
    }
}
