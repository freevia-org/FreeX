using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class DissolveVideoTransitionTests
{
    [Fact]
    public void SamplesTheSameDeterministicTilesAsSlideshow()
    {
        var transition = new SlideTransition { Kind = TransitionKind.Dissolve, DurationMs = 600 };
        var playback = SlideShowPlaybackPlanner.PlanTransition(transition);
        var frame = PresentationVideoTransitionFrame.Create(transition, playback);
        var plan = Assert.IsType<SlideShowDissolveVideoTransitionPlan>(frame.DissolvePlan);
        Assert.True(PresentationVideoFrameTimeline.Supports(transition.Kind));
        Assert.Equal(SlideShowPlaybackPlanner.DissolveRowCount, plan.RowCount);
        Assert.Equal(SlideShowPlaybackPlanner.DissolveColumnCount, plan.ColumnCount);
        Assert.Empty(plan.Sample(0, 96, 48));
        Assert.Empty(plan.Sample(double.NaN, 96, 48));
        foreach (var progress in new[] { 0.01, 0.5, 1.0 })
        {
            var expected = SlideShowMaskGeometryPlanner.BuildDissolveTransitionRects(
                96, 48, plan.RowCount, plan.ColumnCount, progress);
            Assert.Equal(expected, plan.Sample(progress, 96, 48));
            Assert.Equal(expected, plan.Sample(progress, 96, 48));
        }
        Assert.Equal(plan.RowCount * plan.ColumnCount, plan.Sample(1, 96, 48).Count);
        Assert.Throws<ArgumentException>(() => SlideShowDissolveVideoTransitionPlan.FromPlayback(
            SlideShowPlaybackPlanner.PlanTransition(new SlideTransition { Kind = TransitionKind.Fade })));
    }

    [Fact]
    public void PackageEmitsTypedDissolveFrames()
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        deck.Slides.Add(new Slide { Title = "Outgoing" });
        deck.Slides.Add(new Slide { Title = "Incoming", Transition = new SlideTransition
            { Kind = TransitionKind.Dissolve, DurationMs = 600 } });
        var frames = new List<PresentationVideoTransitionFrame>();
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
            new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 1)],
            renderTransition: (_, _, frame) => { frames.Add(frame); return [3]; });
        Assert.NotEmpty(frames);
        Assert.All(frames, frame => Assert.IsType<SlideShowDissolveVideoTransitionPlan>(frame.DissolvePlan));
        Assert.True(PresentationVideoFramePackageExecutor.ValidatePackage(package).IsValid);
    }
}
