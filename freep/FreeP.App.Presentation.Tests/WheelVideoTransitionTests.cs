using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class WheelVideoTransitionTests
{
    [Theory]
    [InlineData(TransitionKind.Wheel, 1, false)]
    [InlineData(TransitionKind.Wheel, 4, false)]
    [InlineData(TransitionKind.Wheel, 8, false)]
    [InlineData(TransitionKind.WheelReverse, 1, true)]
    [InlineData(TransitionKind.WheelReverse, 4, true)]
    [InlineData(TransitionKind.WheelReverse, 8, true)]
    public void SamplesSlideshowArcsAndEndpoints(TransitionKind kind, int spokes, bool reverse)
    {
        var transition = new SlideTransition { Kind = kind, WheelSpokeCount = spokes };
        var playback = SlideShowPlaybackPlanner.PlanTransition(transition);
        var frame = PresentationVideoTransitionFrame.Create(transition, playback);
        var plan = Assert.IsType<SlideShowWheelVideoTransitionPlan>(frame.WheelPlan);
        Assert.Equal(spokes, plan.SpokeCount);
        Assert.Equal(reverse, plan.Reverse);
        Assert.True(plan.Sample(0, 96, 48).IsCollapsed);
        Assert.True(plan.Sample(double.NaN, 96, 48).IsCollapsed);
        Assert.True(plan.Sample(1, 96, 48).IsFullyOpen);
        var middle = plan.Sample(0.75, 96, 48);
        var slideshow = SlideShowMaskGeometryPlanner.BuildWheel(96, 48, 0.75, spokes, !reverse);
        Assert.Equal(slideshow.Arcs, middle.Arcs);
        Assert.Equal(spokes, middle.Arcs.Count);
        Assert.All(middle.Arcs, arc =>
        {
            Assert.Equal(!reverse, arc.IsClockwise);
            Assert.Equal(270.0 / spokes, arc.SweepDegrees);
            Assert.Equal(spokes == 1, arc.IsLargeArc);
        });
        Assert.Equal(reverse ^ (spokes == 1), middle.Arcs[0].End.X < middle.Arcs[0].Center.X);
    }

    [Fact]
    public void DefaultsAndRejectsUnrelatedPlayback()
    {
        var wheel = new SlideTransition { Kind = TransitionKind.Wheel };
        var plan = SlideShowWheelVideoTransitionPlan.FromPlayback(SlideShowPlaybackPlanner.PlanTransition(wheel));
        Assert.Equal(4, plan.SpokeCount);
        Assert.False(plan.Reverse);
        var fade = new SlideTransition { Kind = TransitionKind.Fade };
        Assert.Throws<ArgumentException>(() => SlideShowWheelVideoTransitionPlan.FromPlayback(SlideShowPlaybackPlanner.PlanTransition(fade)));
    }

    [Theory]
    [InlineData(TransitionKind.Wheel)]
    [InlineData(TransitionKind.WheelReverse)]
    public void PackageEmitsTypedWheelFrames(TransitionKind kind)
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        deck.Slides.Add(new Slide { Title = "Outgoing" });
        deck.Slides.Add(new Slide { Title = "Incoming", Transition = new SlideTransition
            { Kind = kind, WheelSpokeCount = 8, DurationMs = 600 } });
        var frames = new List<PresentationVideoTransitionFrame>();
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
            new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 1)],
            renderTransition: (_, _, frame) => { frames.Add(frame); return [3]; });
        Assert.NotEmpty(frames);
        Assert.All(frames, frame =>
        {
            var plan = Assert.IsType<SlideShowWheelVideoTransitionPlan>(frame.WheelPlan);
            Assert.Equal(8, plan.SpokeCount);
            Assert.Equal(kind == TransitionKind.WheelReverse, plan.Reverse);
        });
        Assert.True(PresentationVideoFramePackageExecutor.ValidatePackage(package).IsValid);
    }
}
