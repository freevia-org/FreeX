using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartErrorBarAnchorTests
{
    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.StackedColumn)]
    [InlineData(ChartType.PercentStackedColumn)]
    [InlineData(ChartType.StackedArea)]
    public void Combo_scatter_error_bars_omit_blank_points_even_when_blanks_display_as_zero(ChartType type)
    {
        var chart = Chart(type, c =>
        {
            c.ComboScatterSeriesIndexes = [1];
            c.BlankDisplayMode = ChartBlankDisplayMode.Zero;
            c.ShowErrorBars = true;
            c.ErrorBarKind = ChartErrorBarKind.FixedValue;
            c.ErrorBarValue = 2;
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"],
            [Series(0, "Stack", 10, 20, 30), Series(1, "Markers", 5, null, 8)]));
        var scatter = layout.Series[1];
        scatter.Points.Select(point => point.PointIndex).Should().Equal(0, 2);
        scatter.ErrorBars!.Whiskers.Select(whisker => whisker.PointIndex).Should().Equal(0, 2);
        foreach (var whisker in scatter.ErrorBars.Whiskers)
            whisker.Center.Should().Be(scatter.Points.Single(point => point.PointIndex == whisker.PointIndex).Position);

        chart.BlankDisplayMode = ChartBlankDisplayMode.Gap;
        var gapLayout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"],
            [Series(0, "Stack", 10, 20, 30), Series(1, "Markers", 5, null, 8)]));
        layout.ValueAxis!.Scale.Minimum.Should().Be(gapLayout.ValueAxis!.Scale.Minimum);
        layout.ValueAxis.Scale.Maximum.Should().Be(gapLayout.ValueAxis.Scale.Maximum);
    }

    [Fact]
    public void Clustered_horizontal_bars_use_each_bars_category_slot()
    {
        var chart = Chart(ChartType.Bar, c =>
        {
            c.ShowErrorBars = true;
            c.ErrorBarKind = ChartErrorBarKind.FixedValue;
            c.ErrorBarValue = 2;
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"],
            [Series(0, "First", 10, 20), Series(1, "Second", 15, 25)]));

        foreach (var series in layout.Series)
        {
            foreach (var whisker in series.ErrorBars!.Whiskers)
            {
                var bar = series.Bars.Single(item => item.PointIndex == whisker.PointIndex);
                whisker.Center.Y.Should().BeApproximately(bar.Rect.Center.Y, 0.00001);
                layout.ValueAxis!.Scale.InverseTransform(whisker.Center.X)
                    .Should().BeApproximately(bar.Value, 0.00001);
            }
        }
        layout.Series[0].ErrorBars!.Whiskers[0].Center.Y
            .Should().NotBe(layout.Series[1].ErrorBars!.Whiskers[0].Center.Y);
    }

    [Theory]
    [InlineData(ChartType.StackedColumn)]
    [InlineData(ChartType.PercentStackedColumn)]
    [InlineData(ChartType.StackedBar)]
    [InlineData(ChartType.PercentStackedBar)]
    [InlineData(ChartType.StackedArea)]
    [InlineData(ChartType.PercentStackedArea)]
    public void Stacked_error_bars_follow_the_cumulative_endpoint(ChartType type)
    {
        var chart = Chart(type, c =>
        {
            c.ShowErrorBars = true;
            c.ErrorBarKind = ChartErrorBarKind.FixedValue;
            c.ErrorBarValue = 2;
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"],
            [Series(0, "First", 10, -10), Series(1, "Second", 15, -15)]));
        var scale = layout.ValueAxis!.Scale;
        var whiskers = layout.Series[1].ErrorBars!.Whiskers;
        var horizontal = type is ChartType.StackedBar or ChartType.PercentStackedBar;
        var percent = type is ChartType.PercentStackedBar or ChartType.PercentStackedColumn or ChartType.PercentStackedArea;
        scale.Minimum.Should().BeLessThanOrEqualTo((percent ? -100 : -25) - 2);
        scale.Maximum.Should().BeGreaterThanOrEqualTo((percent ? 100 : 25) + 2);
        foreach (var whisker in whiskers)
        {
            var coordinate = horizontal ? whisker.Center.X : whisker.Center.Y;
            var expected = (whisker.PointIndex == 0 ? 1 : -1) * (percent ? 100 : 25);
            scale.InverseTransform(coordinate).Should().BeApproximately(expected, 0.00001);
        }
    }

    [Fact]
    public void Stacked_line_error_bars_follow_the_cumulative_point()
    {
        var chart = Chart(ChartType.Line, c =>
        {
            c.LineGrouping = ChartLineGrouping.Stacked;
            c.ShowErrorBars = true;
            c.ErrorBarKind = ChartErrorBarKind.FixedValue;
            c.ErrorBarValue = 2;
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"],
            [Series(0, "First", 10, 20), Series(1, "Second", 15, -5)]));
        foreach (var whisker in layout.Series[1].ErrorBars!.Whiskers)
        {
            var point = layout.Series[1].Points.Single(item => item.PointIndex == whisker.PointIndex);
            whisker.Center.Should().Be(point.Position);
        }
    }
}
