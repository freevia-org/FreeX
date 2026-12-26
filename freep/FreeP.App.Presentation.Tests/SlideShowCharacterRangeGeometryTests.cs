using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class SlideShowCharacterRangeGeometryTests
{
    private static SlideShape Shape() => new()
    {
        Id = 7, ExtentCxEmu = 200 * DrawingMlCoordinateUnits.EmuPerPixel,
        ExtentCyEmu = 100 * DrawingMlCoordinateUnits.EmuPerPixel,
        TextBody = new TextBody
        {
            Paragraphs =
            {
                new Paragraph { Runs = { new Run { Text = "A😀B", FontSizePt = 16 } } },
                new Paragraph { RightToLeft = true, Runs = { new Run { Text = "אבCD", FontSizePt = 16 } } }
            }
        }
    };

    [Fact]
    public void InclusiveUtf16RangesRejectSplitSurrogatesAndUnsignedOverflow()
    {
        var shape = Shape();
        SlideShowCharacterRangeGeometry.IsValid(shape, 1, 2).Should().BeTrue();
        SlideShowCharacterRangeGeometry.IsValid(shape, 1, 1).Should().BeFalse();
        SlideShowCharacterRangeGeometry.IsValid(shape, 2, 3).Should().BeFalse();
        SlideShowCharacterRangeGeometry.IsValid(shape, 3, 5).Should().BeTrue();
        SlideShowCharacterRangeGeometry.IsValid(shape, 0, uint.MaxValue).Should().BeFalse();
        SlideShowCharacterRangeGeometry.IsValid(shape, 3, 2).Should().BeFalse();
    }

    [Fact]
    public void NativeRangesKeepParagraphOffsetsAndMultipleBidiRects()
    {
        var presentation = Presentation.CreateEmpty();
        var slide = presentation.Slides[0];
        var shape = Shape();
        slide.Shapes.Add(shape);
        var calls = new List<(int Start, int Length)>();
        using var measure = SlideShowCharacterRangeGeometry.Create<string>(presentation, slide,
            (request, _, _) => new(string.Concat(request.Paragraph.Runs.Select(r => r.Text)), 20, 50),
            (_, start, length) =>
            {
                calls.Add((start, length));
                return [new(10, 0, 5, 10), new(30, 0, 5, 10)];
            });
        var rects = measure.Measure(shape, 3, 6);
        rects.Should().HaveCount(4);
        calls.Should().Equal((3, 1), (0, 2));
    }

    [Fact]
    public void ComplementSubtractsUnionOfOverlappingRects()
    {
        var result = SlideShowCharacterRangeGeometry.Complement(
            [new(10, 10, 20, 10), new(20, 10, 20, 10)], 50, 30);
        result.Should().Contain(new LayoutRect(0, 10, 10, 10));
        result.Should().Contain(new LayoutRect(40, 10, 10, 10));
        result.Sum(r => r.Width * r.Height).Should().Be(1200);
    }

    [Fact]
    public void MaterializationKeepsUnselectedTextAndRegistersOnlyClippedTargets()
    {
        var presentation = Presentation.CreateEmpty();
        var slide = presentation.Slides[0];
        var shape = Shape();
        slide.Shapes.Add(shape);
        var entrance = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Entrance, CharacterRangeStart = 1, CharacterRangeEnd = 2 };
        var emphasis = new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Emphasis, CharacterRangeStart = 1, CharacterRangeEnd = 2 };
        slide.Animations.AddRange([entrance, emphasis]);
        var plan = SlideShowAnimationOverlayPlanner.Build(presentation, slide);
        var targets = new SlideShowAnimationTargetRegistry<SlideShowAnimationOverlayElementPlan>();
        var layers = new List<SlideShowAnimationOverlayElementPlan>();
        var suppressed = new HashSet<uint>();
        SlideShowAnimationOverlayMaterializer.Materialize<SlideShowAnimationOverlayElementPlan, SlideShape>(
            plan, s => s, (_, layer) => layer, layers.Add, targets, suppressed,
            measureCharacters: (_, _, _) => [new(10, 10, 20, 10), new(50, 10, 10, 10)]);
        suppressed.Should().Contain(7u);
        layers.Should().ContainSingle(l => l.ExcludeClipRects);
        var clipped = layers.Single(l => l.ClipRects is not null && !l.ExcludeClipRects);
        clipped.InitialOpacity.Should().Be(0);
        var operations = SlideShowAnimationStepRendererPlanner.BuildOperations(
            new AnimationStep([new(entrance, 0), new(emphasis, 0)]), presentation, targets.BuildAvailability());
        operations.Should().HaveCount(2);
        operations.Select(op => targets.Resolve(op)).Should().OnlyContain(layer => ReferenceEquals(layer, clipped));
    }

    [Fact]
    public void BoldUsesAnIndependentClippedTextVariant()
    {
        var presentation = Presentation.CreateEmpty();
        var slide = presentation.Slides[0];
        slide.Shapes.Add(Shape());
        var bold = new ShapeAnimation
        {
            ShapeId = 7, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Bold,
            CharacterRangeStart = 0, CharacterRangeEnd = 0
        };
        slide.Animations.Add(bold);
        var rendered = new List<SlideShape>();
        var targets = new SlideShowAnimationTargetRegistry<SlideShowAnimationOverlayElementPlan>();
        SlideShowAnimationOverlayMaterializer.Materialize<SlideShowAnimationOverlayElementPlan, SlideShape>(
            SlideShowAnimationOverlayPlanner.Build(presentation, slide),
            shape => { rendered.Add(shape); return shape; }, (_, layer) => layer, _ => { }, targets, new HashSet<uint>(),
            measureCharacters: (_, _, _) => [new(10, 10, 10, 10)]);
        rendered.Should().Contain(s => s.TextBody != null
            && s.TextBody.Paragraphs[0].Runs[0].Bold
            && !s.TextBody.Paragraphs[0].Runs[1].Bold);
        var op = SlideShowAnimationStepRendererPlanner.BuildOperations(
            new AnimationStep([new(bold, 0)]), presentation, targets.BuildAvailability()).Should().ContainSingle().Which;
        targets.Resolve(op)!.InitialOpacity.Should().Be(0);
        targets.Resolve(op)!.ClipRects.Should().NotBeNull();
    }

    [Fact]
    public void MissingOrOverlappingGeometryLeavesBaseVisible()
    {
        var presentation = Presentation.CreateEmpty();
        var slide = presentation.Slides[0];
        slide.Shapes.Add(Shape());
        slide.Animations.Add(new() { ShapeId = 7, Kind = AnimationKind.Entrance, CharacterRangeStart = 0, CharacterRangeEnd = 2 });
        slide.Animations.Add(new() { ShapeId = 7, Kind = AnimationKind.Entrance, CharacterRangeStart = 1, CharacterRangeEnd = 3 });
        var targets = new SlideShowAnimationTargetRegistry<object>();
        var suppressed = new HashSet<uint>();
        var count = SlideShowAnimationOverlayMaterializer.Materialize<object, SlideShape>(
            SlideShowAnimationOverlayPlanner.Build(presentation, slide), s => s, (_, _) => new object(), _ => { },
            targets, suppressed, measureCharacters: (_, _, _) => [new(0, 0, 1, 1)]);
        count.Should().Be(0);
        suppressed.Should().BeEmpty();
    }
}
