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
        chart = ChartDataTableLayoutPlanner.HideCategoryLabelsUnderTable(request.Chart);
        if (!ReferenceEquals(chart, request.Chart))
            request = request.WithChart(chart);
        var layout = ChartLayoutEngine.Layout(request.WithChartSize(width, height));
        var dataTable = AvaloniaChartDataTablePlan.TryCreate(chart, request, theme);
        if (dataTable is not null)
        {
            var bottomAxisGutter = ChartDataTableLayoutPlanner.ResolveBottomAxisGutter(chart, layout, request.TextMeasurer);
            var bottomTitle = AvaloniaChartDataTablePlan.FindAutomaticBottomTitle(chart, layout);
            if (bottomTitle is not null)
            {
                var fontSize = ChartAxisTitleStyle.FontSize(chart, horizontal: true,
                    secondary: ReferenceEquals(bottomTitle, layout.SecondaryValueAxis));
                var size = request.TextMeasurer.Measure(bottomTitle.Title!, null, fontSize, false, false);
                var rotation = ChartAxisTitleStyle.Rotation(chart, true,
                    ReferenceEquals(bottomTitle, layout.SecondaryValueAxis)) ?? 0;
                var radians = rotation * Math.PI / 180;
                var titleHeight = Math.Abs(size.Width * Math.Sin(radians)) + Math.Abs(size.Height * Math.Cos(radians)) + 4;
                // Move the table up to leave room for the title underneath it.
                dataTable = dataTable with { Top = dataTable.Top - titleHeight };
                bottomAxisGutter = Math.Max(0, bottomAxisGutter - (size.Height + 2));
            }
            request = request.WithPlotArea(new PlotRect(
                request.PlotArea.X,
                request.PlotArea.Y,
                request.PlotArea.Width,
                Math.Max(1, dataTable.Top - request.PlotArea.Y - bottomAxisGutter)));
            layout = ChartLayoutEngine.Layout(request.WithChartSize(width, height));

            // Excel's series-by-category table puts the series names left of the plot area; make
            // room for them when the value axis labels leave too little.
            if (dataTable.SeriesRows)
            {
                var nameWidth = ChartDataTableLayoutPlanner.MeasureSeriesNameColumn(
                    dataTable.Rows, dataTable.LegendKeySeries, dataTable.FontSize, request.TextMeasurer,
                    AvaloniaChartRenderer.ChartUiFontFamily.Name);
                // At most 40% of the plot goes to the names; longer names are trimmed.
                var shortfall = Math.Min(nameWidth + 2 - layout.PlotArea.Left, request.PlotArea.Width * 0.4);
                if (shortfall > 0.5 && request.PlotArea.Width - shortfall > 1)
                {
                    request = request.WithPlotArea(new PlotRect(
                        request.PlotArea.X + shortfall,
                        request.PlotArea.Y,
                        request.PlotArea.Width - shortfall,
                        request.PlotArea.Height));
                    layout = ChartLayoutEngine.Layout(request.WithChartSize(width, height));
                }
            }
        }

        if (dataTable is not null)
            dataTable = dataTable.AlignToPlotArea(layout.PlotArea.Left, layout.PlotArea.Width, request.TextMeasurer);
        var canvas = new AvaloniaChartRenderer(chart, theme).Render(layout, width, height, dataTable);
        return new AvaloniaChartVisual(layout, canvas);
    }
}
