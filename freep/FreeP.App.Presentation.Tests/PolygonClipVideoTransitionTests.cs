using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class PolygonClipVideoTransitionTests
{
    [Theory]
    [InlineData(TransitionKind.Honeycomb)]
    [InlineData(TransitionKind.Glitter)]
    [InlineData(TransitionKind.Ripple)]
    [InlineData(TransitionKind.Curtains)]
    [InlineData(TransitionKind.Shred)]
    [InlineData(TransitionKind.Drape)]
    [InlineData(TransitionKind.Fracture)]
    [InlineData(TransitionKind.Crush)]
    [InlineData(TransitionKind.Prism)]
    [InlineData(TransitionKind.Prestige)]
    public void VideoSamplesTheSamePolygonClipAsSlideshow(TransitionKind kind)
    {
        var transition = new SlideTransition { Kind = kind, Direction = TransitionDirection.Left, DurationMs = 600 };
        var playback = SlideShowPlaybackPlanner.PlanTransition(transition);
        var frame = PresentationVideoTransitionFrame.Create(transition, playback);
        var plan = Assert.IsType<SlideShowPolygonClipVideoTransitionPlan>(frame.PolygonClipPlan);
        Assert.True(PresentationVideoFrameTimeline.Supports(kind));
        Assert.True(PresentationVideoFrameTimeline.Plan(transition, TimeSpan.FromSeconds(2), 8).Count > 1);
        var slideshow = SlideShowPolygonClipTransitionPlanner.Build(playback.ActionKind, playback.EffectiveTransition);
        foreach (var progress in new[] { 0.0, 0.25, 0.5, 1.0 })
            Assert.Equal(slideshow.BuildPolygons(96, 64, progress).SelectMany(p => p.Points),
                (frame with { Progress = progress }).SampleIncomingPolygonClip(96, 64).SelectMany(p => p.Points));
        Assert.Empty(plan.Sample(double.NaN, 96, 64));
        Assert.Empty(plan.Sample(0.5, 0, 64));
        Assert.Throws<ArgumentException>(() => SlideShowPolygonClipVideoTransitionPlan.FromPlayback(
            playback with { ActionKind = SlideShowTransitionPlaybackActionKind.Fade }));
    }

    [Fact]
    public void NonPolygonPlaybackIsNotAcceptedAsPolygonGeometry()
    {
        var transition = new SlideTransition { Kind = TransitionKind.Morph, DurationMs = 600 };
        Assert.False(SlideShowPolygonClipVideoTransitionPlan.Supports(transition.Kind));
        Assert.Throws<ArgumentException>(() => SlideShowPolygonClipVideoTransitionPlan.FromPlayback(
            SlideShowPlaybackPlanner.PlanTransition(transition)));
    }
}
