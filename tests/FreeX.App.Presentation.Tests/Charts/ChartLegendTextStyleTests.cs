using FluentAssertions;
using FreeX.App.Presentation.Charts;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartLegendTextStyleTests
{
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
