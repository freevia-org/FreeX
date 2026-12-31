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
    [StaTheory]
    [InlineData(AnimationPreset.Pulse)]
    [InlineData(AnimationPreset.Grow)]
    [InlineData(AnimationPreset.Shrink)]
    public void ScaleEmphasisVideoMatchesSlideshowTracks(AnimationPreset preset)
    {
        var slide = new Slide();
        slide.Shapes.Add(new SlideShape { Id = 1 });
        var animation = new ShapeAnimation { ShapeId = 1, Kind = AnimationKind.Emphasis,
            Preset = preset, DurationMs = 400 };
        slide.Animations.Add(animation);
        var video = PresentationVideoShapeAnimationPlanner.Plan(slide, 800, 800, 600, 120);
        video.CanRender.Should().BeTrue();
        var playback = SlideShowPlaybackPlanner.PlanShapeAnimation(animation, 0);
        var tracks = SlideShowAnimationEffectTrackPlanner.Build(playback)!;
        foreach (int time in new[] { 0, 100, 200, 300, 400 })
        {
            var state = video.SampleAt(time).Single();
            foreach (var (kind, actual) in new[] { (SlideShowAnimationScalarPropertyKind.ScaleX, state.ScaleX),
                         (SlideShowAnimationScalarPropertyKind.ScaleY, state.ScaleY) })
                actual.Should().BeApproximately(SlideShowAnimationEffectTrackPlanner.Sample(
                    tracks.FindTrack(kind)!, time / 400.0), 1e-6);
        }
    }

    [StaTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(25)]
    [InlineData(49)]
    [InlineData(50)]
    public void FadeUsesAuthoredDurationAndDelay(int duration)
    {
        var plan = SlideShowPlaybackPlanner.PlanShapeAnimation(new ShapeAnimation
        {
            Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade, DurationMs = duration
        }, 7);
        var storyboard = new Storyboard();
        SlideShowWindow.FadeEffect(storyboard, new System.Windows.Controls.Border(), plan);
        var fade = storyboard.Children.Single();
        fade.Duration.TimeSpan.Should().Be(TimeSpan.FromMilliseconds(duration));
        fade.BeginTime.Should().Be(TimeSpan.FromMilliseconds(7));
    }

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
