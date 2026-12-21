using FreeP.App.Rendering.Wpf;
using FreeP.App.Compositor;
using FreeP.App.Host;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FreeP.App.Host.Tests;

public sealed class CharacterRangeWpfTests
{
    [StaFact]
    public void InitiallyHiddenCharacterClipBakesOpaquePixels()
    {
        var presentation = Presentation.CreateEmpty();
        var window = new SlideShowWindow(presentation, startIndex: 0);
        try
        {
            var source = BitmapSource.Create(8, 8, 96, 96, PixelFormats.Pbgra32, null,
                Enumerable.Repeat((byte)255, 8 * 8 * 4).ToArray(), 8 * 4);
            var plan = new SlideShowAnimationOverlayElementPlan(7, null, 0)
            {
                ClipRects = [new(0, 0, presentation.SlideSizeCxEmu / 9525d / 2, presentation.SlideSizeCyEmu / 9525d)]
            };
            var method = typeof(SlideShowWindow).GetMethod("CreateAnimationOverlayElement", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var image = (Image)method.Invoke(window, [source, 8d, 8d, plan])!;
            image.Opacity.Should().Be(0);
            image.Opacity = 1;
            var pixels = new byte[8 * 8 * 4];
            ((BitmapSource)image.Source).CopyPixels(pixels, 8 * 4, 0);
            pixels[(2 * 8 + 1) * 4 + 3].Should().BeGreaterThan(0);
            pixels[(2 * 8 + 6) * 4 + 3].Should().Be(0);
        }
        finally { window.Close(); }
    }

    [StaFact]
    public void NativeMeasurementReturnsWrappedBidiRectangles()
    {
        var presentation = Presentation.CreateEmpty();
        var slide = presentation.Slides[0];
        var shape = new SlideShape
        {
            Id = 7, ExtentCxEmu = 80 * DrawingMlCoordinateUnits.EmuPerPixel,
            ExtentCyEmu = 180 * DrawingMlCoordinateUnits.EmuPerPixel,
            TextBody = new TextBody { Paragraphs = { new Paragraph
            {
                RightToLeft = true,
                Runs = { new Run { Text = "אבגדה abc אבגדה abc אבגדה", FontSizePt = 16 } }
            } } }
        };
        slide.Shapes.Add(shape);
        using var measure = SlideCanvas.CreateCharacterRangeMeasure(presentation, slide);
        var rects = measure.Measure(shape, 0, (uint)shape.PlainText.Length - 1);
        rects.Should().NotBeNull();
        rects!.Select(r => r.Y).Distinct().Count().Should().BeGreaterThan(1);
    }
}
