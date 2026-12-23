using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class ChartHistogramValueAxisTests
{
    [Theory]
    [InlineData(true, "Frequency (Thousands)")]
    [InlineData(false, "Frequency")]
    public void ValueAxisRetainsFormatting(bool showUnitLabel, string expectedTitle)
    {
        var chart = new ChartModel
        {
            Type = ChartType.Histogram,
            ShowLegend = false,
            YAxisTitle = "Frequency",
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
            Categories = [],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [1, 2, 3, 4, 5] }],
            PlotArea = new PlotRect(0, 0, 400, 300),
            TextMeasurer = new FixedTextMeasurer(),
        });

        var axis = Assert.IsType<AxisLayout>(layout.ValueAxis);
        Assert.Equal(expectedTitle, axis.Title);
        Assert.Equal(45, axis.LabelAngle);
        Assert.NotNull(axis.MinorTicks);
        Assert.Contains(axis.MinorTicks!, tick => Math.Abs(tick.Value - 2) < 1e-9);
    }

    private sealed class FixedTextMeasurer : ITextMeasurer
    {
        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic) =>
            new((text?.Length ?? 0) * fontSize * 0.6, fontSize);
    }
}
