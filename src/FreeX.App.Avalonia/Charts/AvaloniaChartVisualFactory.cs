using Avalonia.Controls;

using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Charts;

internal sealed record AvaloniaChartVisual(ChartLayout Layout, Canvas Canvas);

/// <summary>Builds a chart layout and its Avalonia visual with shared overlays such as data tables.</summary>
internal static class AvaloniaChartVisualFactory
{

    public static AvaloniaChartVisual Render(
        ChartModel chart,
        ChartLayoutRequest request,
        WorkbookTheme theme,
        double width,
        double height)
    {
        chart = request.Chart;
        var layout = ChartLayoutEngine.Layout(request.WithChartSize(width, height));
        var dataTable = AvaloniaChartDataTablePlan.TryCreate(chart, request, theme);
        if (dataTable is not null)
        {
            var bottomAxisGutter = ChartDataTableLayoutPlanner.ResolveBottomAxisGutter(chart, layout, request.TextMeasurer);
            request = request.WithPlotArea(new PlotRect(
                request.PlotArea.X,
                request.PlotArea.Y,
                request.PlotArea.Width,
                Math.Max(1, dataTable.Top - request.PlotArea.Y - bottomAxisGutter)));
            layout = ChartLayoutEngine.Layout(request.WithChartSize(width, height));
        }

        if (dataTable is not null)
            dataTable = dataTable.AlignToPlotArea(layout.PlotArea.Left, layout.PlotArea.Width, request.TextMeasurer);
        var canvas = new AvaloniaChartRenderer(chart, theme).Render(layout, width, height, dataTable);
        return new AvaloniaChartVisual(layout, canvas);
    }
}
