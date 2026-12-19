namespace FreeX.App.Presentation.Charts;

/// <summary>Reserves space for an automatic chart title when it must remain outside the plot.</summary>
public static class ChartTitleLayout
{
    public static ChartLayoutRequest ReserveAutomaticSpace(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        if (!request.ReserveLegendGutter || chart.TitleOverlay || string.IsNullOrWhiteSpace(chart.Title) ||
            chart.PlotAreaLayout is not null || ChartManualLayoutGeometry.HasVerticalPosition(chart.TitleLayout))
            return request;

        var fontSize = chart.ChartTitleFontSize > 0 ? chart.ChartTitleFontSize : 16;
        var measured = request.TextMeasurer.Measure(chart.Title, null, fontSize, chart.ChartTitleBold != false, false);
        var titleHeight = measured.Height > 0 ? measured.Height : fontSize + 4;
        var plot = request.PlotArea;
        // Both worksheet and print titles start near the top edge. Keep some plot visible in
        // small charts even when the authored title is very large.
        var maxTop = plot.Bottom - Math.Max(1, plot.Height * 0.55);
        var top = Math.Min(maxTop, Math.Max(plot.Top, titleHeight + 8));
        if (top <= plot.Top)
            return request;

        return request.WithPlotArea(new PlotRect(plot.X, top, plot.Width, Math.Max(1, plot.Bottom - top)));
    }
}
