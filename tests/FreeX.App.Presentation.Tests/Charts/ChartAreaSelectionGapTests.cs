using FluentAssertions;
using Free.Shared.Drawing;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartAreaSelectionGapTests
{
    [Theory]
    [InlineData(ChartBlankDisplayMode.Gap, false)]
    [InlineData(ChartBlankDisplayMode.Span, true)]
    [InlineData(ChartBlankDisplayMode.Zero, true)]
    public void Area_selection_follows_the_rendered_blank_cell_mode(ChartBlankDisplayMode mode, bool selectsMiddle)
    {
        var chart = Chart(ChartType.Area, c =>
        {
            c.BlankDisplayMode = mode;
            c.ShowLegend = false;
            c.ShowYAxisMajorGridlines = false;
        });
        var request = Request(chart, ["A", "B", "C", "D", "E"],
            [Series(0, "Area", 20, 20, null, 20, 20)], new PlotRect(50, 40, 300, 200));
        var layout = ChartLayoutEngine.Layout(request);
        var map = ChartElementMapPlanner.Plan(chart, layout, 400, 300, request.TextMeasurer);
        var series = layout.Series[0];
        var shapes = map.Regions.Single(r => r.Element == ChartElementRef.ForSeries(0)).Shapes;
        var left = series.Points[0].Position;
        var right = series.Points[^1].Position;
        var middle = new LayoutPoint(left.X * 0.4 + right.X * 0.6,
            series.AreaBaseline * 0.8 + left.Y * 0.2);
        var filled = new LayoutPoint((series.Points[0].Position.X + series.Points[1].Position.X) / 2,
            (left.Y + series.AreaBaseline) / 2);

        shapes.Any(s => s.Contains(filled)).Should().BeTrue();
        shapes.Any(s => s.Contains(middle)).Should().Be(selectsMiddle);
        if (mode == ChartBlankDisplayMode.Gap)
            shapes.OfType<PolygonHitShape>().Should().HaveCount(2);
    }

    [Fact]
    public void Isolated_area_points_do_not_create_a_filled_selection()
    {
        var chart = Chart(ChartType.Area, c => c.ShowLegend = false);
        var request = Request(chart, ["A", "B", "C"],
            [Series(0, "Area", 20, null, 20)], new PlotRect(50, 40, 300, 200));
        var layout = ChartLayoutEngine.Layout(request);
        var map = ChartElementMapPlanner.Plan(chart, layout, 400, 300, request.TextMeasurer);

        map.Regions.Should().NotContain(r => r.Element == ChartElementRef.ForSeries(0));
    }
    [Fact]
    public void Stacked_area_selection_excludes_the_band_below_it()
    {
        var chart = Chart(ChartType.StackedArea, c => c.ShowLegend = false);
        var request = Request(chart, ["A", "B"],
            [Series(0, "Lower", 10, 10), Series(1, "Upper", 10, 10)], new PlotRect(50, 40, 300, 200));
        var layout = ChartLayoutEngine.Layout(request);
        var map = ChartElementMapPlanner.Plan(chart, layout, 400, 300, request.TextMeasurer);
        var upper = layout.Series[1];
        var shape = map.Regions.Single(r => r.Element == ChartElementRef.ForSeries(1)).Shapes.Single();
        var x = (upper.Points[0].Position.X + upper.Points[1].Position.X) / 2;
        var top = upper.Points[0].Position.Y;
        var baseline = upper.BaselinePoints[0].Position.Y;
        shape.Contains(new LayoutPoint(x, (top + baseline) / 2)).Should().BeTrue();
        shape.Contains(new LayoutPoint(x, (baseline + upper.AreaBaseline) / 2)).Should().BeFalse();
    }

}
