using FreeP.App.Compositor;
using FreeP.App.Rendering.Avalonia;
using FreeP.Core.Model;
using Free.Shared.Drawing;
using Xunit;

namespace FreeP.App.Avalonia.Tests;

public sealed class VideoScaleVisibilityRasterTests
{
    [Fact]
    public async Task GrowAndFadeBothAffectTheRenderedShape()
    {
        var ran = await HeadlessUiThread.Run(() =>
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
                { ShapeId = 7, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade, DurationMs = 400 });
            slide.Animations.Add(new ShapeAnimation
                { ShapeId = 7, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Grow,
                  Trigger = AnimationTrigger.WithPrevious, DurationMs = 400 });
            var plan = PresentationVideoShapeAnimationPlanner.Plan(slide, 1000, 960, 540, 20);
            Assert.True(plan.CanRender);
            var state = plan.SampleAt(200);
            var combined = SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540, state);
            var noScale = SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540,
                state.Select(s => s with { ScaleX = 1, ScaleY = 1 }).ToArray());
            var noFade = SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540,
                state.Select(s => s with { Opacity = 1 }).ToArray());
            Assert.False(combined.SequenceEqual(noScale));
            Assert.False(combined.SequenceEqual(noFade));
        });
        Assert.True(ran);
    }
}
