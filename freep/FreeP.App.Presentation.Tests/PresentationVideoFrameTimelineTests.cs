using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationVideoFrameTimelineTests
{
    [Fact]
    public void FadeSamplesPreserveDurationAndEndWithHold()
    {
        var samples = PresentationVideoFrameTimeline.Plan(
            new SlideTransition { Kind = TransitionKind.Fade, DurationMs = 500 },
            TimeSpan.FromSeconds(3), 20);
        Assert.Equal(5, samples.Count);
        Assert.Equal(TimeSpan.FromSeconds(3).Ticks, samples.Sum(sample => sample.Duration.Ticks));
        Assert.Equal(TimeSpan.FromMilliseconds(500), samples[^1].Offset);
        Assert.Null(samples[^1].FadeProgress);
        Assert.True(samples[0].FadeProgress < samples[3].FadeProgress);
    }

    [Fact]
    public void BudgetAndSegmentDurationBoundSampling()
    {
        var transition = new SlideTransition { Kind = TransitionKind.Fade, DurationMs = int.MaxValue };
        var samples = PresentationVideoFrameTimeline.Plan(transition, TimeSpan.FromMilliseconds(400), 2);
        Assert.Equal(2, samples.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(400).Ticks, samples.Sum(sample => sample.Duration.Ticks));
        Assert.All(samples, sample => Assert.NotNull(sample.FadeProgress));
        Assert.Null(Assert.Single(PresentationVideoFrameTimeline.Plan(transition, TimeSpan.FromSeconds(1), 0)).FadeProgress);
    }

    [Fact]
    public void PackageHandsTimedClipsToEncoderInOrder()
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        deck.Slides.Add(new Slide { Title = "First" });
        deck.Slides.Add(new Slide
        {
            Title = "Second",
            Transition = new SlideTransition { Kind = TransitionKind.Fade, DurationMs = 250 }
        });
        var blends = 0;
        var package = PresentationVideoFramePackageExecutor.BuildPackage(
            deck, new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 1)],
            renderFade: (from, to, progress) =>
            {
                Assert.Equal((byte)1, from[0]);
                Assert.Equal((byte)2, to[0]);
                Assert.InRange(progress, 0, 1);
                blends++;
                return [3];
            });
        Assert.Equal(2, blends);
        Assert.Equal(4, package.Frames.Count);
        Assert.True(PresentationVideoFramePackageExecutor.ValidatePackage(package).IsValid);
        Assert.Equal(TimeSpan.FromSeconds(4).Ticks, package.Frames.Sum(frame => frame.Duration.Ticks));
        for (var i = 1; i < package.Frames.Count; i++)
            Assert.Equal(package.Frames[i - 1].StartTime + package.Frames[i - 1].Duration, package.Frames[i].StartTime);
    }
}
