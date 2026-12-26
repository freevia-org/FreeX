using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class SlideShowBrushUnderlinePlannerTests
{
    private static (SlideShape Shape, ShapeAnimation Animation) Create()
    {
        var shape = new SlideShape { Id = 7, Kind = SlideShapeKind.AutoShape,
            TextBody = new TextBody { Paragraphs = { new Paragraph { Runs = { new Run { Text = "Brush text" } } } } } };
        var animation = PresentationAnimationCommandPlanner.BuildUnderlineAnimation(7);
        return (shape, animation);
    }

    private static IReadOnlyList<LayoutRect> Measure(SlideShape _, uint start, uint end) =>
        [new LayoutRect(start * 10, 20, 10, 18)];

    [Fact]
    public void WrappedLinesKeepSequentialTimingAndRejectOverlappingOrReverseLines()
    {
        var (shape, animation) = Create();
        IReadOnlyList<LayoutRect> Wrapped(SlideShape _, uint start, uint end) =>
            [new((start % 5) * 10, 20 + (start / 5) * 20, 10, 18)];
        var letters = SlideShowBrushUnderlinePlanner.Plan(shape, animation, Wrapped)!;
        Assert.Equal(10, letters.Count);
        Assert.Equal(20, letters[0].Bounds.Y);
        Assert.Equal(40, letters[5].Bounds.Y);
        Assert.True(letters[5].DelayMs > letters[4].DelayMs);
        Assert.Null(SlideShowBrushUnderlinePlanner.Plan(shape, animation, (_, i, _) =>
            [new((i % 5) * 10, 20 + (i / 5) * 10, 10, 18)]));
        Assert.Null(SlideShowBrushUnderlinePlanner.Plan(shape, animation, (_, i, _) =>
            [new((i % 5) * 10, 40 - (i / 5) * 20, 10, 18)]));
    }

    [Fact]
    public void NativeLetterIntervalPreservesOffsetsAndExplicitTarget()
    {
        var (shape, animation) = Create();
        animation.DurationMs = 1000;
        animation.CharacterRangeStart = 2;
        animation.CharacterRangeEnd = 5;
        var letters = SlideShowBrushUnderlinePlanner.Plan(shape, animation, Measure)!;
        Assert.Equal(new uint[] { 2, 3, 4, 5 }, letters.Select(l => l.Offset));
        Assert.Equal(new[] { 0, 40, 80, 120 }, letters.Select(l => l.DelayMs));
        Assert.Equal(new LayoutRect(20, 20, 10, 18), letters[0].Bounds);
        Assert.False(shape.TextBody!.Paragraphs[0].Runs[0].Underline);
    }

    [Fact]
    public void RejectsUnsupportedIterationLayoutAndTiming()
    {
        var (shape, animation) = Create();
        animation.PreservedIterationXml = "<broken";
        Assert.Null(SlideShowBrushUnderlinePlanner.Plan(shape, animation, Measure));
        animation = PresentationAnimationCommandPlanner.BuildUnderlineAnimation(7);
        string iteration = animation.PreservedIterationXml!;
        foreach (string backwards in new[] { "1", "true", "invalid" })
        {
            animation.PreservedIterationXml = iteration.Replace("type=\"lt\"", $"type=\"lt\" backwards=\"{backwards}\"");
            Assert.Null(SlideShowBrushUnderlinePlanner.Plan(shape, animation, Measure));
        }
        animation.PreservedIterationXml = iteration.Replace("type=\"lt\"", "type=\"lt\" backwards=\"0\"");
        Assert.NotNull(SlideShowBrushUnderlinePlanner.Plan(shape, animation, Measure));
        Assert.Null(SlideShowBrushUnderlinePlanner.Plan(shape, animation, (_, i, _) => [new(i * 10, i == 2 ? 40 : 20, 10, 18)]));
        shape.RotationDeg = 15;
        Assert.Null(SlideShowBrushUnderlinePlanner.Plan(shape, animation, Measure));
        shape.RotationDeg = 0;
        shape.TextBody!.Paragraphs[0].RightToLeft = true;
        Assert.Null(SlideShowBrushUnderlinePlanner.Plan(shape, animation, Measure));
        shape.TextBody.Paragraphs[0].RightToLeft = null;
        animation.Acceleration = 10000;
        Assert.Null(SlideShowBrushUnderlinePlanner.Plan(shape, animation, Measure));
        animation.Acceleration = null;
        animation.RepeatIndefinitely = true;
        Assert.Null(SlideShowBrushUnderlinePlanner.Plan(shape, animation, Measure));
    }

    [Fact]
    public void MaterializedLayersProduceIndependentTimedOperations()
    {
        var (shape, animation) = Create();
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        slide.Shapes.Add(shape);
        slide.Animations.Add(animation);
        var plan = SlideShowAnimationOverlayPlanner.Build(deck, slide);
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var nodes = new List<object>();
        var suppressed = new HashSet<uint>();
        SlideShowAnimationOverlayMaterializer.Materialize(plan, _ => new object(), (_, _) => new object(),
            nodes.Add, targets, suppressed, measureCharacters: Measure);
        Assert.Contains(7u, suppressed);
        var steps = SlideShowController.BuildSteps(slide);
        var operations = SlideShowAnimationStepRendererPlanner.BuildOperations(Assert.Single(steps), deck, targets.BuildAvailability());
        Assert.Equal(shape.PlainText.Length * 2, operations.Count);
        Assert.All(operations, op => Assert.NotNull(targets.Resolve(op)));
        Assert.True(operations[0].Playback.BrushUnderlineHideOriginal);
        Assert.False(operations[1].Playback.BrushUnderlineHideOriginal);
        Assert.True(operations[2].Playback.DelayMs > operations[0].Playback.DelayMs);
    }

    [Fact]
    public void DefaultIntervalContinuesPastBaseDurationAndDelaysAfterPrevious()
    {
        var (shape, animation) = Create();
        shape.TextBody!.Paragraphs[0].Runs[0].Text = new string('A', 60);
        animation.DurationMs = 500;
        Assert.True(SlideShowBrushUnderlinePlanner.TryPlanTiming(shape, animation, out var timing));
        Assert.Equal(1180, timing!.OffsetsMs[^1]);
        Assert.Equal(1680, timing.DurationMs);
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        slide.Shapes.Add(shape);
        slide.Animations.Add(animation);
        var next = PresentationAnimationCommandPlanner.BuildUnderlineAnimation(8);
        next.Trigger = AnimationTrigger.AfterPrevious;
        next.DelayMs = 25;
        slide.Animations.Add(next);
        var diagnostics = new List<SlideShowBrushUnderlineDiagnostic>();
        var targets = new SlideShowAnimationTargetRegistry<object>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
            _ => new object(), (_, _) => new object(), _ => { }, targets, new HashSet<uint>(),
            measureCharacters: (_, _, _) => null, reportBrushDiagnostic: diagnostics.Add);
        Assert.Equal(7u, Assert.Single(diagnostics).ShapeId);
        Assert.Empty(targets.BuildAvailability().BrushUnderlineOffsets);
        // The fallback still occupies the authored interval, regardless of host measurement.
        Assert.Equal(1705, SlideShowController.BuildSteps(slide)[0].Entries[1].StartDelayMs);
        var preview = new SlideShowController([slide], 0);
        Assert.True(preview.StartAtAnimationIndex(0));
        Assert.Equal(1705, preview.CurrentSteps[0].Entries[1].StartDelayMs);

        var preceding = PresentationAnimationCommandPlanner.BuildUnderlineAnimation(9);
        preceding.PreservedIterationXml = null;
        animation.Trigger = AnimationTrigger.AfterPrevious;
        slide.Animations.Insert(0, preceding);
        preview = new SlideShowController([slide], 0);
        Assert.True(preview.StartAtAnimationIndex(0));
        Assert.Equal(2205, preview.CurrentSteps[0].Entries[2].StartDelayMs);
    }

    [Fact]
    public void UnderlineOffPreservesMixedRunFontsAndOtherFormatting()
    {
        var (shape, animation) = Create();
        var runs = shape.TextBody!.Paragraphs[0].Runs;
        runs[0].Underline = true;
        runs[0].FontFamily = "Aptos";
        runs.Add(new Run { Text = " second", FontFamily = "Georgia", Bold = true });
        animation.PreservedFontStyleBehaviorXml = animation.PreservedFontStyleBehaviorXml!.Replace("val=\"true\"", "val=\"false\"");
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        slide.Shapes.Add(shape);
        slide.Animations.Add(animation);
        var rendered = new List<SlideShape>();
        var diagnostics = new List<SlideShowBrushUnderlineDiagnostic>();
        SlideShowAnimationOverlayMaterializer.Materialize<SlideShowAnimationOverlayElementPlan, SlideShape>(
            SlideShowAnimationOverlayPlanner.Build(deck, slide), s => { rendered.Add(s); return s; }, (_, p) => p,
            _ => { }, new(), new HashSet<uint>(), measureCharacters: Measure, reportBrushDiagnostic: diagnostics.Add);
        Assert.Empty(diagnostics);
        Assert.Equal(3, rendered.Count);
        var styled = rendered[2].TextBody!.Paragraphs[0].Runs;
        Assert.All(styled, r => Assert.False(r.Underline));
        Assert.Equal(new[] { "Aptos", "Georgia" }, styled.Select(r => r.FontFamily));
        Assert.True(styled[1].Bold);
        Assert.True(runs[0].Underline);
    }

    [Fact]
    public void UnsupportedMixedStyleAndMeasurementFailureReportFallback()
    {
        var (shape, animation) = Create();
        animation.PreservedFontStyleBehaviorXml = animation.PreservedFontStyleBehaviorXml!.Replace(
            "</p:attrNameLst>", "<p:attrName>style.fontWeight</p:attrName></p:attrNameLst>");
        Assert.Null(SlideShowBrushUnderlinePlanner.Plan(shape, animation, Measure));
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        slide.Shapes.Add(shape);
        slide.Animations.Add(animation);
        var diagnostics = new List<SlideShowBrushUnderlineDiagnostic>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
            _ => new object(), (_, _) => new object(), _ => { }, new(), new HashSet<uint>(),
            measureCharacters: (_, _, _) => null, reportBrushDiagnostic: diagnostics.Add);
        Assert.Equal(7u, Assert.Single(diagnostics).ShapeId);
    }
}
