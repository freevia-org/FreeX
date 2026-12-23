using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class ChartParetoValueAxisTests
{
    [Theory]
    [InlineData(null, true, "Count (Thousands)")]
    [InlineData("Frequency", true, "Frequency (Thousands)")]
    [InlineData("Frequency", false, "Frequency")]
    public void ValueAxisRetainsFormatting(string? title, bool showUnitLabel, string expectedTitle)
    {
        var chart = new ChartModel
        {
            Type = ChartType.Pareto,
            ShowLegend = false,
            YAxisTitle = title,
            YAxisDisplayUnit = ChartAxisDisplayUnit.Thousands,
            ShowYAxisDisplayUnitLabel = showUnitLabel,
            YAxisLabelAngle = 45,
            YAxisMinimum = 0,
            YAxisMaximum = 20,
            YAxisMajorUnit = 10,
            YAxisMinorUnit = 2,
            ShowYAxisMinorGridlines = true,
        };
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart,
            Categories = ["A", "B", "C"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [5, 3, 2] }],
            PlotArea = new PlotRect(0, 0, 400, 300),
            TextMeasurer = new FixedTextMeasurer(),
        });

        var axis = Assert.IsType<AxisLayout>(layout.ValueAxis);
        Assert.Equal(expectedTitle, axis.Title);
        Assert.Equal(45, axis.LabelAngle);
        Assert.NotNull(axis.MinorTicks);
        Assert.Contains(axis.MinorTicks!, tick => Math.Abs(tick.Value - 2) < 1e-9);
        Assert.Contains(axis.Ticks, tick => tick.Value == 10 && tick.Label == "0.01");
    }

    private sealed class FixedTextMeasurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) =>
            new((text?.Length ?? 0) * fontSize * 0.6, fontSize);
    }
}
