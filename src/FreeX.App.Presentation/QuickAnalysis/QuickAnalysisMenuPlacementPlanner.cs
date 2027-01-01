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
        double columnHeaderHeight,
        double zoomFactor = 1)
    {
        if (!double.IsFinite(zoomFactor) || zoomFactor <= 0)
            zoomFactor = 1;

        var row = FindLastVisibleRowInSelection(viewport.RowMetrics, selection.Start.Row, selection.End.Row);
        var column = FindLastVisibleColumnInSelection(viewport.ColMetrics, selection.Start.Col, selection.End.Col);

        row ??= viewport.RowMetrics.Count == 0 ? null : viewport.RowMetrics[^1];
        column ??= viewport.ColMetrics.Count == 0 ? null : viewport.ColMetrics[^1];

        if (row is null || column is null)
            return new QuickAnalysisMenuAnchor(rowHeaderWidth + MenuOffset, columnHeaderHeight + MenuOffset);

        return new QuickAnalysisMenuAnchor(
            rowHeaderWidth + (column.LeftOffset + column.Width) * zoomFactor + MenuOffset,
            columnHeaderHeight + (row.TopOffset + row.Height) * zoomFactor + MenuOffset);
    }

    // Split panes can repeat addresses and place the scrollable band after a
    // higher-numbered pinned band. Metrics are in display order.
    private static RowMetric? FindLastVisibleRowInSelection(IReadOnlyList<RowMetric> metrics, uint startRow, uint endRow)
    {
        for (var i = metrics.Count - 1; i >= 0; i--)
            if (metrics[i].Row >= startRow && metrics[i].Row <= endRow)
                return metrics[i];
        return null;
    }

    private static ColMetric? FindLastVisibleColumnInSelection(IReadOnlyList<ColMetric> metrics, uint startCol, uint endCol)
    {
        for (var i = metrics.Count - 1; i >= 0; i--)
            if (metrics[i].Col >= startCol && metrics[i].Col <= endCol)
                return metrics[i];
        return null;
    }
}
