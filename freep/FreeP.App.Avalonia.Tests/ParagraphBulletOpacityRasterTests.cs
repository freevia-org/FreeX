using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using FreeP.App.Compositor;
using FreeP.App.Rendering.Avalonia;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Avalonia.Tests;

public sealed class ParagraphBulletOpacityRasterTests
{
    [Fact]
    public async Task ParagraphMasksHideBulletsAndPreserveVisibleMarkerOpacity()
    {
        var ran = await HeadlessUiThread.Run(() =>
        {
            var deck = Presentation.CreateEmpty();
            var slide = deck.Slides[0];
            var shape = new SlideShape
            {
                Id = 7, OffsetXEmu = 80 * 9525, OffsetYEmu = 80 * 9525,
                ExtentCxEmu = 600 * 9525, ExtentCyEmu = 240 * 9525,
                TextBody = new TextBody
                {
                    Paragraphs =
                    {
                        Marker(BulletKind.Char, new SrgbColor(255, 0, 0)),
                        Marker(BulletKind.Auto, new SrgbColor(0, 180, 0))
                    }
                }
            };
            slide.Shapes.Add(shape);
            byte[] Render() => Pixels(SlideRenderer.RenderToBytes(deck, 0, 960, 540));
            var full = Render();
            shape.TextBody!.Paragraphs[0].BulletColor = new ThemeAwareColor(new SrgbColor(255, 0, 0), 128);
            var half = Render();
            slide.Shapes[0] = SlideShowAnimationBuildPlanner.MaskParagraphs(shape, i => i != 0);
            var masked = Render();
            Assert.True(RedStrength(full) > 200);
            Assert.InRange(RedStrength(half), 1, 150);
            Assert.Equal(0, RedStrength(masked));
            Assert.True(GreenStrength(masked) > 30);
        });
        Assert.True(ran);
    }

    private static Paragraph Marker(BulletKind kind, SrgbColor color) => new()
    {
        BulletKind = kind, BulletChar = "\u2022", BulletColor = new ThemeAwareColor(color),
        BulletSizePt = 36, MarginLeftEmu = 40 * 9525, IndentEmu = -24 * 9525,
        Runs = { new Run { Text = "Marker", FontSizePt = 24 } }
    };

    // Avalonia bitmap channel order can be RGBA or BGRA; green is the middle byte.
    private static int RedStrength(byte[] pixels)
    {
        int max = 0;
        for (int i = 0; i < pixels.Length; i += 4)
            max = Math.Max(max, Math.Max(pixels[i], pixels[i + 2]) - pixels[i + 1]);
        return max;
    }

    private static int GreenStrength(byte[] pixels)
    {
        int max = 0;
        for (int i = 0; i < pixels.Length; i += 4)
            max = Math.Max(max, pixels[i + 1] - Math.Max(pixels[i], pixels[i + 2]));
        return max;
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
