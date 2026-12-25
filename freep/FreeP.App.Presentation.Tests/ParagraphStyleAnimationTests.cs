using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class ParagraphStyleAnimationTests
{
    [Theory]
    [InlineData(AnimationPreset.Bold)]
    [InlineData(AnimationPreset.Underline)]
    public void ParagraphStyleUsesSeparateStyledLayer(AnimationPreset preset)
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        var shape = new SlideShape { Id = 7, Kind = SlideShapeKind.AutoShape,
            TextBody = new TextBody { Paragraphs = {
                new Paragraph { Runs = { new Run { Text = "First" } } },
                new Paragraph { Runs = { new Run { Text = "Second" } } } } } };
        slide.Shapes.Add(shape);
        var animation = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Emphasis, Preset = preset,
            ParagraphRangeStart = 1, ParagraphRangeEnd = 1 };
        slide.Animations.Add(animation);
        var rendered = new List<SlideShape>();
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var elements = new List<SlideShowAnimationOverlayElementPlan>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
            s => { rendered.Add(s); return new object(); },
            (_, p) => { elements.Add(p); return new object(); }, _ => { }, targets, new HashSet<uint>());
        var styled = Assert.Single(rendered, s => s.TextBody?.Paragraphs[1].Runs.Any(r =>
            preset == AnimationPreset.Bold ? r.Bold == true : r.Underline == true) == true);
        Assert.All(styled.TextBody!.Paragraphs[0].Runs, r => Assert.Equal(0, r.Color!.Alpha));
        Assert.All(shape.TextBody!.Paragraphs.SelectMany(p => p.Runs), r => Assert.False(
            (preset == AnimationPreset.Bold ? r.Bold : r.Underline) == true));
        Assert.Equal(0, Assert.Single(elements, e => e.TargetKind == SlideShowAnimationPlaybackTargetKind.ParagraphRange).InitialOpacity);
        var op = Assert.Single(SlideShowAnimationStepRendererPlanner.BuildOperations(
            Assert.Single(SlideShowController.BuildSteps(slide)), deck, targets.BuildAvailability()));
        Assert.Equal(SlideShowAnimationPlaybackTargetKind.ParagraphRange, op.TargetKind);
        Assert.NotNull(targets.Resolve(op));
    }
}
