using FreeP.App.Compositor;
using FreeP.App.Host;
using FreeP.Core.Model;
using Free.Shared.Drawing;
using Xunit;

namespace FreeP.App.Host.Tests;

public sealed class VideoMorphRasterTests
{
    [StaFact]
    public void ResizedRotatedSceneMatchesSourceAndMovesAtMidpoint()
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
        var original = WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false, []);
        var start = WpfPresentationSlideImageRenderer.RenderOnSta(deck, 1, 960, 540, false, plan.Sample(0));
        var middle = WpfPresentationSlideImageRenderer.RenderOnSta(deck, 1, 960, 540, false, plan.Sample(0.5));
        Assert.Equal(original, start);
        Assert.NotEqual(start, middle);

        var entrant = SlideCloner.CloneShape(shape);
        entrant.Id = 9;
        entrant.OffsetYEmu += 250 * 9525;
        target.Shapes.Add(entrant);
        var appearance = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(target.Transition!, source, target));
        var withEntrantStart = WpfPresentationSlideImageRenderer.RenderOnSta(deck, 1, 960, 540, false, appearance.Sample(0));
        var withEntrantMid = WpfPresentationSlideImageRenderer.RenderOnSta(deck, 1, 960, 540, false, appearance.Sample(0.5));
        Assert.Equal(original, withEntrantStart);
        Assert.NotEqual(middle, withEntrantMid);

        target.Shapes.Remove(entrant);
        var departing = SlideCloner.CloneShape(shape);
        departing.Id = 11;
        departing.OffsetYEmu += 250 * 9525;
        source.Shapes.Add(departing);
        var departure = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(target.Transition!, source, target));
        Assert.True(departure.UsesSourceScene);
        var outgoing = WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false, []);
        var departureStart = WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false, departure.Sample(0));
        var departureMid = WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false, departure.Sample(0.5));
        Assert.Equal(outgoing, departureStart);
        Assert.NotEqual(departureStart, departureMid);
        target.Shapes.Add(entrant);
        var mixed = Assert.IsType<PresentationVideoMorphPlan>(PresentationVideoMorphPlanner.Plan(target.Transition!, source, target));
        Assert.True(mixed.IsMixed);
        Assert.Equal(outgoing, WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false, mixed.Sample(0)));
        Assert.NotEqual(outgoing, WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false, mixed.Sample(0.25)));
        var arrivalMid = WpfPresentationSlideImageRenderer.RenderOnSta(deck, 1, 960, 540, false, mixed.Sample(0.75));
        var arrivalEnd = WpfPresentationSlideImageRenderer.RenderOnSta(deck, 1, 960, 540, false, mixed.Sample(1));
        Assert.NotEqual(arrivalMid, arrivalEnd);
        Assert.Equal(WpfPresentationSlideImageRenderer.RenderOnSta(deck, 1, 960, 540, false, []), arrivalEnd);
    }
}
