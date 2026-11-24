using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class Chart3DViewPlannerTests
{
    [Theory]
    [InlineData(ChartType.ThreeDColumn)]
    [InlineData(ChartType.ThreeDBar)]
    [InlineData(ChartType.ThreeDSurface)]
    public void SupportsViewSettingsWhereRenderersConsumeThem(ChartType type) =>
        Chart3DViewPlanner.Supports(new ChartModel { Type = type }).Should().BeTrue();

    [Theory]
    [InlineData(ChartType.ThreeDArea)]
    [InlineData(ChartType.ThreeDLine)]
    [InlineData(ChartType.ThreeDPie)]
    public void DoesNotOfferViewSettingsFor3DTypesThatDoNotConsumeThem(ChartType type) =>
        Chart3DViewPlanner.Supports(new ChartModel { Type = type }).Should().BeFalse();

    [Fact]
    public void Read_UsesChartTypeDefaultsAndPreservesSavedViewValues()
    {
        Chart3DViewPlanner.Read(new ChartModel { Type = ChartType.ThreeDSurface })
            .Should().Be(new Chart3DViewInput(15, 20, 100, 100, false, 0));
        Chart3DViewPlanner.Read(new ChartModel { Type = ChartType.ThreeDColumn })
            .Should().Be(new Chart3DViewInput(15, 20, 100, 100, true, 0));
        Chart3DViewPlanner.Read(new ChartModel
        {
            Type = ChartType.ThreeDSurface,
            ThreeDView = new Chart3DViewModel { RotationX = 30, RotationY = 45, HeightPercent = 150, DepthPercent = 200, RightAngleAxes = false, Perspective = 75 },
        }).Should().Be(new Chart3DViewInput(30, 45, 150, 200, false, 75));
    }

    [Fact]
    public void ThreeDRectangularProjection_UsesExcelViewDefaultsAndAppliesRotationDepthAndPerspective()
    {
        ThreeDRectangularChartProjectionPlanner.Build(null)
            .Should().Be(new ThreeDRectangularDepth(1, 1));

        ThreeDRectangularChartProjectionPlanner.Build(new Chart3DViewModel
            { RotationX = 15, RotationY = 20, HeightPercent = 100, DepthPercent = 100, RightAngleAxes = true, Perspective = 240 })
            .Should().Be(new ThreeDRectangularDepth(1, 1), "right-angle axes disable perspective in Excel");

        var doubledDepth = ThreeDRectangularChartProjectionPlanner.Build(new Chart3DViewModel
            { RotationX = 15, RotationY = 20, HeightPercent = 100, DepthPercent = 200, RightAngleAxes = true, Perspective = 0 });
        doubledDepth.HorizontalScale.Should().BeApproximately(2, 1e-6);
        doubledDepth.VerticalScale.Should().BeApproximately(2, 1e-6);

        var heightChange = ThreeDRectangularChartProjectionPlanner.Build(new Chart3DViewModel
            { RotationX = 15, RotationY = 20, HeightPercent = 200, DepthPercent = 100, RightAngleAxes = true, Perspective = 0 });
        heightChange.HorizontalScale.Should().BeApproximately(1, 1e-6);
        heightChange.VerticalScale.Should().BeApproximately(2, 1e-6);

        ThreeDRectangularChartProjectionPlanner.Build(new Chart3DViewModel
            { RotationX = 15, RotationY = 0, HeightPercent = 100, DepthPercent = 100, RightAngleAxes = true })
            .HorizontalScale.Should().BeApproximately(0, 1e-6);
        ThreeDRectangularChartProjectionPlanner.Build(new Chart3DViewModel
            { RotationX = 0, RotationY = 20, HeightPercent = 100, DepthPercent = 100, RightAngleAxes = true })
            .VerticalScale.Should().BeApproximately(0, 1e-6);

        var changed = ThreeDRectangularChartProjectionPlanner.Build(new Chart3DViewModel
        {
            RotationX = 30,
            RotationY = 45,
            HeightPercent = 150,
            DepthPercent = 200,
            RightAngleAxes = false,
            Perspective = 120,
        });

        changed.HorizontalScale.Should().NotBeApproximately(1, 1e-6);
        changed.VerticalScale.Should().NotBeApproximately(1, 1e-6);
    }

    [Theory]
    [InlineData("-90", "360", "5", "20", "240")]
    [InlineData("90", "0", "500", "2000", "0")]
    public void TryParse_AcceptsInclusiveExcelRanges(string x, string y, string height, string depth, string perspective)
    {
        Chart3DViewPlanner.TryParse(x, y, height, depth, rightAngleAxes: true, perspective, out var input, out var error)
            .Should().BeTrue();
        error.Should().BeNull();
        input.Should().Be(new Chart3DViewInput(int.Parse(x), int.Parse(y), int.Parse(height), int.Parse(depth), true, int.Parse(perspective)));
    }

    [Theory]
    [InlineData("-91", "20", "100", "100", "0", "Chart3DView_InvalidRotationX")]
    [InlineData("0", "361", "100", "100", "0", "Chart3DView_InvalidRotationY")]
    [InlineData("0", "20", "4", "100", "0", "Chart3DView_InvalidHeight")]
    [InlineData("0", "20", "100", "19", "0", "Chart3DView_InvalidDepth")]
    [InlineData("0", "20", "100", "100", "241", "Chart3DView_InvalidPerspective")]
    public void TryParse_RejectsOutOfRangeValuesWithFieldIssue(
        string x, string y, string height, string depth, string perspective, string expectedError)
    {
        Chart3DViewPlanner.TryParse(x, y, height, depth, false, perspective, out _, out var error)
            .Should().BeFalse();
        error.Should().Be(expectedError);
    }
}
