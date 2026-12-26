using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class SweptMaskVideoTransitionTests
{
    [Theory]
    [InlineData(TransitionKind.Wind, TransitionDirection.Left)]
    [InlineData(TransitionKind.Warp, TransitionDirection.Up)]
    [InlineData(TransitionKind.Vortex, TransitionDirection.Right)]
    public void VideoUsesSlideshowIncomingGeometry(TransitionKind kind, TransitionDirection direction)
    {
        var transition = new SlideTransition { Kind = kind, Direction = direction, DurationMs = 600 };
        var playback = SlideShowPlaybackPlanner.PlanTransition(transition);
        var frame = PresentationVideoTransitionFrame.Create(transition, playback);
        var plan = Assert.IsType<SlideShowSweptMaskVideoTransitionPlan>(frame.SweptMaskPlan);
        Assert.True(PresentationVideoFrameTimeline.Supports(kind));
        Assert.True(PresentationVideoFrameTimeline.Plan(transition, TimeSpan.FromSeconds(2), 8).Count > 1);
        Assert.Empty(plan.Sample(0, 96, 64));
        Assert.NotEmpty(plan.Sample(1, 96, 64));
        Assert.Empty(plan.Sample(0.5, 0, 64));
        var expected = kind switch
        {
            TransitionKind.Wind => SlideShowWindTransitionPlanner.BuildPolygons(96, 64, 0.5, SlideShowWindTransitionPlanner.Plan(transition)),
            TransitionKind.Warp => SlideShowWarpTransitionPlanner.BuildPolygons(96, 64, 0.5, SlideShowWarpTransitionPlanner.Plan(transition)),
            _ => SlideShowVortexTransitionPlanner.BuildPolygons(96, 64, 0.5, SlideShowVortexTransitionPlanner.Plan(transition))
        };
        var actual = (frame with { Progress = 0.5 }).SampleIncomingSweptMask(96, 64);
        Assert.Equal(expected.SelectMany(p => p.Points), actual.SelectMany(p => p.Points));
        Assert.Throws<ArgumentException>(() => SlideShowSweptMaskVideoTransitionPlan.FromPlayback(
            SlideShowPlaybackPlanner.PlanTransition(new SlideTransition { Kind = TransitionKind.Fade })));
    }
}
