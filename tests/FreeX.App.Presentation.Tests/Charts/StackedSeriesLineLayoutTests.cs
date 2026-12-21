using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class StackedSeriesLineLayoutTests
{
    [Theory]
    [InlineData(ChartType.StackedColumn, false, false)]
    [InlineData(ChartType.StackedColumn, false, true)]
    [InlineData(ChartType.PercentStackedColumn, false, false)]
    [InlineData(ChartType.StackedBar, true, false)]
    [InlineData(ChartType.StackedBar, true, true)]
    [InlineData(ChartType.PercentStackedBar, true, false)]
    public void LinesFollowOuterStackEdgesInBothOrientations(ChartType type, bool horizontal, bool reversed)
    {
        var chart = Chart(type, c =>
        {
            c.ShowSeriesLines = true;
            c.XAxisReverseOrder = horizontal && reversed;
            c.YAxisReverseOrder = !horizontal && reversed;
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B", "C"],
            [Series(0, "First", 10, -5, 20), Series(1, "Second", 3, -2, 4)]));

        layout.Series.Select(s => s.SeriesIndex).Should().BeEquivalentTo(new[] { 0, 1 });
        layout.StackedSeriesLines.Should().HaveCount(4);
        var lineIndex = 0;
        foreach (var series in layout.Series)
        {
            for (var i = 0; i < series.Bars.Count - 1; i++)
            {
                var line = layout.StackedSeriesLines[lineIndex++];
                var first = series.Bars[i];
                var second = series.Bars[i + 1];
                var firstEdgeIsHigh = horizontal ? (first.Value >= 0) != reversed : (first.Value < 0) != reversed;
                var secondEdgeIsHigh = horizontal ? (second.Value >= 0) != reversed : (second.Value < 0) != reversed;
                var firstCoordinate = horizontal
                    ? firstEdgeIsHigh ? first.Rect.Right : first.Rect.Left
                    : firstEdgeIsHigh ? first.Rect.Bottom : first.Rect.Top;
                var secondCoordinate = horizontal
                    ? secondEdgeIsHigh ? second.Rect.Right : second.Rect.Left
                    : secondEdgeIsHigh ? second.Rect.Bottom : second.Rect.Top;
                (horizontal ? line.From.X : line.From.Y).Should().BeApproximately(firstCoordinate, 1e-6);
                (horizontal ? line.To.X : line.To.Y).Should().BeApproximately(secondCoordinate, 1e-6);
                (horizontal ? line.From.Y : line.From.X).Should().BeApproximately(horizontal ? first.Rect.Center.Y : first.Rect.Center.X, 1e-6);
                (horizontal ? line.To.Y : line.To.X).Should().BeApproximately(horizontal ? second.Rect.Center.Y : second.Rect.Center.X, 1e-6);
            }
        }
    }

    [Fact]
    public void MissingValuesAreBridgedLikeWindowsAndDisabledOrUnstackedChartsHaveNoLines()
    {
        var chart = Chart(ChartType.StackedColumn, c => c.ShowSeriesLines = true);
        var request = Request(chart, ["A", "B", "C", "D"],
            [Series(0, "First", 1, null, 3, 4), Series(1, "Second", 2, 2, 2, 2)]);
        var layout = ChartLayoutEngine.Layout(request);
        // Windows connects available rectangles across the omitted category.
        layout.StackedSeriesLines.Should().HaveCount(5);
        layout.StackedSeriesLines[0].From.X.Should().BeApproximately(layout.Series[0].Bars[0].Rect.Center.X, 1e-6);
        layout.StackedSeriesLines[0].To.X.Should().BeApproximately(layout.Series[0].Bars[1].Rect.Center.X, 1e-6);
        chart.ShowSeriesLines = false;
        ChartLayoutEngine.Layout(request).StackedSeriesLines.Should().BeEmpty();
        chart.ShowSeriesLines = true;
        chart.Type = ChartType.Column;
        ChartLayoutEngine.Layout(request).StackedSeriesLines.Should().BeEmpty();
    }
}
