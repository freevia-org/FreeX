using FluentAssertions;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class Chart3DViewPlannerTests
{
    [Theory]
    [InlineData(ChartType.ThreeDSurface)]
    public void Supports3DSurfaceWhereViewSettingsAreRendered(ChartType type) =>
        Chart3DViewPlanner.Supports(new ChartModel { Type = type }).Should().BeTrue();

    [Theory]
    [InlineData(ChartType.ThreeDColumn)]
    [InlineData(ChartType.ThreeDBar)]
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
        Chart3DViewPlanner.Read(new ChartModel
        {
            Type = ChartType.ThreeDSurface,
            ThreeDView = new Chart3DViewModel { RotationX = 30, RotationY = 45, HeightPercent = 150, DepthPercent = 200, RightAngleAxes = false, Perspective = 75 },
        }).Should().Be(new Chart3DViewInput(30, 45, 150, 200, false, 75));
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
