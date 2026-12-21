using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class CombStripsVideoTests
{
    [Theory]
    [InlineData(TransitionDirection.Left, true, false)]
    [InlineData(TransitionDirection.Right, true, true)]
    [InlineData(TransitionDirection.Up, false, false)]
    [InlineData(TransitionDirection.Down, false, true)]
    public void CombBandsAlternateAndReachEndpoints(TransitionDirection direction, bool horizontal, bool reverse)
    {
        var transition = new SlideTransition { Kind = TransitionKind.Comb, Direction = direction };
        var playback = SlideShowPlaybackPlanner.PlanTransition(transition);
        var frame = PresentationVideoTransitionFrame.Create(transition, playback);
        var plan = Assert.IsType<SlideShowCombTransitionPlan>(frame.CombPlan);
        Assert.Equal(plan, SlideShowCombTransitionPlan.FromPlayback(playback));
        Assert.Equal(horizontal, plan.HorizontalAxis);
        Assert.Equal(reverse, plan.Reverse);
        var start = SlideShowCombTransitionPlanner.BuildBands(96, 24, 0, plan);
        var middle = SlideShowCombTransitionPlanner.BuildBands(96, 24, 0.25, plan);
        var end = SlideShowCombTransitionPlanner.BuildBands(96, 24, 1, plan);
        Assert.Equal(12, middle.Count);
        var distance = horizontal ? 96 : 24;
        for (var i = 0; i < middle.Count; i++)
        {
            double sign = reverse ^ ((i & 1) != 0) ? -1 : 1;
            Assert.Equal(sign * distance, horizontal ? start[i].IncomingX : start[i].IncomingY);
            Assert.Equal(0, horizontal ? start[i].OutgoingX : start[i].OutgoingY);
            Assert.Equal(-sign * distance, horizontal ? end[i].OutgoingX : end[i].OutgoingY);
            Assert.Equal(0, horizontal ? end[i].IncomingX : end[i].IncomingY);
            Assert.Equal(sign * distance * 0.84375, horizontal ? middle[i].IncomingX : middle[i].IncomingY);
            Assert.Equal(-sign * distance * 0.15625, horizontal ? middle[i].OutgoingX : middle[i].OutgoingY);
        }
    }

    [Theory]
    [InlineData(TransitionDirection.LeftUp, false, true)]
    [InlineData(TransitionDirection.LeftDown, true, true)]
    [InlineData(TransitionDirection.RightUp, true, false)]
    [InlineData(TransitionDirection.RightDown, false, false)]
    public void StripsUseCornerGeometry(TransitionDirection direction, bool slopeDown, bool leftward)
    {
        var transition = new SlideTransition { Kind = TransitionKind.Strips, Direction = direction };
        var playback = SlideShowPlaybackPlanner.PlanTransition(transition);
        var frame = PresentationVideoTransitionFrame.Create(transition, playback);
        var plan = Assert.IsType<SlideShowStripsTransitionPlan>(frame.StripsPlan);
        Assert.Equal(plan, SlideShowStripsTransitionPlan.FromPlayback(playback));
        Assert.Equal(slopeDown, plan.SlopeDown);
        Assert.Equal(leftward, plan.RevealsLeftward);
        var state = SlideShowStripsTransitionFrameStatePlanner.Build(plan, 0.25, 96, 24);
        var normal = SlideShowMaskGeometryPlanner.BuildStrips(96, 24, 0.25, 6, slopeDown);
        Assert.Equal(6, state.IncomingPolygons.Count);
        for (var i = 0; i < 6; i++)
        for (var j = 0; j < 4; j++)
        {
            var point = normal.Polygons[i].Points[j];
            Assert.Equal(leftward ? 96 - point.X : point.X, state.IncomingPolygons[i].Points[j].X);
            Assert.Equal(leftward ? 24 - point.Y : point.Y, state.IncomingPolygons[i].Points[j].Y);
        }
        Assert.True(SlideShowStripsTransitionFrameStatePlanner.Build(plan, 1, 96, 24).IsFullyOpen);
    }

    [Theory]
    [InlineData(TransitionKind.Comb, 0)]
    [InlineData(TransitionKind.Comb, 1)]
    [InlineData(TransitionKind.Comb, 2)]
    [InlineData(TransitionKind.Strips, 0)]
    [InlineData(TransitionKind.Strips, 1)]
    [InlineData(TransitionKind.Strips, 2)]
    public void FullSegmentBudgetPreservesIncomingStillAndDuration(TransitionKind kind, int budget)
    {
        var duration = TimeSpan.FromMilliseconds(250);
        var samples = PresentationVideoFrameTimeline.Plan(new SlideTransition { Kind = kind, DurationMs = 250 }, duration, budget);
        Assert.Equal(budget + 1, samples.Count);
        Assert.Null(samples[^1].TransitionProgress);
        Assert.True(samples[^1].Duration > TimeSpan.Zero);
        Assert.Equal(duration.Ticks, samples.Sum(s => s.Duration.Ticks));
    }

    [Theory]
    [InlineData(TransitionKind.Comb)]
    [InlineData(TransitionKind.Strips)]
    public void PackageHandsTypedFramesToRenderer(TransitionKind kind)
    {
        var deck = Presentation.CreateEmpty();
        deck.Slides.Clear();
        deck.Slides.Add(new Slide { Title = "Outgoing" });
        deck.Slides.Add(new Slide { Title = "Incoming", Transition = new SlideTransition
            { Kind = kind, Direction = TransitionDirection.RightUp, DurationMs = 600 } });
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
        Assert.NotEmpty(samples);
        Assert.All(samples, frame =>
        {
            Assert.Equal(kind, frame.Kind);
            Assert.Equal(kind == TransitionKind.Comb, frame.CombPlan is not null);
            Assert.Equal(kind == TransitionKind.Strips, frame.StripsPlan is not null);
        });
        Assert.Equal(package.Frames.Count, package.Frames.Select(f => f.FileName).Distinct().Count());
        Assert.Equal(TimeSpan.FromSeconds(4).Ticks, package.Frames.Sum(f => f.Duration.Ticks));
        Assert.True(PresentationVideoFramePackageExecutor.ValidatePackage(package).IsValid);
    }
}
