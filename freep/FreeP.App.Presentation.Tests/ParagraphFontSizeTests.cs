using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class ParagraphFontSizeTests
{
    [Theory]
    [InlineData(AnimationPreset.Grow, 1.5, 36)]
    [InlineData(AnimationPreset.Shrink, 0.75, 18)]
    public void ExplicitParagraphSizeReplacesOnlySelectedRuns(AnimationPreset preset, double multiplier, double expected)
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        var shape = new SlideShape { Id = 7, Kind = SlideShapeKind.AutoShape,
            TextBody = new TextBody { Paragraphs = {
                new Paragraph { Runs = { new Run { Text = "First" } } },
                new Paragraph { Runs = { new Run { Text = "Second", FontSizePt = 24 } } } } } };
        slide.Shapes.Add(shape);
        var animation = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Emphasis, Preset = preset,
            ParagraphRangeStart = 1, ParagraphRangeEnd = 1,
            PreservedNumericBehaviorXml = FormattableString.Invariant($"<p:anim xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\" to=\"{multiplier}\"><p:attrName>style.fontSize</p:attrName></p:anim>") };
        slide.Animations.Add(animation);
        var rendered = new List<SlideShape>();
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var layers = new List<SlideShowAnimationOverlayElementPlan>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
            s => { rendered.Add(s); return new object(); }, (_, p) => { layers.Add(p); return new object(); },
            _ => { }, targets, new HashSet<uint>());
        Assert.Single(rendered, s => s.TextBody?.Paragraphs[1].Runs[0].FontSizePt == expected);
        Assert.Equal(24, shape.TextBody!.Paragraphs[1].Runs[0].FontSizePt);
        var ops = SlideShowAnimationStepRendererPlanner.BuildOperations(Assert.Single(SlideShowController.BuildSteps(slide)), deck, targets.BuildAvailability());
        Assert.Equal(2, ops.Count);
        Assert.Equal(SlideShowAnimationPlaybackTargetKind.ParagraphRangeOriginal, ops[0].TargetKind);
        Assert.True(ops[0].Playback.HideOriginalTextLayer);
        Assert.False(ops[1].Playback.HideOriginalTextLayer);
        Assert.NotSame(targets.Resolve(ops[0]), targets.Resolve(ops[1]));
        Assert.Equal(0, Assert.Single(layers, p => p.TargetKind == SlideShowAnimationPlaybackTargetKind.ParagraphRange).InitialOpacity);
        shape.TextBody.Paragraphs[1].Runs[0].FontSizePt = null;
        targets.Clear();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
            _ => new object(), (_, _) => new object(), _ => { }, targets, new HashSet<uint>());
        Assert.DoesNotContain(SlideShowAnimationStepRendererPlanner.BuildOperations(Assert.Single(SlideShowController.BuildSteps(slide)), deck, targets.BuildAvailability()),
            op => op.TargetKind == SlideShowAnimationPlaybackTargetKind.ParagraphRangeOriginal);
    }
}
