using FreeP.App.Compositor;
using FreeP.Core.Model;
using System.IO.Compression;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class CoverUncoverSplitVideoTests
{
    [Theory]
    [InlineData(TransitionKind.Cover)]
    [InlineData(TransitionKind.Uncover)]
    [InlineData(TransitionKind.Split)]
    public void PackageDispatchesTypedFramesWithoutChangingTiming(TransitionKind kind)
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        deck.Slides.Add(new Slide());
        deck.Slides.Add(new Slide { Transition = new SlideTransition { Kind = kind, DurationMs = 1000 } });
        var frames = new List<PresentationVideoTransitionFrame>();
        var package = PresentationVideoFramePackageExecutor.BuildPackage(
            deck, new PresentationVideoExportRequest(SecondsPerSlide: 1, UseRecordedTimings: false),
            (_, index, _, _) => [(byte)(index + 1)],
            renderTransition: (_, _, frame) => { frames.Add(frame); return [3]; });
        Assert.NotEmpty(frames);
        Assert.All(frames, f => Assert.Equal(kind, f.CoverUncoverSplitPlan!.Kind));
        Assert.True(package.Frames[^1].Duration > TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromSeconds(2).Ticks, package.Frames.Sum(f => f.Duration.Ticks));
        Assert.Equal(package.Frames.Count, package.Frames.Select(f => f.FileName).Distinct().Count());
        Assert.All(package.Frames.Skip(1), f => Assert.Equal(1, f.SegmentIndex));
        using var archive = new ZipArchive(new MemoryStream(package.Bytes), ZipArchiveMode.Read);
        using var final = archive.GetEntry(package.Frames[^1].FileName)!.Open();
        Assert.Equal(2, final.ReadByte());
        Assert.True(PresentationVideoFramePackageExecutor.ValidatePackage(package).IsValid);
    }

    [Theory]
    [InlineData(TransitionKind.Cover)]
    [InlineData(TransitionKind.Uncover)]
    [InlineData(TransitionKind.Split)]
    public void CancellationStopsFurtherCompositing(TransitionKind kind)
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Add(new Slide { Transition = new SlideTransition { Kind = kind, DurationMs = 600 } });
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

    [Theory]
    [InlineData(TransitionDirection.Horizontal, TransitionDirection.In, true, false)]
    [InlineData(TransitionDirection.Horizontal, TransitionDirection.Out, true, true)]
    [InlineData(TransitionDirection.Vertical, TransitionDirection.In, false, false)]
    [InlineData(TransitionDirection.Vertical, TransitionDirection.Out, false, true)]
    public void SplitUsesSlideshowMasks(TransitionDirection orientation, TransitionDirection direction, bool horizontal, bool fromCenter)
    {
        var transition = new SlideTransition { Kind = TransitionKind.Split, SplitOrientation = orientation, Direction = direction };
        var plan = SlideShowCoverUncoverSplitVideoPlan.FromPlayback(transition.Kind, SlideShowPlaybackPlanner.PlanTransition(transition));
        var state = plan.Sample(0.5, 80, 60);
        Assert.False(state.ClipOutgoing);
        Assert.Equal(SlideShowMaskGeometryPlanner.BuildSplitRects(80, 60, 0.5, horizontal, fromCenter), state.Clips);
    }
}
