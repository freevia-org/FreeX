using FreeX.Core.Model;

namespace FreeX.App.Presentation.QuickAnalysis;

public readonly record struct QuickAnalysisMenuAnchor(double X, double Y);
public readonly record struct QuickAnalysisAffordanceBounds(double X, double Y, double Width, double Height)
{
    public bool Contains(double x, double y) => x >= X && y >= Y && x < X + Width && y < Y + Height;
}

public static class QuickAnalysisMenuPlacementPlanner
{
    private const double MenuOffset = 4;
    public const double AffordanceSize = 22;

    /// <summary>
    /// Places Excel's Quick Analysis button beside the visible bottom-right edge of a supported
    /// multi-cell selection. The selection may extend off-screen; the button follows its last
    /// visible row and column and is clamped into the visible worksheet surface.
    /// </summary>
    public static QuickAnalysisAffordanceBounds? BuildAffordanceBounds(
        GridRange selection,
        ViewportModel viewport,
        double rowHeaderWidth,
        double columnHeaderHeight,
        double viewportWidth,
        double viewportHeight,
        double metricScale = 1)
    {
        if (QuickAnalysisSelectionInterpreter.ClassifyEligibility(selection) != QuickAnalysisSelectionEligibility.Eligible ||
            !double.IsFinite(metricScale) || metricScale <= 0)
        {
            return null;
        }

        var anchor = BuildAnchor(selection, viewport, rowHeaderWidth, columnHeaderHeight);
        var x = anchor.X * metricScale;
        var y = anchor.Y * metricScale - AffordanceSize / 2;
        var maxX = Math.Max(0, viewportWidth - AffordanceSize);
        var maxY = Math.Max(0, viewportHeight - AffordanceSize);
        x = Math.Clamp(x, 0, maxX);
        y = Math.Clamp(y, 0, maxY);
        return new QuickAnalysisAffordanceBounds(x, y, AffordanceSize, AffordanceSize);
    }

    public static QuickAnalysisMenuAnchor BuildAnchor(
        GridRange selection,
        ViewportModel viewport,
        double rowHeaderWidth,
        double columnHeaderHeight)
    {
        var row = FindLastVisibleRowInSelection(viewport.RowMetrics, selection.Start.Row, selection.End.Row);
        var column = FindLastVisibleColumnInSelection(viewport.ColMetrics, selection.Start.Col, selection.End.Col);

        row ??= viewport.RowMetrics.Count == 0 ? null : viewport.RowMetrics[^1];
        column ??= viewport.ColMetrics.Count == 0 ? null : viewport.ColMetrics[^1];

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
