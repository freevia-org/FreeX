using FluentAssertions;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Compositor.Tests;

public sealed class MorphReviewRegressionTests
{
    private const long Unit = 9525;

    [Fact]
    public void NativeRunAndChildLinksTakePrecedenceOverShapeLink()
    {
        var presentation = Presentation.CreateEmpty();
        var slide = presentation.Slides[0];
        slide.Shapes.Clear();
        var outer = new Hyperlink { Url = "https://example.com/shape" };
        var run = new Hyperlink { Url = "https://example.com/run" };
        var childLink = new Hyperlink { Url = "https://example.com/child" };
        var body = new TextBody();
        var paragraph = new Paragraph();
        paragraph.Runs.Add(new Run { Text = "link", Hyperlink = run });
        body.Paragraphs.Add(paragraph);
        var shape = new SlideShape
        {
            Id = 1, Kind = SlideShapeKind.AutoShape, AutoShapeKind = DrawingShapeKind.Rectangle,
            ExtentCxEmu = 100 * Unit, ExtentCyEmu = 100 * Unit, Hyperlink = outer, TextBody = body
        };
        slide.Shapes.Add(shape);
        var route = SlideShowCustomShowPlanner.BuildFullPresentationRoute(presentation, 0);
        var session = new SlideShowSessionController(presentation, route, DateTimeOffset.UtcNow,
            new SlideShowDeterministicRecordingCaptureBackend("morph regression"));
        var hit = session.CreateTextHitTest(slide, (_, _) => new SlideShowShapeTextHitPlan(
            new ShapeAffineTransform(1, 0, 0, 1, 0, 0),
            new[] { new SlideShowMeasuredHyperlinkPlanner.LinkBounds(run, 10, 10, 20, 20) }))!;

        hit(shape, new SlideShowPoint(15, 15)).Should().BeSameAs(run);
        hit(shape, new SlideShowPoint(70, 70)).Should().BeSameAs(outer);
        shape.Children.Add(new SlideShape
        {
            Id = 2, Kind = SlideShapeKind.AutoShape, AutoShapeKind = DrawingShapeKind.Rectangle,
            ExtentCxEmu = 100 * Unit, ExtentCyEmu = 100 * Unit, Hyperlink = childLink
        });
        hit(shape, new SlideShowPoint(15, 15)).Should().BeSameAs(childLink);
    }

    [Fact]
    public void OverlappingLinksAreHitFrontToBack()
    {
        var slide = new Slide();
        var back = new Hyperlink { Url = "https://example.com/back" };
        var front = new Hyperlink { Url = "https://example.com/front" };
        foreach (var (id, link) in new[] { (1u, back), (2u, front) })
            slide.Shapes.Add(new SlideShape
            {
                Id = id, Kind = SlideShapeKind.AutoShape, AutoShapeKind = DrawingShapeKind.Rectangle,
                ExtentCxEmu = 100 * Unit, ExtentCyEmu = 100 * Unit, Hyperlink = link
            });
        var point = new SlideShowPoint(20, 20);
        SlideShowHostPlanner.HitTestHyperlink(slide, point).Should().BeSameAs(front);
        SlideShowHostPlanner.HitTestHyperlink(slide, point, (shape, _) => shape.Hyperlink)
            .Should().BeSameAs(front);
    }

    [Fact]
    public void RasterRetainsLayoutInheritanceWithoutPaintingTemplateDecoration()
    {
        var presentation = new Presentation();
        var master = new SlideMaster { Id = "m" };
        var layout = new SlideLayout { Id = "l", MasterId = "m" };
        var fill = new ShapeFill.Solid(new ThemeAwareColor(new SrgbColor(0x11, 0x22, 0x33)));
        master.Placeholders.Add(new SlideShape
        {
            Id = 10, Kind = SlideShapeKind.AutoShape, AutoShapeKind = DrawingShapeKind.Rectangle,
            ExtentCxEmu = 100 * Unit, ExtentCyEmu = 100 * Unit
        });
        layout.Placeholders.Add(new SlideShape
        {
            Id = 11, Kind = SlideShapeKind.AutoShape, AutoShapeKind = DrawingShapeKind.Rectangle,
            Placeholder = new Placeholder { Type = PlaceholderType.Body }, Fill = fill
        });
        presentation.Masters.Add(master);
        presentation.Layouts.Add(layout);
        var slide = new Slide { Id = "s", LayoutId = "l", ColorMapOverride = new() { ["tx1"] = "lt1" } };
        var shape = new SlideShape
        {
            Id = 1, Kind = SlideShapeKind.AutoShape, AutoShapeKind = DrawingShapeKind.Rectangle,
            Placeholder = new Placeholder { Type = PlaceholderType.Body },
            ExtentCxEmu = 100 * Unit, ExtentCyEmu = 100 * Unit
        };
        slide.Shapes.Add(shape);
        presentation.Slides.Add(slide);
        var raster = MorphTextGeometry.CreateRasterSlide(slide, shape);
        raster.LayoutId.Should().Be(slide.LayoutId);
        raster.ColorMapOverride.Should().NotBeSameAs(slide.ColorMapOverride);
        var ops = SlideCompositor.Compose(presentation, raster, includeBackground: false, includeTemplateShapes: false)
            .OfType<DrawOp.Shape>().ToArray();
        ops.Should().ContainSingle();
        var original = SlideCompositor.Compose(presentation, slide, includeBackground: false)
            .OfType<DrawOp.Shape>().Single(op => op.ShapeId == shape.Id);
        ops[0].ShapeId.Should().Be(shape.Id);
        var color = ops[0].Fill.Should().BeOfType<ResolvedFill.Solid>().Which.Color;
        color.Should().Be(original.Fill.Should().BeOfType<ResolvedFill.Solid>().Which.Color);
        color.Should().Be(new SrgbColor(0x11, 0x22, 0x33));
    }
}
