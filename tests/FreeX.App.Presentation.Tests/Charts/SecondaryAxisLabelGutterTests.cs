using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class SecondaryAxisLabelGutterTests
{
    [Fact]
    public void ExplicitFirstSeriesUsesSecondaryScaleEvenWhenItIsTheOnlySeries()
    {
        var chart = Chart(ChartType.Column, c =>
        {
            c.ShowSecondaryAxis = true;
            c.SecondaryAxisSeriesIndexes = [0];
        });
        var layout = ChartLayoutEngine.Layout(Request(chart, ["A", "B"],
            [Series(0, "Only", 100, 200)]));
        layout.SecondaryValueAxis.Should().NotBeNull();
        layout.Series.Single().UsesSecondaryAxis.Should().BeTrue();
    }

    [Fact]
    public void LargeSecondaryLabelsReserveTheirOwnWidth()
    {
        static ChartLayout Layout(double secondaryFontSize)
        {
            var chart = Chart(ChartType.Column, c =>
            {
                c.ShowSecondaryAxis = true;
                c.SecondaryAxisSeriesIndexes = [1];
                c.YAxisLabelFontSize = 10;
                c.SecondaryAxisLabelFontSize = secondaryFontSize;
            });
            return ChartLayoutEngine.Layout(Request(chart, ["A", "B"],
                [Series(0, "Primary", 10, 20), Series(1, "Secondary", 100, 200)],
                new PlotRect(30, 20, 350, 240)).WithChartSize(400, 300));
        }

        var small = Layout(10);
        var large = Layout(32);
        large.SecondaryValueAxis!.Side.Should().Be(AxisSide.Right);
        large.PlotArea.Right.Should().BeLessThan(small.PlotArea.Right - 10);
        large.PlotArea.Left.Should().BeApproximately(small.PlotArea.Left, 0.001);
    }
}
