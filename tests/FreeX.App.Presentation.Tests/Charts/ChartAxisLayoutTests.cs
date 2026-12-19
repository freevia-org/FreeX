using FluentAssertions;

using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartAxisLayoutTests
{
    [Fact]
    public void ValueAxis_MinorTickStyleProducesMinorTicksWithoutMinorGridlines()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            ShowLegend = false,
            YAxisMinimum = 0,
            YAxisMaximum = 20,
            YAxisMajorUnit = 10,
            YAxisMinorUnit = 5,
            YAxisMinorTickStyle = ChartAxisTickStyle.Inside,
            ShowYAxisMinorGridlines = false,
        };

        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart,
            Categories = ["A", "B"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [5, 15] }],
            PlotArea = new PlotRect(0, 0, 400, 300),
            TextMeasurer = new FixedTextMeasurer(),
        });

        layout.ValueAxis!.MinorTicks.Should().NotBeNullOrEmpty();
    }

    [Theory]
    [InlineData(0, 20, 5)]
    [InlineData(0, 20, 1e-12)]
    [InlineData(100000000000000000000d, 100000000000001000000d, 1e-8)]
    [InlineData(0, 20, double.Epsilon)]
    public void ValueAxis_MinorTicksRemainBoundedForExtremeIntervals(double minimum, double maximum, double interval)
    {
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            ShowLegend = false,
            YAxisMinimum = minimum,
            YAxisMaximum = maximum,
            YAxisMajorUnit = maximum - minimum,
            YAxisMinorUnit = interval,
            ShowYAxisMinorGridlines = true,
        };
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart,
            Categories = ["A", "B"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [minimum, maximum] }],
            PlotArea = new PlotRect(0, 0, 400, 300),
            TextMeasurer = new FixedTextMeasurer(),
        });

        var ticks = layout.ValueAxis!.MinorTicks!;
        ticks.Count.Should().BeLessThanOrEqualTo(2000);
        ticks.Should().OnlyContain(t => double.IsFinite(t.Value) && double.IsFinite(t.Position));
        if (interval == 5)
            ticks.Select(t => t.Value).Should().Equal(0, 5, 10, 15, 20);
    }

    private sealed class FixedTextMeasurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontName, double fontSize, bool bold, bool italic)
            => new((text?.Length ?? 1) * fontSize * 0.6, fontSize + 4);
    }
}
