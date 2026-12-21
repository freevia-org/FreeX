using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class PageCurlVideoTimelineTests
{
    [Theory]
    [InlineData(TransitionKind.PageCurlSingle, 0)]
    [InlineData(TransitionKind.PageCurlSingle, 1)]
    [InlineData(TransitionKind.PageCurlSingle, 2)]
    [InlineData(TransitionKind.PageCurlDouble, 1)]
    [InlineData(TransitionKind.PageCurlDouble, 2)]
    public void FullSegmentCurlAlwaysEndsOnIncomingStill(TransitionKind kind, int budget)
    {
        var duration = TimeSpan.FromMilliseconds(250);
        var samples = PresentationVideoFrameTimeline.Plan(
            new SlideTransition { Kind = kind, DurationMs = 250 }, duration, budget);
        Assert.Equal(budget + 1, samples.Count);
        Assert.Null(samples[^1].TransitionProgress);
        Assert.True(samples[^1].Duration > TimeSpan.Zero);
        Assert.Equal(duration.Ticks, samples.Sum(s => s.Duration.Ticks));
        for (var i = 1; i < samples.Count; i++)
            Assert.Equal(samples[i - 1].Offset + samples[i - 1].Duration, samples[i].Offset);
    }

    [Theory]
    [InlineData(TransitionKind.PageCurlSingle)]
    [InlineData(TransitionKind.PageCurlDouble)]
    public void ShortCurlsSampleIntermediateGeometry(TransitionKind kind)
    {
        var samples = PresentationVideoFrameTimeline.Plan(
            new SlideTransition { Kind = kind, DurationMs = 250 }, TimeSpan.FromSeconds(1), 2);
        Assert.Equal(0.25, samples[0].TransitionProgress);
        Assert.Equal(0.75, samples[1].TransitionProgress);
        Assert.Null(samples[2].TransitionProgress);
    }

    [Theory]
    [InlineData(TransitionKind.PageCurlSingle)]
    [InlineData(TransitionKind.PageCurlDouble)]
    public void PackageUsesTypedPlansAndPreservesTimeline(TransitionKind kind)
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        deck.Slides.Add(new Slide { Title = "Outgoing" });
        deck.Slides.Add(new Slide { Title = "Incoming", Transition = new SlideTransition
            { Kind = kind, Direction = TransitionDirection.Right, DurationMs = 600 } });
        var samples = new List<PresentationVideoTransitionFrame>();
        var package = PresentationVideoFramePackageExecutor.BuildPackage(
            deck, new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 1)],
            renderTransition: (from, to, frame) =>
            {
                Assert.Equal(new byte[] { 1 }, from);
                Assert.Equal(new byte[] { 2 }, to);
                samples.Add(frame);
                return [3];
            });

        Assert.InRange(samples.Count, 3, PresentationVideoFrameTimeline.MaxTransitionSamplesPerSegment);
        Assert.Equal(0, samples[0].Progress);
        Assert.Equal(1, samples[^1].Progress);
        Assert.All(samples, frame =>
        {
            Assert.Equal(kind, frame.Kind);
            Assert.Equal(kind == TransitionKind.PageCurlSingle, frame.PageCurlSinglePlan is not null);
            Assert.Equal(kind == TransitionKind.PageCurlDouble, frame.PageCurlDoublePlan is not null);
            Assert.NotNull(frame.SampleOutgoingPage(80, 60));
        });
        Assert.Equal(package.Frames.Count, package.Frames.Select(f => f.FileName).Distinct().Count());
        Assert.Equal(TimeSpan.FromSeconds(4).Ticks, package.Frames.Sum(f => f.Duration.Ticks));
        Assert.All(package.Frames.Skip(1), f => Assert.Equal(1, f.SegmentIndex));
        for (var i = 1; i < package.Frames.Count; i++)
            Assert.Equal(package.Frames[i - 1].StartTime + package.Frames[i - 1].Duration, package.Frames[i].StartTime);
        Assert.True(PresentationVideoFramePackageExecutor.ValidatePackage(package).IsValid);
    }

    [Fact]
    public void CancellationStopsFurtherCurlSamples()
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Add(new Slide { Transition = new SlideTransition { Kind = TransitionKind.PageCurlDouble, DurationMs = 600 } });
        using var cancellation = new CancellationTokenSource();
        var calls = 0;
        Assert.Throws<OperationCanceledException>(() => PresentationVideoFramePackageExecutor.BuildPackage(
            deck, new PresentationVideoExportRequest(SecondsPerSlide: 2, UseRecordedTimings: false),
            (_, _, _, _) => [1], renderTransition: (_, _, _) =>
            {
                calls++;
                cancellation.Cancel();
                return [2];
            }, cancellationToken: cancellation.Token));
        Assert.Equal(1, calls);
    }
}
