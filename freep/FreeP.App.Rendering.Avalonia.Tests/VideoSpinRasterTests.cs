using Avalonia.Headless;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Avalonia;
using FreeP.Core.Model;
using Free.Shared.Drawing;
using Xunit;

namespace FreeP.App.Rendering.Avalonia.Tests;

public sealed class VideoSpinRasterTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(SlideHeadlessApp).Assembly);

    [Fact]
    public async Task SpinChangesTheRenderedShape()
    {
        await Session.Dispatch(() =>
        {
            var deck = Presentation.CreateEmpty();
            var slide = deck.Slides[0];
            slide.Shapes.Add(new SlideShape
            {
                Id = 7, OffsetXEmu = 100 * 9525, OffsetYEmu = 100 * 9525,
                ExtentCxEmu = 300 * 9525, ExtentCyEmu = 80 * 9525,
                Fill = new ShapeFill.Solid(new ThemeAwareColor(new SrgbColor(0x44, 0x72, 0xC4)))
            });
            slide.Animations.Add(new ShapeAnimation
                { ShapeId = 7, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Spin, EffectSubtype = "halfSpin", DurationMs = 400 });
            var plan = PresentationVideoShapeAnimationPlanner.Plan(slide, 1000, 960, 540, 20);
            Assert.True(plan.CanRender);
            var initial = SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540, plan.SampleAt(0));
            var rotated = SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540, plan.SampleAt(200));
            Assert.False(initial.SequenceEqual(rotated));
            slide.Animations.Add(new ShapeAnimation
            {
                ShapeId = 7, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Zoom,
                Trigger = AnimationTrigger.WithPrevious, DurationMs = 400
            });
            var mixed = PresentationVideoShapeAnimationPlanner.Plan(slide, 1000, 960, 540, 20);
            Assert.True(mixed.CanRender);
            var scaledAndRotated = SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540, mixed.SampleAt(200));
            Assert.False(rotated.SequenceEqual(scaledAndRotated));
            var withoutRotation = mixed.SampleAt(200).Select(s => s with { RotationDegrees = 0 }).ToArray();
            var scaled = SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540, withoutRotation);
            Assert.False(scaled.SequenceEqual(scaledAndRotated));
        }, CancellationToken.None);
    }
}
