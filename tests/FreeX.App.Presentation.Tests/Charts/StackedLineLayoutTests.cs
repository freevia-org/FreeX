using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

/// <summary>
/// Excel's Stacked Line and 100% Stacked Line subtypes (<see cref="ChartType.Line"/> with a
/// <see cref="ChartModel.LineGrouping"/>) plot each series at the running total of the series before it.
/// </summary>
public sealed class StackedLineLayoutTests
{
    private static ChartLayoutRequest TwoSeriesRequest(ChartLineGrouping grouping, Action<ChartModel>? configure = null) =>
        Request(
            Chart(ChartType.Line, chart =>
            {
                chart.LineGrouping = grouping;
                configure?.Invoke(chart);
            }),
            ["Q1", "Q2", "Q3"],
            [Series(0, "North", 10, 20, 30), Series(1, "South", 5, 15, 10)]);

    [Fact]
    public void StandardLine_plots_each_series_at_its_own_values()
    {
        var layout = ChartLayoutEngine.Layout(TwoSeriesRequest(ChartLineGrouping.Standard));

        layout.Series[0].Points.Select(p => p.DataY).Should().Equal(10, 20, 30);
        layout.Series[1].Points.Select(p => p.DataY).Should().Equal(5, 15, 10);
    }

    [Fact]
    public void StackedLine_plots_each_series_on_the_running_total_below()
    {
        var layout = ChartLayoutEngine.Layout(TwoSeriesRequest(ChartLineGrouping.Stacked));

        layout.Series.Should().HaveCount(2);
        layout.Series.Should().OnlyContain(series => series.Kind == SeriesGeometryKind.Line);
        layout.Series[0].Points.Select(p => p.DataY).Should().Equal(10, 20, 30);
        layout.Series[1].Points.Select(p => p.DataY).Should().Equal(15, 35, 40);

        // The value axis reaches the top of the stack, not just the largest single value.
        layout.ValueAxis!.Scale.Maximum.Should().BeGreaterThanOrEqualTo(40);
        for (var i = 0; i < 3; i++)
            layout.Series[1].Points[i].Position.Y.Should().BeLessThan(layout.Series[0].Points[i].Position.Y);
    }

    [Fact]
    public void PercentStackedLine_normalizes_every_category_to_100_percent()
    {
        var layout = ChartLayoutEngine.Layout(TwoSeriesRequest(ChartLineGrouping.PercentStacked));

        layout.Series[0].Points[0].DataY.Should().BeApproximately(100.0 * 10 / 15, 0.01);
        layout.Series[0].Points[1].DataY.Should().BeApproximately(100.0 * 20 / 35, 0.01);
        layout.Series[1].Points.Select(p => p.DataY).Should().AllSatisfy(y => y.Should().BeApproximately(100, 0.01));
        layout.ValueAxis!.Scale.Minimum.Should().Be(0);
        layout.ValueAxis.Scale.Maximum.Should().Be(100);
    }

    [Fact]
    public void PercentStackedLine_labels_show_each_series_share_and_raw_value()
    {
        var request = Request(
            Chart(ChartType.Line, chart =>
            {
                chart.LineGrouping = ChartLineGrouping.PercentStacked;
                chart.ShowDataLabels = true;
                chart.ShowDataLabelValue = true;
                chart.ShowDataLabelPercentage = true;
                chart.DataLabelSeparator = ChartDataLabelSeparator.Custom;
                chart.DataLabelSeparatorText = " | ";
            }),
            ["A", "B"],
            [Series(0, "Lower", 10, 20), Series(1, "Upper", 30, 20)]);

        var layout = ChartLayoutEngine.Layout(request);
        layout.DataLabels.Single(label => label.SeriesIndex == 0 && label.PointIndex == 0).Text.Should().Be("10 | 25%");
        layout.DataLabels.Single(label => label.SeriesIndex == 1 && label.PointIndex == 0).Text.Should().Be("30 | 75%");
        layout.DataLabels.Single(label => label.SeriesIndex == 1 && label.PointIndex == 1).Text.Should().Be("20 | 50%");
        layout.DataLabels.Single(label => label.SeriesIndex == 1 && label.PointIndex == 0).Anchor
            .Should().Be(layout.Series[1].Points[0].Position);
    }

    [Fact]
    public void StackedLine_data_labels_show_each_series_own_value_at_the_stacked_point()
    {
        var layout = ChartLayoutEngine.Layout(TwoSeriesRequest(ChartLineGrouping.Stacked, chart =>
        {
            chart.ShowDataLabels = true;
            chart.ShowDataLabelValue = true;
        }));

        var south = layout.DataLabels.Where(label => label.SeriesIndex == 1).OrderBy(label => label.PointIndex).ToList();
        south.Select(label => label.Text).Should().Equal("5", "15", "10");
        south[1].Anchor.Y.Should().BeApproximately(layout.Series[1].Points[1].Position.Y, 1e-6);
    }

    [Fact]
    public void StackedLine_blank_point_leaves_a_gap_and_adds_nothing_to_the_stack()
    {
        var request = Request(
            Chart(ChartType.Line, chart => chart.LineGrouping = ChartLineGrouping.Stacked),
            ["Q1", "Q2"],
            [Series(0, "North", 10, null), Series(1, "South", 5, 15)]);

        var layout = ChartLayoutEngine.Layout(request);

        double.IsNaN(layout.Series[0].Points[1].DataY).Should().BeTrue();
        layout.Series[1].Points.Select(p => p.DataY).Should().Equal(15, 15);
    }

    [Fact]
    public void Only_a_2D_line_with_a_non_standard_grouping_is_a_stacked_line()
    {
        ChartTypeSupport.IsStackedLine(Chart(ChartType.Line, c => c.LineGrouping = ChartLineGrouping.Stacked)).Should().BeTrue();
        ChartTypeSupport.IsPercentStackedLine(Chart(ChartType.Line, c => c.LineGrouping = ChartLineGrouping.PercentStacked)).Should().BeTrue();
        ChartTypeSupport.IsStackedLine(Chart(ChartType.Line)).Should().BeFalse();
        // Excel's 3-D Line has no stacked subtype.
        ChartTypeSupport.IsStackedLine(Chart(ChartType.ThreeDLine, c => c.LineGrouping = ChartLineGrouping.Stacked)).Should().BeFalse();
    }

    [Fact]
    public void StackedLine_negative_value_pulls_the_line_below_the_series_underneath()
    {
        // Excel stacks lines as one running total: North 10, South -4 plots South at 6, not at -4.
        var request = Request(
            Chart(ChartType.Line, chart => chart.LineGrouping = ChartLineGrouping.Stacked),
            ["Q1", "Q2"],
            [Series(0, "North", 10, 20), Series(1, "South", -4, 5), Series(2, "West", 3, -30)]);

        var layout = ChartLayoutEngine.Layout(request);

        layout.Series[1].Points.Select(p => p.DataY).Should().Equal(6, 25);
        layout.Series[2].Points.Select(p => p.DataY).Should().Equal(9, -5);
        layout.ValueAxis!.Scale.Minimum.Should().BeLessThanOrEqualTo(-5);
        layout.ValueAxis.Scale.Maximum.Should().BeGreaterThanOrEqualTo(25);
    }

    [Fact]
    public void PercentStackedLine_with_a_negative_value_uses_the_total_magnitude()
    {
        var request = Request(
            Chart(ChartType.Line, chart => chart.LineGrouping = ChartLineGrouping.PercentStacked),
            ["Q1"],
            [Series(0, "North", 15), Series(1, "South", -5)]);

        var layout = ChartLayoutEngine.Layout(request);

        // Magnitude 20: North 75%, then South -25% brings the running total to 50%.
        layout.Series[0].Points[0].DataY.Should().BeApproximately(75, 1e-9);
        layout.Series[1].Points[0].DataY.Should().BeApproximately(50, 1e-9);
    }
}
