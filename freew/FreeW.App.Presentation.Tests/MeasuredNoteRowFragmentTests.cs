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
    public void RepeatingHeadersHaveOneSourceUnitAndDoNotBecomeConsumedBodyRows()
    {
        var table = Table.Create(3, 1); table.Rows[0].IsRepeatingHeader = true;
        DocumentViewLayoutPlanner.BuildTableRowFragmentIntervals(table).Should().Equal((0, 1), (1, 1), (2, 1));
        var body = DocumentViewLayoutPlanner.BuildMeasuredTableRowFragment(table, [24, 80, 80], 1, 2, 200);
        body.SourceRowIndexes.Should().Equal(1, 2);
        body.RepeatedHeaderRowIndexes.Should().BeEmpty("repeat painting must not consume source headers twice");
        var document = TextDocument.CreateEmpty(); document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [table]);
        var text = DocumentNoteTextProjection.Create(document, 47, DocumentNoteRegionKind.Footnotes);
        var projection = DocumentNoteBlockProjection.Create(document, text)!;
        projection.Units.Should().HaveCount(3);
        projection.Units.Count(unit => unit.FirstTableRow == 0).Should().Be(1);
        projection.Slice(1, 2).Units.Should().OnlyContain(unit => unit.FirstTableRow > 0);
        table.Rows[0].IsRepeatingHeader.Should().BeTrue();
    }

    [Fact]
    public void ParallelCellCursorsRetainDiscontiguousDisplayRangesAndTheirCapturedOwners()
    {
        var document = TextDocument.CreateEmpty(); var table = Table.Create(1, 2);
        table.Rows[0].Cells[0].Paragraphs[0].Runs.Add(new Run("LEFT0LEFT1"));
        table.Rows[0].Cells[1].Paragraphs[0].Runs.Add(new Run("RIGHT0RIGHT1"));
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [table]);
        var text = DocumentNoteTextProjection.Create(document, 47, DocumentNoteRegionKind.Footnotes);
        var original = DocumentNoteBlockProjection.Create(document, text)!;
        var left = text.Paragraphs[0]; var right = text.Paragraphs[1];
        var lines = new[] { new DocumentNoteCellLineRange(table.Rows[0].Cells[0], left.SourceParagraph, left.DisplayStartUtf16, 5),
            new DocumentNoteCellLineRange(table.Rows[0].Cells[1], right.SourceParagraph, right.DisplayStartUtf16, 6) };
        var unit = original.Units[0] with { CellLines = lines, CellLineOrdinal = 0 };
        var refined = original.WithMeasuredUnits([unit]);
        refined.Owner.Should().BeSameAs(original.Owner); refined.TextProjection.Should().BeSameAs(text);
        refined.Slice(0, 1).Text.Should().Be("LEFT0RIGHT0");
        refined.Units[0].CellLines![0].SourceCell.Should().BeSameAs(table.Rows[0].Cells[0]);
        refined.Units[0].CellLines![1].SourceParagraph.Should().BeSameAs(right.SourceParagraph);
        lines[0] = lines[0] with { DisplayLengthUtf16 = 0 };
        refined.Units[0].CellLines![0].DisplayLengthUtf16.Should().Be(5, "caller arrays cannot mutate captured cursors");
        Action foreign = () => original.WithMeasuredUnits([unit with { CellLines =
            [new(new TableCell("foreign"), left.SourceParagraph, left.DisplayStartUtf16, 1)] }]);
        foreign.Should().Throw<InvalidOperationException>();
        Action outside = () => original.WithMeasuredUnits([unit with { CellLines =
            [new(table.Rows[0].Cells[0], left.SourceParagraph, right.DisplayStartUtf16, 1)] }]);
        outside.Should().Throw<InvalidOperationException>();
    }

    [Theory]
    [InlineData(60, 1)]
    [InlineData(25, 2)]
    public void CapturedCantSplitDefersBeforeFreshMeasuredWholeRowOrLineContinuation(double freshCapacity, int contentPages)
    {
        var document = TextDocument.CreateEmpty(); var table = Table.Create(1, 1);
        table.Rows[0].AllowBreakAcrossPages = false;
        var paragraph = table.Rows[0].Cells[0].Paragraphs[0]; paragraph.Runs.Add(new Run("ABCD"));
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [table]);
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [47], 240,
            page => new DocumentFootnotePageCapacity(page, page == 0 ? 25 : freshCapacity), request =>
            {
                // Controlled host measurements for four captured real-source line intervals.
                var measured = request.Fragments.Sum(fragment => fragment.BlockRange!.Units.Count) * 10d;
                return new DocumentFootnoteMeasurement(measured, 0, measured);
            }, (original, _, _) =>
            {
                var snapshot = original.TextProjection.Paragraphs.Single();
                return original.WithMeasuredUnits(Enumerable.Range(0, 4).Select(index => original.Units[0] with
                {
                    DisplayStartUtf16 = snapshot.DisplayStartUtf16 + index, DisplayLengthUtf16 = 1,
                    CellLines = new[] { new DocumentNoteCellLineRange(table.Rows[0].Cells[0], paragraph,
                        snapshot.DisplayStartUtf16 + index, 1) },
                    CellLineOrdinal = index, KeepRowTogetherWhenPossible = true,
                }).ToArray());
            });
        plan.Failure.Should().BeNull(); plan.Pages[0].HasContent.Should().BeFalse();
        plan.Pages.Where(page => page.HasContent).Should().HaveCount(contentPages);
        string.Concat(plan.Pages.SelectMany(page => page.Fragments).Select(fragment => fragment.Text)).Should().Be("ABCD");
        plan.Pages.Where(page => page.HasContent).Should().OnlyContain(page => page.EstimatedHeightDip <= freshCapacity);
        table.Rows[0].AllowBreakAcrossPages.Should().BeFalse(); paragraph.Runs.Single().Text.Should().Be("ABCD");
    }

    [Fact]
    public void CapturedCantSplitStaysOnTheCurrentPageWhenItsWholeMeasuredRowFits()
    {
        var document = TextDocument.CreateEmpty(); var table = Table.Create(1, 1);
        table.Rows[0].AllowBreakAcrossPages = false;
        var paragraph = table.Rows[0].Cells[0].Paragraphs[0]; paragraph.Runs.Add(new Run("ABCD"));
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [table]);
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [47], 240,
            page => new DocumentFootnotePageCapacity(page, 60), request =>
            {
                var measured = request.Fragments.Sum(fragment => fragment.BlockRange!.Units.Count) * 10d;
                return new DocumentFootnoteMeasurement(measured, 0, measured);
            }, (original, _, _) =>
            {
                var snapshot = original.TextProjection.Paragraphs.Single();
                return original.WithMeasuredUnits(Enumerable.Range(0, 4).Select(index => original.Units[0] with
                {
                    DisplayStartUtf16 = snapshot.DisplayStartUtf16 + index, DisplayLengthUtf16 = 1,
                    CellLines = new[] { new DocumentNoteCellLineRange(table.Rows[0].Cells[0], paragraph,
                        snapshot.DisplayStartUtf16 + index, 1) },
                    CellLineOrdinal = index, KeepRowTogetherWhenPossible = true,
                }).ToArray());
            });
        plan.Failure.Should().BeNull(); plan.Pages.Should().ContainSingle();
        plan.Pages[0].PageNumber.Should().Be(1); plan.Pages[0].HasContent.Should().BeTrue();
        var fragment = plan.Pages[0].Fragments.Should().ContainSingle().Which;
        fragment.StartsNote.Should().BeTrue(); fragment.EndsNote.Should().BeTrue(); fragment.Text.Should().Be("ABCD");
        fragment.BlockRange!.Units.Should().HaveCount(4); plan.Pages[0].EstimatedHeightDip.Should().Be(40);
        table.Rows[0].AllowBreakAcrossPages.Should().BeFalse(); paragraph.Runs.Single().Text.Should().Be("ABCD");
    }

}
