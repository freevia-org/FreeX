using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class OfPieLayoutTests
{
    private static readonly string[] Categories = ["A", "B", "C", "D", "E", "F"];

    [Fact]
    public void Auto_split_moves_the_last_three_points_to_the_secondary_pie()
    {
        var layout = ChartLayoutEngine.Layout(Request(Chart(ChartType.PieOfPie), Categories, [Series(0, "S", 30, 25, 20, 10, 10, 5)]));

        var slices = layout.Series[0].Slices;
        // Main pie: A, B, C and the aggregate "Other" (point index 6), then the secondary D, E, F.
        slices.Select(s => s.PointIndex).Should().Equal(0, 1, 2, 6, 3, 4, 5);
        var other = slices[3];
        other.Label.Should().Be(OfPieLayoutPlanner.OtherLabel);
        other.Value.Should().Be(25);
        other.Fraction.Should().BeApproximately(0.25, 1e-9);
        // The "Other" slice faces the secondary plot: centred at 3 o'clock.
        other.Arc.MidAngleDegrees.Should().BeApproximately(90, 1e-9);

        slices.Take(4).Sum(s => s.Arc.SweepAngleDegrees).Should().BeApproximately(360, 1e-6);
        slices.Skip(4).Sum(s => s.Arc.SweepAngleDegrees).Should().BeApproximately(360, 1e-6);
    }

    [Fact]
    public void Secondary_pie_sits_right_of_the_main_pie_at_the_second_plot_size()
    {
        var chart = Chart(ChartType.PieOfPie, c => c.OfPieSecondPlotSize = 50);
        var layout = ChartLayoutEngine.Layout(Request(chart, Categories, [Series(0, "S", 30, 25, 20, 10, 10, 5)]));

        var slices = layout.Series[0].Slices;
        var main = slices[0].Arc;
        var secondary = slices[^1].Arc;
        secondary.Center.X.Should().BeGreaterThan(main.Center.X + main.OuterRadius);
        secondary.Center.Y.Should().BeApproximately(main.Center.Y, 1e-9);
        secondary.OuterRadius.Should().BeApproximately(main.OuterRadius * 0.5, 1e-9);
        // Secondary fractions are still shares of the whole series, as Excel's percentage labels show.
        slices[^1].Fraction.Should().BeApproximately(0.05, 1e-9);
    }

    [Fact]
    public void Position_split_uses_the_split_position_and_keeps_one_point_in_the_main_pie()
    {
        var chart = Chart(ChartType.PieOfPie, c =>
        {
            c.OfPieSplitType = ChartOfPieSplitType.Position;
            c.OfPieSplitPosition = 10;
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"], [Series(0, "S", 1, 2, 3)]));

        layout.Series[0].Slices.Select(s => s.PointIndex).Should().Equal(0, 3, 1, 2);
    }

    [Fact]
    public void Value_percent_and_custom_splits_choose_the_secondary_points()
    {
        double?[] values = [50, 4, 30, 2, 14];
        var points = values.Select((v, i) => new OfPiePoint(i, v!.Value, "")).ToList();

        OfPieLayoutPlanner.ResolveSecondaryPoints(Chart(ChartType.PieOfPie, c =>
        {
            c.OfPieSplitType = ChartOfPieSplitType.Value;
            c.OfPieSplitPosition = 5;
        }), points).Should().BeEquivalentTo([1, 3]);

        OfPieLayoutPlanner.ResolveSecondaryPoints(Chart(ChartType.PieOfPie, c =>
        {
            c.OfPieSplitType = ChartOfPieSplitType.Percent;
            c.OfPieSplitPosition = 20;
        }), points).Should().BeEquivalentTo([1, 3, 4]);

        OfPieLayoutPlanner.ResolveSecondaryPoints(Chart(ChartType.PieOfPie, c =>
        {
            c.OfPieSplitType = ChartOfPieSplitType.Custom;
            c.OfPieCustomSplitPoints = [0, 2];
        }), points).Should().BeEquivalentTo([0, 2]);
    }

    [Fact]
    public void Bar_of_pie_stacks_the_secondary_points_in_a_bar_and_draws_series_lines()
    {
        var chart = Chart(ChartType.BarOfPie, c => c.ShowSeriesLines = true);
        var layout = ChartLayoutEngine.Layout(Request(chart, Categories, [Series(0, "S", 30, 25, 20, 10, 10, 5)]));

        var series = layout.Series.Should().ContainSingle().Subject;
        series.Kind.Should().Be(SeriesGeometryKind.PieSlices);
        series.Slices.Select(s => s.PointIndex).Should().Equal(0, 1, 2, 6);

        var bars = series.SecondaryBars;
        bars.Select(b => b.PointIndex).Should().Equal(3, 4, 5);
        var main = series.Slices[0].Arc;
        bars.Sum(b => b.Rect.Height).Should().BeApproximately(2 * main.OuterRadius * 0.75, 1e-6);
        bars[0].Rect.Height.Should().BeApproximately(bars[2].Rect.Height * 2, 1e-6);
        for (var i = 1; i < bars.Count; i++)
            bars[i].Rect.Top.Should().BeApproximately(bars[i - 1].Rect.Bottom, 1e-9);

        series.OfPieSeriesLines.Should().HaveCount(2);
        series.OfPieSeriesLines[0].To.X.Should().BeApproximately(bars[0].Rect.Left, 1e-9);
        series.OfPieSeriesLines[0].To.Y.Should().BeApproximately(bars[0].Rect.Top, 1e-9);
        series.OfPieSeriesLines[1].To.X.Should().BeApproximately(bars[0].Rect.Left, 1e-9);
        series.OfPieSeriesLines[1].To.Y.Should().BeApproximately(bars[^1].Rect.Bottom, 1e-9);
    }

    [Fact]
    public void Series_lines_are_omitted_when_turned_off()
    {
        var layout = ChartLayoutEngine.Layout(Request(Chart(ChartType.PieOfPie), Categories, [Series(0, "S", 30, 25, 20, 10, 10, 5)]));
        layout.Series[0].OfPieSeriesLines.Should().BeEmpty();
    }

    [Fact]
    public void Geometry_fits_inside_the_plot_area()
    {
        foreach (var type in new[] { ChartType.PieOfPie, ChartType.BarOfPie })
        {
            var chart = Chart(type, c => { c.OfPieSecondPlotSize = 200; c.OfPieGapWidth = 500; c.ShowLegend = false; });
            var layout = ChartLayoutEngine.Layout(Request(chart, Categories, [Series(0, "S", 30, 25, 20, 10, 10, 5)]));
            var plot = layout.PlotArea;
            foreach (var slice in layout.Series[0].Slices)
            {
                (slice.Arc.Center.X - slice.Arc.OuterRadius).Should().BeGreaterThanOrEqualTo(plot.Left - 1e-6);
                (slice.Arc.Center.X + slice.Arc.OuterRadius).Should().BeLessThanOrEqualTo(plot.Right + 1e-6);
                (slice.Arc.Center.Y - slice.Arc.OuterRadius).Should().BeGreaterThanOrEqualTo(plot.Top - 1e-6);
                (slice.Arc.Center.Y + slice.Arc.OuterRadius).Should().BeLessThanOrEqualTo(plot.Bottom + 1e-6);
            }

            foreach (var bar in layout.Series[0].SecondaryBars)
            {
                bar.Rect.Right.Should().BeLessThanOrEqualTo(plot.Right + 1e-6);
                bar.Rect.Bottom.Should().BeLessThanOrEqualTo(plot.Bottom + 1e-6);
            }
        }
    }

    [Fact]
    public void Legend_lists_categories_without_the_other_slice()
    {
        var layout = ChartLayoutEngine.Layout(Request(Chart(ChartType.PieOfPie, c => c.ShowLegend = true), Categories, [Series(0, "S", 30, 25, 20, 10, 10, 5)]));
        layout.Legend.Entries.Select(e => e.Label).Should().Equal(Categories);
    }
}
