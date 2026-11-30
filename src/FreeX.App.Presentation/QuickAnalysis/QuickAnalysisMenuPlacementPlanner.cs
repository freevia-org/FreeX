using FreeX.Core.Model;

namespace FreeX.App.Presentation.QuickAnalysis;

public readonly record struct QuickAnalysisMenuAnchor(double X, double Y);

public static class QuickAnalysisMenuPlacementPlanner
{
    private const double MenuOffset = 4;

    public static QuickAnalysisMenuAnchor BuildAnchor(
        GridRange selection,
        ViewportModel viewport,
        double rowHeaderWidth,
        double columnHeaderHeight) =>
        BuildAnchor(
            selection,
            viewport.RowMetrics,
            viewport.ColMetrics,
            rowHeaderWidth,
            columnHeaderHeight);

    public static QuickAnalysisMenuAnchor BuildAnchor(
        GridRange selection,
        IReadOnlyList<RowMetric> rowMetrics,
        IReadOnlyList<ColMetric> colMetrics,
        double rowHeaderWidth,
        double columnHeaderHeight)
    {
        ArgumentNullException.ThrowIfNull(rowMetrics);
        ArgumentNullException.ThrowIfNull(colMetrics);

        var row = FindLastVisibleRowInSelection(rowMetrics, selection.Start.Row, selection.End.Row);
        var column = FindLastVisibleColumnInSelection(colMetrics, selection.Start.Col, selection.End.Col);

        row ??= rowMetrics.Count == 0 ? null : rowMetrics[^1];
        column ??= colMetrics.Count == 0 ? null : colMetrics[^1];

        if (row is null || column is null)
            return new QuickAnalysisMenuAnchor(rowHeaderWidth + MenuOffset, columnHeaderHeight + MenuOffset);

        return new QuickAnalysisMenuAnchor(
            rowHeaderWidth + column.LeftOffset + column.Width + MenuOffset,
            columnHeaderHeight + row.TopOffset + row.Height + MenuOffset);
    }

    private static RowMetric? FindLastVisibleRowInSelection(IReadOnlyList<RowMetric> metrics, uint startRow, uint endRow)
    {
        var index = FindLastRowIndexAtOrBefore(metrics, endRow);
        return index >= 0 && metrics[index].Row >= startRow ? metrics[index] : null;
    }

    private static ColMetric? FindLastVisibleColumnInSelection(IReadOnlyList<ColMetric> metrics, uint startCol, uint endCol)
    {
        var index = FindLastColumnIndexAtOrBefore(metrics, endCol);
        return index >= 0 && metrics[index].Col >= startCol ? metrics[index] : null;
    }

    private static int FindLastRowIndexAtOrBefore(IReadOnlyList<RowMetric> metrics, uint target)
    {
        var low = 0;
        var high = metrics.Count - 1;
        var result = -1;

        while (low <= high)
        {
            var mid = low + ((high - low) / 2);
            if (metrics[mid].Row <= target)
            {
                result = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return result;
    }

    private static int FindLastColumnIndexAtOrBefore(IReadOnlyList<ColMetric> metrics, uint target)
    {
        var low = 0;
        var high = metrics.Count - 1;
        var result = -1;

        while (low <= high)
        {
            var mid = low + ((high - low) / 2);
            if (metrics[mid].Col <= target)
            {
                result = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return result;
    }
}
