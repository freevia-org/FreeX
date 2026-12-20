using FluentAssertions;
using Free.Shared.Drawing;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartScatterSelectionTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Scatter_selection_matches_connected_stroke(bool connect, bool smooth)
    {
        var chart = Chart(ChartType.Scatter, c =>
        {
            c.ShowLegend = false;
            if (connect)
                c.SeriesFormats.Add(new ChartSeriesFormat(0, StrokeColor: new CellColor(20, 80, 120), Smooth: smooth));
        });
        var request = Request(chart, [],
            [ScatterSeries(0, "Values", [0, 1, 2, 3], 0, 100, 100, 0)], new PlotRect(50, 40, 300, 200));
        var layout = ChartLayoutEngine.Layout(request);
        var series = layout.Series.Single();
        var map = ChartElementMapPlanner.Plan(chart, layout, 400, 300, request.TextMeasurer);
        var shapes = map.Regions.Single(r => r.Element == ChartElementRef.ForSeries(0)).Shapes;
        var stroke = smooth ? series.CurvePoints : series.Points.Select(p => p.Position).ToArray();
        var midpoint = smooth ? stroke[stroke.Count / 2] : new LayoutPoint(
            (stroke[0].X + stroke[1].X) / 2, (stroke[0].Y + stroke[1].Y) / 2);

        shapes.Any(s => s.Contains(midpoint)).Should().Be(connect);
        shapes.Any(s => s.Contains(series.Points[0].Position)).Should().BeTrue();
        if (connect)
            map.HitTest(midpoint).Should().Be(ChartElementRef.ForSeries(0));
    }
}
