using FluentAssertions;
using Free.Shared.Drawing;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Charts;

public sealed class ChartPartialManualLayoutTests
{
    [Fact]
    public void Origin_UsesAutomaticCoordinateForMissingOrInvalidAxis()
    {
        ChartManualLayoutGeometry.TryResolveOrigin(
            new ChartManualLayoutModel { XMode = "edge", X = .25, Y = double.NaN },
            400, 300, new LayoutPoint(80, 40), out var origin).Should().BeTrue();
        origin.Should().Be(new LayoutPoint(100, 40));
        ChartManualLayoutGeometry.TryResolveOrigin(
            new ChartManualLayoutModel { YMode = "factor", Y = .1 },
            400, 300, new LayoutPoint(80, 40), out origin).Should().BeTrue();
        origin.Should().Be(new LayoutPoint(80, 70));
    }

    [Fact]
    public void Rect_ResolvesSizeWithoutExplicitPosition()
    {
        ChartManualLayoutGeometry.TryResolveRect(
            new ChartManualLayoutModel { Width = .5, Height = .4 },
            400, 300, new LayoutRect(20, 30, 200, 150), out var rect).Should().BeTrue();
        rect.Should().Be(new LayoutRect(20, 30, 200, 120));
        ChartManualLayoutGeometry.TryResolveRect(
            new ChartManualLayoutModel { WidthMode = "edge", Width = .75 },
            400, 300, new LayoutRect(20, 30, 200, 150), out rect).Should().BeTrue();
        rect.Should().Be(new LayoutRect(20, 30, 280, 150));
    }
}
