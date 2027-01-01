using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Joins the outer edges of successive available stacked segments in plot space.</summary>
internal static class StackedSeriesLinePlanner
{
    public static IReadOnlyList<(LayoutPoint From, LayoutPoint To)> Build(
        ChartModel chart, IReadOnlyList<SeriesLayout> series, AxisScale valueScale, bool horizontal,
        AxisScale? secondaryScale = null)
    {
        if (!chart.ShowSeriesLines || chart.Type is not (ChartType.StackedColumn or ChartType.PercentStackedColumn
            or ChartType.StackedBar or ChartType.PercentStackedBar))
            return [];

        // The rectangles already include normalization, stacking, date positions and display order.
        // A negative segment's outer edge lies in the opposite direction from a positive segment's.
        var lines = new List<(LayoutPoint From, LayoutPoint To)>();
        foreach (var layout in series)
        {
            if (layout.Kind != (horizontal ? SeriesGeometryKind.Bars : SeriesGeometryKind.Columns))
                continue;

            var scale = layout.UsesSecondaryAxis ? secondaryScale ?? valueScale : valueScale;
            var increasing = scale.ScreenMax > scale.ScreenMin;
            LayoutPoint? previous = null;
            foreach (var bar in layout.Bars)
            {
                var highEdge = (bar.Value >= 0) == increasing;
                var rect = bar.Rect;
                var point = horizontal
                    ? new LayoutPoint(highEdge ? rect.Right : rect.Left, rect.Center.Y)
                    : new LayoutPoint(rect.Center.X, highEdge ? rect.Bottom : rect.Top);
                if (!double.IsFinite(bar.Value) || !double.IsFinite(point.X) || !double.IsFinite(point.Y))
                {
                    previous = null;
                    continue;
                }

                // Like the desktop renderer, connect the available segments across omitted cells.
                if (previous is { } from)
                    lines.Add((from, point));
                previous = point;
            }
        }
        return lines;
    }
}
