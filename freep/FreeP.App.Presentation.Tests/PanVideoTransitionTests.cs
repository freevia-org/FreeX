using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class PanVideoTransitionTests
{
    [Theory]
    [InlineData(null, 1, 0)]
    [InlineData(TransitionDirection.Left, 1, 0)]
    [InlineData(TransitionDirection.Right, -1, 0)]
    [InlineData(TransitionDirection.Up, 0, 1)]
    [InlineData(TransitionDirection.Down, 0, -1)]
    public void SamplesSlideshowScaleAndDirectionWithCubicEasing(TransitionDirection? direction, double x, double y)
    {
        var transition = new SlideTransition { Kind = TransitionKind.Pan, Direction = direction };
        var playback = SlideShowPlaybackPlanner.PlanTransition(transition);
        var plan = Assert.IsType<SlideShowPanVideoTransitionPlan>(PresentationVideoTransitionFrame.Create(transition, playback).PanPlan);
        Assert.Equal(SlideShowTransformTransitionPlanner.Build(playback), plan.Transform);
        foreach (var (progress, eased) in new[] { (double.NaN, 0.0), (-1.0, 0.0), (0.25, 1.0 / 16), (0.5, 0.5), (0.75, 15.0 / 16), (2.0, 1.0) })
        {
            var rect = plan.Sample(progress, 960, 540);
            var scale = 1.12 + (1 - 1.12) * eased;
            Assert.Equal(960 * scale, rect.Width, 8);
            Assert.Equal(540 * scale, rect.Height, 8);
            Assert.Equal((960 - rect.Width) / 2 + x * 960 * (1 - eased), rect.X, 8);
            Assert.Equal((540 - rect.Height) / 2 + y * 540 * (1 - eased), rect.Y, 8);
        }
    }

    [Fact]
    public void RejectsUnrelatedPlaybackAndPlansTransitionSamples()
    {
        var fade = new SlideTransition { Kind = TransitionKind.Fade };
        Assert.Throws<ArgumentException>(() => SlideShowPanVideoTransitionPlan.FromPlayback(SlideShowPlaybackPlanner.PlanTransition(fade)));
        var pan = new SlideTransition { Kind = TransitionKind.Pan, DurationMs = 600 };
        Assert.True(PresentationVideoFrameTimeline.Supports(pan.Kind));
        var samples = PresentationVideoFrameTimeline.Plan(pan, TimeSpan.FromSeconds(2), 8);
        Assert.Contains(samples, sample => sample.TransitionProgress.HasValue);
        Assert.Null(samples[^1].TransitionProgress);
    }
}
