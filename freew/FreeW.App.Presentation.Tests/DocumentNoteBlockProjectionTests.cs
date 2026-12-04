using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class DocumentNoteBlockProjectionTests
{
    [Fact]
    public void ParallelCellsAndNestedBlocksRemainOneAtomicTableUnit()
    {
        var document = TextDocument.CreateEmpty();
        var table = Table.Create(1, 2);
        var cell = table.Rows[0].Cells[0];
        cell.Paragraphs.Clear(); cell.Paragraphs.Add(new Paragraph("before words"));
        cell.Paragraphs.Add(new Paragraph("after words"));
        var nested = Table.Create(1, 1); nested.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("nested words"));
        cell.NestedTables.Add(nested); cell.NestedTableParagraphOffsets.Add(1);
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run("parallel words"));
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [table]);
        var text = DocumentNoteTextProjection.Create(document, 47, DocumentNoteRegionKind.Footnotes);

        var blocks = DocumentNoteBlockProjection.Create(document, text)!;
        blocks.Units.Should().ContainSingle().Which.Source.Should().BeSameAs(table);
        blocks.Slice(0, 1).TextRange.Text.Should().Be(text.Text);
        text.Text.IndexOf("before words", StringComparison.Ordinal).Should()
            .BeLessThan(text.Text.IndexOf("nested words", StringComparison.Ordinal));
        text.Text.IndexOf("nested words", StringComparison.Ordinal).Should()
            .BeLessThan(text.Text.IndexOf("after words", StringComparison.Ordinal));
        NoteStoryOwner.Capture(document, 47, true).Roots.Should().ContainSingle().Which.Should().BeSameAs(table);
        cell.NestedTables.Should().ContainSingle().Which.Should().BeSameAs(nested);
        cell.NestedTableParagraphOffsets.Should().Equal(1);
    }

    [Fact]
    public void EmptyCellStillConsumesAStructuralUnitWithoutInventedText()
    {
        var document = TextDocument.CreateEmpty(); var table = Table.Create(1, 1);
        document.Endnotes[47] = Endnote.FromOrderedBlocks(47, [table]);
        var text = DocumentNoteTextProjection.Create(document, 47, DocumentNoteRegionKind.Endnotes);
        text.Text.Should().BeEmpty();
        var blocks = DocumentNoteBlockProjection.Create(document, text)!;
        blocks.Units.Should().ContainSingle().Which.Source.Should().BeSameAs(table);
        blocks.Slice(0, 1).TextRange.Text.Should().BeEmpty();
        table.Rows[0].Cells[0].Paragraphs.Should().ContainSingle().Which.Runs.Should().BeEmpty();
    }

    [Fact]
    public void MeasuredUnfitAtomicTableReturnsFailureWithoutPublishingAPartialTable()
    {
        var document = TextDocument.CreateEmpty(); var table = Table.Create(1, 2);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("many source words in left cell"));
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run("many source words in right cell"));
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [table]);
        var measured = 0;
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [47], 240,
            index => new DocumentFootnotePageCapacity(index, 20), request =>
            {
                measured++;
                var fragment = request.Fragments.Should().ContainSingle().Which;
                fragment.BlockRange.Should().NotBeNull();
                fragment.BlockRange!.Units.Should().ContainSingle().Which.Source.Should().BeSameAs(table);
                // Supplied host geometry tests allocation, not Word's native capacity policy.
                return new DocumentFootnoteMeasurement(100, 0, 100);
            });
        measured.Should().BeGreaterThan(0);
        plan.Failure.Should().NotBeNull(); plan.Pages.Should().BeEmpty();
        plan.Failure!.NoteId.Should().Be(47); plan.Failure!.RequiredHeightDip.Should().Be(100);
        NoteStoryOwner.Capture(document, 47, true).Roots.Should().ContainSingle().Which.Should().BeSameAs(table);
    }
    [Fact]
    public void MeasuredAtomicTableMovesIntactToAProvidedLargerCapacity()
    {
        var document = TextDocument.CreateEmpty(); var table = Table.Create(1, 2);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("left words"));
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run("right words"));
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [table]);
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [47], 240,
            index => new DocumentFootnotePageCapacity(index, index == 0 ? 20 : 100), request =>
            {
                var fragment = request.Fragments.Should().ContainSingle().Which;
                fragment.BlockRange!.Units.Should().ContainSingle().Which.Source.Should().BeSameAs(table);
                return new DocumentFootnoteMeasurement(80, 0, 83);
            });
        plan.Failure.Should().BeNull();
        var actual = plan.Pages.Where(page => page.HasContent).Should().ContainSingle().Which;
        actual.AvailableHeightDip.Should().Be(100); actual.EstimatedHeightDip.Should().Be(83);
        var result = actual.Fragments.Should().ContainSingle().Which;
        result.StartsNote.Should().BeTrue(); result.EndsNote.Should().BeTrue();
        result.BlockRange!.Units.Should().ContainSingle().Which.Source.Should().BeSameAs(table);
        result.Text.Should().Contain("left words").And.Contain("right words");
    }

}
