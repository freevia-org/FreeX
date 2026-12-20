using System.Windows;
using System.Windows.Media.Animation;
using FluentAssertions;
using FreeP.App.Compositor;
using FreeP.App.Host;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Host.Tests;

public sealed class SlideShowMotionTimingTests
{
    [StaFact]
    public void MotionAxesUseAuthoredTimingOnBothKeyframeTracks()
    {
        var plan = SlideShowPlaybackPlanner.PlanShapeAnimation(new ShapeAnimation
        {
            Kind = AnimationKind.Motion, DurationMs = 1000,
            Acceleration = 25000, Deceleration = 35000
        }, 0);
        var storyboard = new Storyboard();
        foreach (var _ in new[] { 0, 1 })
        {
            var axis = new DoubleAnimationUsingKeyFrames { Duration = new Duration(TimeSpan.FromSeconds(1)) };
            axis.KeyFrames.Add(new LinearDoubleKeyFrame(0.5, KeyTime.FromPercent(0.5)));
            storyboard.Children.Add(axis);
        }

        SlideShowWindow.ApplyHostTimingEasing(storyboard, plan);
        var expected = SlideShowPlaybackPlanner.InvertHostTimingEasing(0.5, 25000, 35000);
        foreach (var axis in storyboard.Children.OfType<DoubleAnimationUsingKeyFrames>())
            axis.KeyFrames.Cast<DoubleKeyFrame>().Single().KeyTime.Percent.Should().BeApproximately(expected, 1e-9);
    }
}
