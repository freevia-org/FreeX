using FluentAssertions;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class MorphTextGeometryTests
{
    [Fact]
    public void MeasureReleasesNativeResourcesOnlyOnce()
    {
        int releases = 0;
        var measure = new MorphTextMeasure((_, _, _) => null, () => releases++);
        measure.Dispose();
        measure.Dispose();
        releases.Should().Be(1);
    }

    [Fact]
    public void RendererUsesMeasuredBoundsAndFallsBackWhenAnyRangeIsUnavailable()
    {
        const long unit = DrawingMlCoordinateUnits.EmuPerPixel;
        var source = new Slide();
        var target = new Slide();
        source.Shapes.Add(new SlideShape { Id = 1, Text = "Wide narrow", ExtentCxEmu = 100 * unit, ExtentCyEmu = 60 * unit });
        target.Shapes.Add(new SlideShape { Id = 1, Text = "Wide narrow", ExtentCxEmu = 100 * unit, ExtentCyEmu = 60 * unit });
        var transition = new SlideTransition { Kind = TransitionKind.Morph, MorphOption = "byWord" };
        var plan = SlideShowMorphPlanner.BuildRendererPlan(transition, source, target, 100, 60, 100, 60,
            (_, start, _) => start == 0 ? new LayoutRect(12, 4, 38, 15) : new LayoutRect(8, 24, 29, 15));
        plan.Overlays.Where(o => o.Kind == SlideShowMorphOverlayKind.TextToken)
            .Select(o => o.TargetBounds).Should().Equal(new SlideShowMorphRect(12, 4, 38, 15), new SlideShowMorphRect(8, 24, 29, 15));
        var fallback = SlideShowMorphPlanner.BuildRendererPlan(transition, source, target, 100, 60, 100, 60,
            (_, start, _) => start == 0 ? new LayoutRect(12, 4, 38, 15) : null);
        fallback.Overlays.Should().ContainSingle().Which.Kind.Should().Be(SlideShowMorphOverlayKind.Shape);
    }
}
