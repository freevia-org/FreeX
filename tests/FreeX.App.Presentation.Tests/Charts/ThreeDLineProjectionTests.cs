using FluentAssertions;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using static FreeX.App.Presentation.Tests.Charts.ChartLayoutTestData;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ThreeDLineProjectionTests
{
    [Fact]
    public void Ribbons_RespectGapsAndOnlyAppearForThreeDLines()
    {
        var series = Series(0, "Values", 1, 3, null, 2, 4);
        var categories = new[] { "A", "B", "C", "D", "E" };
        var layout = ChartLayoutEngine.Layout(Request(Chart(ChartType.ThreeDLine), categories, [series])).Series[0];
        var ribbons = ThreeDLineProjection.Ribbons(layout).ToArray();
        ribbons.Should().HaveCount(2);
        ribbons.Should().OnlyContain(ribbon => ribbon.Count == 4 && ribbon.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y)));

        var flat = ChartLayoutEngine.Layout(Request(Chart(ChartType.Line), categories, [series])).Series[0];
        ThreeDLineProjection.Ribbons(flat).Should().BeEmpty();
    }
    [Fact]
    public void Layout_UsesAuthoredViewForDepth()
    {
        var chart = Chart(ChartType.ThreeDLine, c => c.ThreeDView = new Chart3DViewModel
        {
            RotationX = -15, RotationY = 340, DepthPercent = 200
        });
        var series = Series(0, "Values", 1, 3, 2);
        var categories = new[] { "A", "B", "C" };
        var normal = ChartLayoutEngine.Layout(Request(Chart(ChartType.ThreeDLine), categories, [series])).Series[0].LineDepthOffset;
        var rotated = ChartLayoutEngine.Layout(Request(chart, categories, [series])).Series[0];
        rotated.LineDepthOffset.X.Should().BeApproximately(-2 * normal.X, 1e-8);
        rotated.LineDepthOffset.Y.Should().BeApproximately(-2 * normal.Y, 1e-8);
        ThreeDLineProjection.Ribbons(rotated).Should().NotBeEmpty();
    }
}
