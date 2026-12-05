using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class NestedNoteRowPolicyBoundaryTests
{
    [Fact]
    public void UnequalChildrenKeepIndependentBoundariesAroundTheMiddleParagraph()
    {
        var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0];
        cell.Paragraphs[0] = new Paragraph("BEFORE"); cell.Paragraphs.Add(new Paragraph("MIDDLE")); cell.Paragraphs.Add(new Paragraph("AFTER"));
        var first = Child("AB"); var second = Child("WXYZ");
        cell.NestedTables.AddRange([first, second]); cell.NestedTableParagraphOffsets.AddRange([1, 2]);
        var plan = Plan(outer, 45, 50, capture =>
        {
            var units = new List<DocumentNoteBlockUnit> { capture.Text(cell, cell.Paragraphs[0]) };
            units.AddRange(capture.Child(cell, first)); units.Add(capture.Text(cell, cell.Paragraphs[1]));
            units.AddRange(capture.Child(cell, second)); units.Add(capture.Text(cell, cell.Paragraphs[2])); return units;
        });
        plan.Failure.Should().BeNull();
        plan.Pages.SelectMany(page => page.Fragments).Select(fragment => fragment.Text).Should().Equal("BEFOREABMIDDLE", "WXYZAFTER");
        cell.NestedTableParagraphOffsets.Should().Equal(1, 2); first.Rows[0].AllowBreakAcrossPages.Should().BeFalse();
        second.Rows[0].AllowBreakAcrossPages.Should().BeFalse();
    }

    [Fact]
    public void OversizedParallelChildMayFlowWithoutSplittingItsSmallerPeer()
    {
        var outer = Table.Create(1, 2); var left = outer.Rows[0].Cells[0]; var right = outer.Rows[0].Cells[1];
        left.Paragraphs[0] = new Paragraph("Z"); right.Paragraphs[0] = new Paragraph("Q");
        var tall = Child("ABCD"); var shortChild = Child("UV");
        left.NestedTables.Add(tall); right.NestedTables.Add(shortChild);
        left.NestedTableParagraphOffsets.Add(0); right.NestedTableParagraphOffsets.Add(0);
        var plan = Plan(outer, 25, 25, capture =>
        {
            var l = capture.Child(left, tall).ToArray(); var r = capture.Child(right, shortChild).ToArray();
            return new[] { l[0], r[0], l[1], r[1], capture.Text(right, right.Paragraphs[0]), l[2], l[3], capture.Text(left, left.Paragraphs[0]) };
        }, request => request.Fragments.SelectMany(fragment => fragment.BlockRange!.Units)
            .GroupBy(unit => unit.StructuralCells![0].SourceCell).Select(group => group.Count() * 10d).DefaultIfEmpty().Max());
        plan.Failure.Should().BeNull(); plan.Pages[0].HasContent.Should().BeFalse();
        var tallPages = ChildPages(plan, tall); var shortPages = ChildPages(plan, shortChild);
        tallPages.Should().HaveCountGreaterThan(1); tallPages.Min().Should().BeGreaterThan(0);
        shortPages.Should().ContainSingle(); shortPages[0].Should().BeGreaterThan(0);
        ChildText(plan, tall).Should().Be("ABCD"); ChildText(plan, shortChild).Should().Be("UV");
        tall.Rows[0].AllowBreakAcrossPages.Should().BeFalse(); shortChild.Rows[0].AllowBreakAcrossPages.Should().BeFalse();
    }

    [Fact]
    public void SmallerParallelChildDoesNotHideTheOversizedLaterStartingPeer()
    {
        var outer = Table.Create(1, 2); outer.ColumnWidthsPt.AddRange([90, 90]);
        var left = outer.Rows[0].Cells[0]; var right = outer.Rows[0].Cells[1];
        left.Paragraphs[0] = new Paragraph("Z"); right.Paragraphs[0] = new Paragraph("Q");
        var shortChild = Child("AB"); var tall = Child("UVWX");
        left.NestedTables.Add(shortChild); right.NestedTables.Add(tall);
        left.NestedTableParagraphOffsets.Add(0); right.NestedTableParagraphOffsets.Add(0);
        var plan = Plan(outer, 25, 25, capture =>
        {
            var l = capture.Child(left, shortChild).ToArray(); var r = capture.Child(right, tall).ToArray();
            return new[] { l[0], r[0], l[1], r[1], capture.Text(left, left.Paragraphs[0]), r[2], r[3], capture.Text(right, right.Paragraphs[0]) };
        }, request => request.Fragments.SelectMany(fragment => fragment.BlockRange!.Units)
            .GroupBy(unit => unit.StructuralCells![0].SourceCell).Select(group => group.Count() * 10d).DefaultIfEmpty().Max());
        plan.Failure.Should().BeNull("swapping equal-width columns must not make a measured splittable row unrenderable");
        ChildPages(plan, shortChild).Should().ContainSingle();
        var tallPages = ChildPages(plan, tall); tallPages.Should().HaveCountGreaterThan(1); tallPages.Min().Should().BeGreaterThan(0);
        ChildText(plan, shortChild).Should().Be("AB"); ChildText(plan, tall).Should().Be("UVWX");
        foreach (var paragraph in new[] { left.Paragraphs[0], right.Paragraphs[0] })
        {
            var projection = plan.Pages.SelectMany(page => page.Fragments).First().TextProjection!;
            var snapshot = projection.Paragraphs.Single(item => ReferenceEquals(item.SourceParagraph, paragraph));
            var consumed = plan.Pages.SelectMany(page => page.Fragments).SelectMany(fragment => DocumentNoteBlockRange.LeafRanges(fragment.BlockRange!.Units))
                .Where(piece => piece.Start >= snapshot.DisplayStartUtf16 && piece.Start + piece.Length <= snapshot.DisplayStartUtf16 + snapshot.DisplayLengthUtf16);
            string.Concat(consumed.Select(piece => projection.Text.Substring(piece.Start, piece.Length))).Should().Be(paragraph.PlainText);
        }
        outer.ColumnWidthsPt.Should().Equal(90, 90); left.NestedTableParagraphOffsets.Should().Equal(0); right.NestedTableParagraphOffsets.Should().Equal(0);
        shortChild.Rows[0].AllowBreakAcrossPages.Should().BeFalse(); tall.Rows[0].AllowBreakAcrossPages.Should().BeFalse();
    }

    [Fact]
    public void AChildMergedRowGroupKeepsItsCapturedLegalIntervalWhenItFitsFresh()
    {
        var outer = Table.Create(1, 1); var cell = outer.Rows[0].Cells[0];
        cell.Paragraphs[0] = new Paragraph("BEFORE"); cell.Paragraphs.Add(new Paragraph("AFTER"));
        var child = Table.Create(2, 2); child.Rows[0].AllowBreakAcrossPages = false;
        child.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
        child.Rows[1].Cells[0].VerticalMerge = VerticalMergeState.Continue;
        child.Rows[0].Cells[0].Paragraphs[0] = new Paragraph("ABCD");
        child.Rows[0].Cells[1].Paragraphs[0] = new Paragraph("EF"); child.Rows[1].Cells[1].Paragraphs[0] = new Paragraph("GH");
        cell.NestedTables.Add(child); cell.NestedTableParagraphOffsets.Add(1);
        DocumentViewLayoutPlanner.BuildTableRowFragmentIntervals(child).Should().Equal((0, 2));
        var plan = Plan(outer, 25, 100, capture =>
        {
            var units = new List<DocumentNoteBlockUnit> { capture.Text(cell, cell.Paragraphs[0]) };
            units.AddRange(capture.Child(cell, child, rowCount: 2)); units.Add(capture.Text(cell, cell.Paragraphs[1])); return units;
        });
        plan.Failure.Should().BeNull();
        plan.Pages.SelectMany(page => page.Fragments).Select(fragment => fragment.Text).Should().Equal("BEFORE", "ABCDEFGHAFTER");
        var captured = plan.Pages.SelectMany(page => page.Fragments).SelectMany(fragment => fragment.BlockRange!.Units)
            .SelectMany(unit => unit.StructuralCells!).Where(slice => slice.NestedTable is not null).SelectMany(slice => slice.NestedUnits!);
        captured.Should().OnlyContain(unit => unit.FirstTableRow == 0 && unit.TableRowCount == 2);
        child.Rows[0].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Restart);
        child.Rows[1].Cells[0].VerticalMerge.Should().Be(VerticalMergeState.Continue);
        child.Rows[1].Cells[0].Paragraphs[0].PlainText.Should().BeEmpty(); cell.NestedTableParagraphOffsets.Should().Equal(1);
    }

    private static Table Child(string text)
    {
        var table = Table.Create(1, 1); table.Rows[0].AllowBreakAcrossPages = false;
        table.Rows[0].Cells[0].Paragraphs[0] = new Paragraph(text); return table;
    }
    private static DocumentFootnoteContinuationPlan Plan(Table outer, double initial, double fresh,
        Func<Capture, IReadOnlyList<DocumentNoteBlockUnit>> prepare, Func<DocumentFootnoteMeasureRequest, double>? height = null)
    {
        var document = new TextDocument(); document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [outer]);
        return DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [47], 240,
            page => new(page, page == 0 ? initial : fresh), request =>
            {
                // Explicit host measurements of selected source units. These are allocator policy
                // contracts, not assumed shaper line heights or native Word page-count witnesses.
                var measured = height?.Invoke(request) ?? request.Fragments.Sum(fragment => fragment.BlockRange!.Units.Count) * 10d;
                return new(measured, 0, measured);
            }, (original, _, _) => original.WithMeasuredUnits(prepare(new Capture(original, outer))));
    }
    private static int[] ChildPages(DocumentFootnoteContinuationPlan plan, Table child) => plan.Pages
        .Select((page, index) => (Page: page, Index: index)).Where(item => item.Page.Fragments
            .Any(fragment => fragment.BlockRange!.Units.Any(unit => unit.StructuralCells!.Any(slice => ReferenceEquals(slice.NestedTable, child)))))
        .Select(item => item.Index).ToArray();
    private static string ChildText(DocumentFootnoteContinuationPlan plan, Table child) => string.Concat(plan.Pages
        .SelectMany(page => page.Fragments).SelectMany(fragment => fragment.BlockRange!.Units.SelectMany(unit => unit.StructuralCells!)
            .Where(slice => ReferenceEquals(slice.NestedTable, child)).SelectMany(slice => slice.NestedUnits!)
            .SelectMany(unit => unit.CellLines!).Select(line => fragment.TextProjection!.Text.Substring(line.DisplayStartUtf16, line.DisplayLengthUtf16))));

    private sealed class Capture(DocumentNoteBlockProjection source, Table outer)
    {
        private readonly HeaderFooterTableLayoutPlan _grid = HeaderFooterTableLayoutPlanner.Build(outer, 240, false);
        public DocumentNoteBlockUnit Text(TableCell cell, Paragraph paragraph)
        {
            var snapshot = source.TextProjection.Paragraphs.Single(item => ReferenceEquals(item.SourceParagraph, paragraph));
            return Parent(cell, new(source.Owner.CellContainer(cell), cell,
                Line: new(cell, paragraph, snapshot.DisplayStartUtf16, snapshot.DisplayLengthUtf16)));
        }
        public IEnumerable<DocumentNoteBlockUnit> Child(TableCell cell, Table table, int rowCount = 1)
        {
            var ordinal = 0;
            foreach (var row in table.Rows)
                foreach (var child in row.Cells.Where(child => child.VerticalMerge != VerticalMergeState.Continue))
                    foreach (var paragraph in child.Paragraphs)
                    {
                        var snapshot = source.TextProjection.Paragraphs.Single(item => ReferenceEquals(item.SourceParagraph, paragraph));
                        for (var index = 0; index < snapshot.DisplayLengthUtf16; index++)
                        {
                            var nested = new DocumentNoteBlockUnit(table, snapshot.DisplayStartUtf16 + index, 1, 0, rowCount)
                            { CellLines = new[] { new DocumentNoteCellLineRange(child, paragraph, snapshot.DisplayStartUtf16 + index, 1) },
                                CellLineOrdinal = ordinal++, KeepRowTogetherWhenPossible = true };
                            yield return Parent(cell, new(source.Owner.CellContainer(cell), cell, NestedTable: table, NestedUnits: new[] { nested }));
                        }
                    }
        }
        private DocumentNoteBlockUnit Parent(TableCell cell, DocumentNoteCellContentSlice slice) => source.Units[0] with
        { StructuralGrid = _grid, StructuralCells = new[] { slice }, CellLineOrdinal = 0 };
    }
}
