using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FreeP.App.Compositor;
using FreeP.App.Host;
using FreeP.Core.Model;
using Xunit;

namespace FreeP.App.Host.Tests;

public sealed class ParagraphBulletOpacityRasterTests
{
    [StaFact]
    public void VideoParagraphOpacityIncludesBulletWithoutFadingOtherParagraphs()
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        slide.Shapes.Clear();
        var shape = new SlideShape
        {
            Id = 7, OffsetXEmu = 80 * 9525, OffsetYEmu = 80 * 9525,
            ExtentCxEmu = 600 * 9525, ExtentCyEmu = 240 * 9525,
            Fill = new ShapeFill.Solid(new SrgbColor(80, 80, 80)),
            Outline = ShapeOutline.None.Instance,
            TextBody = new TextBody { Paragraphs = {
                Marker(BulletKind.Char, new SrgbColor(255, 0, 0)),
                Marker(BulletKind.Auto, new SrgbColor(0, 180, 0)) } }
        };
        slide.Shapes.Add(shape);
        byte[] Render(double opacity) => Pixels(WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false,
            [new(7, 1, 0, 0, 1, 1) { ParagraphRanges = [new(0, 0, opacity)] }]));
        var shown = Render(1);
        var hidden = Render(0);
        Assert.True(RedStrength(shown) > 200);
        Assert.InRange(RedStrength(Render(0.5)), 1, 150);
        shape.TextBody!.Paragraphs[0].BulletColor = new ThemeAwareColor(new SrgbColor(0, 0, 255));
        Assert.Equal(hidden, Render(0));
        shape.TextBody.Paragraphs[0].BulletColor = new ThemeAwareColor(new SrgbColor(255, 0, 0));
        Assert.True(GreenStrength(hidden) > 30);
        Assert.Equal(Pixels(WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false)), shown);
    }

    [StaFact]
    public void ParagraphMasksHideBulletsAndPreserveVisibleMarkerOpacity()
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        slide.Shapes.Clear();
        var shape = new SlideShape
        {
            Id = 7, OffsetXEmu = 80 * 9525, OffsetYEmu = 80 * 9525,
            ExtentCxEmu = 600 * 9525, ExtentCyEmu = 240 * 9525,
            Fill = ShapeFill.None.Instance, Outline = ShapeOutline.None.Instance,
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
        byte[] Render() => Pixels(WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false));
        var full = Render();
        shape.TextBody!.Paragraphs[0].BulletColor = new ThemeAwareColor(new SrgbColor(255, 0, 0), 128);
        var half = Render();
        int index = slide.Shapes.IndexOf(shape);
        var maskedShape = SlideShowAnimationBuildPlanner.MaskParagraphs(shape, i => i != 0);
        slide.Shapes[index] = maskedShape;
        var op = Assert.Single(SlideCompositor.Compose(deck, slide, includeBackground: false, includeTemplateShapes: false)
            .OfType<DrawOp.Shape>(), s => s.ShapeId == 7);
        Assert.Equal((byte)0, op.Text!.Paragraphs[0].BulletAlpha);
        Assert.Equal(SrgbColor.Black, op.Text.Paragraphs[0].BulletColor);
        var masked = Render();
        var blankMarker = SlideCloner.CloneShape(maskedShape);
        blankMarker.TextBody!.Paragraphs[0].BulletChar = " ";
        slide.Shapes[index] = blankMarker;
        var reference = Render();
        Assert.True(RedStrength(full) > 200);
        Assert.InRange(RedStrength(half), 1, 150);
        Assert.Equal(reference, masked);
        Assert.True(GreenStrength(masked) > 30);
    }

    private static Paragraph Marker(BulletKind kind, SrgbColor color) => new()
    {
        BulletKind = kind, BulletChar = "\u2022", BulletColor = new ThemeAwareColor(color),
        BulletSizePt = 36, MarginLeftEmu = 40 * 9525, IndentEmu = -24 * 9525,
        Runs = { new Run { Text = "Marker", FontSizePt = 24 } }
    };

    private static int RedStrength(byte[] pixels)
    {
        int max = 0;
        for (int i = 0; i < pixels.Length; i += 4)
            max = Math.Max(max, pixels[i + 2] - pixels[i + 1]);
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
        var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var bitmap = new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }
}
