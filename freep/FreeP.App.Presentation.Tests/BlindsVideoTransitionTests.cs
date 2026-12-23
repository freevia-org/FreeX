using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class BlindsVideoTransitionTests
{
    [Theory]
    [InlineData(TransitionDirection.Horizontal, true)]
    [InlineData(TransitionDirection.Vertical, false)]
    public void SamplesSharedBandsAtEndpointsAndMidpoint(TransitionDirection direction, bool horizontal)
    {
        var transition = new SlideTransition { Kind = TransitionKind.Blinds, Direction = direction };
        var playback = SlideShowPlaybackPlanner.PlanTransition(transition);
        var plan = Assert.IsType<SlideShowBlindsVideoTransitionPlan>(PresentationVideoTransitionFrame.Create(transition, playback).BlindsPlan);
        Assert.Equal(horizontal, plan.Horizontal);
        Assert.Equal(SlideShowPlaybackPlanner.BlindsBandCount, plan.BandCount);
        var closed = plan.Sample(0, 96, 24);
        var middle = plan.Sample(0.5, 96, 24);
        var open = plan.Sample(1, 96, 24);
        Assert.Equal(SlideShowMaskGeometryPlanner.BuildBlindsTransitionRects(96, 24, plan.BandCount, 0.5, horizontal), middle);
        for (var i = 0; i < plan.BandCount; i++)
        {
            Assert.Equal(0, horizontal ? closed[i].Height : closed[i].Width);
            Assert.Equal(horizontal ? 3 : 12, horizontal ? open[i].Height : open[i].Width);
            Assert.Equal(horizontal ? 1.5 : 6, horizontal ? middle[i].Height : middle[i].Width);
        }
        Assert.Equal(closed, plan.Sample(double.NaN, 96, 24));
    }

    [Fact]
    public void UnsupportedTransitionsStayStaticAndWrongPlaybackIsRejected()
    {
        var transition = new SlideTransition { Kind = TransitionKind.Dissolve, DurationMs = 500 };
        Assert.False(PresentationVideoFrameTimeline.Supports(transition.Kind));
        var samples = PresentationVideoFrameTimeline.Plan(transition, TimeSpan.FromSeconds(2), 8);
        Assert.Single(samples);
        Assert.Null(samples[0].TransitionProgress);
        Assert.Throws<ArgumentException>(() => SlideShowBlindsVideoTransitionPlan.FromPlayback(
            SlideShowPlaybackPlanner.PlanTransition(transition)));
    }

    [Fact]
    public void PackageEmitsTypedBlindsFrames()
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        deck.Slides.Add(new Slide { Title = "Outgoing" });
        deck.Slides.Add(new Slide { Title = "Incoming", Transition = new SlideTransition
            { Kind = TransitionKind.Blinds, Direction = TransitionDirection.Vertical, DurationMs = 600 } });
        var frames = new List<PresentationVideoTransitionFrame>();
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
            new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 1)],
            renderTransition: (_, _, frame) => { frames.Add(frame); return [3]; });
        Assert.NotEmpty(frames);
        Assert.All(frames, frame => Assert.False(Assert.IsType<SlideShowBlindsVideoTransitionPlan>(frame.BlindsPlan).Horizontal));
        Assert.True(PresentationVideoFramePackageExecutor.ValidatePackage(package).IsValid);
    }
}
