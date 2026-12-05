using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Tests;

public sealed class NestedNoteParallelOwnPrefixTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OwnPrefixesAreConsumedBeforeEachIndependentChildInBothColumnOrders(bool smallOnLeft)
    {
        var document = new TextDocument(); var outer = Table.Create(1, 2);
        outer.ColumnWidthsPt.AddRange([90, 90]);
        var left = outer.Rows[0].Cells[0]; var right = outer.Rows[0].Cells[1];
        left.Paragraphs[0] = new Paragraph("LPREFIX"); left.Paragraphs.Add(new Paragraph("LAFTER"));
        right.Paragraphs[0] = new Paragraph("RPREFIX"); right.Paragraphs.Add(new Paragraph("RAFTER"));
        var small = Child("AB"); var tall = Child("UVWX");
        left.NestedTables.Add(smallOnLeft ? small : tall); right.NestedTables.Add(smallOnLeft ? tall : small);
        left.NestedTableParagraphOffsets.Add(1); right.NestedTableParagraphOffsets.Add(1);
        document.Footnotes[47] = Footnote.FromOrderedBlocks(47, [outer]);
        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuation(document, [47], 240,
            page => new(page, 25), request =>
            {
                // An explicit host contract: each selected unit advances its own cell by 10 DIP.
                // No scalar source prefix or assumed native Word line height defines this oracle.
                var height = request.Fragments.SelectMany(fragment => fragment.BlockRange!.Units)
                    .GroupBy(unit => unit.StructuralCells![0].SourceCell)
                    .Select(group => group.Count() * 10d).DefaultIfEmpty().Max();
                return new(height, 0, height);
            }, (projection, _, _) =>
            {
                var grid = HeaderFooterTableLayoutPlanner.Build(outer, 240, false);
                DocumentNoteBlockUnit Parent(TableCell cell, DocumentNoteCellContentSlice slice) => projection.Units[0] with
                    { StructuralGrid = grid, StructuralCells = new[] { slice }, CellLineOrdinal = 0 };
                DocumentNoteBlockUnit Text(TableCell cell, Paragraph paragraph)
                {
                    var snapshot = projection.TextProjection.Paragraphs.Single(item => ReferenceEquals(item.SourceParagraph, paragraph));
                    return Parent(cell, new(projection.Owner.CellContainer(cell), cell,
                        Line: new(cell, paragraph, snapshot.DisplayStartUtf16, snapshot.DisplayLengthUtf16)));
                }
                DocumentNoteBlockUnit[] Units(TableCell cell)
                {
                    var child = cell.NestedTables.Single(); var paragraph = child.Rows[0].Cells[0].Paragraphs.Single();
                    var snapshot = projection.TextProjection.Paragraphs.Single(item => ReferenceEquals(item.SourceParagraph, paragraph));
                    return Enumerable.Range(0, snapshot.DisplayLengthUtf16).Select(index => Parent(cell,
                        new(projection.Owner.CellContainer(cell), cell, NestedTable: child, NestedUnits: new[]
                        {
                            new DocumentNoteBlockUnit(child, snapshot.DisplayStartUtf16 + index, 1, 0, 1)
                            { CellLines = new[] { new DocumentNoteCellLineRange(child.Rows[0].Cells[0], paragraph, snapshot.DisplayStartUtf16 + index, 1) },
                                CellLineOrdinal = index, KeepRowTogetherWhenPossible = true }
                        }))).ToArray();
                }
                var l = Units(left); var r = Units(right);
                var units = new List<DocumentNoteBlockUnit> { Text(left, left.Paragraphs[0]), Text(right, right.Paragraphs[0]) };
                for (var index = 0; index < Math.Max(l.Length, r.Length); index++)
                { if (index < l.Length) units.Add(l[index]); if (index < r.Length) units.Add(r[index]); }
                units.Add(Text(left, left.Paragraphs[1])); units.Add(Text(right, right.Paragraphs[1]));
                return projection.WithMeasuredUnits(units);
            });
        plan.Failure.Should().BeNull();
        var fragments = plan.Pages.SelectMany(page => page.Fragments).ToArray();
        var prepared = fragments[0].BlockRange!.Projection;
        var pieces = plan.Pages.SelectMany((page, index) => page.Fragments.SelectMany(fragment =>
            DocumentNoteBlockRange.LeafRanges(fragment.BlockRange!.Units).Select(range => (Page: index, Range: range)))).ToArray();
        foreach (var cell in new[] { left, right })
        {
            var child = cell.NestedTables.Single(); var childParagraph = child.Rows[0].Cells[0].Paragraphs.Single();
            var prefix = prepared.TextProjection.Paragraphs.Single(item => ReferenceEquals(item.SourceParagraph, cell.Paragraphs[0]));
            var nested = prepared.TextProjection.Paragraphs.Single(item => ReferenceEquals(item.SourceParagraph, childParagraph));
            var after = prepared.TextProjection.Paragraphs.Single(item => ReferenceEquals(item.SourceParagraph, cell.Paragraphs[1]));
            var childPieces = pieces.Where(piece => piece.Range.Start >= nested.DisplayStartUtf16
                && piece.Range.Start + piece.Range.Length <= nested.DisplayStartUtf16 + nested.DisplayLengthUtf16).ToArray();
            string.Concat(childPieces.Select(piece => prepared.TextProjection.Text.Substring(piece.Range.Start, piece.Range.Length)))
                .Should().Be(childParagraph.PlainText);
            var childPages = childPieces.Select(piece => piece.Page).Distinct().ToArray();
            if (ReferenceEquals(child, small)) childPages.Should().ContainSingle();
            else childPages.Should().HaveCountGreaterThan(1);
            foreach (var snapshot in new[] { prefix, after })
            {
                var consumed = pieces.Where(piece => piece.Range.Start == snapshot.DisplayStartUtf16
                    && piece.Range.Length == snapshot.DisplayLengthUtf16).Should().ContainSingle().Which;
                if (ReferenceEquals(snapshot.SourceParagraph, cell.Paragraphs[0])) consumed.Page.Should().BeLessThan(childPages.Min());
                else consumed.Page.Should().BeGreaterThanOrEqualTo(childPages.Max());
            }
            cell.NestedTableParagraphOffsets.Should().Equal(1); child.Rows[0].AllowBreakAcrossPages.Should().BeFalse();
        }
        outer.ColumnWidthsPt.Should().Equal(90, 90);
    }
    private static Table Child(string text)
    {
        var child = Table.Create(1, 1); child.Rows[0].AllowBreakAcrossPages = false;
        child.Rows[0].Cells[0].Paragraphs[0] = new Paragraph(text); return child;
    }
}
