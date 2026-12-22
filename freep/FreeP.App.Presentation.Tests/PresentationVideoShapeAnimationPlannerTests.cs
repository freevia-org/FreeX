using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationVideoShapeAnimationPlannerTests
{
    [Fact]
    public void CharacterRangesSampleIndependentlyWithoutChangingTheBody()
    {
        var slide = SlideWithShapes(1);
        slide.Shapes[0].Text = "ABCD";
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, CharacterRangeStart = 0, CharacterRangeEnd = 1,
            Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade, DurationMs = 400
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, CharacterRangeStart = 2, CharacterRangeEnd = 3,
            Kind = AnimationKind.Entrance, Preset = AnimationPreset.Appear,
            Trigger = AnimationTrigger.WithPrevious, DurationMs = 400
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, CharacterRangeStart = 0, CharacterRangeEnd = 1,
            Kind = AnimationKind.Exit, Preset = AnimationPreset.Fade,
            Trigger = AnimationTrigger.AfterPrevious, DurationMs = 400
        });
        var plan = Plan(slide);
        Assert.True(plan.CanRender, string.Join("; ", plan.Diagnostics));
        var initial = State(plan, 0, 1);
        Assert.Equal(1, initial.Opacity);
        Assert.Equal(0, initial.CharacterRanges[0].Opacity);
        var middle = State(plan, 200, 1);
        Assert.Equal(0.5, middle.CharacterRanges[0].Opacity, 3);
        Assert.Equal(1, middle.CharacterRanges[1].Opacity);
        Assert.Equal(0.5, State(plan, 600, 1).CharacterRanges[0].Opacity, 3);
        Assert.Equal(0, State(plan, 900, 1).CharacterRanges[0].Opacity);
        Assert.Equal(1, State(plan, 900, 1).CharacterRanges[1].Opacity);
        Assert.Contains(200, plan.SampleOffsetsMs);
    }

    [Fact]
    public void CharacterTargetsRejectEffectRenderedText()
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        var shape = new SlideShape { Id = 777, ExtentCxEmu = 500 * 9525, ExtentCyEmu = 100 * 9525 };
        shape.Text = "ABCD";
        slide.Shapes.Add(shape);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 777, CharacterRangeStart = 0, CharacterRangeEnd = 1,
            Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade
        });
        Assert.True(PresentationVideoShapeAnimationPlanner.Plan(slide, 2000, 800, 600, 120, deck).CanRender);

        shape.TextBody!.Paragraphs[0].Runs[0].TextShadow = new RunTextShadow();
        var plan = PresentationVideoShapeAnimationPlanner.Plan(slide, 2000, 800, 600, 120, deck);
        Assert.False(plan.CanRender);
        Assert.Contains(plan.Diagnostics, d => d.ShapeId == 777 && d.Reason.Contains("layout"));
    }

    [Theory]
    [InlineData(0, 1, 1, 2, AnimationPreset.Fade)]
    [InlineData(0, 1, 2, 3, AnimationPreset.FlyIn)]
    [InlineData(0, 1, 3, 5, AnimationPreset.Appear)]
    [InlineData(0, 1, 2, 2, AnimationPreset.Wipe)]
    public void InvalidOrOverlappingCharacterTargetsAreRejected(
        int firstStart, int firstEnd, int secondStart, int secondEnd, AnimationPreset preset)
    {
        var slide = SlideWithShapes(1);
        slide.Shapes[0].Text = "ABCD";
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, CharacterRangeStart = (uint)firstStart, CharacterRangeEnd = (uint)firstEnd,
            Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, CharacterRangeStart = (uint)secondStart, CharacterRangeEnd = (uint)secondEnd,
            Kind = AnimationKind.Entrance, Preset = preset
        });
        var plan = Plan(slide);
        Assert.False(plan.CanRender);
        Assert.NotEmpty(plan.Diagnostics);
    }

    [Fact]
    public void WholeShapeAndCharacterTracksCannotBeSilentlyCombined()
    {
        var slide = SlideWithShapes(1);
        slide.Shapes[0].Text = "AB";
        slide.Animations.Add(new ShapeAnimation { ShapeId = 1, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Exit, Preset = AnimationPreset.Appear,
            CharacterRangeStart = 0, CharacterRangeEnd = 0
        });
        Assert.False(Plan(slide).CanRender);
    }

    [Fact]
    public void CharacterClipsRejectFailedOrOverlappingNativeMeasurements()
    {
        var slide = SlideWithShapes(1);
        slide.Shapes[0].Text = "ABCD";
        var state = new PresentationVideoShapeAnimationState(1, 1, 0, 0, 1, 1)
        {
            CharacterRanges = [new(0, 1, 0), new(2, 3, 0.5)]
        };
        using var valid = new SlideShowCharacterRangeMeasure((_, start, _) =>
            [new(start == 0 ? 10 : 30, 10, 10, 10)]);
        var clips = PresentationVideoCharacterClips.Resolve(slide, state, valid, 50, 30);
        Assert.Equal(2, clips.Ranges.Count);
        Assert.Equal(0.5, clips.Ranges[1].Opacity);
        Assert.Equal(1300, clips.Unanimated.Sum(r => r.Width * r.Height));

        using var overlap = new SlideShowCharacterRangeMeasure((_, _, _) => [new(10, 10, 10, 10)]);
        using var missing = new SlideShowCharacterRangeMeasure((_, _, _) => null);
        Assert.Throws<PresentationVideoCharacterMeasurementException>(() => PresentationVideoCharacterClips.Resolve(slide, state, overlap, 50, 30));
        Assert.Throws<PresentationVideoCharacterMeasurementException>(() => PresentationVideoCharacterClips.Resolve(slide, state, missing, 50, 30));
    }

    [Fact]
    public void ComposedUnsupportedTextLayoutIsRejectedBeforeRendering()
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        var shape = new SlideShape { Id = 777, ExtentCxEmu = 500 * 9525, ExtentCyEmu = 100 * 9525 };
        shape.Text = "AB\tCD";
        slide.Shapes.Add(shape);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 777, CharacterRangeStart = 0, CharacterRangeEnd = 1,
            Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade
        });
        var plan = PresentationVideoShapeAnimationPlanner.Plan(slide, 2000, 800, 600, 120, deck);
        Assert.False(plan.CanRender);
        Assert.Contains(plan.Diagnostics, d => d.Reason.Contains("layout"));
    }

    [Theory]
    [InlineData("isometricTopUp", false)]
    [InlineData("isometricRightUp", false)]
    [InlineData("orthographicFront", true)]
    public void CharacterTargetsRejectNonidentityTextProjection(string camera, bool supported)
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        var shape = new SlideShape
        {
            Id = 777, ExtentCxEmu = 500 * 9525, ExtentCyEmu = 100 * 9525,
            Effects = new ShapeEffects { Scene3d = new Scene3dInfo { CameraPreset = camera } }
        };
        shape.Text = "ABCD";
        slide.Shapes.Add(shape);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 777, CharacterRangeStart = 0, CharacterRangeEnd = 1,
            Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade
        });
        var plan = PresentationVideoShapeAnimationPlanner.Plan(slide, 2000, 800, 600, 120, deck);
        Assert.Equal(supported, plan.CanRender);
        Assert.Equal(supported, PresentationVideoShapeAnimationPlanner.Plan(slide, 2000, 800, 600, 120).CanRender);
        if (!supported) Assert.Contains(plan.Diagnostics, d => d.Reason.Contains("layout"));
    }

    [Fact]
    public void EntranceAndExitUseSlideshowStepTimingAndPreserveVisibility()
    {
        var slide = SlideWithShapes(1, 2);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade,
            Trigger = AnimationTrigger.OnClick, DelayMs = 100, DurationMs = 400
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 2, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Appear,
            Trigger = AnimationTrigger.WithPrevious, DelayMs = 200, DurationMs = 100
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Exit, Preset = AnimationPreset.Fade,
            Trigger = AnimationTrigger.AfterPrevious, DelayMs = 100, DurationMs = 400
        });

        var plan = Plan(slide);
        Assert.True(plan.CanRender);
        Assert.Equal(0, State(plan, 0, 1).Opacity);
        Assert.Equal(0.5, State(plan, 300, 1).Opacity, 3);
        Assert.Equal(1, State(plan, 550, 1).Opacity, 3);
        Assert.Equal(0.5, State(plan, 800, 1).Opacity, 3);
        Assert.Equal(0, State(plan, 1000, 1).Opacity);
        Assert.Equal(0, State(plan, 100, 2).Opacity);
        Assert.Equal(1, State(plan, 250, 2).Opacity);
        Assert.Contains(800, plan.SampleOffsetsMs);
    }

    [Fact]
    public void MotionUsesSlideDimensionsAndComposesWithFade()
    {
        var slide = SlideWithShapes(1);
        var path = new MotionPath();
        path.Segments.Add(MotionPathSegment.MoveTo(0, 0));
        path.Segments.Add(MotionPathSegment.LineTo(0.5, 0.25));
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade,
            Trigger = AnimationTrigger.OnClick, DurationMs = 1000
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Motion, Motion = path,
            Trigger = AnimationTrigger.WithPrevious, DurationMs = 1000
        });

        var plan = Plan(slide);
        Assert.True(plan.CanRender);
        var middle = State(plan, 500, 1);
        Assert.Equal(0.5, middle.Opacity, 3);
        Assert.Equal(200, middle.TranslateXDip, 3);
        Assert.Equal(75, middle.TranslateYDip, 3);
        Assert.Equal(400, State(plan, 1000, 1).TranslateXDip, 3);
        Assert.Equal(1, State(plan, 1000, 1).Opacity);
    }

    [Fact]
    public void ClickStepsAdvanceAfterAllConcurrentEntriesAndRespectSlideCutoff()
    {
        var slide = SlideWithShapes(1, 2, 3);
        slide.Animations.Add(new ShapeAnimation { ShapeId = 1, Preset = AnimationPreset.Fade, DurationMs = 100 });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 2, Preset = AnimationPreset.Fade, Trigger = AnimationTrigger.WithPrevious, DurationMs = 600
        });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 3, Preset = AnimationPreset.Fade, DurationMs = 400 });
        var plan = Plan(slide, 800);
        Assert.True(plan.CanRender);
        Assert.Equal(0, State(plan, 599, 3).Opacity);
        Assert.Equal(0.25, State(plan, 700, 3).Opacity, 3);
        Assert.All(plan.SampleOffsetsMs, offset => Assert.InRange(offset, 0, 799));
        Assert.Equal(799, plan.SampleOffsetsMs[^1]);
    }

    [Fact]
    public void UnsupportedOrConflictingTracksInvalidateRatherThanSilentlyDrop()
    {
        var slide = SlideWithShapes(1);
        slide.Animations.Add(new ShapeAnimation { ShapeId = 1, CharacterRangeStart = 0 });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 1, TriggerShapeId = 2 });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 99 });
        var plan = Plan(slide);
        Assert.False(plan.CanRender);
        Assert.Equal(3, plan.Diagnostics.Count);
        Assert.Empty(plan.SampleOffsetsMs);
        Assert.Throws<InvalidOperationException>(() => plan.SampleAt(0));

        slide.Animations.Clear();
        slide.Animations.Add(new ShapeAnimation { ShapeId = 1, Preset = AnimationPreset.Fade });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Preset = AnimationPreset.Fade, Trigger = AnimationTrigger.WithPrevious
        });
        Assert.False(Plan(slide).CanRender);
    }

    [Fact]
    public void BudgetFailureIsExplicitAndStaticSlidesNeedOneSample()
    {
        var slide = SlideWithShapes(1);
        var empty = Plan(slide, budget: 1);
        Assert.True(empty.CanRender);
        Assert.Equal(new[] { 0 }, empty.SampleOffsetsMs);
        Assert.Empty(empty.SampleAt(0));
        slide.Animations.Add(new ShapeAnimation { ShapeId = 1, Preset = AnimationPreset.Fade });
        var limited = Plan(slide, budget: 2);
        Assert.False(limited.CanRender);
        Assert.Contains("budget", limited.Diagnostics[0].Reason);
        Assert.Empty(limited.SampleOffsetsMs);
    }

    [Fact]
    public void InfiniteRepeatCannotAutomaticallyAdvanceToAnotherClick()
    {
        var slide = SlideWithShapes(1, 2);
        slide.Animations.Add(new ShapeAnimation { ShapeId = 1, Preset = AnimationPreset.Fade, RepeatIndefinitely = true });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 2, Preset = AnimationPreset.Fade });
        Assert.False(Plan(slide).CanRender);
    }

    [Fact]
    public void ReversedRepeatUsesTheSlideshowEndpoint()
    {
        var slide = SlideWithShapes(1);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Preset = AnimationPreset.Fade, DurationMs = 400,
            RepeatCount = 2, AutoReverse = true
        });
        var plan = Plan(slide);
        Assert.True(plan.CanRender);
        Assert.Equal(1, State(plan, 400, 1).Opacity, 3);
        Assert.Equal(0.5, State(plan, 600, 1).Opacity, 3);
        Assert.Equal(0, State(plan, 800, 1).Opacity, 3);
        Assert.Contains(800, plan.SampleOffsetsMs);
        Assert.Contains(200, plan.SampleOffsetsMs);
        Assert.Contains(600, plan.SampleOffsetsMs);
        Assert.False(Plan(slide, budget: 3).CanRender);
    }

    [Fact]
    public void FlyAndZoomSampleTheSharedPlaybackGeometry()
    {
        var slide = SlideWithShapes(1, 2);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Preset = AnimationPreset.FlyIn,
            Direction = AnimationDirection.Left, DurationMs = 400
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 2, Preset = AnimationPreset.Zoom,
            Trigger = AnimationTrigger.WithPrevious, DurationMs = 400
        });
        var plan = Plan(slide);
        Assert.True(plan.CanRender);
        foreach (var animation in slide.Animations)
        {
            var playback = SlideShowPlaybackPlanner.PlanShapeAnimation(animation, 0);
            var expected = SlideShowPlaybackFramePlanner.PlanFrame(playback, 200, 800, 600);
            var actual = State(plan, 200, animation.ShapeId);
            Assert.Equal(expected.TranslateXDip, actual.TranslateXDip, 3);
            Assert.Equal(expected.TranslateYDip, actual.TranslateYDip, 3);
            Assert.Equal(expected.ScaleX, actual.ScaleX, 3);
            Assert.Equal(expected.ScaleY, actual.ScaleY, 3);
        }
    }

    [Fact]
    public void EmptyMotionAndUnmodeledEffectsAreNotTreatedAsStatic()
    {
        var slide = SlideWithShapes(1, 2);
        slide.Animations.Add(new ShapeAnimation { ShapeId = 1, Kind = AnimationKind.Motion, Motion = new MotionPath() });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 2, Preset = AnimationPreset.Wipe });
        var plan = Plan(slide);
        Assert.False(plan.CanRender);
        Assert.Equal(2, plan.Diagnostics.Count);
    }

    [Fact]
    public void InvalidInputsAreRejected()
    {
        var slide = SlideWithShapes();
        Assert.Throws<ArgumentOutOfRangeException>(() => Plan(slide, duration: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => Plan(slide, budget: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PresentationVideoShapeAnimationPlanner.Plan(slide, 1000, double.NaN, 600, 10));
        var plan = Plan(slide);
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.SampleAt(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.SampleAt(2001));
    }

    private static Slide SlideWithShapes(params uint[] ids)
    {
        var slide = new Slide();
        foreach (var id in ids)
            slide.Shapes.Add(new SlideShape { Id = id });
        return slide;
    }

    private static PresentationVideoShapeAnimationPlan Plan(Slide slide, int duration = 2000, int budget = 120) =>
        PresentationVideoShapeAnimationPlanner.Plan(slide, duration, 800, 600, budget);

    private static PresentationVideoShapeAnimationState State(PresentationVideoShapeAnimationPlan plan, int time, uint id) =>
        Assert.Single(plan.SampleAt(time), state => state.ShapeId == id);
}
