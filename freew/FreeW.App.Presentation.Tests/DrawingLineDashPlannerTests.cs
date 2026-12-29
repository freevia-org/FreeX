using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class DrawingLineDashPlannerTests
{
    [Theory]
    [InlineData("dash", new double[] { 4, 3 })]
    [InlineData("sysDash", new double[] { 3, 1 })]
    [InlineData("dot", new double[] { 1, 3 })]
    [InlineData("sysDot", new double[] { 1, 1 })]
    [InlineData("dashDot", new double[] { 4, 3, 1, 3 })]
    [InlineData("sysDashDot", new double[] { 3, 1, 1, 1 })]
    [InlineData("sysDashDotDot", new double[] { 3, 1, 1, 1, 1, 1 })]
    [InlineData("lgDash", new double[] { 8, 3 })]
    [InlineData("lgDashDot", new double[] { 8, 3, 1, 3 })]
    [InlineData(" lgDashDotDot ", new double[] { 8, 3, 1, 3, 1, 3 })]
    public void PresetsMapToStrokeRelativeSegments(string preset, double[] expected) =>
        DrawingLineDashPlanner.GetSegments(preset).Should().Equal(expected);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("solid")]
    [InlineData("unknown")]
    public void UnspecifiedOrUnknownPresetsRemainSolid(string? preset) =>
        DrawingLineDashPlanner.GetSegments(preset).Should().BeNull();
}
