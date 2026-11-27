using System.IO.Compression;
using System.Xml.Linq;

namespace FreeW.Core.IO.Tests;

public sealed class EmptyTableHeaderFooterTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    [Theory]
    [InlineData(false, "exact", TableRowHeightRule.Exact)]
    [InlineData(true, "atLeast", TableRowHeightRule.AtLeast)]
    public void ImportedRunlessDecoratedTableSurvivesWriteAndReimport(bool footer, string heightRule, TableRowHeightRule expectedRule)
    {
        // Generate a package with a real relationship/reference, then replace only its story XML.
        // No empty-string runs are used: each source cell contains exactly <w:p/>.
        var document = TextDocument.CreateEmpty();
        if (footer) document.Footer = new HeaderFooter("seed"); else document.Header = new HeaderFooter("seed");
        using var package = new MemoryStream();
        DocxWriter.Write(document, package);
        package.Position = 0;
        using (var zip = new ZipArchive(package, ZipArchiveMode.Update, leaveOpen: true))
        {
            var name = footer ? "word/footer1.xml" : "word/header1.xml";
            zip.GetEntry(name)!.Delete();
            using var stream = zip.CreateEntry(name).Open();
            new XDocument(new XElement(W + (footer ? "ftr" : "hdr"),
                new XElement(W + "tbl",
                    new XElement(W + "tblPr", new XElement(W + "tblW", new XAttribute(W + "w", 4320), new XAttribute(W + "type", "dxa")),
                        new XElement(W + "tblBorders", new[] { "top", "bottom", "left", "right", "insideV" }.Select(edge =>
                            new XElement(W + edge, new XAttribute(W + "val", "single"), new XAttribute(W + "sz", 16), new XAttribute(W + "color", "123456"))))),
                    new XElement(W + "tblGrid", new XElement(W + "gridCol", new XAttribute(W + "w", 2160)), new XElement(W + "gridCol", new XAttribute(W + "w", 2160))),
                    new XElement(W + "tr", new XElement(W + "trPr", new XElement(W + "trHeight", new XAttribute(W + "val", 1200), new XAttribute(W + "hRule", heightRule))),
                        new[] { "943634", "26734D" }.Select(color => new XElement(W + "tc",
                            new XElement(W + "tcPr", new XElement(W + "tcW", new XAttribute(W + "w", 2160), new XAttribute(W + "type", "dxa")),
                                new XElement(W + "shd", new XAttribute(W + "fill", color))), new XElement(W + "p"))))), new XElement(W + "p"))).Save(stream);
        }
        package.Position = 0;
        var imported = DocxReader.Read(package);
        var original = (footer ? imported.Footer : imported.Header)!;
        AssertStory(original, expectedRule);
        using var saved = new MemoryStream();
        DocxWriter.Write(imported, saved);
        saved.Position = 0;
        var reopened = DocxReader.Read(saved);
        (footer ? reopened.Footer : reopened.Header).Should().NotBeNull("a runless table still owns visible layout");
        AssertStory((footer ? reopened.Footer : reopened.Header)!, expectedRule);
        AssertStory(original, expectedRule);
    }

    [Fact]
    public void DecoratedOwnerRetainsExplicitBlankUnlinkAndAbsentLinkedSlots()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("first") { SectionBreak = new Section(new PageSettings()) });
        document.Blocks.Add(new Paragraph("second") { SectionBreak = new Section(new PageSettings()) });
        document.Blocks.Add(new Paragraph("third"));
        var table = Table.Create(1, 2);
        table.Rows[0].HeightPt = 60;
        table.Rows[0].Cells[0].ShadingColorHex = "#943634";
        var story = new HeaderFooter { Table = table };
        foreach (var cell in table.Rows[0].Cells) { cell.Paragraphs[0].Runs.Clear(); story.Paragraphs.Add(cell.Paragraphs[0]); }
        document.Sections[0].HeadersFooters.Header = story;
        document.Sections[1].HeadersFooters.Header = new HeaderFooter();
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
        var reopened = DocxReader.Read(stream);
        reopened.Sections[0].HeadersFooters.Header.Should().NotBeNull();
        reopened.Sections[0].HeadersFooters.Header!.Table.Should().NotBeNull();
        reopened.Sections[1].HeadersFooters.Header.Should().NotBeNull("explicit blank must stop inheriting the decorated table");
        reopened.Sections[1].HeadersFooters.Header!.Table.Should().BeNull();
        reopened.Sections[1].HeadersFooters.Header!.IsEmpty.Should().BeTrue();
        reopened.Sections[2].HeadersFooters.Header.Should().BeNull("the next section remains linked to its blank predecessor");
    }

    [Fact]
    public void RunlessFirstPageTableHiddenInOwnerSurvivesForLaterLinkedSection()
    {
        var document = TextDocument.CreateEmpty();
        document.Blocks.Clear();
        document.Blocks.Add(new Paragraph("first") { SectionBreak = new Section(new PageSettings()) });
        document.Blocks.Add(new Paragraph("second"));
        document.Sections[1].Page.DifferentFirstPage = true;
        var table = Table.Create(1, 2);
        table.Rows[0].HeightPt = 60;
        table.Rows[0].Cells[0].ShadingColorHex = "#943634";
        var story = new HeaderFooter { Table = table };
        foreach (var cell in table.Rows[0].Cells) { cell.Paragraphs[0].Runs.Clear(); story.Paragraphs.Add(cell.Paragraphs[0]); }
        document.Sections[0].HeadersFooters.FirstHeader = story;
        using var stream = new MemoryStream(); DocxWriter.Write(document, stream); stream.Position = 0;
        var reopened = DocxReader.Read(stream);
        reopened.Sections[0].HeadersFooters.FirstHeader.Should().NotBeNull();
        reopened.Sections[0].HeadersFooters.FirstHeader!.Table.Should().NotBeNull();
        reopened.Sections[0].Page.DifferentFirstPage.Should().BeFalse();
        reopened.Sections[1].HeadersFooters.FirstHeader.Should().BeNull();
        reopened.Sections[1].Page.DifferentFirstPage.Should().BeTrue();
    }

    private static void AssertStory(HeaderFooter story, TableRowHeightRule rule)
    {
        story.IsEmpty.Should().BeTrue("legacy run emptiness remains separate from table structure");
        story.Table.Should().NotBeNull();
        story.Table!.Rows.Should().ContainSingle();
        story.Table.Rows[0].Cells.Should().HaveCount(2);
        story.Table.Rows[0].HeightPt.Should().Be(60);
        story.Table.Rows[0].HeightRule.Should().Be(rule);
        story.Table.Rows[0].Cells.Select(cell => cell.ShadingColorHex).Should().Equal("#943634", "#26734D");
        story.Table.Borders!.Top!.Style.Should().Be(BorderLineStyle.Single);
        story.Paragraphs.Should().HaveCount(2).And.OnlyContain(p => p.Runs.Count == 0);
        for (var i = 0; i < 2; i++) story.Paragraphs[i].Should().BeSameAs(story.Table.Rows[0].Cells[i].Paragraphs.Single());
    }
}
