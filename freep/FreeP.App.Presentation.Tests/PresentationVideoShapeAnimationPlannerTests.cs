using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationVideoShapeAnimationPlannerTests
{
    [Theory]
    [InlineData(AnimationPreset.Pulse)]
    [InlineData(AnimationPreset.Grow)]
    [InlineData(AnimationPreset.Shrink)]
    public void StandaloneScaleUsesSharedTimingAndRejectsComposition(AnimationPreset preset)
    {
        var slide = SlideWithShapes(1);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Emphasis, Preset = preset,
            DelayMs = 100, DurationMs = 400, RepeatCount = 2, AutoReverse = true
        });
        var plan = Plan(slide);
        Assert.True(plan.CanRender, string.Join("; ", plan.Diagnostics));
        var playback = SlideShowPlaybackPlanner.PlanShapeAnimation(slide.Animations[0], 100);
        foreach (int time in new[] { 0, 100, 200, 300, 500, 700, 900 })
        {
            var expected = SlideShowPlaybackFramePlanner.PlanFrame(playback, time, 800, 600);
            var actual = State(plan, time, 1);
            Assert.Equal(expected.ScaleX, actual.ScaleX, 6);
            Assert.Equal(expected.ScaleY, actual.ScaleY, 6);
            Assert.Equal(1, actual.Opacity);
        }
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Zoom, DurationMs = 200
        });
        Assert.False(Plan(slide).CanRender);
    }

    [Theory]
    [InlineData(AnimationPreset.Pulse)]
    [InlineData(AnimationPreset.Grow)]
    [InlineData(AnimationPreset.Shrink)]
    public void ScaleEmphasisComposesWithWholeShapeVisibility(AnimationPreset preset)
    {
        var slide = SlideWithShapes(1);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade, DurationMs = 400
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Emphasis, Preset = preset,
            Trigger = AnimationTrigger.WithPrevious, DelayMs = 100, DurationMs = 400
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Exit, Preset = AnimationPreset.Fade, DurationMs = 400
        });
        var plan = Plan(slide);
        Assert.True(plan.CanRender, string.Join("; ", plan.Diagnostics));
        var scale = SlideShowPlaybackPlanner.PlanShapeAnimation(slide.Animations[1], 100);
        foreach (int time in new[] { 0, 100, 200, 300, 400, 500, 700 })
        {
            var expected = SlideShowPlaybackFramePlanner.PlanFrame(scale, time, 800, 600);
            var actual = State(plan, time, 1);
            Assert.Equal(expected.ScaleX, actual.ScaleX, 6);
            Assert.Equal(expected.ScaleY, actual.ScaleY, 6);
        }
        Assert.Equal(0.5, State(plan, 200, 1).Opacity, 3);
        Assert.Equal(0.5, State(plan, 700, 1).Opacity, 3);
    }

    [Fact]
    public void IndefiniteZeroDurationSamplesAsAnInstantAndAllowsFollowingStep()
    {
        var slide = SlideWithShapes(1, 2);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade,
            DurationMs = 0, RepeatIndefinitely = true
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 2, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade,
            DurationMs = 100
        });
        var plan = Plan(slide);
        Assert.True(plan.CanRender, string.Join("; ", plan.Diagnostics));
        Assert.Equal(2000, plan.DurationMs);
        Assert.Equal(1, State(plan, 0, 1).Opacity);
        Assert.Equal(0.5, State(plan, 50, 2).Opacity, 3);
        Assert.Contains(100, plan.SampleOffsetsMs);
    }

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
    public void CharacterClipComplementIncludesSourceOutsideTheSlideThatRotatesIntoView()
    {
        var slide = SlideWithShapes(1);
        var state = new PresentationVideoShapeAnimationState(1, 1, 0, 0, 1, 1)
            { CharacterRanges = [new(0, 1, 0)] };
        using var measure = new SlideShowCharacterRangeMeasure((_, _, _) => [new(10, 10, 10, 10)]);
        // (x, y) maps to (40 - y, x); source (5, -5) is visible at (45, 5).
        var clips = PresentationVideoCharacterClips.Resolve(slide, state, measure, 50, 30, new(0, 1, -1, 0, 40, 0));
        Assert.Contains(clips.Unanimated, r => r.X <= 5 && r.X + r.Width > 5 && r.Y <= -5 && r.Y + r.Height > -5);
        Assert.Equal(1400, clips.Unanimated.Sum(r => r.Width * r.Height), 3);
        Assert.Throws<PresentationVideoCharacterMeasurementException>(() =>
            PresentationVideoCharacterClips.Resolve(slide, state, measure, 50, 30, new(0, 0, 0, 0, 0, 0)));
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
    public void StandaloneSpinUsesSlideshowTimingAndDoesNotFadeTheShape()
    {
        var slide = SlideWithShapes(1);
        var animation = new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Spin,
            EffectSubtype = "halfSpin", DelayMs = 100, DurationMs = 400,
            RepeatCount = 2, AutoReverse = true
        };
        slide.Animations.Add(animation);
        var plan = Plan(slide);
        Assert.True(plan.CanRender);
        Assert.Equal(0, State(plan, 0, 1).RotationDegrees);
        Assert.Equal(90, State(plan, 300, 1).RotationDegrees, 3);
        Assert.Equal(180, State(plan, 500, 1).RotationDegrees, 3);
        Assert.Equal(90, State(plan, 700, 1).RotationDegrees, 3);
        Assert.Equal(0, State(plan, 900, 1).RotationDegrees, 3);
        Assert.All(plan.SampleAt(300), state => Assert.Equal(1, state.Opacity));
        Assert.Contains(300, plan.SampleOffsetsMs);
    }

    [Fact]
    public void NativeSpinMustMatchTheModeledOption()
    {
        const string ns = "http://schemas.openxmlformats.org/presentationml/2006/main";
        string Rotation(string by, string duration = "500", string timing = "") => $"<p:childTnLst xmlns:p=\"{ns}\"><p:animRot by=\"{by}\"><p:cBhvr><p:cTn id=\"3\" dur=\"{duration}\" {timing}/><p:tgtEl><p:spTgt spid=\"1\"/></p:tgtEl></p:cBhvr></p:animRot></p:childTnLst>";
        var slide = SlideWithShapes(1);
        var animation = new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Spin,
            EffectSubtype = "halfSpin", PreservedSpinRotationXml = Rotation("10800000")
        };
        slide.Animations.Add(animation);
        Assert.True(Plan(slide).CanRender);
        animation.PreservedSpinRotationXml = Rotation("-10800000");
        Assert.False(Plan(slide).CanRender);
        animation.PreservedSpinRotationXml = Rotation("5400000");
        Assert.False(Plan(slide).CanRender);
        animation.PreservedSpinRotationXml = Rotation("10800000", "250");
        Assert.False(Plan(slide).CanRender);
        animation.PreservedSpinRotationXml = Rotation("10800000", timing: "repeatCount=\"2000\"");
        Assert.False(Plan(slide).CanRender);
        animation.PreservedSpinRotationXml = Rotation("10800000", timing: "autoRev=\"1\"");
        Assert.False(Plan(slide).CanRender);
        animation.PreservedSpinRotationXml = Rotation("10800000");
        animation.PreservedSpinDurationMs = 500;
        animation.DurationMs = 1000;
        Assert.True(Plan(slide).CanRender);
        animation.PreservedSpinRotationXml = "<broken";
        Assert.False(Plan(slide).CanRender);
    }

    [Fact]
    public void NativeSpinRejectsSubShapeTargets()
    {
        const string ns = "http://schemas.openxmlformats.org/presentationml/2006/main";
        var slide = SlideWithShapes(1);
        var animation = new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Spin, EffectSubtype = "halfSpin"
        };
        slide.Animations.Add(animation);
        foreach (var target in new[] { "graphicEl", "oleChartEl", "subSp", "txEl" })
        {
            animation.PreservedSpinRotationXml =
                $"<p:childTnLst xmlns:p=\"{ns}\"><p:animRot by=\"10800000\"><p:cBhvr><p:cTn id=\"3\" dur=\"500\"/><p:tgtEl><p:spTgt spid=\"1\"><p:{target}/></p:spTgt></p:tgtEl></p:cBhvr></p:animRot></p:childTnLst>";
            Assert.False(Plan(slide).CanRender);
        }
    }

    [Fact]
    public void RepeatedNonReversingSpinSamplesBeforeReset()
    {
        var slide = SlideWithShapes(1);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Spin,
            EffectSubtype = "halfSpin", DurationMs = 50, RepeatCount = 2
        });
        var plan = Plan(slide, budget: 20);
        Assert.True(plan.CanRender);
        Assert.Contains(49, plan.SampleOffsetsMs);
        Assert.Contains(50, plan.SampleOffsetsMs);
        Assert.Equal(176.4, State(plan, 49, 1).RotationDegrees, 3);
        Assert.Equal(0, State(plan, 50, 1).RotationDegrees, 3);
        Assert.False(Plan(slide, budget: plan.SampleOffsetsMs.Count - 1).CanRender);
    }

    [Fact]
    public void TwoSpinsRequireAngularCheckpointsEvenOnAShortTimeline()
    {
        var slide = SlideWithShapes(1);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Spin,
            EffectSubtype = "twoSpins", DurationMs = 50
        });
        var plan = Plan(slide, budget: 20);
        Assert.True(plan.CanRender);
        var angles = plan.SampleOffsetsMs.Select(t => State(plan, t, 1).RotationDegrees).ToArray();
        Assert.Contains(angles, angle => angle > 0 && angle < 180);
        Assert.True(angles.Zip(angles.Skip(1), (a, b) => Math.Abs(b - a)).All(delta => delta <= 90.00001));
        Assert.False(Plan(slide, budget: 3).CanRender);
    }

    [Fact]
    public void SpinComposesWithFadeAndMotionAtTheirOwnTimes()
    {
        var slide = SlideWithShapes(1, 2);
        var path = new MotionPath();
        path.Segments.Add(MotionPathSegment.MoveTo(0, 0));
        path.Segments.Add(MotionPathSegment.LineTo(0.5, 0.25));
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade, DurationMs = 400
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Motion, Motion = path,
            Trigger = AnimationTrigger.WithPrevious, DurationMs = 400
        });
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Spin,
            EffectSubtype = "halfSpin", Trigger = AnimationTrigger.WithPrevious, DelayMs = 100, DurationMs = 400
        });
        var plan = Plan(slide);
        Assert.True(plan.CanRender, string.Join("; ", plan.Diagnostics));
        var beforeSpin = State(plan, 100, 1);
        Assert.Equal(0.25, beforeSpin.Opacity, 3);
        Assert.Equal(0, beforeSpin.RotationDegrees, 3);
        var middle = State(plan, 300, 1);
        Assert.Equal(0.75, middle.Opacity, 3);
        Assert.Equal(300, middle.TranslateXDip, 3);
        Assert.Equal(112.5, middle.TranslateYDip, 3);
        Assert.Equal(90, middle.RotationDegrees, 3);
        var end = State(plan, 500, 1);
        Assert.Equal(1, end.Opacity);
        Assert.Equal(400, end.TranslateXDip, 3);
        Assert.Equal(180, end.RotationDegrees, 3);
        Assert.Contains(100, plan.SampleOffsetsMs);
        Assert.Contains(300, plan.SampleOffsetsMs);
    }

    [Fact]
    public void SpinComposesWithCharacterFadeWithoutFadingTheBody()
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
            ShapeId = 1, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Spin,
            EffectSubtype = "halfSpin", Trigger = AnimationTrigger.WithPrevious, DurationMs = 400
        });
        var plan = Plan(slide);
        Assert.True(plan.CanRender, string.Join("; ", plan.Diagnostics));
        var middle = State(plan, 200, 1);
        Assert.Equal(1, middle.Opacity);
        Assert.Equal(0.5, Assert.Single(middle.CharacterRanges).Opacity, 3);
        Assert.Equal(90, middle.RotationDegrees, 3);
        var shape = new DrawOp.Shape { SlideOwnedShapeId = 1, BoundsDip = new(10, 20, 80, 40) };
        Assert.True(PresentationVideoAnimationTimeline.TryGetTransform(shape,
            new Dictionary<uint, PresentationVideoShapeAnimationState> { [1] = middle }, out _, out var matrix));
        Assert.Equal(50, 50 * matrix.M11 + 40 * matrix.M21 + matrix.OffsetX, 3);
        Assert.Equal(40, 50 * matrix.M12 + 40 * matrix.M22 + matrix.OffsetY, 3);
        Assert.Equal(50, 60 * matrix.M11 + 40 * matrix.M21 + matrix.OffsetX, 3);
        Assert.Equal(50, 60 * matrix.M12 + 40 * matrix.M22 + matrix.OffsetY, 3);
    }

    [Fact]
    public void SpinPreservesFlyInTranslationAndVisibility()
    {
        var slide = SlideWithShapes(1);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Entrance, Preset = AnimationPreset.FlyIn,
            EffectSubtype = "fromLeft", DurationMs = 400
        });
        var baseline = Plan(slide);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Spin,
            EffectSubtype = "halfSpin", Trigger = AnimationTrigger.WithPrevious, DurationMs = 400
        });
        var mixed = Plan(slide);
        Assert.True(mixed.CanRender, string.Join("; ", mixed.Diagnostics));
        var expected = State(baseline, 200, 1);
        var actual = State(mixed, 200, 1);
        Assert.Equal(expected.Opacity, actual.Opacity, 3);
        Assert.Equal(expected.TranslateXDip, actual.TranslateXDip, 3);
        Assert.Equal(expected.TranslateYDip, actual.TranslateYDip, 3);
        Assert.Equal(90, actual.RotationDegrees, 3);
    }

    [Fact]
    public void AmbiguousSpinCombinationsAreRejected()
    {
        var slide = SlideWithShapes(1, 2);
        slide.Animations.Add(new ShapeAnimation { ShapeId = 1, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Spin });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 1, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Spin });
        Assert.False(Plan(slide).CanRender);
        slide.Animations[1].ShapeId = 2;
        Assert.True(Plan(slide).CanRender);
        slide.Animations[0].Preset = AnimationPreset.Teeter;
        Assert.False(Plan(slide).CanRender);
        slide.Animations[0].Preset = AnimationPreset.Spin;
        slide.Animations[1] = new ShapeAnimation { ShapeId = 1, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Zoom };
        Assert.True(Plan(slide).CanRender);
    }

    [Fact]
    public void DelayedSpinComposesWithZoomAcrossItsOwnTiming()
    {
        var slide = SlideWithShapes(1);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Zoom, DurationMs = 400
        });
        var zoom = Plan(slide);
        slide.Animations.Add(new ShapeAnimation
        {
            ShapeId = 1, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Spin,
            EffectSubtype = "halfSpin", Trigger = AnimationTrigger.WithPrevious, DelayMs = 100, DurationMs = 400
        });
        var mixed = Plan(slide);
        Assert.True(mixed.CanRender, string.Join("; ", mixed.Diagnostics));
        foreach (int time in new[] { 0, 100, 300, 400, 500 })
        {
            var expected = State(zoom, time, 1);
            var actual = State(mixed, time, 1);
            Assert.Equal(expected.Opacity, actual.Opacity, 3);
            Assert.Equal(expected.ScaleX, actual.ScaleX, 3);
            Assert.Equal(expected.ScaleY, actual.ScaleY, 3);
        }
        Assert.Equal(0, State(mixed, 100, 1).RotationDegrees, 3);
        Assert.Equal(90, State(mixed, 300, 1).RotationDegrees, 3);
        Assert.Equal(180, State(mixed, 500, 1).RotationDegrees, 3);
        Assert.Contains(100, mixed.SampleOffsetsMs);
        Assert.Contains(300, mixed.SampleOffsetsMs);
    }

    [Fact]
    public void SpinTransformRotatesAtTheOwnedDrawOperationCenter()
    {
        var shape = new DrawOp.Shape
        {
            SlideOwnedShapeId = 1, ShapeId = 1, BoundsDip = new(10, 20, 80, 40)
        };
        var state = new PresentationVideoShapeAnimationState(1, 1, 0, 0, 1, 1)
            { RotationDegrees = 90 };
        var states = new Dictionary<uint, PresentationVideoShapeAnimationState> { [1] = state };
        Assert.True(PresentationVideoAnimationTimeline.TryGetTransform(shape, states, out _, out var matrix));
        Assert.Equal(50, 50 * matrix.M11 + 40 * matrix.M21 + matrix.OffsetX, 3);
        Assert.Equal(40, 50 * matrix.M12 + 40 * matrix.M22 + matrix.OffsetY, 3);
        Assert.Equal(50, 60 * matrix.M11 + 40 * matrix.M21 + matrix.OffsetX, 3);
        Assert.Equal(50, 60 * matrix.M12 + 40 * matrix.M22 + matrix.OffsetY, 3);
        Assert.False(PresentationVideoAnimationTimeline.TryGetTransform(
            new DrawOp.Shape { ShapeId = 1, BoundsDip = shape.BoundsDip }, states, out _, out _));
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
