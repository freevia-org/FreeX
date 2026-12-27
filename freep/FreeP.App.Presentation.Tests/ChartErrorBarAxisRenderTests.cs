using FreeP.App.Compositor;

namespace FreeP.App.Compositor.Tests;

public sealed class ChartErrorBarAxisRenderTests
{
    [Theory]
    [InlineData(ChartType.Line, false)]
    [InlineData(ChartType.Line, true)]
    [InlineData(ChartType.BarClustered, false)]
    [InlineData(ChartType.BarClustered, true)]
    public void ValueErrorEndpointsFollowAxisOrientation(ChartType type, bool reversed)
    {
        var chart = new ChartShape { ChartType = type };
        chart.ValueAxis.Min = 0;
        chart.ValueAxis.Max = 20;
        chart.ValueAxis.ReverseOrder = reversed;
        chart.Categories.AddRange(new[] { "A", "B" });
        var series = new ChartSeries { ErrorBars = new ChartErrorBars { Value = 2, BarType = ChartErrorBarType.Plus } };
        series.Values.AddRange(new double?[] { 10, 15 });
        chart.Series.Add(series);

        var bars = ChartRenderPlanner.BuildScenePlan(chart, new ChartPlanRect(0, 0, 480, 320)).ErrorBars;
        bars.Should().HaveCount(2);
        foreach (var bar in bars)
        {
            bar.MinusEnd.Should().BeNull();
            bar.PlusEnd.Should().NotBeNull();
            var plus = bar.PlusEnd!.Value;
            if (type == ChartType.BarClustered)
            {
                plus.Y.Should().Be(bar.Center.Y);
                Math.Sign(plus.X - bar.Center.X).Should().Be(reversed ? -1 : 1);
            }
            else
            {
                plus.X.Should().Be(bar.Center.X);
                Math.Sign(plus.Y - bar.Center.Y).Should().Be(reversed ? 1 : -1);
            }
        }
    }
}
