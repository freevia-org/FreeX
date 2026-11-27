using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed partial class OrderedHeaderFooterDocxTests
{
    [Fact]
    public void DrawingTextBoxParagraphs_RemainOwnedByTheirShapeNotStoryAliases()
    {
        var paragraph = new Paragraph("outer");
        paragraph.Runs.Add(Run.FromShape(Shape.TextBoxWith("inside", 50, 20)));
        var seed = new TextDocument { Header = new HeaderFooter() };
        seed.Header.Paragraphs.Add(paragraph); seed.Blocks.Add(new Paragraph("body"));
        using var stream = new MemoryStream(); DocxWriter.Write(seed, stream); stream.Position = 0;
        var document = ReadOrdered(stream);
        void AssertOwnership(HeaderFooter story)
        {
            story.OrderedBlocks!.Should().ContainSingle(); story.Paragraphs.Should().ContainSingle();
            var shape = story.Paragraphs.Single().Runs.Single(run => run.Shape is not null).Shape!;
            shape.TextParagraphs.Should().ContainSingle().Which.PlainText.Should().Be("inside");
            story.Paragraphs.Should().NotContain(shape.TextParagraphs[0]);
        }
        AssertOwnership(document.Header!); AssertOwnership(OrderedRoundTrip(document).Header!);
    }

    [Fact]
    public void OrderedMixedStory_RetainsPartLocalImageLinkFieldBookmarkRevisionAndNumbering()
    {
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a5xkAAAAASUVORK5CYII=");
        var picture = new Paragraph(); picture.Runs.Add(Run.FromImage(new InlineImage(png, 23, 17)));
        var seed = new TextDocument { Header = new HeaderFooter() }; seed.Header.Paragraphs.Add(picture);
        seed.Blocks.Add(new Paragraph("body"));
        using var seedBytes = new MemoryStream(); DocxWriter.Write(seed, seedBytes); seedBytes.Position = 0;
        using var seedZip = new ZipArchive(seedBytes, ZipArchiveMode.Read);
        XDocument Load(ZipArchive zip, string name) { using var input = zip.GetEntry(name)!.Open(); return XDocument.Load(input); }
        var imageRun = Load(seedZip, "word/header1.xml").Descendants(W + "r").Single();
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        var headerRels = Load(seedZip, "word/_rels/header1.xml.rels");
        headerRels.Root!.Add(new XElement(rel + "Relationship", new XAttribute("Id", "sameLink"),
            new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink"),
            new XAttribute("Target", "https://example.invalid/header"), new XAttribute("TargetMode", "External")));
        var extra = new Dictionary<string, byte[]>();
        foreach (var entry in seedZip.Entries.Where(entry => entry.FullName.StartsWith("word/media/", StringComparison.Ordinal)))
        { using var source = entry.Open(); using var buffer = new MemoryStream(); source.CopyTo(buffer); extra[entry.FullName] = buffer.ToArray(); }
        extra["word/_rels/header1.xml.rels"] = Encoding.UTF8.GetBytes(headerRels.ToString());
        extra["word/_rels/document.xml.rels"] = Encoding.UTF8.GetBytes("<Relationships xmlns=\"" + rel + "\"><Relationship Id=\"header\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/header\" Target=\"header1.xml\"/><Relationship Id=\"sameLink\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink\" Target=\"https://example.invalid/body\" TargetMode=\"External\"/></Relationships>");
        extra["word/numbering.xml"] = Encoding.UTF8.GetBytes("<w:numbering xmlns:w=\"" + W + "\"><w:abstractNum w:abstractNumId=\"42\"><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"upperRoman\"/><w:lvlRestart w:val=\"0\"/><w:lvlText w:val=\"Article %1.\"/></w:lvl></w:abstractNum><w:num w:numId=\"7\"><w:abstractNumId w:val=\"42\"/></w:num></w:numbering>");
        // Explicit level-restart policy takes the preserved-numbering route rather than a native list.
        var rich = "<w:p><w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"7\"/></w:numPr><w:rPr><w:ins w:id=\"11\" w:author=\"Reviewer\" w:date=\"2026-01-01T00:00:00Z\"/><w:b/></w:rPr></w:pPr><w:bookmarkStart w:id=\"1\" w:name=\"SyntheticAnchor\"/><w:hyperlink r:id=\"sameLink\"><w:r><w:t>linked</w:t></w:r></w:hyperlink><w:fldSimple w:instr=\" PAGE \"><w:r><w:t>1</w:t></w:r></w:fldSimple><w:ins w:id=\"12\" w:author=\"Reviewer\" w:date=\"2026-01-01T00:00:00Z\"><w:r><w:t>tracked</w:t></w:r></w:ins>" + imageRun + "<w:bookmarkEnd w:id=\"1\"/></w:p>";
        using var input = SourcePackage(P("before") + T(rich) + P("after"), extra);
        var document = ReadOrdered(input);
        void AssertMetadata(TextDocument value)
        {
            var story = value.Header!; story.OrderedBlocks!.Should().HaveCount(3);
            var paragraph = ((Table)story.OrderedBlocks[1]).Rows[0].Cells[0].Paragraphs.Single();
            story.Paragraphs[1].Should().BeSameAs(paragraph);
            paragraph.Runs.Single(run => run.Image is not null).Image!.PngBytes.Should().Equal(png);
            paragraph.Runs.Single(run => run.HyperlinkUrl is not null).HyperlinkUrl.Should().Be("https://example.invalid/header");
            paragraph.Runs.Should().Contain(run => run.FieldKind == RunFieldKind.PageNumber);
            paragraph.BookmarkNames.Should().Contain("SyntheticAnchor"); paragraph.BookmarkBoundaries.Should().HaveCount(2);
            paragraph.Runs.Should().Contain(run => run.Revision == RevisionKind.Inserted && run.RevisionAuthor == "Reviewer" && run.Text == "tracked");
            paragraph.MarkRevision.Should().Be(RevisionKind.Inserted); paragraph.MarkFormatting!.Bold.Should().BeTrue();
            paragraph.PreservedNumbering.Should().NotBeNull(); paragraph.PreservedNumbering!.Value.Ilvl.Should().Be(0);
        }
        AssertMetadata(document);
        AssertMetadata(OrderedRoundTrip(document));
        using var output = new MemoryStream(); DocxWriter.Write(document, output); output.Position = 0;
        using var zip = new ZipArchive(output, ZipArchiveMode.Read);
        var numbering = Load(zip, "word/numbering.xml");
        numbering.Descendants(W + "lvlRestart").Single().Attribute(W + "val")!.Value.Should().Be("0");
        var numId = Load(zip, "word/header1.xml").Descendants(W + "numPr").Single().Element(W + "numId")!.Attribute(W + "val")!.Value;
        numbering.Root!.Elements(W + "num").Should().Contain(element => element.Attribute(W + "numId")!.Value == numId);
    }
}
