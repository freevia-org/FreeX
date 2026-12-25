using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Free.Shared.Drawing;
using FreeP.App.Rendering.Avalonia;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Avalonia.Tests;

public sealed class ShapeInnerShadowRasterTests
{
    [Fact]
    public async Task InnerShadow_IsClippedAndFollowsDirection()
    {
        bool ran = await HeadlessUiThread.Run(() =>
        {
            var plain = Render(false);
            var shadow = Render(true);
            int Brightness(byte[] pixels, int x, int y)
            {
                int i = (y * 200 + x) * 4;
                return pixels[i] + pixels[i + 1] + pixels[i + 2];
            }

            Assert.True(Brightness(shadow, 45, 80) < Brightness(plain, 45, 80) - 30);
            foreach (var (x, y) in new[] { (35, 80), (145, 80), (90, 80), (135, 80) })
                Assert.Equal(Brightness(plain, x, y), Brightness(shadow, x, y));
        });
        Assert.True(ran);
    }

    private static byte[] Render(bool shadow)
    {
        const int width = 200, height = 160;
        var deck = Presentation.CreateEmpty();
        deck.SlideSizeCxEmu = width * 9525L;
        deck.SlideSizeCyEmu = height * 9525L;
        var slide = deck.Slides[0];
        slide.Background = new ShapeFill.Solid(SrgbColor.White);
        slide.Shapes.Clear();
        slide.Shapes.Add(new SlideShape
        {
            Id = 1, AutoShapeKind = DrawingShapeKind.Rectangle,
            OffsetXEmu = 40 * 9525, OffsetYEmu = 40 * 9525,
            ExtentCxEmu = 100 * 9525, ExtentCyEmu = 80 * 9525,
            Fill = new ShapeFill.Solid(new SrgbColor(255, 0, 0)), Outline = ShapeOutline.None.Instance,
            Effects = shadow ? new ShapeEffects
            {
                HasInnerShadow = true, InnerShadowColor = new SrgbColor(0, 0, 0),
                InnerShadowAlpha = 200, InnerShadowDistEmu = 12 * 9525, InnerShadowDirDeg = 0
            } : null
        });
        var canvas = new SlideCanvas { Presentation = deck, Slide = slide, RenderViewAidsEnabled = false };
        canvas.Measure(new Size(width, height));
        canvas.Arrange(new Rect(0, 0, width, height));
        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height));
        bitmap.Render(canvas);
        var pixels = new byte[width * height * 4];
        var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try { bitmap.CopyPixels(new PixelRect(0, 0, width, height), handle.AddrOfPinnedObject(), pixels.Length, width * 4); }
        finally { handle.Free(); }
        return pixels;
    }
}
