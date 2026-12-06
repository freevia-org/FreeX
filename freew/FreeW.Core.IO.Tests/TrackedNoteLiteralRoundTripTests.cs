using System.IO.Compression;
using System.Xml.Linq;
using FreeW.Core.Model;

namespace FreeW.Core.IO.Tests;

public sealed class TrackedNoteLiteralRoundTripTests
{
    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Author = "Review User", Date = "2026-12-06T10:00:00Z";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void NoteReplacementSerializesBothRevisionsAndReopensWithoutTouchingTheSource(bool endnote, bool nested)
    {
        var document = new TextDocument { TrackRevisions = true };
        document.Blocks.Add(new Paragraph("BODY"));
        var paragraph = new Paragraph { MarkFormatting = new RunFormatting { Italic = true } };
        paragraph.Runs.Add(new Run("") { NoteReferenceMark = endnote ? NoteReferenceMarkKind.Endnote : NoteReferenceMarkKind.Footnote });
        paragraph.Runs.Add(new Run("source", new RunFormatting { Bold = true }));
        IReadOnlyList<Block> roots = [paragraph];
        if (nested)
        {
            var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0]; var inner = Table.Create(1, 1);
            cell.NestedTables.Add(inner); cell.NestedTableParagraphOffsets.Add(0);
            inner.Rows[0].Cells[0].Paragraphs.Clear(); inner.Rows[0].Cells[0].Paragraphs.Add(paragraph); roots = [outer];
        }
        if (endnote) document.Endnotes[7] = Endnote.FromOrderedBlocks(7, roots);
        else document.Footnotes[7] = Footnote.FromOrderedBlocks(7, roots);
        var source = paragraph.Runs[1]; var address = NoteStoryOwner.Capture(document, 7, !endnote).ParagraphAddress(paragraph);
        var bus = new DocumentCommandBus(new Context(document));
        NoteEditorPlanner.TrackedLiteral(address, new(source, 1, 1), new(source, 1, 3), "NEW", Author, Date)!.Execute(bus, "replace note text");
        var runs = paragraph.Runs.ToArray(); var snapshot = System.Text.Json.JsonSerializer.Serialize(paragraph);
        using var output = new MemoryStream(); DocxWriter.Write(document, output); var bytes = output.ToArray();
        using (var archive = new ZipArchive(new MemoryStream(bytes)))
        {
            var part = archive.GetEntry(endnote ? "word/endnotes.xml" : "word/footnotes.xml")!;
            using var input = part.Open(); var xml = XDocument.Load(input);
            xml.Descendants(W + "ins").Single().Value.Should().Be("NEW");
            xml.Descendants(W + "del").Single().Descendants(W + "delText").Single().Value.Should().Be("ou");
            xml.Descendants(W + "ins").Single().Attribute(W + "author")!.Value.Should().Be(Author);
            xml.Descendants(W + "del").Single().Attribute(W + "date")!.Value.Should().Be(Date);
            xml.Descendants(endnote ? W + "endnoteRef" : W + "footnoteRef").Single()
                .Ancestors().Should().NotContain(element => element.Name == W + "ins" || element.Name == W + "del");
        }
        var reopened = DocxReader.Read(new MemoryStream(bytes));
        var content = endnote ? reopened.Endnotes[7].Content : reopened.Footnotes[7].Content;
        var actual = content.Single(p => p.Runs.Any(run => run.Revision == RevisionKind.Inserted));
        var insertion = actual.Runs.Single(run => run.Revision == RevisionKind.Inserted);
        var deletion = actual.Runs.Single(run => run.Revision == RevisionKind.Deleted);
        insertion.Text.Should().Be("NEW"); deletion.Text.Should().Be("ou");
        insertion.RevisionAuthor.Should().Be(Author); deletion.RevisionAuthor.Should().Be(Author);
        insertion.RevisionDateXml.Should().Be(Date); deletion.RevisionDateXml.Should().Be(Date);
        actual.Runs[0].NoteReferenceMark.Should().Be(paragraph.Runs[0].NoteReferenceMark);
        actual.Runs[0].Revision.Should().Be(RevisionKind.None); actual.MarkFormatting!.Italic.Should().BeTrue();
        actual.Runs[1].Text = "changed readback";
        paragraph.Runs.Should().Equal(runs); System.Text.Json.JsonSerializer.Serialize(paragraph).Should().Be(snapshot);
        document.Blocks.OfType<Paragraph>().Single().PlainText.Should().Be("BODY");
    }

    private sealed record Context(TextDocument Document) : IDocumentCommandContext;
}
