using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartDataTableTitleExtentTests
{
    [Theory]
    [InlineData(false, 0, 22)]
    [InlineData(false, 90, 102)]
    [InlineData(true, 90, 152)]
    public void BottomTitleExtent_UsesAuthoredSizeAndRotation(bool secondary, double degrees, double expected)
    {
        var chart = new ChartModel
        {
            XAxisTitleFontSize = 20, XAxisTitleRotation = degrees * 60000,
            SecondaryAxisTitleFontSize = 30, SecondaryAxisTitleRotation = degrees * 60000
        };
        var axis = new AxisLayout
        {
            Side = AxisSide.Bottom, Title = "ABCDE", Ticks = [],
            Scale = AxisScale.CreateIndexAxis(0, 1, new PlotRect(0, 0, 200, 100), AxisSide.Bottom)
        };
        ChartDataTableLayoutPlanner.MeasureBottomTitleExtent(chart, axis, secondary, new FakeTextMeasurer(1))
            .Should().BeApproximately(expected, 0.001);
    }
}
