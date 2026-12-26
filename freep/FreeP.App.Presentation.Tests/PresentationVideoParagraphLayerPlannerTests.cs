using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class PresentationVideoParagraphLayerPlannerTests
{
    private static SlideShape Shape() => new()
    {
        Id = 7,
        Fill = new ShapeFill.Solid(SrgbColor.Black),
        TextBody = new TextBody
        {
            Paragraphs =
            {
                new Paragraph { BulletKind = BulletKind.Auto, Runs = { new Run { Text = "First", Bold = true } } },
                new Paragraph { Runs = { new Run { Text = "Second " }, new Run { Text = "run", Italic = true } } },
                new Paragraph { BulletKind = BulletKind.Char, Runs = { new Run { Text = "Third" } } }
            }
        }
    };

    [Fact]
    public void PartialRangesKeepFullLayoutAndSeparateBodyAndOpacity()
    {
        var source = Shape();
        var plan = PresentationVideoParagraphLayerPlanner.Plan(source, [new(2, 2, 0), new(1, 1, 0.5)]);
        Assert.Null(plan.Body.TextBody);
        Assert.Same(source.Fill, plan.Body.Fill);
        Assert.Equal(3, plan.TextLayers.Count);
        Assert.Equal(new[] { 1d, 0.5, 0 }, plan.TextLayers.Select(l => l.Opacity));
        for (int layer = 0; layer < 3; layer++)
        {
            var masked = plan.TextLayers[layer].Shape;
            Assert.Null(masked.Fill);
            Assert.Null(masked.Outline);
            Assert.Null(masked.Effects);
            var paragraphs = masked.TextBody!.Paragraphs;
            Assert.Equal(3, paragraphs.Count);
            Assert.Equal(BulletKind.Auto, paragraphs[0].BulletKind);
            Assert.Equal(BulletKind.Char, paragraphs[2].BulletKind);
            Assert.Equal("Second ", paragraphs[1].Runs[0].Text);
            Assert.True(paragraphs[1].Runs[1].Italic);
            for (int p = 0; p < 3; p++)
            {
                if (p == layer)
                    Assert.All(paragraphs[p].Runs, run => Assert.Null(run.TextFill));
                else
                    Assert.All(paragraphs[p].Runs, run => Assert.Equal((byte)0, Assert.IsType<ShapeFill.Solid>(run.TextFill).Color.Alpha));
            }
        }
        Assert.NotNull(source.TextBody);
        Assert.All(source.TextBody!.Paragraphs.SelectMany(p => p.Runs), run => Assert.Null(run.TextFill));
    }

    [Fact]
    public void InclusiveMultiParagraphRangeDoesNotAddAnUncoveredLayerWhenFullyCovered()
    {
        var plan = PresentationVideoParagraphLayerPlanner.Plan(Shape(), [new(0, 1, 0.25), new(2, 2, 1)]);
        Assert.Equal(2, plan.TextLayers.Count);
        Assert.Null(plan.TextLayers[0].Shape.TextBody!.Paragraphs[0].Runs[0].TextFill);
        Assert.Null(plan.TextLayers[0].Shape.TextBody!.Paragraphs[1].Runs[0].TextFill);
        Assert.IsType<ShapeFill.Solid>(plan.TextLayers[0].Shape.TextBody!.Paragraphs[2].Runs[0].TextFill);
    }

    [Fact]
    public void NoRangesLeavesAllTextVisible()
    {
        var plan = PresentationVideoParagraphLayerPlanner.Plan(Shape(), []);
        var layer = Assert.Single(plan.TextLayers);
        Assert.Equal(1, layer.Opacity);
        Assert.All(layer.Shape.TextBody!.Paragraphs.SelectMany(p => p.Runs), run => Assert.Null(run.TextFill));
    }

    [Theory]
    [InlineData(2u, 1u, 0.5)]
    [InlineData(0u, 3u, 0.5)]
    [InlineData(0u, uint.MaxValue, 0.5)]
    [InlineData(0u, 0u, double.NaN)]
    [InlineData(0u, 0u, double.PositiveInfinity)]
    [InlineData(0u, 0u, -0.1)]
    [InlineData(0u, 0u, 1.1)]
    public void InvalidRangesOrOpacityAreRejected(uint start, uint end, double opacity) =>
        Assert.Throws<ArgumentException>(() => PresentationVideoParagraphLayerPlanner.Plan(Shape(), [new(start, end, opacity)]));

    [Fact]
    public void OverlapAndDuplicateRangesAreRejected()
    {
        Assert.Throws<ArgumentException>(() => PresentationVideoParagraphLayerPlanner.Plan(Shape(), [new(0, 1, 1), new(1, 2, 0)]));
        Assert.Throws<ArgumentException>(() => PresentationVideoParagraphLayerPlanner.Plan(Shape(), [new(0, 0, 1), new(0, 0, 0)]));
    }

    [Fact]
    public void UnsupportedLayoutsAndUnmaskableContentAreRejected()
    {
        var shape = Shape();
        shape.RotationDeg = double.NaN;
        Assert.Throws<NotSupportedException>(() => PresentationVideoParagraphLayerPlanner.Plan(shape, [new(0, 0, 1)]));
        shape.RotationDeg = 0;
        shape.FlipH = true;
        Assert.Throws<NotSupportedException>(() => PresentationVideoParagraphLayerPlanner.Plan(shape, [new(0, 0, 1)]));
        shape.FlipH = false;
        shape.TextBody!.Paragraphs[0].BulletKind = BulletKind.Image;
        Assert.Throws<NotSupportedException>(() => PresentationVideoParagraphLayerPlanner.Plan(shape, [new(0, 0, 1)]));
        shape.TextBody.Paragraphs[0].BulletKind = BulletKind.None;
        shape.TextBody.Paragraphs[1].Runs[0].TextShadow = new RunTextShadow();
        Assert.Throws<NotSupportedException>(() => PresentationVideoParagraphLayerPlanner.Plan(shape, [new(0, 0, 1)]));
    }
}
