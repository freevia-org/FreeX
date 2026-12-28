using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartLegendTextStyleTests
{
    [Fact]
    public void FontFamily_ResolvesThemeAndEntryOverrides()
    {
        var theme = WorkbookTheme.Office.WithFonts("Major Face", "Minor Face");
        var chart = new ChartModel { LegendFontFamily = "+mn-lt" };
        ChartLegendTextStyle.FontFamily(chart, null, theme).Should().Be("Minor Face");
        ChartLegendTextStyle.FontFamily(chart, new ChartLegendEntryModel(0, null, TextFontFamily: "+mj-lt"), theme)
            .Should().Be("Major Face");
        ChartLegendTextStyle.FontFamily(chart, new ChartLegendEntryModel(0, null, TextFontFamily: "Courier New"), theme)
            .Should().Be("Courier New");
        chart.LegendFontFamily = null;
        ChartLegendTextStyle.FontFamily(chart, null, theme).Should().BeNull();
    }

    [Fact]
    public void FitLabel_PreservesAnExactFitDespiteCoordinateRounding()
    {
        var measurer = new FakeTextMeasurer();
        var width = measurer.Measure("Value", null, 12, false, false).Width;

        ChartLegendTextStyle.FitLabel("Value", width - 1e-12, measurer, null, 12, false, false)
            .Should().Be("Value");
        ChartLegendTextStyle.FitLabel("Value", width - 10, measurer, null, 12, false, false)
            .Should().EndWith("…");
    }
}
