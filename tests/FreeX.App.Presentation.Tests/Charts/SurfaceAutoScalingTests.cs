using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class SurfaceAutoScalingTests
{
    [Theory]
    [InlineData(200, 100, 50)]
    [InlineData(100, 200, 200)]
    public void ThreeDSurface_OmittedHeightPercentUsesPlotAreaAspectRatio(
        double plotWidth,
        double plotHeight,
        int equivalentHeightPercent)
    {
        var automatic = Build(plotWidth, plotHeight, heightPercent: null);
        var explicitEquivalent = Build(plotWidth, plotHeight, equivalentHeightPercent);

        Points(automatic).Should().Equal(Points(explicitEquivalent));
    }

    [Fact]
    public void ThreeDSurface_ExplicitHeightPercentRemainsIndependentOfPlotAreaAspectRatio()
    {
        var widePlot = Build(200, 100, 100);
        var tallPlot = Build(100, 200, 100);

        Points(widePlot).Should().NotEqual(Points(tallPlot));
    }

    private static SurfaceGeometry Build(double width, double height, int? heightPercent)
    {
        var chart = new ChartModel
        {
            Type = ChartType.ThreeDSurface,
            ThreeDView = new Chart3DViewModel
            {
                RotationX = 25,
                RotationY = 35,
                DepthPercent = 100,
                HeightPercent = heightPercent,
                RightAngleAxes = true,
            },
            YAxisMinimum = 0,
            YAxisMaximum = 100,
            YAxisMajorUnit = 20,
        };
        var series = new[]
        {
            new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = new double?[] { 10, 70, 30 } },
            new ChartSeriesData { SeriesIndex = 1, Name = "South", Values = new double?[] { 80, 20, 60 } },
        };

        return SurfaceChartPlanner.Build(chart, series, ["A", "B", "C"], new LayoutRect(0, 0, width, height), new FakeTextMeasurer());
    }

    private static LayoutPoint[] Points(SurfaceGeometry geometry) =>
        geometry.Primitives.SelectMany(primitive => primitive.Points).ToArray();
}
