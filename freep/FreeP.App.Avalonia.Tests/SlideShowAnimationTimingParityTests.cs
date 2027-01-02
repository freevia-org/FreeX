using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Avalonia.Tests;

public sealed class SlideShowAnimationTimingParityTests
{
    [Fact]
    public void ScalarBlinkRetimesItsTransitionOnce()
    {
        var playback = SlideShowPlaybackPlanner.PlanShapeAnimation(new ShapeAnimation
        {
            Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Blink, DurationMs = 400,
            Acceleration = 25000, Deceleration = 35000
        }, 0);
        var track = SlideShowAnimationEffectTrackPlanner.Build(playback)!.Tracks.Single();
        var retimed = track with
        {
            KeyFrames = track.KeyFrames.Select(key => key with
            {
                Progress = AvaloniaSlideShowAnimationTiming.RetimedKeyframeProgress(
                    key.Progress, playback.Acceleration, playback.Deceleration)
            }).ToArray()
        };
        var transition = SlideShowPlaybackPlanner.InvertHostTimingEasing(0.25, 25000, 35000);
        SlideShowAnimationEffectTrackPlanner.Sample(retimed, transition - 1e-5).Should().Be(1);
        SlideShowAnimationEffectTrackPlanner.Sample(retimed, transition).Should().Be(0.15);
    }

    [Theory]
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

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(25)]
    [InlineData(49)]
    [InlineData(50)]
    public void ShortShapeTimingUsesElapsedTimeAndInstantEndpoint(int duration)
    {
        SlideShowRepeatTiming.ElapsedProgress(0, duration).Should().Be(duration == 0 ? 1 : 0);
        SlideShowRepeatTiming.ElapsedProgress(duration / 2.0, duration)
            .Should().Be(duration == 0 ? 1 : 0.5);
        SlideShowRepeatTiming.ElapsedProgress(duration + 10, duration).Should().Be(1);
    }

    private const int Acceleration = 25000;

    [Fact]
    public void ShapeAdaptersUseElapsedTiming()
    {
        var root = TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeP.slnx");
        var source = File.ReadAllText(Path.Combine(root, "freep", "FreeP.App.Avalonia", "SlideShowWindow.cs"));
        foreach (var name in new[] { "AnimateTrajectory", "AnimateFlashOpacity" })
        {
            var start = source.IndexOf("private void " + name + "(", StringComparison.Ordinal);
            start.Should().BeGreaterThanOrEqualTo(0);
            var end = source.IndexOf("\n    private ", start + 1, StringComparison.Ordinal);
            var method = source[start..end];
            method.Should().Contain("SlideShowRepeatTiming.ElapsedProgress(clock.Elapsed.TotalMilliseconds");
            method.Should().Contain("Stopwatch.StartNew()");
            method.Should().NotContain("frame / (double)steps");
        }
    }
    private const int Deceleration = 35000;

    [Fact]
    public void Flash_sampling_retimes_one_keyframe_timeline_without_restarting_easing()
    {
        var plan = SlideShowPlaybackPlanner.PlanShapeAnimation(
            new ShapeAnimation
            {
                ShapeId = 1,
                Kind = AnimationKind.Entrance,
                Preset = AnimationPreset.Flash,
                DurationMs = 1000,
                Acceleration = Acceleration,
                Deceleration = Deceleration
            },
            startDelayMs: 0);
        var firstKeyTime = SlideShowPlaybackPlanner.InvertHostTimingEasing(
            0.2,
            Acceleration,
            Deceleration);
        var secondKeyTime = SlideShowPlaybackPlanner.InvertHostTimingEasing(
            0.55,
            Acceleration,
            Deceleration);
        var timeline = AvaloniaSlideShowAnimationTiming.BuildFlashTimeline(plan);

        AvaloniaSlideShowAnimationTiming.SampleFlash(timeline, firstKeyTime)
            .Should().BeApproximately(0.7, 1e-9);
        AvaloniaSlideShowAnimationTiming.SampleFlash(timeline, secondKeyTime)
            .Should().BeApproximately(0.35, 1e-9);

        var halfwayToFirstKey = firstKeyTime / 2;
        var expectedSplineProgress = SampleKeySpline(0.2, 0, 0.4, 1, 0.5);
        AvaloniaSlideShowAnimationTiming.SampleFlash(timeline, halfwayToFirstKey)
            .Should().BeApproximately(0.7 * expectedSplineProgress, 1e-9);
        AvaloniaSlideShowAnimationTiming.SampleFlash(timeline, 0.2)
            .Should().NotBeApproximately(0.7, 1e-4,
                "the authored curve retimes the 20% key instead of restarting inside a fixed 20% phase");
    }

    [Fact]
    public void Trajectory_sampling_retimes_frame_keys_and_preserves_the_wpf_spline()
    {
        var playback = SlideShowPlaybackPlanner.PlanShapeAnimation(
            new ShapeAnimation
            {
                ShapeId = 2,
                Kind = AnimationKind.Entrance,
                Preset = AnimationPreset.Float,
                Direction = AnimationDirection.FromTop,
                DurationMs = 1000,
                Acceleration = Acceleration,
                Deceleration = Deceleration
            },
            startDelayMs: 0);
        var trajectory = SlideShowAnimationEffectFramePlanner.Build(
            playback.EffectKind,
            playback.Animation.Kind,
            playback.OffsetXFactor,
            playback.OffsetYFactor);
        var first = trajectory.Frames[0];
        var middle = trajectory.Frames[1];
        var middleKeyTime = SlideShowPlaybackPlanner.InvertHostTimingEasing(
            middle.Progress,
            Acceleration,
            Deceleration);
        var timeline = AvaloniaSlideShowAnimationTiming.BuildTrajectoryTimeline(
            trajectory,
            Acceleration,
            Deceleration);

        var atMiddleKey = AvaloniaSlideShowAnimationTiming.SampleTrajectory(
            timeline,
            middleKeyTime);
        atMiddleKey.NormalizedX.Should().BeApproximately(middle.NormalizedX, 1e-9);
        atMiddleKey.NormalizedY.Should().BeApproximately(middle.NormalizedY, 1e-9);

        var halfwayToMiddleKey = middleKeyTime / 2;
        var spline = middle.StoryboardSpline;
        spline.Should().NotBeNull();
        var expectedSplineProgress = SampleKeySpline(
            spline!.ControlPoint1X,
            spline.ControlPoint1Y,
            spline.ControlPoint2X,
            spline.ControlPoint2Y,
            0.5);
        var expected = (
            X: Lerp(first.NormalizedX, middle.NormalizedX, expectedSplineProgress),
            Y: Lerp(first.NormalizedY, middle.NormalizedY, expectedSplineProgress));
        var actual = AvaloniaSlideShowAnimationTiming.SampleTrajectory(
            timeline,
            halfwayToMiddleKey);

        actual.NormalizedX.Should().BeApproximately(expected.X, 1e-9);
        actual.NormalizedY.Should().BeApproximately(expected.Y, 1e-9);

        var oldGlobalProgressSample = SlideShowAnimationEffectFramePlanner.SampleSmooth(
            trajectory,
            SlideShowPlaybackPlanner.ApplyHostTimingEasing(
                halfwayToMiddleKey,
                Acceleration,
                Deceleration));
        Math.Abs(actual.NormalizedY - oldGlobalProgressSample.NormalizedY)
            .Should().BeGreaterThan(1e-3,
                "WPF retimes trajectory key times and preserves their interpolation instead of easing global elapsed progress");
    }

    [Fact]
    public void Repeated_color_pass_reuses_one_persistent_overlay()
    {
        var cache = new SlideShowColorOverlayCache();
        var parent = new global::Avalonia.Controls.Canvas();
        var target = new global::Avalonia.Controls.Border();
        var created = 0;
        global::Avalonia.Controls.Shapes.Rectangle Create()
        {
            created++;
            return new global::Avalonia.Controls.Shapes.Rectangle();
        }

        var forward = cache.GetOrCreate(target, parent, Create);
        var reverse = cache.GetOrCreate(target, parent, Create);
        reverse.Should().BeSameAs(forward);
        parent.Children.Should().ContainSingle();
        created.Should().Be(1);
        parent.Children.Remove(forward);
        cache.GetOrCreate(target, parent, Create).Should().NotBeSameAs(forward);
        created.Should().Be(2);
    }

    [Fact]
    public void Reversed_color_overlay_samples_original_clock_at_partial_endpoint()
    {
        var plan = SlideShowPlaybackPlanner.PlanShapeAnimation(new ShapeAnimation
        {
            Kind = AnimationKind.Emphasis, Preset = AnimationPreset.ColorPulse, DurationMs = 400
        }, 0) with { ReverseScalarPass = true, PassProgressLimit = 0.5 };
        var from = global::Avalonia.Media.Color.FromArgb(255, 0, 0, 0);
        var to = global::Avalonia.Media.Color.FromArgb(255, 200, 100, 40);
        var progress = SlideShowRepeatTiming.ScalarProgress(plan, 0.5);
        AvaloniaSlideShowAnimationTiming.SampleColorKeyframes([(from, 0), (to, 1)], progress)
            .Should().Be(global::Avalonia.Media.Color.FromArgb(255, 150, 75, 30));
    }

    [Fact]
    public void Color_keyframe_sampling_matches_wpf_linear_color_interpolation()
    {
        var from = global::Avalonia.Media.Color.FromArgb(255, 0, 20, 40);
        var to = global::Avalonia.Media.Color.FromArgb(255, 100, 180, 240);

        var sampled = AvaloniaSlideShowAnimationTiming.SampleColorKeyframes(
            [(from, 0), (to, 1)],
            0.25);

        sampled.Should().Be(global::Avalonia.Media.Color.FromArgb(255, 25, 60, 90),
            "WPF uses LinearColorKeyFrame, while easing each Avalonia segment changes authored playback timing");
    }

    private static double Lerp(double from, double to, double progress) =>
        from + (to - from) * progress;

    private static double SampleKeySpline(
        double controlPoint1X,
        double controlPoint1Y,
        double controlPoint2X,
        double controlPoint2Y,
        double progress)
    {
        var low = 0.0;
        var high = 1.0;
        for (var iteration = 0; iteration < 40; iteration++)
        {
            var parameter = (low + high) / 2;
            if (CubicBezier(parameter, controlPoint1X, controlPoint2X) < progress)
                low = parameter;
            else
                high = parameter;
        }

        return CubicBezier((low + high) / 2, controlPoint1Y, controlPoint2Y);
    }

    private static double CubicBezier(double parameter, double control1, double control2)
    {
        var inverse = 1 - parameter;
        return 3 * inverse * inverse * parameter * control1
            + 3 * inverse * parameter * parameter * control2
            + parameter * parameter * parameter;
    }
}
