using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using FreeP.App.Compositor;
using FreeP.App.Host;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Host.Tests;

public sealed class ParagraphFontSizeWpfTests
{
    [StaFact]
    public void GrowMaterializesDistinctOriginalAndResizedLayers()
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        slide.Shapes.Add(new SlideShape { Id = 7, Kind = SlideShapeKind.AutoShape,
            ExtentCxEmu = 500 * 9525, ExtentCyEmu = 150 * 9525,
            TextBody = new TextBody { Paragraphs = {
                new Paragraph { Runs = { new Run { Text = "First line", FontSizePt = 24 } } },
                new Paragraph { Runs = { new Run { Text = "Second line", FontSizePt = 24 } } } } } });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Emphasis, Preset = AnimationPreset.Grow,
            ParagraphRangeStart = 1, ParagraphRangeEnd = 1,
            PreservedNumericBehaviorXml = "<anim to='1.5' xmlns='http://schemas.openxmlformats.org/presentationml/2006/main'><attrName>style.fontSize</attrName></anim>" });
        var window = new SlideShowWindow(deck, startIndex: 0);
        try
        {
            var render = typeof(SlideShowWindow).GetMethod("RenderShapeToOverlayBitmap", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var create = typeof(SlideShowWindow).GetMethod("CreateAnimationOverlayElement", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var canvas = new Canvas();
            var targets = new SlideShowAnimationTargetRegistry<FrameworkElement>();
            SlideShowAnimationOverlayMaterializer.Materialize<FrameworkElement, BitmapSource>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
                s => (BitmapSource?)render.Invoke(window, [slide, s, 960d, 540d]),
                (b, p) => (FrameworkElement)create.Invoke(window, [b, 960d, 540d, p])!,
                e => canvas.Children.Add(e), targets, new HashSet<uint>());
            var ops = SlideShowAnimationStepRendererPlanner.BuildOperations(Assert.Single(SlideShowController.BuildSteps(slide)), deck, targets.BuildAvailability());
            Assert.Equal(2, ops.Count);
            Assert.Equal(1, targets.Resolve(ops[0])!.Opacity);
            Assert.Equal(0, targets.Resolve(ops[1])!.Opacity);
            Assert.NotSame(targets.Resolve(ops[0]), targets.Resolve(ops[1]));
            Assert.True(ops[0].Playback.HideOriginalTextLayer);
        }
        finally { window.Close(); }
    }
}
