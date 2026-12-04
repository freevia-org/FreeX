using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class DocxNoteOrderedStoryFoundationTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel = "http://schemas.openxmlformats.org/package/2006/relationships";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TableOnlyNotesHaveNoInjectedHeaderParagraphOrAutomaticMark(bool endnote)
    {
        var table = Table.Create(1, 1); table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("only cell"));
        var document = WithNote(endnote, [table], automaticMark: false);
        using var output = Save(document); using var archive = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        var note = Note(archive, endnote);
        note.Elements().Select(element => element.Name.LocalName).Should().Equal("tbl");
        note.Descendants(W + (endnote ? "endnoteRef" : "footnoteRef")).Should().BeEmpty();
        output.Position = 0; var reopened = DocxReader.Read(output);
        var roots = endnote ? reopened.Endnotes[47].OrderedBlocks! : reopened.Footnotes[47].OrderedBlocks!;
        var aliases = endnote ? reopened.Endnotes[47].Content : reopened.Footnotes[47].Content;
        var reopenedTable = roots.Should().ContainSingle().Which.Should().BeOfType<Table>().Which;
        aliases.Should().ContainSingle().Which.Should().BeSameAs(reopenedTable.Rows[0].Cells[0].Paragraphs[0]);
        aliases[0].PlainText.Should().Be("only cell");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmptyLegacyNotesKeepTheirSingleParagraphAndLegacyAutomaticMark(bool endnote)
    {
        var document = TextDocument.CreateEmpty();
        if (endnote) document.Endnotes[47] = new Endnote(47); else document.Footnotes[47] = new Footnote(47);
        using var output = Save(document); using var archive = new ZipArchive(output, ZipArchiveMode.Read);
        var note = Note(archive, endnote);
        note.Elements().Select(element => element.Name.LocalName).Should().Equal("p");
        note.Descendants(W + (endnote ? "endnoteRef" : "footnoteRef")).Should().ContainSingle();
        note.Descendants(W + "t").Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedCellsPreserveOrderAndUseNoteLocalImageHyperlinkControlAndNumberingResources(bool endnote)
    {
        var table = Table.Create(1, 1); var cell = table.Rows[0].Cells[0]; cell.Paragraphs.Clear();
        cell.Paragraphs.Add(new Paragraph("cell before")); cell.Paragraphs.Add(new Paragraph("cell after"));
        var nested = Table.Create(1, 1); cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1);
        var paragraph = nested.Rows[0].Cells[0].Paragraphs[0];
        paragraph.Formatting = paragraph.Formatting with { ListKind = ListKind.Number, ListStartOverride = 4 };
        paragraph.Runs.Add(new Run("linked") { HyperlinkUrl = "https://example.invalid/note-cell",
            Control = new ContentControl(ContentControlKind.RichText, Tag: "note-cell-control") });
        paragraph.Runs.Add(new Run("cached-source") { FieldKind = RunFieldKind.PageNumber });
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a8mQAAAAASUVORK5CYII=");
        paragraph.Runs.Add(Run.FromImage(new InlineImage(png, 12, 12)));
        var document = WithNote(endnote, [new Paragraph("before"), table, new Paragraph("after")], automaticMark: false);
        using var output = Save(document); using var archive = new ZipArchive(output, ZipArchiveMode.Read, leaveOpen: true);
        var note = Note(archive, endnote); var outerCell = note.Element(W + "tbl")!.Element(W + "tr")!.Element(W + "tc")!;
        outerCell.Elements().Where(element => element.Name != W + "tcPr").Select(element => element.Name.LocalName)
            .Should().Equal("p", "tbl", "p");
        var relations = Part(archive, endnote ? "word/_rels/endnotes.xml.rels" : "word/_rels/footnotes.xml.rels");
        var imageId = note.Descendants(A + "blip").Should().ContainSingle().Which.Attribute(R + "embed")!.Value;
        var image = relations.Root!.Elements(Rel + "Relationship").Single(item => (string?)item.Attribute("Id") == imageId);
        image.Attribute("Target")!.Value.Should().StartWith(endnote ? "media/endnote_image" : "media/footnote_image");
        archive.GetEntry("word/" + image.Attribute("Target")!.Value).Should().NotBeNull();
        relations.Root!.Elements(Rel + "Relationship").Should().ContainSingle(item => (string?)item.Attribute("Target") == "https://example.invalid/note-cell");
        note.Descendants(W + "tag").Should().ContainSingle(item => (string?)item.Attribute(W + "val") == "note-cell-control");
        note.Descendants(W + "numPr").Should().ContainSingle(); archive.GetEntry("word/numbering.xml").Should().NotBeNull();
        output.Position = 0; var reopened = DocxReader.Read(output);
        var content = endnote ? reopened.Endnotes[47].Content : reopened.Footnotes[47].Content;
        var rich = content.Should().ContainSingle(item => item.Runs.Any(run => run.FieldKind == RunFieldKind.PageNumber)).Which;
        rich.Runs.Should().ContainSingle(run => run.FieldKind == RunFieldKind.PageNumber).Which.Text.Should().Be("cached-source");
        rich.Runs.Should().ContainSingle(run => run.Image != null).Which.Image!.Bytes.Should().Equal(png);
        rich.Runs.Should().ContainSingle(run => run.HyperlinkUrl == "https://example.invalid/note-cell").Which.Control!.Tag.Should().Be("note-cell-control");
    }

    [Theory]
    [InlineData("aliases")]
    [InlineData("chart")]
    public void InvalidOrUnsupportedOrderedNotesRefuseBeforeTouchingAStream(string failure)
    {
        var table = Table.Create(1, 1); var document = WithNote(false, [table], automaticMark: false);
        if (failure == "aliases") document.Footnotes[47].Content.Clear();
        else table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(Run.FromChart(new Chart()));
        using var destination = new MemoryStream(); destination.Write(new byte[] { 4, 3, 2, 1 }); destination.Position = 2;
        Action write = () => DocxWriter.Write(document, destination);
        if (failure == "aliases") write.Should().Throw<NoteStoryIntegrityException>();
        else write.Should().Throw<NotSupportedException>();
        destination.ToArray().Should().Equal(new byte[] { 4, 3, 2, 1 }); destination.Position.Should().Be(2);
        using var temporary = new TestTemporaryDirectory("freew-ordered-note-destination-");
        var path = Path.Combine(temporary.Path, "existing.docx"); File.WriteAllBytes(path, new byte[] { 4, 3, 2, 1 });
        Action writePath = () => DocxWriter.Write(document, path);
        if (failure == "aliases") writePath.Should().Throw<NoteStoryIntegrityException>();
        else writePath.Should().Throw<NotSupportedException>();
        File.ReadAllBytes(path).Should().Equal(new byte[] { 4, 3, 2, 1 });
    }

    private static TextDocument WithNote(bool endnote, IEnumerable<Block> blocks, bool automaticMark)
    {
        var document = TextDocument.CreateEmpty();
        if (endnote) document.Endnotes[47] = Endnote.FromOrderedBlocks(47, blocks);
        else document.Footnotes[47] = Footnote.FromOrderedBlocks(47, blocks);
        if (endnote) document.Endnotes[47].HasAutomaticReferenceMark = automaticMark;
        else document.Footnotes[47].HasAutomaticReferenceMark = automaticMark;
        return document;
    }
    private static MemoryStream Save(TextDocument document)
    {
        var output = new MemoryStream(); DocxWriter.Write(document, output); output.Position = 0; return output;
    }
    private static XElement Note(ZipArchive archive, bool endnote) => Part(archive, endnote ? "word/endnotes.xml" : "word/footnotes.xml").Root!
        .Elements(W + (endnote ? "endnote" : "footnote")).Single(note => (string?)note.Attribute(W + "id") == "47");
    private static XDocument Part(ZipArchive archive, string name)
    {
        using var input = archive.GetEntry(name)!.Open(); return XDocument.Load(input);
    }
}
