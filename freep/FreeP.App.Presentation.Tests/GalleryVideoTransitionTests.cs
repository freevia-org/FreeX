using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class GalleryVideoTransitionTests
{
    [Theory]
    [InlineData(null, 1, 0)]
    [InlineData(TransitionDirection.Left, 1, 0)]
    [InlineData(TransitionDirection.Right, -1, 0)]
    [InlineData(TransitionDirection.Up, 0, 1)]
    [InlineData(TransitionDirection.Down, 0, -1)]
    public void SamplesBothSlideshowSurfacesWithCubicEasing(TransitionDirection? direction, double x, double y)
    {
        var transition = new SlideTransition { Kind = TransitionKind.Gallery, Direction = direction };
        var playback = SlideShowPlaybackPlanner.PlanTransition(transition);
        var plan = Assert.IsType<SlideShowGalleryVideoTransitionPlan>(PresentationVideoTransitionFrame.Create(transition, playback).GalleryPlan);
        Assert.Equal(SlideShowTransformTransitionPlanner.Build(playback), plan.Transform);
        foreach (var (progress, eased) in new[] { (double.NaN, 0.0), (-1.0, 0.0), (0.25, 1.0 / 16), (0.5, 0.5), (0.75, 15.0 / 16), (2.0, 1.0) })
        {
            var sample = plan.Sample(progress, 960, 540);
            Check(sample.Incoming, 0.78 + 0.22 * eased, 0.55 * (1 - eased));
            Check(sample.Outgoing, 1 - 0.12 * eased, 0.55 * eased);
        }

        void Check(SlideShowMaskRect rect, double scale, double travel)
        {
            Assert.Equal(960 * scale, rect.Width, 8);
            Assert.Equal(540 * scale, rect.Height, 8);
            Assert.Equal((960 - rect.Width) / 2 + x * 960 * travel, rect.X, 8);
            Assert.Equal((540 - rect.Height) / 2 + y * 540 * travel, rect.Y, 8);
        }
    }

    [Fact]
    public void RejectsUnrelatedPlaybackAndPlansGallerySamples()
    {
        var fade = new SlideTransition { Kind = TransitionKind.Fade };
        Assert.Throws<ArgumentException>(() => SlideShowGalleryVideoTransitionPlan.FromPlayback(SlideShowPlaybackPlanner.PlanTransition(fade)));
        var gallery = new SlideTransition { Kind = TransitionKind.Gallery, DurationMs = 600 };
        Assert.True(PresentationVideoFrameTimeline.Supports(gallery.Kind));
        var samples = PresentationVideoFrameTimeline.Plan(gallery, TimeSpan.FromSeconds(2), 8);
        Assert.Contains(samples, sample => sample.TransitionProgress.HasValue);
        Assert.Null(samples[^1].TransitionProgress);
    }
}
