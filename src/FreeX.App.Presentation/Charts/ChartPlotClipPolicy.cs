using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Chart families whose data marks are bounded by the Cartesian plot rectangle.</summary>
public static class ChartPlotClipPolicy
{
    public static bool ShouldClip(ChartType type) => type is
        ChartType.Column or ChartType.StackedColumn or ChartType.PercentStackedColumn or
        ChartType.Bar or ChartType.StackedBar or ChartType.PercentStackedBar or
        ChartType.Line or ChartType.Area or ChartType.StackedArea or ChartType.PercentStackedArea or
        ChartType.Scatter or ChartType.Bubble or ChartType.Stock or ChartType.Histogram or
        ChartType.Pareto or ChartType.BoxAndWhisker or ChartType.Waterfall;
}
