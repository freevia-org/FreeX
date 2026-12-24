using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class MixedTextFadeTests
{
    private static (Presentation Deck, SlideShape Shape, ShapeAnimation Paragraph, ShapeAnimation Character) Create()
    {
        var deck = Presentation.CreateEmpty();
        var shape = new SlideShape { Id = 7, Kind = SlideShapeKind.AutoShape,
            TextBody = new TextBody { Paragraphs = {
                new Paragraph { Runs = { new Run { Text = "First" } } },
                new Paragraph { Runs = { new Run { Text = "Second" } } } } } };
        var paragraph = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance,
            Preset = AnimationPreset.Fade, ParagraphRangeStart = 0, ParagraphRangeEnd = 0, DurationMs = 400 };
        var character = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Exit,
            Preset = AnimationPreset.Fade, Trigger = AnimationTrigger.WithPrevious,
            CharacterRangeStart = 6, CharacterRangeEnd = 8, DurationMs = 400 };
        deck.Slides[0].Shapes.Add(shape);
        deck.Slides[0].Animations.Add(paragraph);
        deck.Slides[0].Animations.Add(character);
        return (deck, shape, paragraph, character);
    }

    [Fact]
    public void DisjointTargetsKeepIdentityVisibilityAndPlaybackOrder()
    {
        var (deck, shape, paragraph, character) = Create();
        var ranges = SlideShowMixedTextFadePlanner.Plan(shape, [character], [paragraph])!;
        Assert.Equal((0u, 4u), ranges[paragraph]);
        Assert.Equal((6u, 8u), ranges[character]);
        var slide = deck.Slides[0];
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var elements = new List<SlideShowAnimationOverlayElementPlan>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(
            SlideShowAnimationOverlayPlanner.Build(deck, slide), _ => new object(),
            (_, plan) => { elements.Add(plan); return new object(); }, _ => { }, targets, new HashSet<uint>(),
            measureCharacters: (_, start, end) => [new LayoutRect(start * 10, 0, (end - start + 1) * 10, 20)]);
        Assert.Contains(elements, p => p.TargetKind == SlideShowAnimationPlaybackTargetKind.ParagraphRange && p.InitialOpacity == 0);
        Assert.Contains(elements, p => p.TargetKind == SlideShowAnimationPlaybackTargetKind.ParagraphRange && p.InitialOpacity == 1);
        var operations = SlideShowAnimationStepRendererPlanner.BuildOperations(
            Assert.Single(SlideShowController.BuildSteps(slide)), deck, targets.BuildAvailability());
        Assert.Equal(new[] { paragraph, character }, operations.Select(o => o.Playback.Animation));
        Assert.NotSame(targets.Resolve(operations[0]), targets.Resolve(operations[1]));
    }

    [Theory]
    [InlineData("overlap")]
    [InlineData("invalid")]
    [InlineData("rtl")]
    [InlineData("style")]
    public void UnsupportedMixedTargetsStayOnFallback(string reason)
    {
        var (_, shape, paragraph, character) = Create();
        if (reason == "overlap") character.CharacterRangeStart = 3;
        if (reason == "invalid") character.CharacterRangeEnd = 500;
        if (reason == "rtl") shape.TextBody!.Paragraphs[1].RightToLeft = true;
        if (reason == "style") character.Preset = AnimationPreset.Underline;
        Assert.Null(SlideShowMixedTextFadePlanner.Plan(shape, [character], [paragraph]));
    }
}
