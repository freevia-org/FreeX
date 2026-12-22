using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Avalonia;
using FreeP.Core.Model;
using Free.Shared.Drawing;
using Xunit;

namespace FreeP.App.Avalonia.Tests;

public sealed class VideoCharacterRangeRasterTests
{
    [Fact]
    public async Task RotatedUnanimatedTextCanEnterFromOutsideTheSlide()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var deck = Presentation.CreateEmpty();
            var slide = deck.Slides[0];
            var shape = new SlideShape
            {
                Id = 7, OffsetXEmu = -120 * 9525, OffsetYEmu = 200 * 9525,
                ExtentCxEmu = 400 * 9525, ExtentCyEmu = 150 * 9525,
                TextBody = new TextBody { Paragraphs = { new Paragraph { Runs = { new Run { Text = "FIRST SECOND", FontSizePt = 30 } } } } }
            };
            slide.Shapes.Add(shape);
            var hidden = Pixels(SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540,
                [new(7, 1, 0, 0, 1, 1) { RotationDegrees = 90, CharacterRanges = [new(6, 11, 0)] }]));
            shape.TextBody = null;
            var blank = Pixels(SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540,
                [new(7, 1, 0, 0, 1, 1) { RotationDegrees = 90 }]));
            int rows = (int)(190 * 540d / (deck.SlideSizeCyEmu / 9525d));
            int visible = 0;
            for (int i = 0; i < rows * 960 * 4; i += 4)
                if (!hidden.AsSpan(i, 4).SequenceEqual(blank.AsSpan(i, 4))) visible++;
            Assert.True(visible > 10);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task SpinRotatesCharacterClipsWithTheShape()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var deck = Presentation.CreateEmpty();
            var slide = deck.Slides[0];
            var shape = new SlideShape
            {
                Id = 7, OffsetXEmu = 250 * 9525, OffsetYEmu = 200 * 9525,
                ExtentCxEmu = 400 * 9525, ExtentCyEmu = 150 * 9525,
                TextBody = new TextBody { Paragraphs = { new Paragraph { Runs = { new Run { Text = "FIRST SECOND", FontSizePt = 30 } } } } }
            };
            slide.Shapes.Add(shape);
            using var measure = SlideCanvas.CreateCharacterRangeMeasure(deck, slide);
            var rects = Assert.IsAssignableFrom<IReadOnlyList<LayoutRect>>(measure.Measure(shape, 0, 4));
            byte[] Render(double opacity) => Pixels(SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540,
                [new(7, 1, 0, 0, 1, 1) { RotationDegrees = 90, CharacterRanges = [new(0, 4, opacity)] }]));
            var hidden = Render(0);
            var shown = Render(1);
            int changed = 0, outside = 0;
            double sx = 960d / (deck.SlideSizeCxEmu / 9525d), sy = 540d / (deck.SlideSizeCyEmu / 9525d);
            for (int y = 0; y < 540; y++)
            for (int x = 0; x < 960; x++)
            {
                int i = (y * 960 + x) * 4;
                if (hidden.AsSpan(i, 4).SequenceEqual(shown.AsSpan(i, 4))) continue;
                changed++;
                if (!rects.Any(r => x >= (725 - r.Y - r.Height) * sx - 3 && x <= (725 - r.Y) * sx + 3 &&
                                    y >= (r.X - 175) * sy - 3 && y <= (r.X + r.Width - 175) * sy + 3)) outside++;
            }
            Assert.True(changed > 10);
            Assert.Equal(0, outside);
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task NativeMeasurementFailureIsReportedBeforeRendering()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var deck = Presentation.CreateEmpty();
            var slide = deck.Slides[0];
            var shape = new SlideShape { Id = 7, ExtentCxEmu = 500 * 9525, ExtentCyEmu = 100 * 9525 };
            shape.Text = "AB\tCD";
            slide.Shapes.Add(shape);
            using var renderer = new AvaloniaVideoTransitionRenderer(CancellationToken.None);
            Assert.Throws<PresentationVideoCharacterMeasurementException>(() => renderer.RenderSlide(deck, 0, 960, 540,
                [new(7, 1, 0, 0, 1, 1) { CharacterRanges = [new(0, 1, 0)] }]));
        });
        Assert.True(ran);
    }

    [Fact]
    public async Task FadingTextPreservesShapeAndUnanimatedText()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var deck = Presentation.CreateEmpty();
            var slide = deck.Slides[0];
            var shape = new SlideShape
            {
                Id = 7, OffsetXEmu = 50 * 9525, OffsetYEmu = 50 * 9525,
                ExtentCxEmu = 700 * 9525, ExtentCyEmu = 150 * 9525,
                Fill = new ShapeFill.Solid(new ThemeAwareColor(new SrgbColor(0x44, 0x72, 0xC4))),
                TextBody = new TextBody { Paragraphs = { new Paragraph { Runs = { new Run { Text = "FIRST SECOND", FontSizePt = 30 } } } } }
            };
            slide.Shapes.Add(shape);
            using var measure = SlideCanvas.CreateCharacterRangeMeasure(deck, slide);
            var rects = Assert.IsAssignableFrom<IReadOnlyList<LayoutRect>>(measure.Measure(shape, 0, 4));
            byte[] Render(double opacity) => Pixels(SlideRenderer.RenderAnimatedToBytes(deck, 0, 960, 540,
                [new(7, 1, 0, 0, 1, 1) { CharacterRanges = [new(0, 4, opacity)] }]));
            var hidden = Render(0);
            var half = Render(0.5);
            var shown = Render(1);
            Assert.False(hidden.SequenceEqual(half));
            Assert.False(half.SequenceEqual(shown));
            shape.TextBody = null;
            var body = Pixels(SlideRenderer.RenderToBytes(deck, 0, 960, 540));
            int unchangedFill = 0, changedOutside = 0, unanimatedText = 0;
            double sx = 960d / (deck.SlideSizeCxEmu / 9525d), sy = 540d / (deck.SlideSizeCyEmu / 9525d);
            for (int y = 0; y < 540; y++)
            for (int x = 0; x < 960; x++)
            {
                int i = (y * 960 + x) * 4;
                bool inside = rects.Any(r => x >= r.X * sx - 2 && x <= (r.X + r.Width) * sx + 2 &&
                                             y >= r.Y * sy - 2 && y <= (r.Y + r.Height) * sy + 2);
                bool same = hidden.AsSpan(i, 4).SequenceEqual(shown.AsSpan(i, 4));
                if (!inside)
                {
                    if (!same) changedOutside++;
                    if (!hidden.AsSpan(i, 4).SequenceEqual(body.AsSpan(i, 4))) unanimatedText++;
                }
                else if (same && hidden[i + 1] == 0x72 &&
                    ((hidden[i] == 0xC4 && hidden[i + 2] == 0x44) || (hidden[i] == 0x44 && hidden[i + 2] == 0xC4)))
                    unchangedFill++;
            }
            Assert.True(unchangedFill > 10);
            Assert.True(unanimatedText > 10);
            Assert.Equal(0, changedOutside);
        });
        Assert.True(ran);
    }

    private static byte[] Pixels(byte[] png)
    {
        using var stream = new MemoryStream(png);
        using var bitmap = new Bitmap(stream);
        var pixels = new byte[bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height),
                handle.AddrOfPinnedObject(), pixels.Length, bitmap.PixelSize.Width * 4);
        }
        finally { handle.Free(); }
        return pixels;
    }
}
