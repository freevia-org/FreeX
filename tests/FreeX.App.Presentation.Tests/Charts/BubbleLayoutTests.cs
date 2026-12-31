using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class BubbleLayoutTests
{
    [Fact]
    public void Bubble_series_produces_one_bubble_per_point()
    {
        var chart = Chart(ChartType.Bubble);
        var series = BubbleSeries(0, "S1", [1, 2, 3], [10, 20, 30], [4, 16, 36]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"], [series]));

        var s = layout.Series.Should().ContainSingle().Subject;
        s.Kind.Should().Be(SeriesGeometryKind.Bubbles);
        s.Bubbles.Should().HaveCount(3);
    }

    [Fact]
    public void Bubble_radius_scales_with_square_root_of_size_for_area_representation()
    {
        var chart = Chart(ChartType.Bubble, c => c.BubbleSizeRepresents = ChartBubbleSizeRepresents.Area);
        // Sizes 9, 36: max is 36. Area mode => radius ∝ sqrt(size/max).
        var series = BubbleSeries(0, "S1", [1, 2], [10, 20], [9, 36]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"], [series]));

        var bubbles = layout.Series[0].Bubbles;
        var rSmall = bubbles[0].Radius;
        var rLarge = bubbles[1].Radius;

        // sqrt(9/36) = 0.5, so the smaller bubble is half the radius of the largest.
        (rSmall / rLarge).Should().BeApproximately(0.5, 1e-9);
        // Largest bubble sits at the max radius (BubbleScale 100%).
        rLarge.Should().BeApproximately(20, 1e-9);
    }

    [Fact]
    public void Bubble_radius_scales_linearly_for_width_representation()
    {
        var chart = Chart(ChartType.Bubble, c => c.BubbleSizeRepresents = ChartBubbleSizeRepresents.Width);
        var series = BubbleSeries(0, "S1", [1, 2], [10, 20], [9, 36]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"], [series]));

        var bubbles = layout.Series[0].Bubbles;
        // Width mode => radius ∝ size/max = 9/36 = 0.25.
        (bubbles[0].Radius / bubbles[1].Radius).Should().BeApproximately(0.25, 1e-9);
    }

    [Fact]
    public void Bubble_scale_percentage_shrinks_radii_proportionally()
    {
        var chart = Chart(ChartType.Bubble, c => c.BubbleScale = 50);
        var series = BubbleSeries(0, "S1", [1], [10], [36]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A"], [series]));

        // Max-size bubble at 50% scale => half the max radius.
        layout.Series[0].Bubbles[0].Radius.Should().BeApproximately(10, 1e-9);
    }

    [Fact]
    public void Negative_bubbles_are_dropped_unless_shown()
    {
        var hidden = Chart(ChartType.Bubble, c => c.ShowNegativeBubbles = false);
        var shown = Chart(ChartType.Bubble, c => c.ShowNegativeBubbles = true);
        var series = BubbleSeries(0, "S1", [1, 2], [10, 20], [4, -16]);

        ChartLayoutEngine.Layout(Request(hidden, ["A", "B"], [series])).Series[0].Bubbles.Should().HaveCount(1);
        ChartLayoutEngine.Layout(Request(shown, ["A", "B"], [series])).Series[0].Bubbles.Should().HaveCount(2);
    }

    [Fact]
    public void Bubble_scale_uses_only_plottable_points_across_series()
    {
        var chart = Chart(ChartType.Bubble, c => c.ShowNegativeBubbles = false);
        var first = BubbleSeries(0, "S1", [1, 2, 3], [10, null, 30], [4, 1000, -900]);
        var second = BubbleSeries(1, "S2", [4, double.NaN], [40, 50], [16, 2000]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"], [first, second]));

        layout.Series[0].Bubbles.Should().ContainSingle();
        layout.Series[0].Bubbles[0].Radius.Should().BeApproximately(10, 1e-9);
        layout.Series[1].Bubbles.Should().ContainSingle();
        layout.Series[1].Bubbles[0].Radius.Should().BeApproximately(20, 1e-9);
    }

    [Fact]
    public void Bubble_scale_includes_default_sizes_and_visible_negative_sizes()
    {
        var chart = Chart(ChartType.Bubble, c => c.ShowNegativeBubbles = true);
        var series = BubbleSeries(0, "S1", [1, 2, 3, 4], [10, 20, 30, 40], [null, -4, double.NaN, double.PositiveInfinity]);
        var bubbles = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C", "D"], [series])).Series[0].Bubbles;

        bubbles.Should().HaveCount(2);
        bubbles[0].Radius.Should().BeApproximately(10, 1e-9);
        bubbles[1].Radius.Should().BeApproximately(20, 1e-9);
    }

    [Fact]
    public void Bubble_scale_defaults_to_one_when_sizes_are_missing()
    {
        var chart = Chart(ChartType.Bubble);
        var series = BubbleSeries(0, "S1", [1, 2], [10, 20], []);
        var bubbles = ChartLayoutEngine.Layout(Request(chart, ["A", "B"], [series])).Series[0].Bubbles;

        bubbles.Should().HaveCount(2);
        bubbles.Should().OnlyContain(b => b.Radius == 20);
    }

    [Fact]
    public void Hidden_bubbles_do_not_extend_axes_or_contribute_to_adornments()
    {
        var chart = Chart(ChartType.Bubble, c =>
        {
            c.ShowNegativeBubbles = false;
            c.ShowLinearTrendline = true;
            c.TrendlineType = ChartTrendlineType.Linear;
            c.ShowErrorBars = true;
            c.ErrorBarKind = ChartErrorBarKind.FixedValue;
            c.ErrorBarValue = 2;
        });
        var baseline = BubbleSeries(0, "S1", [1, 2, 3], [10, 20, 30], [1, 1, 1]);
        var hidden = BubbleSeries(0, "S1", [1, 2, 3, 1000], [10, 20, 30, 2000], [1, 1, 1, -100]);
        var expected = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"], [baseline]));
        var actual = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C", "D"], [hidden]));

        actual.CategoryAxis!.Scale.Minimum.Should().Be(expected.CategoryAxis!.Scale.Minimum);
        actual.CategoryAxis.Scale.Maximum.Should().Be(expected.CategoryAxis.Scale.Maximum);
        actual.ValueAxis!.Scale.Minimum.Should().Be(expected.ValueAxis!.Scale.Minimum);
        actual.ValueAxis.Scale.Maximum.Should().Be(expected.ValueAxis.Scale.Maximum);
        actual.Series[0].Trendline!.Points.Should().Equal(expected.Series[0].Trendline!.Points);
        actual.Series[0].ErrorBars!.Whiskers.Select(w => w.PointIndex).Should().Equal(0, 1, 2);
    }

    [Fact]
    public void Bubble_center_maps_through_value_axes()
    {
        var chart = Chart(ChartType.Bubble);
        var series = BubbleSeries(0, "S1", [0, 10], [0, 100], [1, 1]);
        var plot = new PlotRect(0, 0, 200, 100);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"], [series], plot));

        var bubbles = layout.Series[0].Bubbles;
        // x grows left→right; the larger x sits further right than the smaller x.
        bubbles[1].Center.X.Should().BeGreaterThan(bubbles[0].Center.X);
        // y grows upward on screen (smaller Y), so the larger value is higher on screen.
        bubbles[1].Center.Y.Should().BeLessThan(bubbles[0].Center.Y);
    }
}
