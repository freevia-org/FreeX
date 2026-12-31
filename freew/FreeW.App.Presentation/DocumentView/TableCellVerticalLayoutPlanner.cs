using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>
/// Owns the renderer-neutral geometry for vertically positioning content in a table cell.
/// Renderers supply their measured row and content heights; the shared planner resolves the
/// logical vertical-merge region and the Word-compatible top/center/bottom offset.
/// </summary>
public static class TableCellVerticalLayoutPlanner
{
    /// <summary>Grow flexible rows only when a merged cell exceeds its entire span.</summary>
    public static double[] ResolveMergedRowHeights(
        Table table, IReadOnlyList<double> baseHeights, IEnumerable<(int Row, int Column, double Height)> cells)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(baseHeights);
        ArgumentNullException.ThrowIfNull(cells);
        if (baseHeights.Count != table.Rows.Count)
            throw new ArgumentException("A height is required for every row.", nameof(baseHeights));
        var heights = baseHeights.Select(NonNegativeFinite).ToArray();
        foreach (var (row, column, height) in cells)
        {
            if (row < 0 || row >= heights.Length || !double.IsFinite(height) || height <= 0) continue;
            var start = TableGridProjection.StartingAt(table.Rows[row], column);
            if (start?.Cell.VerticalMerge != VerticalMergeState.Restart) continue;
            var end = row + 1;
            while (end < heights.Length
                && TableGridProjection.StartingAt(table.Rows[end], column)?.Cell.VerticalMerge == VerticalMergeState.Continue)
                end++;
            var deficit = height - heights.Skip(row).Take(end - row).Sum();
            if (deficit <= 0) continue;
            // Exact row heights are authored constraints; place any deficit in the last flexible row.
            for (var target = end - 1; target >= row; target--)
            {
                if (table.Rows[target].HeightRule == TableRowHeightRule.Exact) continue;
                heights[target] += deficit;
                break;
            }
        }
        return heights;
    }

    /// <summary>
    /// Returns the measured height of the logical cell region. A vertical-merge restart includes
    /// every consecutive continuation row at the same logical grid column; all other cells use
    /// only their own row.
    /// </summary>
    public static double ResolveRegionHeight(
        Table table,
        IReadOnlyList<double> rowHeightsDip,
        int rowIndex,
        int gridColumn)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(rowHeightsDip);
        if (rowHeightsDip.Count < table.Rows.Count)
        {
            throw new ArgumentException(
                "A measured height is required for every table row.",
                nameof(rowHeightsDip));
        }

        if (rowIndex < 0 || rowIndex >= table.Rows.Count || gridColumn < 0)
            return 0;

        var projected = TableGridProjection.StartingAt(table.Rows[rowIndex], gridColumn);
        if (projected is null)
            return 0;

        var regionHeight = NonNegativeFinite(rowHeightsDip[rowIndex]);
        if (projected.Value.Cell.VerticalMerge != VerticalMergeState.Restart)
            return regionHeight;

        for (var continuationRow = rowIndex + 1;
             continuationRow < table.Rows.Count;
             continuationRow++)
        {
            var continuation = TableGridProjection.StartingAt(
                table.Rows[continuationRow],
                gridColumn);
            if (continuation?.Cell.VerticalMerge != VerticalMergeState.Continue)
                break;

            regionHeight += NonNegativeFinite(rowHeightsDip[continuationRow]);
        }

        return regionHeight;
    }

    /// <summary>
    /// Returns the additional offset after the cell's leading padding. Content that is taller than
    /// the available interior remains top-aligned instead of receiving a negative offset.
    /// </summary>
    public static double ResolveContentOffset(
        TableCellVerticalAlignment alignment,
        double regionHeightDip,
        double contentHeightDip,
        double verticalPaddingDip)
    {
        var regionHeight = NonNegativeFinite(regionHeightDip);
        var contentHeight = NonNegativeFinite(contentHeightDip);
        var padding = NonNegativeFinite(verticalPaddingDip);
        var freeSpace = Math.Max(0, regionHeight - (2 * padding) - contentHeight);

        return alignment switch
        {
            TableCellVerticalAlignment.Center => freeSpace / 2,
            TableCellVerticalAlignment.Bottom => freeSpace,
            _ => 0,
        };
    }

    private static double NonNegativeFinite(double value) =>
        double.IsFinite(value) ? Math.Max(0, value) : 0;
}
