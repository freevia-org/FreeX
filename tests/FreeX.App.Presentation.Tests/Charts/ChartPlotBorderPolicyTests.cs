using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartPlotBorderPolicyTests
{
    [Theory]
    [InlineData(ChartType.Histogram, true)]
    [InlineData(ChartType.Waterfall, true)]
    [InlineData(ChartType.Column, false)]
    [InlineData(ChartType.Line, false)]
    public void DefaultBorderDependsOnChartType(ChartType type, bool suppressed) =>
        ChartStylePlanner.IsPlotAreaBorderSuppressed(new ChartModel { Type = type }).Should().Be(suppressed);

    [Fact]
    public void AuthoredBorderSettingsTakePrecedence()
    {
        var chart = new ChartModel { Type = ChartType.Waterfall };
        chart.PlotAreaBorderColor = new CellColor(12, 34, 56);
        ChartStylePlanner.IsPlotAreaBorderSuppressed(chart).Should().BeFalse();
        chart.PlotAreaBorderColor = null;
        chart.PlotAreaBorderThemeColor = new WorkbookThemeColorReference(WorkbookThemeColorSlot.Accent1);
        ChartStylePlanner.IsPlotAreaBorderSuppressed(chart).Should().BeFalse();
        chart.PlotAreaBorderThemeColor = null;
        chart.PlotAreaBorderThickness = 2;
        ChartStylePlanner.IsPlotAreaBorderSuppressed(chart).Should().BeFalse();
        chart.PlotAreaBorderThickness = 1;
        chart.PlotAreaNoLine = false;
        ChartStylePlanner.IsPlotAreaBorderSuppressed(chart).Should().BeFalse();
        chart.PlotAreaNoLine = true;
        ChartStylePlanner.IsPlotAreaBorderSuppressed(chart).Should().BeTrue();
    }
}
