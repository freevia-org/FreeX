using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class MeasuredNoteRowFragmentTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(160)]
    public void ActualRowOffsetsPreserveTheProvidedCapacityWithoutAnEstimatedMinimum(double capacity)
    {
        var table = Table.Create(3, 2);
        var plan = DocumentViewLayoutPlanner.BuildMeasuredTableRowFragment(table, [100, 80, 80], 1, 2, capacity);
        plan.AvailableHeightDip.Should().Be(capacity); plan.UsedHeightDip.Should().Be(160);
        plan.SourceRowIndexes.Should().Equal(1, 2);
        plan.RenderRows.Select(row => row.PageOffsetYDip).Should().Equal(0, 80);
        table.Rows.Should().HaveCount(3); table.ColumnWidthsPt.Should().BeEmpty();
    }

    [Fact]
    public void AVerticalMergeRemainsOneLegalGroupUntilMergeSplittingIsImplemented()
    {
        var table = Table.Create(3, 2);
        table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
        table.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
        DocumentViewLayoutPlanner.BuildTableRowFragmentIntervals(table).Should().Equal((0, 2), (2, 1));
        Action cut = () => DocumentViewLayoutPlanner.BuildMeasuredTableRowFragment(table, [80, 80, 80], 1, 1, 200);
        cut.Should().Throw<InvalidOperationException>();
        var complete = DocumentViewLayoutPlanner.BuildMeasuredTableRowFragment(table, [80, 80, 80], 0, 2, 200);
        complete.SourceRowIndexes.Should().Equal(0, 1); complete.UsedHeightDip.Should().Be(160);
    }

    [Fact]
    public void CanonicalRowIntervalsConcatenateExactlyWithoutLosingTheirParagraphSeparators()
    {
        var document = TextDocument.CreateEmpty(); var table = Table.Create(3, 2);
        for (var row = 0; row < 3; row++)
            for (var cell = 0; cell < 2; cell++) table.Rows[row].Cells[cell].Paragraphs[0].Runs.Add(new Run($"R{row}C{cell}"));
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [table]);
        var text = DocumentNoteTextProjection.Create(document, 47, DocumentNoteRegionKind.Footnotes);
        var blocks = DocumentNoteBlockProjection.Create(document, text)!;
        blocks.Units.Select(unit => (unit.FirstTableRow, unit.TableRowCount)).Should().Equal((0, 1), (1, 1), (2, 1));
        string.Concat(Enumerable.Range(0, 3).Select(index => blocks.Slice(index, 1).TextRange.Text)).Should().Be(text.Text);
        blocks.Slice(1, 2).Units.Should().OnlyContain(unit => ReferenceEquals(unit.Source, table));
        NoteStoryOwner.Capture(document, 47, true).Roots.Should().ContainSingle().Which.Should().BeSameAs(table);
    }

    [Fact]
    public void EndnoteContinuationUsesEndnoteMarkAndNumberingWithCompleteSourceRows()
    {
        var document = TextDocument.CreateEmpty(); var table = Table.Create(3, 1);
        document.EndnoteNumbering.StartAt = 23; document.EndnoteNumbering.NumberFormat = NoteNumberFormat.Decimal;
        var mark = new Run(string.Empty) { NoteReferenceMark = NoteReferenceMarkKind.Endnote };
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(mark);
        for (var row = 0; row < 3; row++) table.Rows[row].Cells[0].Paragraphs[0].Runs.Add(new Run($"ROW{row}"));
        document.Endnotes[47] = Endnote.FromOrderedBlocks(47, [table]);
        var plan = DocumentNoteRegionPlanner.BuildEndnoteContinuation(document, [47], 240,
            index => new DocumentFootnotePageCapacity(index, 90), request =>
            {
                var count = request.Fragments.Sum(fragment => fragment.BlockRange!.Units.Sum(unit => unit.TableRowCount));
                return new DocumentFootnoteMeasurement(count * 80, 0, count * 80);
            });
        plan.Failure.Should().BeNull();
        var fragments = plan.Pages.SelectMany(page => page.Fragments).ToArray();
        fragments.Should().HaveCount(3);
        fragments.SelectMany(fragment => fragment.BlockRange!.Units).Select(unit => unit.FirstTableRow).Should().Equal(0, 1, 2);
        string.Concat(fragments.Select(fragment => fragment.Text)).Should().StartWith("23ROW0").And.Contain("ROW2");
        fragments.Should().OnlyContain(fragment => fragment.TextProjection!.Kind == DocumentNoteRegionKind.Endnotes
            && fragment.TextProjection.SourceEndnote == document.Endnotes[47]);
        fragments.Skip(1).Should().OnlyContain(fragment => fragment.Label == null && !fragment.StartsNote);
        mark.Text.Should().BeEmpty(); mark.NoteReferenceMark.Should().Be(NoteReferenceMarkKind.Endnote);
    }
    [Fact]
    public void RepeatingHeadersStayAnExplicitUnsplitGroupInThisStage()
    {
        var table = Table.Create(3, 1); table.Rows[0].IsRepeatingHeader = true;
        DocumentViewLayoutPlanner.BuildTableRowFragmentIntervals(table).Should().Equal((0, 3));
        Action partial = () => DocumentViewLayoutPlanner.BuildMeasuredTableRowFragment(table, [80, 80, 80], 1, 2, 200);
        partial.Should().Throw<InvalidOperationException>();
    }

}
