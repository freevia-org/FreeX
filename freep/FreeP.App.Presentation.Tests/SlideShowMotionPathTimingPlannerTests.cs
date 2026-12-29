using FluentAssertions;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class SlideShowMotionPathTimingPlannerTests
{
    private static SlideShowShapeAnimationPlaybackPlan CreatePlan()
    {
        var path = new MotionPath();
        path.Segments.Add(MotionPathSegment.MoveTo(0.2, 0.3));
        path.Segments.Add(MotionPathSegment.LineTo(0.8, 0.6));
        return SlideShowPlaybackPlanner.PlanShapeAnimation(new ShapeAnimation
        {
            Kind = AnimationKind.Motion,
            Motion = path,
            DurationMs = 1000
        }, 0);
    }

    [Fact]
    public void Build_PreservesLinearGeometryWithoutTimingOverrides()
    {
        var plan = CreatePlan();
        SlideShowMotionPathTimingPlanner.Build(plan).Should().BeSameAs(plan.MotionKeyFrames);
        var (x, y) = SlideShowMotionPathTimingPlanner.Sample(plan.MotionKeyFrames, 0.5);
        x.Should().BeApproximately(0.3, 1e-8);
        y.Should().BeApproximately(0.15, 1e-8);
    }

    [Fact]
    public void Build_AppliesEasingAndPartialPassToBothAxes()
    {
        var plan = CreatePlan() with { Acceleration = 40000, Deceleration = 20000, PassProgressLimit = 0.75 };
        var frames = SlideShowMotionPathTimingPlanner.Build(plan);
        var early = SlideShowMotionPathTimingPlanner.Sample(frames, 0.1);
        var end = SlideShowMotionPathTimingPlanner.Sample(frames, 1);
        early.X.Should().BeLessThan(0.6 * 0.075);
        early.Y.Should().BeApproximately(early.X / 2, 1e-8);
        var expected = SlideShowMotionPathTimingPlanner.Sample(plan.MotionKeyFrames,
            SlideShowPlaybackPlanner.ApplyTimingEasing(0.75, 40000, 20000));
        end.X.Should().BeApproximately(expected.X, 1e-8);
        end.Y.Should().BeApproximately(expected.Y, 1e-8);
    }

    [Fact]
    public void Build_HandlesReversedAndZeroLengthPasses()
    {
        var plan = CreatePlan();
        var reversed = plan with
        {
            MotionKeyFrames = SlideShowPlaybackPlanner.ReverseMotionPathKeyFrames(plan.MotionKeyFrames),
            PassProgressLimit = 0
        };
        var frames = SlideShowMotionPathTimingPlanner.Build(reversed);
        SlideShowMotionPathTimingPlanner.Sample(frames, 0.6)
            .Should().Be(SlideShowMotionPathTimingPlanner.Sample(reversed.MotionKeyFrames, 0));
        var empty = plan with { MotionKeyFrames = Array.Empty<SlideShowMotionPathKeyFrame>() };
        SlideShowMotionPathTimingPlanner.Build(empty).Should().BeEmpty();
        var act = () => SlideShowMotionPathTimingPlanner.Sample(empty.MotionKeyFrames, 0);
        act.Should().Throw<ArgumentException>();
    }
}
