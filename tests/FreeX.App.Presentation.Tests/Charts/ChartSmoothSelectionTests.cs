using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartSmoothSelectionTests
{
    [Fact]
    public void Smooth_line_selection_follows_the_drawn_curve()
    {
        var chart = Chart(ChartType.Line, c =>
        {
            c.ShowLegend = false;
            c.SeriesFormats.Add(new ChartSeriesFormat(0, Smooth: true));
        });
        var request = Request(chart, ["A", "B", "C", "D"],
            [Series(0, "Values", 0, 100, 100, 0)], new PlotRect(50, 40, 300, 200));
        var layout = ChartLayoutEngine.Layout(request);
        var series = layout.Series[0];
        var straight = SegmentsHitShape.FromPolyline(series.Points.Select(p => p.Position), 5);
        var curvedOnly = series.CurvePoints.First(p => !straight.Contains(p));
        var map = ChartElementMapPlanner.Plan(chart, layout, 400, 300, request.TextMeasurer);
        var shapes = map.Regions.Single(r => r.Element == ChartElementRef.ForSeries(0)).Shapes;

        shapes.Any(s => s.Contains(curvedOnly)).Should().BeTrue();
        map.HitTest(curvedOnly).Should().Be(ChartElementRef.ForSeries(0));
    }
}
