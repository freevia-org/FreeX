using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class DrawingLineDashPlannerTests
{
    [Theory]
    [InlineData("dash", new double[] { 4, 3 })]
    [InlineData("sysDash", new double[] { 4, 3 })]
    [InlineData("dot", new double[] { 1, 2 })]
    [InlineData("sysDot", new double[] { 1, 2 })]
    [InlineData("dashDot", new double[] { 4, 2, 1, 2 })]
    [InlineData("sysDashDot", new double[] { 4, 2, 1, 2 })]
    [InlineData("sysDashDotDot", new double[] { 4, 2, 1, 2, 1, 2 })]
    [InlineData("lgDash", new double[] { 8, 3 })]
    [InlineData("lgDashDot", new double[] { 8, 2, 1, 2 })]
    [InlineData(" lgDashDotDot ", new double[] { 8, 2, 1, 2, 1, 2 })]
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
