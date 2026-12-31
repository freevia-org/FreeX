using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class StockLayoutTests
{
    [Fact]
    public void Volume_outside_date_categories_does_not_extend_the_volume_axis()
    {
        var chart = Chart(ChartType.Stock);
        ChartSeriesData Series(double?[] volumes) => new()
        {
            SeriesIndex = 0, Name = "Stock", Values = [15, 16],
            HighValues = [20, 22], LowValues = [10, 11], VolumeValues = volumes
        };
        string[] dates = ["2026-01-01", "2026-01-02"];
        var expected = ChartLayoutEngine.Layout(Request(chart, dates, [Series([100, 200])]));
        var actual = ChartLayoutEngine.Layout(Request(chart, dates, [Series([100, 200, 100000])]));

        actual.ValueAxis!.Scale.Minimum.Should().Be(expected.ValueAxis!.Scale.Minimum);
        actual.ValueAxis.Scale.Maximum.Should().Be(expected.ValueAxis.Scale.Maximum);
        actual.Series.Single(s => s.IsStockVolumeSeries).Bars.Select(b => b.Value).Should().Equal(100, 200);
    }

    [Fact]
    public void Volume_only_outside_date_categories_does_not_create_a_volume_axis()
    {
        var chart = Chart(ChartType.Stock);
        var series = new ChartSeriesData
        {
            SeriesIndex = 0, Name = "Stock", Values = [15, 16],
            HighValues = [20, 22], LowValues = [10, 11], VolumeValues = [null, null, 100000]
        };
        var layout = ChartLayoutEngine.Layout(Request(chart, ["2026-01-01", "2026-01-02"], [series]));
        layout.Series.Should().NotContain(s => s.IsStockVolumeSeries);
        layout.SecondaryValueAxis.Should().BeNull();
    }

    [Fact]
    public void StockAxesHonorCustomCrossingAndMaximumPlacement()
    {
        var chart = Chart(ChartType.Stock, c =>
        {
            c.XAxisCrosses = ChartAxisCrosses.Custom;
            c.XAxisCrossesAt = 15;
            c.YAxisCrosses = ChartAxisCrosses.Maximum;
        });
        var series = StockSeries(0, high: [20, 22], low: [10, 11], close: [15, 16]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"], [series]));
        layout.CategoryAxis!.LinePosition.Should().BeApproximately(layout.ValueAxis!.Scale.Transform(15), 0.00001);
        layout.ValueAxis.Side.Should().Be(AxisSide.Right);
    }

    [Fact]
    public void High_low_close_produces_one_element_per_category_without_open()
    {
        var chart = Chart(ChartType.Stock, c => c.StockSubtype = StockChartSubtype.HighLowClose);
        var series = StockSeries(0, high: [12, 14], low: [8, 9], close: [10, 13]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["D1", "D2"], [series]));

        var s = layout.Series.Should().ContainSingle().Subject;
        s.Kind.Should().Be(SeriesGeometryKind.StockBars);
        s.StockElements.Should().HaveCount(2);
        s.StockElements.Should().OnlyContain(e => !e.HasOpen);
    }

    [Fact]
    public void Open_high_low_close_marks_elements_as_having_open()
    {
        var chart = Chart(ChartType.Stock, c => c.StockSubtype = StockChartSubtype.OpenHighLowClose);
        var series = StockSeries(0, high: [12], low: [8], close: [11], open: [9]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["D1"], [series]));

        var e = layout.Series[0].StockElements.Should().ContainSingle().Subject;
        e.HasOpen.Should().BeTrue();
        e.OpenValue.Should().Be(9);
        e.CloseValue.Should().Be(11);
        e.IsUp.Should().BeTrue(); // close above open
    }

    [Fact]
    public void Incomplete_stock_points_do_not_extend_the_price_axis()
    {
        var chart = Chart(ChartType.Stock);
        var baseline = StockSeries(0, high: [20, 22], low: [10, 11], close: [15, 16], open: [12, 14]);
        var incomplete = StockSeries(0, high: [20, 22, 1000, null], low: [10, 11, null, -1000],
            close: [15, 16, 500, 300], open: [12, 14, -900, 900]);
        var expected = ChartLayoutEngine.Layout(Request(chart, ["A", "B"], [baseline]));
        var actual = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C", "D"], [incomplete]));

        actual.ValueAxis!.Scale.Minimum.Should().Be(expected.ValueAxis!.Scale.Minimum);
        actual.ValueAxis.Scale.Maximum.Should().Be(expected.ValueAxis.Scale.Maximum);
        actual.Series[0].StockElements.Select(e => e.PointIndex).Should().Equal(0, 1);
    }

    [Fact]
    public void Nonfinite_stock_values_are_not_rendered_and_invalid_open_uses_close()
    {
        var chart = Chart(ChartType.Stock);
        var series = StockSeries(0, high: [20, double.PositiveInfinity, 22], low: [10, 11, 12],
            close: [15, 16, double.NaN], open: [double.NaN, 14, 14]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"], [series]));
        var element = layout.Series[0].StockElements.Should().ContainSingle().Subject;
        element.HasOpen.Should().BeFalse();
        element.OpenValue.Should().Be(15);
        double.IsFinite(layout.ValueAxis!.Scale.Minimum).Should().BeTrue();
        double.IsFinite(layout.ValueAxis.Scale.Maximum).Should().BeTrue();
    }

    [Fact]
    public void High_is_above_low_on_screen()
    {
        var chart = Chart(ChartType.Stock);
        var series = StockSeries(0, high: [20], low: [10], close: [15]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["D1"], [series]));

        var e = layout.Series[0].StockElements[0];
        // y grows downward on screen, so the high value has the smaller Y.
        e.HighY.Should().BeLessThan(e.LowY);
        e.HighValue.Should().Be(20);
        e.LowValue.Should().Be(10);
    }

    [Fact]
    public void Close_between_high_and_low_lands_inside_the_vertical_line()
    {
        var chart = Chart(ChartType.Stock);
        var series = StockSeries(0, high: [20], low: [10], close: [12]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["D1"], [series]));

        var e = layout.Series[0].StockElements[0];
        e.CloseY.Should().BeInRange(Math.Min(e.HighY, e.LowY), Math.Max(e.HighY, e.LowY));
    }

    [Fact]
    public void Down_bar_is_flagged_when_close_below_open()
    {
        var chart = Chart(ChartType.Stock);
        var series = StockSeries(0, high: [20], low: [10], close: [11], open: [18]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["D1"], [series]));

        layout.Series[0].StockElements[0].IsUp.Should().BeFalse();
    }

    [Fact]
    public void Elements_share_distinct_x_positions_per_category()
    {
        var chart = Chart(ChartType.Stock);
        var series = StockSeries(0, high: [20, 22, 24], low: [10, 11, 12], close: [15, 16, 17]);
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"], [series]));

        var xs = layout.Series[0].StockElements.Select(e => e.X).ToArray();
        xs.Should().OnlyHaveUniqueItems();
        xs[0].Should().BeLessThan(xs[1]);
        xs[1].Should().BeLessThan(xs[2]);
    }

    [Fact]
    public void Missing_high_or_low_yields_no_elements()
    {
        var chart = Chart(ChartType.Stock);
        var series = new ChartSeriesData
        {
            SeriesIndex = 0,
            Name = "Stock",
            Values = [10d],
            // No HighValues/LowValues supplied.
        };
        var layout = ChartLayoutEngine.Layout(Request(chart, ["D1"], [series]));
        layout.Series[0].StockElements.Should().BeEmpty();
    }
}
