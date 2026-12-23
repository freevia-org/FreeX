using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class RandomBarVideoTransitionTests
{
    [Theory]
    [InlineData(TransitionDirection.Horizontal, true)]
    [InlineData(TransitionDirection.Vertical, false)]
    public void SamplesDeterministicSlideshowBandsOnAuthoredAxis(TransitionDirection direction, bool horizontal)
    {
        var transition = new SlideTransition { Kind = TransitionKind.RandomBar, Direction = direction };
        var playback = SlideShowPlaybackPlanner.PlanTransition(transition);
        var frame = PresentationVideoTransitionFrame.Create(transition, playback);
        var plan = Assert.IsType<SlideShowRandomBarVideoTransitionPlan>(frame.RandomBarPlan);
        Assert.Equal(horizontal, plan.Horizontal);
        Assert.Equal(8, plan.BandCount);
        var order = SlideShowMaskGeometryPlanner.BuildRandomBarsOrder(plan.BandCount);
        Assert.Equal(new[] { 1, 3, 7, 5, 2, 6, 0, 4 }, order);
        var closed = plan.Sample(0, 96, 24);
        var middle = plan.Sample(0.25, 96, 24);
        var open = plan.Sample(1, 96, 24);
        Assert.Equal(SlideShowMaskGeometryPlanner.BuildRandomBarsTransitionRects(96, 24, 8, 0.25, horizontal), middle);
        Assert.Equal(closed, plan.Sample(double.NaN, 96, 24));
        var bandSize = horizontal ? 3.0 : 12.0;
        for (var rank = 0; rank < order.Count; rank++)
        {
            var index = order[rank];
            double Size(SlideShowMaskRect rect) => horizontal ? rect.Height : rect.Width;
            Assert.Equal(0, Size(closed[index]));
            Assert.Equal(bandSize, Size(open[index]));
            Assert.Equal(bandSize * Math.Clamp(2.25 - rank, 0, 1), Size(middle[index]));
            Assert.Equal(index * bandSize, horizontal ? middle[index].Y : middle[index].X);
        }
    }

    [Fact]
    public void RejectsUnrelatedPlaybackAndKeepsUnsupportedTransitionsStatic()
    {
        var fade = new SlideTransition { Kind = TransitionKind.Fade };
        Assert.Throws<ArgumentException>(() => SlideShowRandomBarVideoTransitionPlan.FromPlayback(
            SlideShowPlaybackPlanner.PlanTransition(fade)));
        var unsupported = new SlideTransition { Kind = TransitionKind.Dissolve, DurationMs = 500 };
        Assert.False(PresentationVideoFrameTimeline.Supports(unsupported.Kind));
        Assert.Null(Assert.Single(PresentationVideoFrameTimeline.Plan(unsupported, TimeSpan.FromSeconds(2), 8)).TransitionProgress);
    }

    [Fact]
    public void PackageEmitsTypedRandomBarFrames()
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        deck.Slides.Add(new Slide { Title = "Outgoing" });
        deck.Slides.Add(new Slide { Title = "Incoming", Transition = new SlideTransition
            { Kind = TransitionKind.RandomBar, Direction = TransitionDirection.Vertical, DurationMs = 600 } });
        var frames = new List<PresentationVideoTransitionFrame>();
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
            new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 1)],
            renderTransition: (_, _, frame) => { frames.Add(frame); return [3]; });
        Assert.NotEmpty(frames);
        Assert.All(frames, frame => Assert.False(Assert.IsType<SlideShowRandomBarVideoTransitionPlan>(frame.RandomBarPlan).Horizontal));
        Assert.True(PresentationVideoFramePackageExecutor.ValidatePackage(package).IsValid);
    }
}
