using Avalonia.Headless;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Avalonia;
using FreeP.Core.Model;
using Free.Shared.Drawing;
using Xunit;

namespace FreeP.App.Rendering.Avalonia.Tests;

public sealed class VideoMorphRasterTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(SlideHeadlessApp).Assembly);

    [Fact]
    public async Task ResizedRotatedSceneMatchesSourceAndMovesAtMidpoint()
    {
        await Session.Dispatch(() =>
        {
            var deck = Presentation.CreateEmpty();
            var source = deck.Slides[0];
            var target = new Slide { Transition = new SlideTransition { Kind = TransitionKind.Morph } };
            deck.Slides.Add(target);
            var shape = new SlideShape { Id = 7, OffsetXEmu = 100 * 9525, OffsetYEmu = 100 * 9525,
                ExtentCxEmu = 200 * 9525, ExtentCyEmu = 80 * 9525,
                Fill = new ShapeFill.Solid(new ThemeAwareColor(new SrgbColor(0x44, 0x72, 0xC4))) };
            source.Shapes.Clear();
            source.Shapes.Add(shape);
            var moved = SlideCloner.CloneShape(shape);
            moved.OffsetXEmu += 200 * 9525;
            moved.ExtentCxEmu *= 2;
            moved.ExtentCyEmu *= 2;
            moved.RotationDeg = 90;
            target.Shapes.Add(moved);
            var plan = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(target.Transition!, source, target));
            var original = SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540, []);
            var start = SlideRenderer.RenderAnimatedToBytes(deck, 1, 960, 540, plan.Sample(0));
            var middle = SlideRenderer.RenderAnimatedToBytes(deck, 1, 960, 540, plan.Sample(0.5));
            Assert.Equal(original, start);
            Assert.NotEqual(start, middle);

            var entrant = SlideCloner.CloneShape(shape);
            entrant.Id = 9;
            entrant.OffsetYEmu += 250 * 9525;
            target.Shapes.Add(entrant);
            var appearance = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(target.Transition!, source, target));
            var withEntrantStart = SlideRenderer.RenderAnimatedToBytes(deck, 1, 960, 540, appearance.Sample(0));
            var withEntrantMid = SlideRenderer.RenderAnimatedToBytes(deck, 1, 960, 540, appearance.Sample(0.5));
            Assert.Equal(original, withEntrantStart);
            Assert.NotEqual(middle, withEntrantMid);

            target.Shapes.Remove(entrant);
            var departing = SlideCloner.CloneShape(shape);
            departing.Id = 11;
            departing.OffsetYEmu += 250 * 9525;
            source.Shapes.Add(departing);
            var departure = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(target.Transition!, source, target));
            Assert.True(departure.UsesSourceScene);
            var outgoing = SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540, []);
            var departureStart = SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540, departure.Sample(0));
            var departureMid = SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540, departure.Sample(0.5));
            Assert.Equal(outgoing, departureStart);
            Assert.NotEqual(departureStart, departureMid);
            target.Shapes.Add(entrant);
            var mixed = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(target.Transition!, source, target));
            Assert.True(mixed.IsMixed);
            Assert.Equal(outgoing, SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540, mixed.Sample(0)));
            Assert.NotEqual(outgoing, SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540, mixed.Sample(0.25)));
            var arrivalMid = SlideRenderer.RenderAnimatedToBytes(deck, 1, 960, 540, mixed.Sample(0.75));
            var arrivalEnd = SlideRenderer.RenderAnimatedToBytes(deck, 1, 960, 540, mixed.Sample(1));
            Assert.NotEqual(arrivalMid, arrivalEnd);
            Assert.Equal(SlideRenderer.RenderAnimatedToBytes(deck, 1, 960, 540, []), arrivalEnd);
        }, CancellationToken.None);
    }
}
