using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    /// <summary>
    /// Horizontal border bands separate the content of ordinary automatic rows. Rectangles meet
    /// at each band's centre; half its thickness belongs to each adjacent row. At the perimeter
    /// the remaining half is outside the first/last row. Word's custom-border reference has a
    /// 3pt opening band and 6pt shared double rules, with zero authored vertical cell margins.
    /// Resolve conflicts before measuring so a suppressed edge cannot inflate a row.
    /// </summary>
    private double[] BodyTableRowBorderBands(Table table, double[] columnOffsets)
    {
        var bands = new double[table.Rows.Count + 1];
        // Authored heights, vertical merges, independent spaced cells and recursive/floating
        // tables have their own geometry contracts. Their border/content interaction still needs
        // separate Word controls; do not silently change those contracts with this flow fix.
        if (table.FloatingPosition is not null || table.CellSpacingPt is > 0
            || table.Rows.Any(row => row.HeightPt is not null || row.IsRepeatingHeader
                || row.GridBefore != 0 || row.GridAfter != 0
                || row.Cells.Any(cell => cell.VerticalMerge != VerticalMergeState.None || cell.NestedTables.Count != 0)))
            return bands;

        var cells = new List<TableSharedBorderCell>();
        var rows = new List<int>();
        for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            foreach (var projected in TableGridProjection.ProjectRow(table.Rows[rowIndex]))
            {
                if (projected.StartColumn >= columnOffsets.Length - 1) break;
                var span = TableGridProjection.SpanWithinWidth(projected, columnOffsets.Length - 1);
                var left = columnOffsets[projected.StartColumn];
                var width = columnOffsets[projected.StartColumn + span] - left;
                cells.Add(new(cells.Count, left, rowIndex, width, 1, projected.Cell.Borders, false));
                rows.Add(rowIndex);
            }
        }
        var preferFollowing = _doc.CompatibilityFlags.Contains("useSingleBorderforContiguousCells", StringComparer.Ordinal);
        foreach (var owner in TableSharedBorderOwnershipPlanner.Build(cells, table.CellSpacingPt, preferFollowing))
        {
            var plan = TableCellBorderVisualPlanner.Build(cells[owner.CellId].Borders, PxPerPoint);
            foreach (var interval in owner.PositiveEdges)
            {
                if (interval.Edge is not (TableCellBorderVisualEdge.Top or TableCellBorderVisualEdge.Bottom)) continue;
                var boundary = rows[owner.CellId] + (interval.Edge == TableCellBorderVisualEdge.Bottom ? 1 : 0);
                bands[boundary] = Math.Max(bands[boundary],
                    TableCellBorderVisualPlanner.StrokeExtentDip(plan.Edge(interval.Edge)));
            }
        }
        return bands;
    }
}
