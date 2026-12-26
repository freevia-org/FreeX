using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using FreeP.App.Compositor;
using FreeP.App.Host;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Host.Tests;

public sealed class ParagraphStyleWpfTests
{
    [StaFact]
    public void UnderlineRendersOnSelectedParagraphLayer()
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        slide.Shapes.Add(new SlideShape { Id = 7, Kind = SlideShapeKind.AutoShape,
            ExtentCxEmu = 500 * 9525, ExtentCyEmu = 150 * 9525,
            TextBody = new TextBody { Paragraphs = {
                new Paragraph { Runs = { new Run { Text = "First line", FontSizePt = 24 } } },
                new Paragraph { Runs = { new Run { Text = "Second line", FontSizePt = 24 } } } } } });
        slide.Animations.Add(new ShapeAnimation { ShapeId = 7, Kind = AnimationKind.Emphasis,
            Preset = AnimationPreset.Underline, ParagraphRangeStart = 1, ParagraphRangeEnd = 1 });
        var window = new SlideShowWindow(deck, startIndex: 0);
        try
        {
            var render = typeof(SlideShowWindow).GetMethod("RenderShapeToOverlayBitmap", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var create = typeof(SlideShowWindow).GetMethod("CreateAnimationOverlayElement", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var canvas = new Canvas { Width = 960, Height = 540 };
            var targets = new SlideShowAnimationTargetRegistry<FrameworkElement>();
            SlideShowAnimationOverlayMaterializer.Materialize<FrameworkElement, BitmapSource>(SlideShowAnimationOverlayPlanner.Build(deck, slide),
                s => (BitmapSource?)render.Invoke(window, [slide, s, 960d, 540d]),
                (b, p) => (FrameworkElement)create.Invoke(window, [b, 960d, 540d, p])!,
                e => canvas.Children.Add(e), targets, new HashSet<uint>());
            var op = Assert.Single(SlideShowAnimationStepRendererPlanner.BuildOperations(Assert.Single(SlideShowController.BuildSteps(slide)), deck, targets.BuildAvailability()));
            var layer = Assert.IsAssignableFrom<FrameworkElement>(targets.Resolve(op));
            Assert.Equal(0, layer.Opacity);
            Assert.Equal(3, canvas.Children.Count); // Background, original range, styled range.
            layer.Opacity = 1;
            Assert.Equal(1, layer.Opacity);
        }
        finally { window.Close(); }
    }
}
