using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class RadarLayoutTests
{
    private static readonly PlotRect SquarePlot = new(0, 0, 200, 200);

    [Fact]
    public void Radar_produces_one_spoke_per_category_at_even_angles()
    {
        var chart = Chart(ChartType.Radar);
        var series = Series(0, "S1", 1, 2, 3, 4);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C", "D"], [series], SquarePlot));

        layout.Radar.Should().NotBeNull();
        var spokes = layout.Radar!.Spokes;
        spokes.Should().HaveCount(4);
        spokes[0].AngleDegrees.Should().Be(0);
        spokes[1].AngleDegrees.Should().Be(90);
        spokes[2].AngleDegrees.Should().Be(180);
        spokes[3].AngleDegrees.Should().Be(270);
    }

    [Fact]
    public void Radar_first_spoke_points_straight_up_from_center()
    {
        var chart = Chart(ChartType.Radar);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"], [Series(0, "S1", 1, 1, 1)], SquarePlot));

        var radar = layout.Radar!;
        var first = radar.Spokes[0];
        // 0° = straight up: same X as center, smaller Y (toward the top of the plot).
        first.Outer.X.Should().BeApproximately(radar.Center.X, 1e-9);
        first.Outer.Y.Should().BeApproximately(radar.Center.Y - radar.OuterRadius, 1e-9);
    }

    [Fact]
    public void Radar_series_polyline_closes_back_to_first_vertex()
    {
        var chart = Chart(ChartType.Radar);
        var series = Series(0, "S1", 5, 10, 15);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"], [series], SquarePlot));

        var points = layout.Series[0].Points;
        points.Should().HaveCount(4); // 3 vertices + closing vertex
        points[^1].Position.Should().Be(points[0].Position);
        layout.Series[0].Kind.Should().Be(SeriesGeometryKind.RadarPolyline);
    }

    [Fact]
    public void Radar_vertex_radius_is_proportional_to_value()
    {
        var chart = Chart(ChartType.Radar, c => c.YAxisMaximum = 10);
        // Value 10 reaches the outer radius; value 5 is halfway.
        var series = Series(0, "S1", 10, 5, 10);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"], [series], SquarePlot));

        var radar = layout.Radar!;
        var points = layout.Series[0].Points;

        // First vertex (top, value 10) sits at the outer radius distance from center.
        var d0 = Distance(radar.Center, points[0].Position);
        d0.Should().BeApproximately(radar.OuterRadius, 1e-6);

        // Second vertex (value 5) is at half the radius.
        var d1 = Distance(radar.Center, points[1].Position);
        d1.Should().BeApproximately(radar.OuterRadius / 2, 1e-6);
    }

    [Fact]
    public void Radar_long_side_labels_reduce_radius_to_fit_the_plot()
    {
        var chart = Chart(ChartType.Radar);
        var series = Series(0, "S1", 1, 2, 3, 4);
        var shortLayout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C", "D"], [series], SquarePlot)).Radar!;
        var longLayout = ChartLayoutEngine.Layout(Request(chart,
            ["A", "A moderately long category", "C", "Another long category"], [series], SquarePlot)).Radar!;

        longLayout.OuterRadius.Should().BeLessThan(shortLayout.OuterRadius);
        longLayout.OuterRadius.Should().BeGreaterThan(0);
        Distance(longLayout.Center, longLayout.Spokes[1].Outer).Should().BeApproximately(longLayout.OuterRadius, 1e-6);
        var size = new FreeX.App.Presentation.Text.TextSize(120, 10);
        var origin = RadarLabelPlacement.CategoryOrigin(longLayout, 90, size);
        origin.X.Should().BeGreaterThanOrEqualTo(longLayout.PlotBounds.Left);
        (origin.X + size.Width).Should().BeLessThanOrEqualTo(longLayout.PlotBounds.Right);
        var fitted = RadarLabelPlacement.Fit("A very long category name", 60, new FakeTextMeasurer(), 10);
        fitted.Should().EndWith("…");
        new FakeTextMeasurer().Measure(fitted, null, 10, false, false).Width.Should().BeLessThanOrEqualTo(60);
    }

    [Fact]
    public void Radar_rotated_label_bounds_stay_inside_plot()
    {
        var radar = ChartLayoutEngine.Layout(Request(Chart(ChartType.Radar), ["A", "B", "C"],
            [Series(0, "S1", 1, 2, 3)], SquarePlot)).Radar!;
        var size = new FreeX.App.Presentation.Text.TextSize(80, 12);
        var rotated = RadarLabelPlacement.RotatedSize(size, 90);
        rotated.Width.Should().BeApproximately(12, 1e-6);
        rotated.Height.Should().BeApproximately(80, 1e-6);
        var origin = RadarLabelPlacement.CategoryOrigin(radar, 90, size, 90);
        var left = origin.X + (size.Width - rotated.Width) / 2;
        var top = origin.Y + (size.Height - rotated.Height) / 2;
        left.Should().BeGreaterThanOrEqualTo(radar.PlotBounds.Left - 1e-6);
        top.Should().BeGreaterThanOrEqualTo(radar.PlotBounds.Top - 1e-6);
        (left + rotated.Width).Should().BeLessThanOrEqualTo(radar.PlotBounds.Right + 1e-6);
        (top + rotated.Height).Should().BeLessThanOrEqualTo(radar.PlotBounds.Bottom + 1e-6);
        RadarLabelPlacement.Rotation(double.NaN).Should().Be(0);
    }

    [Fact]
    public void Radar_hidden_category_labels_do_not_reduce_radius()
    {
        var chart = Chart(ChartType.Radar, c => c.ShowXAxisLabels = false);
        var series = Series(0, "S1", 1, 2, 3, 4);
        var layout = ChartLayoutEngine.Layout(Request(chart,
            ["A", new string('W', 60), "C", new string('W', 60)], [series], SquarePlot)).Radar!;

        layout.OuterRadius.Should().Be(76);
    }

    [Fact]
    public void Radar_value_label_origins_stay_inside_plot()
    {
        var chart = Chart(ChartType.Radar);
        var radar = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"],
            [Series(0, "S1", 1, 2, 3)], SquarePlot)).Radar!;
        var size = new FreeX.App.Presentation.Text.TextSize(RadarLabelPlacement.ValueLabelWidth(radar), 20);
        var origin = RadarLabelPlacement.ValueOrigin(radar, radar.OuterRadius + 100, size);
        origin.X.Should().BeGreaterThanOrEqualTo(radar.PlotBounds.Left);
        origin.Y.Should().Be(radar.PlotBounds.Top);
        (origin.X + size.Width).Should().BeLessThan(radar.Center.X);
    }

    [Fact]
    public void Radar_single_point_series_is_not_closed()
    {
        var chart = Chart(ChartType.Radar);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A"], [Series(0, "S1", 5)], SquarePlot));
        layout.Series[0].Points.Should().HaveCount(1);
    }

    private static double Distance(LayoutPoint a, LayoutPoint b) =>
        Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}
