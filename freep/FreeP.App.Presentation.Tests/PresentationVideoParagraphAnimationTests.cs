using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationVideoParagraphAnimationTests
{
    private static (Presentation Deck, Slide Slide, SlideShape Shape) Create()
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        var shape = new SlideShape
        {
            Id = 7, ExtentCxEmu = 600 * 9525, ExtentCyEmu = 250 * 9525,
            TextBody = new TextBody
            {
                Paragraphs =
                {
                    new Paragraph { BulletKind = BulletKind.Char, BulletChar = "*", Runs = { new Run { Text = "First" } } },
                    new Paragraph { Runs = { new Run { Text = "Second" } } },
                    new Paragraph { BulletKind = BulletKind.Auto, Runs = { new Run { Text = "Third" } } }
                }
            }
        };
        slide.Shapes.Add(shape);
        return (deck, slide, shape);
    }

    private static ShapeAnimation Range(uint start, uint end, AnimationKind kind = AnimationKind.Entrance,
        AnimationPreset preset = AnimationPreset.Fade, AnimationTrigger trigger = AnimationTrigger.OnClick) =>
        new() { ShapeId = 7, ParagraphRangeStart = start, ParagraphRangeEnd = end,
            Kind = kind, Preset = preset, Trigger = trigger, DurationMs = 400 };

    [Fact]
    public void SamplesRangesIndependentlyAndRetainsUncoveredLayout()
    {
        var (deck, slide, _) = Create();
        slide.Animations.Add(Range(0, 0));
        slide.Animations.Add(Range(2, 2, AnimationKind.Entrance, AnimationPreset.Appear, AnimationTrigger.WithPrevious));
        slide.Animations.Add(Range(0, 0, AnimationKind.Exit, AnimationPreset.Fade, AnimationTrigger.AfterPrevious));
        var plan = PresentationVideoShapeAnimationPlanner.Plan(slide, 2000, 800, 600, 120, deck);
        Assert.True(plan.CanRender, string.Join("; ", plan.Diagnostics));
        var initial = Assert.Single(plan.SampleAt(0));
        Assert.Equal(0, initial.ParagraphRanges[0].Opacity);
        var middle = Assert.Single(plan.SampleAt(200));
        Assert.Equal(0.5, middle.ParagraphRanges[0].Opacity, 3);
        var exit = Assert.Single(plan.SampleAt(600));
        Assert.Equal(0.5, exit.ParagraphRanges[0].Opacity, 3);
        Assert.Equal(1, exit.ParagraphRanges[1].Opacity);
        Assert.Contains(200, plan.SampleOffsetsMs);
        var op = Assert.Single(SlideCompositor.Compose(deck, slide, includeBackground: false, includeTemplateShapes: false)
            .OfType<DrawOp.Shape>(), s => s.ShapeId == 7);
        var layout = PresentationVideoParagraphLayerPlanner.PlanTextLayout(slide, op, exit.ParagraphRanges);
        Assert.Equal(new[] { 0.5, 1, 1 }, layout.Paragraphs.Select(p => p.RenderOpacity));
        Assert.Equal(BulletKind.Char, layout.Paragraphs[0].BulletKind);
        Assert.All(op.Text!.Paragraphs, p => Assert.Equal(1, p.RenderOpacity));
    }

    [Theory]
    [InlineData(2u, 1u)]
    [InlineData(0u, 3u)]
    [InlineData(0u, uint.MaxValue)]
    public void InvalidRangesFailClosed(uint start, uint end)
    {
        var (deck, slide, _) = Create();
        slide.Animations.Add(Range(start, end));
        Assert.False(PresentationVideoShapeAnimationPlanner.Plan(slide, 2000, 800, 600, 120, deck).CanRender);
    }

    [Fact]
    public void ConflictsMalformedTargetsAndUnsupportedEffectsFailClosed()
    {
        var (deck, slide, _) = Create();
        bool CanRender() => PresentationVideoShapeAnimationPlanner.Plan(slide, 2000, 800, 600, 120, deck).CanRender;
        slide.Animations.Add(Range(0, 1));
        slide.Animations.Add(Range(1, 2));
        Assert.False(CanRender());
        slide.Animations[1] = Range(2, 2, preset: AnimationPreset.FlyIn);
        Assert.False(CanRender());
        slide.Animations[1] = new ShapeAnimation { ShapeId = 7, ParagraphRangeEnd = 1 };
        Assert.False(CanRender());
        slide.Animations[1] = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade };
        Assert.False(CanRender());
        slide.Animations[1] = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance, Preset = AnimationPreset.Fade,
            CharacterRangeStart = 0, CharacterRangeEnd = 1 };
        Assert.False(CanRender());
    }
}
