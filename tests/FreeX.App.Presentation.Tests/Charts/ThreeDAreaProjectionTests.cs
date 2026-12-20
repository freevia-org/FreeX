using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ThreeDAreaProjectionTests
{
    [Fact]
    public void Layout_ExtrudesOnlyThreeDAreaAndSplitsFacesAtGaps()
    {
        var series = Series(0, "Values", 1, 3, null, 2, 4);
        var categories = new[] { "A", "B", "C", "D", "E" };
        var layout = ChartLayoutEngine.Layout(Request(Chart(ChartType.ThreeDArea), categories, [series])).Series[0];
        var faces = ThreeDAreaProjection.Faces(layout).ToArray();
        faces.Should().HaveCount(4);
        faces.Count(face => face.EndFace).Should().Be(2);
        faces.Should().OnlyContain(face => face.Points.Count == 4 && face.Points.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y)));

        var flat = ChartLayoutEngine.Layout(Request(Chart(ChartType.Area), categories, [series])).Series[0];
        ThreeDAreaProjection.Faces(flat).Should().BeEmpty();
    }
    [Fact]
    public void Layout_UsesAuthoredViewForDepth()
    {
        var chart = Chart(ChartType.ThreeDArea, c => c.ThreeDView = new Chart3DViewModel
        {
            RotationX = -15, RotationY = 340, DepthPercent = 200
        });
        var series = Series(0, "Values", 1, 3, 2);
        var categories = new[] { "A", "B", "C" };
        var normal = ChartLayoutEngine.Layout(Request(Chart(ChartType.ThreeDArea), categories, [series])).Series[0].AreaDepthOffset;
        var rotated = ChartLayoutEngine.Layout(Request(chart, categories, [series])).Series[0];
        rotated.AreaDepthOffset.X.Should().BeApproximately(-2 * normal.X, 1e-8);
        rotated.AreaDepthOffset.Y.Should().BeApproximately(-2 * normal.Y, 1e-8);
        ThreeDAreaProjection.Faces(rotated).Should().NotBeEmpty();
    }
}
