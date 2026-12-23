using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class ZoomVideoTransitionTests
{
    [Theory]
    [InlineData(null, 0.65)]
    [InlineData(TransitionDirection.In, 0.65)]
    [InlineData(TransitionDirection.Out, 1.35)]
    [InlineData(TransitionDirection.Left, 0.65)]
    public void SamplesCenteredSlideshowScaleWithCubicEasing(TransitionDirection? direction, double startScale)
    {
        var transition = new SlideTransition { Kind = TransitionKind.Zoom, Direction = direction };
        var playback = SlideShowPlaybackPlanner.PlanTransition(transition);
        var plan = Assert.IsType<SlideShowZoomVideoTransitionPlan>(PresentationVideoTransitionFrame.Create(transition, playback).ZoomPlan);
        Assert.Equal(SlideShowTransformTransitionPlanner.Build(playback), plan.Transform);
        void Check(double progress, double scale)
        {
            var rect = plan.Sample(progress, 960, 540);
            Assert.Equal(960 * scale, rect.Width, 8);
            Assert.Equal(540 * scale, rect.Height, 8);
            Assert.Equal((960 - rect.Width) / 2, rect.X, 8);
            Assert.Equal((540 - rect.Height) / 2, rect.Y, 8);
        }
        Check(0, startScale);
        Check(double.NaN, startScale);
        Check(0.25, startScale + (1 - startScale) / 16);
        Check(0.5, (startScale + 1) / 2);
        Check(0.75, startScale + (1 - startScale) * 15 / 16);
        Check(1, 1);
    }

    [Fact]
    public void RejectsUnrelatedPlaybackAndKeepsUnsupportedTransitionsStatic()
    {
        var fade = new SlideTransition { Kind = TransitionKind.Fade };
        Assert.Throws<ArgumentException>(() => SlideShowZoomVideoTransitionPlan.FromPlayback(SlideShowPlaybackPlanner.PlanTransition(fade)));
        var unsupported = new SlideTransition { Kind = TransitionKind.Dissolve, DurationMs = 500 };
        Assert.False(PresentationVideoFrameTimeline.Supports(unsupported.Kind));
        Assert.Null(Assert.Single(PresentationVideoFrameTimeline.Plan(unsupported, TimeSpan.FromSeconds(2), 8)).TransitionProgress);
    }

    [Fact]
    public void PackageEmitsTypedZoomFrames()
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        deck.Slides.Add(new Slide { Title = "Outgoing" });
        deck.Slides.Add(new Slide { Title = "Incoming", Transition = new SlideTransition
            { Kind = TransitionKind.Zoom, Direction = TransitionDirection.Out, DurationMs = 600 } });
        var frames = new List<PresentationVideoTransitionFrame>();
        var package = PresentationVideoFramePackageExecutor.BuildPackage(deck,
            new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 1)],
            renderTransition: (_, _, frame) => { frames.Add(frame); return [3]; });
        Assert.NotEmpty(frames);
        Assert.All(frames, frame => Assert.False(Assert.IsType<SlideShowZoomVideoTransitionPlan>(frame.ZoomPlan).Transform.IncomingStart.Scale < 1));
        Assert.True(PresentationVideoFramePackageExecutor.ValidatePackage(package).IsValid);
    }
}
