using FluentAssertions;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;
using Xunit;

namespace FreeW.App.Presentation.Tests.Editing;

public sealed class DocumentNoteAnchorPlannerTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TextBoxReferencesRetainTheirOwnParagraphAndRun(bool footnote)
    {
        Run Reference(int id) => footnote ? Run.FootnoteReference(id) : Run.EndnoteReference(id);
        var inner = new Paragraph { Runs = { new Run("box "), Reference(2) } };
        var shape = new Shape(ShapeKind.TextBox, 120, 60);
        shape.TextParagraphs.Add(inner);
        var body = new Paragraph { Runs = { Reference(1), new Run("") { Shape = shape }, Reference(3) } };
        var anchors = DocumentNoteAnchorPlanner.ReferencesInBlock(body, 4, footnote).ToArray();
        anchors.Select(a => a.Id).Should().Equal(1, 2, 3);
        anchors[1].Position.Should().BeNull();
        anchors[1].Paragraph.Should().BeSameAs(inner);
        anchors[1].Run.Should().BeSameAs(inner.Runs[1]);
        anchors[1].ParagraphOffset.Should().Be(4);
    }

    [Fact]
    public void ReferencesInBlock_ProjectsNestedReferencesWithoutInventingDirectCellCoordinates()
    {
        var table = new Table();
        var row = new TableRow { GridBefore = 1 };
        var cell = new TableCell { GridSpan = 2 };
        cell.Paragraphs.Add(new Paragraph { Runs = { new Run("abc"), new Run("") { FootnoteId = 7 } } });
        var nested = new Table();
        var nestedRow = new TableRow();
        var nestedCell = new TableCell();
        nestedCell.Paragraphs.Add(new Paragraph { Runs = { Run.FootnoteReference(8) } });
        nestedRow.Cells.Add(nestedCell);
        nested.Rows.Add(nestedRow);
        cell.NestedTables.Add(nested);
        cell.NestedTableParagraphOffsets.Add(1);
        row.Cells.Add(cell);
        table.Rows.Add(row);

        var anchors = DocumentNoteAnchorPlanner.ReferencesInBlock(table, 4, footnote: true).ToArray();
        anchors.Should().HaveCount(2);
        anchors[0].Id.Should().Be(7);
        anchors[0].Position.Should().Be(DocumentNoteMarkerPosition.TableCell(4, 0, 1, 0, 3));
        anchors[1].Id.Should().Be(8);
        anchors[1].Position.Should().BeNull();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NotesFollowNestedTablePositionRatherThanCellParagraphOrder(bool footnote)
    {
        Run Reference(int id) => footnote ? Run.FootnoteReference(id) : Run.EndnoteReference(id);
        var doc = TextDocument.CreateEmpty();
        doc.Blocks.Clear();
        var table = Table.Create(1, 1);
        var cell = table.Rows[0].Cells[0];
        cell.Paragraphs.Clear();
        cell.Paragraphs.Add(new Paragraph { Runs = { Reference(30) } });
        cell.Paragraphs.Add(new Paragraph { Runs = { Reference(10) } });
        var nested = Table.Create(1, 1);
        nested.Rows[0].Cells[0].Paragraphs.Clear();
        nested.Rows[0].Cells[0].Paragraphs.Add(new Paragraph { Runs = { Reference(20) } });
        cell.NestedTables.Add(nested);
        cell.NestedTableParagraphOffsets.Add(1);
        doc.Blocks.Add(table);
        foreach (var id in new[] { 10, 20, 30 })
            if (footnote) doc.Footnotes[id] = new Footnote(id, "note");
            else doc.Endnotes[id] = new Endnote(id, "note");

        DocumentNoteAnchorPlanner.ReferencesInBlock(table, 0, footnote).Select(a => a.Id)
            .Should().Equal(30, 20, 10);
        var sequence = DocumentNoteRegionPlanner.ComputeSequenceById(doc, footnote);
        new[] { sequence[30], sequence[20], sequence[10] }.Should().Equal(1, 2, 3);
        TextDocumentStoryTraversal.EnumerateBlockParagraphs(doc.Blocks,
                TextDocumentStoryTraversalOptions.IncludeNestedTables)
            .SelectMany(p => p.Runs).Select(r => footnote ? r.FootnoteId : r.EndnoteId)
            .Where(id => id.HasValue).Select(id => id!.Value).Should().Equal(30, 20, 10);
    }

    [Theory]
    [InlineData(2, 0, 1, 2)]
    [InlineData(null, 1, 1, 1)]
    [InlineData(null, 1, 2, null)]
    [InlineData(null, null, 2, null)]
    [InlineData(null, 1, null, null)]
    public void ResolvePage_RequiresAnAnchorOrAgreeingNeighbors(int? anchor, int? before, int? after, int? expected)
    {
        DocumentNoteAnchorPlanner.ResolvePage(anchor, before, after).Should().Be(expected);
    }
}
