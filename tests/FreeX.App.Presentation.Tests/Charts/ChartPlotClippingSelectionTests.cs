using FluentAssertions;
using Free.Shared.Drawing;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartPlotClippingSelectionTests
{
    [Fact]
    public void Column_selection_and_highlight_stop_at_the_plot_boundary()
    {
        var chart = Chart(ChartType.Column, c =>
        {
            c.YAxisMinimum = 50;
            c.YAxisMaximum = 100;
            c.ShowYAxisMajorGridlines = false;
        });
        var request = Request(chart, ["A"], [Series(0, "Value", 75)], new PlotRect(50, 40, 300, 200));
        var layout = ChartLayoutEngine.Layout(request);
        var map = ChartElementMapPlanner.Plan(chart, layout, 400, 300, request.TextMeasurer);
        var plot = layout.PlotArea;
        var bar = layout.Series[0].Bars.Single().Rect;
        bar.Bottom.Should().BeGreaterThan(plot.Bottom);
        var inside = new LayoutPoint(bar.Center.X, (bar.Top + plot.Bottom) / 2);
        var outside = new LayoutPoint(bar.Center.X, plot.Bottom + 8);
        var region = map.Regions.Single(r => r.Element == ChartElementRef.ForSeries(0));
        region.Contains(inside).Should().BeTrue();
        region.Contains(outside).Should().BeFalse();
        map.ResolveClick(outside, ChartElementRef.ForSeries(0)).Should().NotBe(ChartElementRef.ForDataPoint(0, 0));
        var highlight = map.GetHighlightBounds(ChartElementRef.ForSeries(0)).Should().ContainSingle().Subject;
        highlight.Bottom.Should().BeLessThanOrEqualTo(plot.Bottom);
        var point = map.NestedRegions.Single(r => r.Element == ChartElementRef.ForDataPoint(0, 0));
        point.Contains(outside).Should().BeFalse();
    }

    [Fact]
    public void Line_crossing_the_plot_remains_selectable_inside_with_both_endpoints_outside()
    {
        var chart = Chart(ChartType.Line, c =>
        {
            c.YAxisMinimum = 50;
            c.YAxisMaximum = 100;
            c.ShowYAxisMajorGridlines = false;
        });
        var request = Request(chart, ["A", "B"], [Series(0, "Value", 0, 150)], new PlotRect(50, 40, 300, 200));
        var layout = ChartLayoutEngine.Layout(request);
        var map = ChartElementMapPlanner.Plan(chart, layout, 400, 300, request.TextMeasurer);
        var points = layout.Series[0].Points;
        var plot = layout.PlotArea;
        var region = map.Regions.Single(r => r.Element == ChartElementRef.ForSeries(0));
        var middle = new LayoutPoint((points[0].Position.X + points[1].Position.X) / 2,
            (points[0].Position.Y + points[1].Position.Y) / 2);
        region.Contains(middle).Should().BeTrue();
        region.Contains(points[0].Position).Should().BeFalse();
        map.GetHighlightBounds(ChartElementRef.ForSeries(0)).Should().OnlyContain(r =>
            r.Left >= plot.Left && r.Right <= plot.Right && r.Top >= plot.Top && r.Bottom <= plot.Bottom);
    }

    [Fact]
    public void Additional_error_bars_and_trendlines_are_selectable_only_inside_the_plot()
    {
        var chart = Chart(ChartType.Line);
        var request = Request(chart, ["A", "B"], [Series(0, "Value", 10, 20)], new PlotRect(50, 40, 300, 200));
        var original = ChartLayoutEngine.Layout(request);
        var errors = new ErrorBarLayout
        {
            Whiskers = [new ErrorBarWhisker(0, new(100, 100), new(100, 10), new(100, 270), true, true,
                new(90, 10), new(110, 10), new(90, 270), new(110, 270))],
            EndCaps = true,
        };
        var trend = new TrendlineLayout { Fit = TrendlineFitKind.Linear, Points = [new(20, 100), new(380, 100)] };
        var layout = new ChartLayout
        {
            Type = original.Type,
            PlotArea = original.PlotArea,
            Series = [original.Series[0] with { AdditionalErrorBars = [errors], AdditionalTrendlines = [trend] }]
        };
        var map = ChartElementMapPlanner.Plan(chart, layout, 400, 300, request.TextMeasurer, individualTrendlines: true);
        var errorRegion = map.Regions.Single(r => r.Element == ChartElementRef.ForErrorBars(0));
        var trendRegion = map.Regions.Single(r => r.Element == ChartElementRef.ForTrendline(0, trend.TrendlineIndex));
        errorRegion.Contains(new(100, 80)).Should().BeTrue();
        errorRegion.Contains(new(100, 20)).Should().BeFalse();
        trendRegion.Contains(new(150, 100)).Should().BeTrue();
        trendRegion.Contains(new(30, 100)).Should().BeFalse();
    }

    [Theory]
    [InlineData(ChartType.Radar)]
    [InlineData(ChartType.ThreeDColumn)]
    [InlineData(ChartType.ThreeDLine)]
    [InlineData(ChartType.ThreeDPie)]
    [InlineData(ChartType.Surface)]
    [InlineData(ChartType.Treemap)]
    public void Projected_and_non_cartesian_geometry_keeps_its_own_extent(ChartType type) =>
        ChartPlotClipPolicy.ShouldClip(type).Should().BeFalse();
}
