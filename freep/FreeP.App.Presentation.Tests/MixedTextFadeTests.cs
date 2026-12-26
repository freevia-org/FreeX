using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class MixedTextFadeTests
{
    [Fact]
    public void RepeatedParagraphFadesShareOneOverlayOnlyWhenClickGated()
    {
        var (deck, shape, entrance, exit) = Create();
        exit.CharacterRangeStart = exit.CharacterRangeEnd = null;
        exit.ParagraphRangeStart = exit.ParagraphRangeEnd = 0;
        exit.Trigger = AnimationTrigger.OnClick;
        var order = new[] { entrance, exit };
        Assert.NotNull(SlideShowMixedTextFadePlanner.Plan(shape, [], order, order));
        var slide = deck.Slides[0];
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var elements = new List<SlideShowAnimationOverlayElementPlan>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(
            SlideShowAnimationOverlayPlanner.Build(deck, slide), _ => new object(),
            (_, plan) => { elements.Add(plan); return new object(); }, _ => { }, targets, new HashSet<uint>(),
            measureCharacters: (_, start, end) => [new LayoutRect(0, 0, 50, 20)]);
        var ops = SlideShowController.BuildSteps(slide).SelectMany(step =>
            SlideShowAnimationStepRendererPlanner.BuildOperations(step, deck, targets.BuildAvailability())).ToArray();
        Assert.Equal(2, ops.Length);
        Assert.Same(targets.Resolve(ops[0]), targets.Resolve(ops[1]));
        Assert.Equal(0, Assert.Single(elements, e => e.TargetKind == SlideShowAnimationPlaybackTargetKind.ParagraphRange).InitialOpacity);
        exit.Trigger = AnimationTrigger.WithPrevious;
        Assert.Null(SlideShowMixedTextFadePlanner.Plan(shape, [], order, order));
        exit.Trigger = AnimationTrigger.OnClick;
        Assert.Null(SlideShowMixedTextFadePlanner.Plan(shape, [], order, [exit, entrance]));
        exit.AutoReverse = true;
        Assert.Null(SlideShowMixedTextFadePlanner.Plan(shape, [], order, order));
    }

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EquivalentClickGatedTargetsReuseOneOverlayInAuthoredOrder(bool exitFirst)
    {
        var (deck, shape, paragraph, character) = Create();
        character.CharacterRangeStart = 0;
        character.CharacterRangeEnd = 4;
        character.Trigger = AnimationTrigger.OnClick;
        if (exitFirst)
        {
            paragraph.Kind = AnimationKind.Exit;
            character.Kind = AnimationKind.Entrance;
        }
        var slide = deck.Slides[0];
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var elements = new List<SlideShowAnimationOverlayElementPlan>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(
            SlideShowAnimationOverlayPlanner.Build(deck, slide), _ => new object(),
            (_, plan) => { elements.Add(plan); return new object(); }, _ => { }, targets, new HashSet<uint>(),
            measureCharacters: (_, start, end) => [new LayoutRect(start * 10, 0, (end - start + 1) * 10, 20)]);
        var steps = SlideShowController.BuildSteps(slide);
        Assert.Equal(2, steps.Count);
        var operations = steps.SelectMany(step => SlideShowAnimationStepRendererPlanner.BuildOperations(
            step, deck, targets.BuildAvailability())).ToArray();
        Assert.Equal(new[] { paragraph, character }, operations.Select(o => o.Playback.Animation));
        Assert.Same(targets.Resolve(operations[0]), targets.Resolve(operations[1]));
        var overlay = Assert.Single(elements, e => e.TargetKind == SlideShowAnimationPlaybackTargetKind.ParagraphRange);
        Assert.Equal(exitFirst ? 1 : 0, overlay.InitialOpacity);
    }

    [Fact]
    public void EquivalentConcurrentOrSameKindTargetsStillFallBack()
    {
        var (_, shape, paragraph, character) = Create();
        character.CharacterRangeStart = 0;
        character.CharacterRangeEnd = 4;
        Assert.Null(SlideShowMixedTextFadePlanner.Plan(shape, [character], [paragraph]));
        character.Trigger = AnimationTrigger.OnClick;
        character.Kind = AnimationKind.Entrance;
        Assert.Null(SlideShowMixedTextFadePlanner.Plan(shape, [character], [paragraph]));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void CrossingSameDirectionClicksAnimateOnlyNewText(bool characterFirst, bool exit)
    {
        var (deck, shape, paragraph, character) = Create();
        character.CharacterRangeStart = 3;
        character.CharacterRangeEnd = 8;
        character.Trigger = AnimationTrigger.OnClick;
        paragraph.Kind = character.Kind = exit ? AnimationKind.Exit : AnimationKind.Entrance;
        var slide = deck.Slides[0];
        if (characterFirst) { slide.Animations.Remove(character); slide.Animations.Insert(0, character); }
        var order = slide.Animations.ToArray();
        var ranges = SlideShowMixedTextFadePlanner.Plan(shape, [character], [paragraph], order)!;
        Assert.Equal(characterFirst ? (0u, 2u) : (6u, 8u), ranges[order[1]]);
        Assert.Equal(characterFirst ? (3u, 8u) : (0u, 4u), ranges[order[0]]);
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var elements = new List<SlideShowAnimationOverlayElementPlan>();
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(
            SlideShowAnimationOverlayPlanner.Build(deck, slide), _ => new object(),
            (_, plan) => { elements.Add(plan); return new object(); }, _ => { }, targets, new HashSet<uint>(),
            measureCharacters: (_, start, end) => [new LayoutRect(start * 10, 0, (end - start + 1) * 10, 20)]);
        var ops = SlideShowController.BuildSteps(slide).SelectMany(step =>
            SlideShowAnimationStepRendererPlanner.BuildOperations(step, deck, targets.BuildAvailability())).ToArray();
        Assert.Equal(order, ops.Select(o => o.Playback.Animation));
        Assert.NotSame(targets.Resolve(ops[0]), targets.Resolve(ops[1]));
        Assert.All(elements.Where(e => e.TargetKind == SlideShowAnimationPlaybackTargetKind.ParagraphRange),
            e => Assert.Equal(exit ? 1 : 0, e.InitialOpacity));
    }

    [Fact]
    public void CrossingOppositeOrRepeatingFadesStillFallBack()
    {
        var (deck, shape, paragraph, character) = Create();
        character.CharacterRangeStart = 3;
        character.CharacterRangeEnd = 8;
        character.Trigger = AnimationTrigger.OnClick;
        var order = deck.Slides[0].Animations.ToArray();
        Assert.Null(SlideShowMixedTextFadePlanner.Plan(shape, [character], [paragraph], order));
        character.Kind = paragraph.Kind;
        paragraph.AutoReverse = true;
        Assert.Null(SlideShowMixedTextFadePlanner.Plan(shape, [character], [paragraph], order));
        paragraph.AutoReverse = false;
        character.RepeatCount = 2;
        Assert.Null(SlideShowMixedTextFadePlanner.Plan(shape, [character], [paragraph], order));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OuterEntranceThenInnerExitUsesNestedTargets(bool characterIsOuter)
    {
        var (deck, shape, paragraph, character) = Create();
        character.Trigger = AnimationTrigger.OnClick;
        character.CharacterRangeStart = characterIsOuter ? 0u : 1u;
        character.CharacterRangeEnd = characterIsOuter ? 8u : 3u;
        paragraph.Kind = characterIsOuter ? AnimationKind.Exit : AnimationKind.Entrance;
        character.Kind = characterIsOuter ? AnimationKind.Entrance : AnimationKind.Exit;
        var slide = deck.Slides[0];
        if (characterIsOuter) { slide.Animations.Remove(character); slide.Animations.Insert(0, character); }
        var order = slide.Animations.ToArray();
        Assert.NotNull(SlideShowMixedTextFadePlanner.Plan(shape, [character], [paragraph], order));
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var children = new List<(object Parent, object Child)>();
        var group = new object();
        double? groupOpacity = null;
        SlideShowAnimationOverlayMaterializer.Materialize<object, object>(
            SlideShowAnimationOverlayPlanner.Build(deck, slide), _ => new object(), (_, _) => new object(), _ => { },
            targets, new HashSet<uint>(), (id, opacity) => { groupOpacity = opacity; return group; },
            (parent, child) => children.Add((parent, child)),
            measureCharacters: (_, start, end) => [new LayoutRect(start * 10, 0, (end - start + 1) * 10, 20)]);
        var ops = SlideShowController.BuildSteps(slide).SelectMany(step =>
            SlideShowAnimationStepRendererPlanner.BuildOperations(step, deck, targets.BuildAvailability())).ToArray();
        Assert.Equal(order, ops.Select(o => o.Playback.Animation));
        Assert.Same(group, targets.Resolve(ops[0]));
        Assert.Equal(0, groupOpacity);
        Assert.Contains(children, c => ReferenceEquals(c.Parent, group) && ReferenceEquals(c.Child, targets.Resolve(ops[1])));
    }

    [Fact]
    public void OuterExitThenInnerEntranceRemainsFallback()
    {
        var (deck, shape, paragraph, character) = Create();
        paragraph.Kind = AnimationKind.Exit;
        character.Kind = AnimationKind.Entrance;
        character.Trigger = AnimationTrigger.OnClick;
        character.CharacterRangeStart = 1;
        character.CharacterRangeEnd = 3;
        Assert.Null(SlideShowMixedTextFadePlanner.Plan(shape, [character], [paragraph], deck.Slides[0].Animations.ToArray()));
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
