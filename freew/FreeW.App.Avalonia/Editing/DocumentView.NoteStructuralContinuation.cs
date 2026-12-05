using Avalonia;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private IReadOnlyList<DocumentNoteBlockUnit> PrepareNoteStructuralGroup(DocumentNoteBlockProjection source,
        DocumentNoteBlockUnit root, NoteRowLayout layout, string label, double width)
    {
        var owner = source.Owner;
        var frames = new Dictionary<Table, (double Width, HeaderFooterTableLayoutPlan Plan)>(ReferenceEqualityComparer.Instance);
        (double Top, double Bottom) Exterior(HeaderFooterTableLayoutPlan frame)
        {
            var top = 0d; var bottom = frame.HeightDip;
            foreach (var cell in frame.Cells)
            {
                var ink = NoteTableInkBounds(new Rect(cell.Bounds.XDip, cell.Bounds.YDip, cell.Bounds.WidthDip, cell.Bounds.HeightDip), cell.Borders);
                top = Math.Min(top, ink.Top); bottom = Math.Max(bottom, ink.Bottom);
            }
            return (-top, Math.Max(0, bottom - frame.HeightDip));
        }
        HeaderFooterTableLayoutPlan Frame(Table table, double available)
        {
            if (frames.TryGetValue(table, out var cached))
            {
                if (Math.Abs(cached.Width - available) > .001) throw new InvalidOperationException("A captured nested table acquired a different content width.");
                return cached.Plan;
            }
            var preliminary = HeaderFooterTableLayoutPlanner.Build(table, available, _doc.UsesLegacyCompatibilityLayout);
            var measurements = new List<HeaderFooterTableCellMeasurement>();
            foreach (var cell in preliminary.Cells)
            {
                var advance = 0d;
                foreach (var block in owner.ContainerBlocks(owner.CellContainer(cell.SourceCell)))
                    if (block is Paragraph paragraph)
                        advance = PrepareNoteCellParagraphLines(source, layout, label, cell, paragraph, advance).EndAdvance;
                    else
                    {
                        var child = Frame((Table)block, Math.Max(1, cell.ContentBounds.WidthDip)); var ink = Exterior(child);
                        advance += child.HeightDip + ink.Top + ink.Bottom;
                    }
                measurements.Add(new(cell.RowIndex, cell.CellIndex, advance));
            }
            var result = HeaderFooterTableLayoutPlanner.Build(table, available, _doc.UsesLegacyCompatibilityLayout, measurements);
            frames.Add(table, (available, result)); return result;
        }
        IEnumerable<Paragraph> Paragraphs(Block block)
        {
            if (block is Paragraph paragraph) { yield return paragraph; yield break; }
            foreach (var cell in ((Table)block).Rows.SelectMany(row => row.Cells))
                foreach (var child in owner.ContainerBlocks(owner.CellContainer(cell)))
                    foreach (var descendant in Paragraphs(child)) yield return descendant;
        }
        IReadOnlyList<DocumentNoteBlockUnit> TableUnits(Table table, double available)
        {
            var frame = Frame(table, available); var result = new List<DocumentNoteBlockUnit>();
            foreach (var group in DocumentViewLayoutPlanner.BuildTableRowFragmentIntervals(table))
            {
                var paragraphs = table.Rows.Skip(group.FirstRow).Take(group.RowCount).SelectMany(row => row.Cells)
                    .SelectMany(cell => owner.ContainerBlocks(owner.CellContainer(cell))).SelectMany(Paragraphs).ToArray();
                var snapshots = paragraphs.Select(paragraph => source.TextProjection.Paragraphs.Single(p => ReferenceEquals(p.SourceParagraph, paragraph))).ToArray();
                var start = snapshots.Min(p => p.DisplayStartUtf16); var end = snapshots.Max(p => p.DisplayStartUtf16 + p.DisplayLengthUtf16);
                var unit = new DocumentNoteBlockUnit(table, start, end - start, group.FirstRow, group.RowCount);
                result.AddRange(GroupUnits(unit, frame));
            }
            return result;
        }
        IReadOnlyList<DocumentNoteBlockUnit> GroupUnits(DocumentNoteBlockUnit unit, HeaderFooterTableLayoutPlan frame)
        {
            var table = (Table)unit.Source;
            var origin = frame.RowHeightsDip.Take(unit.FirstTableRow).Sum();
            var groupHeight = frame.RowHeightsDip.Skip(unit.FirstTableRow).Take(unit.TableRowCount).Sum();
            if (unit.FirstTableRow < NoteRepeatedHeaderCount(table)
                || table.Rows.Skip(unit.FirstTableRow).Take(unit.TableRowCount).Any(row => row.HeightRule == TableRowHeightRule.Exact))
                return new[] { unit with { StructuralGrid = frame, PreparedAdvanceDip = groupHeight } };
            var groupCells = frame.Cells.Where(cell => cell.RowIndex >= unit.FirstTableRow
                && cell.RowIndex + cell.RowSpan <= unit.FirstTableRow + unit.TableRowCount).ToArray();
            // A lane may continue through vertically merged rows, but a horizontal-span bridge
            // between different lanes needs a separate row-boundary map. Preserve its old whole
            // measured group instead of stacking overlapping source cells in a false geometry.
            if (groupCells.Any(first => groupCells.Any(second => first.GridColumn < second.GridColumn + second.GridSpan
                && second.GridColumn < first.GridColumn + first.GridSpan
                && (first.GridColumn != second.GridColumn || first.GridSpan != second.GridSpan))))
                return new[] { unit with { StructuralGrid = frame, PreparedAdvanceDip = groupHeight } };
            var frontier = new List<(DocumentNoteCellContentSlice Slice, double End, int Column, int Row)>();
            foreach (var cell in groupCells)
            {
                var container = owner.CellContainer(cell.SourceCell);
                var topMargin = cell.ContentBounds.YDip - cell.Bounds.YDip;
                var bottomMargin = cell.Bounds.YDip + cell.Bounds.HeightDip - cell.ContentBounds.YDip - cell.ContentBounds.HeightDip;
                var baseY = cell.Bounds.YDip - origin + topMargin;
                var advance = 0d;
                void Add(DocumentNoteCellContentSlice slice, double at) => frontier.Add((slice, baseY + at, cell.GridColumn, cell.RowIndex));
                if (cell.ContentOffsetDip > 0)
                { advance = cell.ContentOffsetDip; Add(new(container, cell.SourceCell, PaddingDip: advance), advance); }
                foreach (var block in owner.ContainerBlocks(container))
                {
                    if (block is Paragraph paragraph)
                    {
                        var prepared = PrepareNoteCellParagraphLines(source, layout, label, cell, paragraph, advance);
                        foreach (var line in prepared.Lines) Add(new(container, cell.SourceCell, Line: line.Range), line.EndAdvance);
                        advance = prepared.EndAdvance;
                    }
                    else
                    {
                        var childTable = (Table)block; var childFrame = Frame(childTable, Math.Max(1, cell.ContentBounds.WidthDip)); var ink = Exterior(childFrame);
                        foreach (var nested in TableUnits(childTable, Math.Max(1, cell.ContentBounds.WidthDip)))
                            Add(new(container, cell.SourceCell, NestedTable: childTable, NestedUnits: new[] { nested }),
                                advance + ink.Top + childFrame.RowHeightsDip.Take(nested.FirstTableRow).Sum() + nested.PreparedAdvanceDip);
                        advance += childFrame.HeightDip + ink.Top + ink.Bottom;
                    }
                }
                var padding = Math.Max(0, cell.Bounds.HeightDip - topMargin - bottomMargin - advance);
                Add(new(container, cell.SourceCell, PaddingDip: padding, CompletesCell: true), advance + padding + bottomMargin);
            }
            // Empty tails caused by a taller parallel cell follow its actual prepared/grid
            // boundaries. They are source cell coverage, not synthetic paragraph characters.
            // A page-tall authored minimum with no intervening real boundary remains atomic.
            var boundaries = frontier.Select(item => item.End).Distinct().OrderBy(at => at).ToArray();
            var split = new List<(DocumentNoteCellContentSlice Slice, double End, int Column, int Row)>();
            foreach (var item in frontier)
            {
                if (!item.Slice.CompletesCell || item.Slice.PaddingDip <= 0) { split.Add(item); continue; }
                var previous = item.End - item.Slice.PaddingDip;
                foreach (var boundary in boundaries.Where(at => at > previous && at < item.End).Append(item.End))
                {
                    split.Add((item.Slice with { PaddingDip = boundary - previous, CompletesCell = boundary == item.End },
                        boundary, item.Column, item.Row));
                    previous = boundary;
                }
            }
            var ordered = split.OrderBy(item => item.End).ThenBy(item => item.Column).ThenBy(item => item.Row).ToArray();
            return ordered.Select((item, index) => unit with
            {
                StructuralGrid = frame, StructuralCells = new[] { item.Slice }, CellLineOrdinal = index,
                KeepRowTogetherWhenPossible = table.Rows.Skip(unit.FirstTableRow).Take(unit.TableRowCount).Any(row => !row.AllowBreakAcrossPages),
                PreparedAdvanceDip = item.End,
            }).ToArray();
        }
        return GroupUnits(root, Frame((Table)root.Source, width));
    }
    private sealed record NoteStructuralCellFragment(HeaderFooterTableCellLayout Source, double TopDip,
        double HeightDip, IReadOnlyList<DocumentNoteCellContentSlice> Content, bool CompletesCell);
    private sealed record NoteStructuralFragmentPlan(double HeightDip, IReadOnlyList<NoteStructuralCellFragment> Cells);

    private static NoteStructuralFragmentPlan PlanNoteStructuralFragment(IReadOnlyList<DocumentNoteBlockUnit> units,
        Func<HeaderFooterTableCellLayout, IReadOnlyList<DocumentNoteCellContentSlice>, double> measure)
    {
        var first = units[0]; var frame = first.StructuralGrid
            ?? throw new InvalidOperationException("A structural cursor has no captured measured grid.");
        if (units.Any(unit => !ReferenceEquals(unit.StructuralGrid, frame)))
            throw new InvalidOperationException("A structural fragment must share one captured grid.");
        var content = units.SelectMany(unit => unit.StructuralCells!).ToArray();
        var cells = frame.Cells.Where(cell => cell.RowIndex >= first.FirstTableRow
            && cell.RowIndex + cell.RowSpan <= first.FirstTableRow + first.TableRowCount)
            .Where(cell => content.Any(slice => ReferenceEquals(slice.SourceCell, cell.SourceCell))).ToArray();
        var result = new List<NoteStructuralCellFragment>(); var lastByLane = new List<int>(); var height = 0d;
        foreach (var lane in cells.GroupBy(cell => (cell.GridColumn, cell.GridSpan)))
        {
            var top = 0d; var last = -1;
            foreach (var cell in lane.OrderBy(cell => cell.RowIndex))
            {
                var selected = content.Where(slice => ReferenceEquals(slice.SourceCell, cell.SourceCell)).ToArray();
                var topMargin = cell.ContentBounds.YDip - cell.Bounds.YDip;
                var bottomMargin = cell.Bounds.YDip + cell.Bounds.HeightDip - cell.ContentBounds.YDip - cell.ContentBounds.HeightDip;
                var advance = topMargin + measure(cell, selected) + bottomMargin;
                result.Add(new(cell, top, advance, selected, selected[^1].CompletesCell));
                last = result.Count - 1; top += advance;
            }
            if (last >= 0) lastByLane.Add(last);
            height = Math.Max(height, top);
        }
        if (first.CellLineOrdinal == 0)
        {
            var table = (Table)first.Source;
            var minimum = table.Rows.Skip(first.FirstTableRow).Take(first.TableRowCount)
                .Sum(row => row.HeightPt is { } authored ? authored * PxPerPoint : 0);
            height = Math.Max(height, minimum);
        }
        var groupBottom = frame.RowHeightsDip.Take(first.FirstTableRow + first.TableRowCount).Sum();
        foreach (var index in lastByLane)
            if (!result[index].CompletesCell || Math.Abs(result[index].Source.Bounds.YDip
                + result[index].Source.Bounds.HeightDip - groupBottom) < .001)
                result[index] = result[index] with { HeightDip = Math.Max(result[index].HeightDip, height - result[index].TopDip) };
        return new(height, result);
    }

}
