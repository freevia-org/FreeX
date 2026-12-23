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
                96, 48, plan.RowCount, plan.ColumnCount, SlideShowDissolveTransitionTiming.MaskProgress(progress));
            Assert.Equal(expected, plan.Sample(progress, 96, 48));
            Assert.Equal(expected, plan.Sample(progress, 96, 48));
        }
        Assert.Equal(plan.RowCount * plan.ColumnCount, plan.Sample(1, 96, 48).Count);
        Assert.Throws<ArgumentException>(() => SlideShowDissolveVideoTransitionPlan.FromPlayback(
            SlideShowPlaybackPlanner.PlanTransition(new SlideTransition { Kind = TransitionKind.Fade })));
    }

    [Fact]
    public void VideoSamplesUseClipStartAndTheSameDiscreteClockAsSlideshow()
    {
        var transition = new SlideTransition { Kind = TransitionKind.Dissolve, DurationMs = 1000 };
        var samples = PresentationVideoFrameTimeline.Plan(transition, TimeSpan.FromSeconds(2), 8);
        var plan = SlideShowDissolveVideoTransitionPlan.FromPlayback(SlideShowPlaybackPlanner.PlanTransition(transition));
        Assert.Equal(0, samples[0].TransitionProgress);
        Assert.Null(samples[^1].TransitionProgress);
        foreach (var (milliseconds, tiles) in new[] { (0, 0), (125, 1), (250, 10), (500, 96), (750, 178) })
        {
            var sample = Assert.Single(samples.Where(s => s.Offset == TimeSpan.FromMilliseconds(milliseconds)));
            var elapsed = sample.TransitionProgress!.Value;
            Assert.Equal(milliseconds / 1000.0, elapsed);
            Assert.Equal(tiles, plan.Sample(elapsed, 96, 48).Count);
            Assert.Equal(SlideShowMaskGeometryPlanner.BuildDissolveTransitionRects(
                96, 48, plan.RowCount, plan.ColumnCount, SlideShowDissolveTransitionTiming.MaskProgress(elapsed)),
                plan.Sample(elapsed, 96, 48));
        }
        for (var step = 0; step <= SlideShowDissolveTransitionTiming.StepCount; step++)
        {
            var time = step / (double)SlideShowDissolveTransitionTiming.StepCount;
            Assert.Equal(SlideShowDissolveTransitionTiming.MaskProgress(time),
                SlideShowDissolveTransitionTiming.MaskProgress(time + 1e-12));
        }
    }

    [Fact]
    public void SingleSampleRetainsPartialDissolveMask()
    {
        foreach (var (durationMs, budget) in new[] { (100, 8), (1000, 1) })
        {
            var transition = new SlideTransition { Kind = TransitionKind.Dissolve, DurationMs = durationMs };
            var samples = PresentationVideoFrameTimeline.Plan(transition, TimeSpan.FromSeconds(2), budget);
            var sample = Assert.Single(samples.Where(s => s.TransitionProgress.HasValue));
            Assert.Equal(0.5, sample.TransitionProgress!.Value);
            var plan = SlideShowDissolveVideoTransitionPlan.FromPlayback(SlideShowPlaybackPlanner.PlanTransition(transition));
            var tiles = plan.Sample(sample.TransitionProgress.Value, 96, 48);
            Assert.InRange(tiles.Count, 1, plan.RowCount * plan.ColumnCount - 1);
        }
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
