using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FreeP.App.Compositor;
using FreeP.App.Host;
using FreeP.Core.Model;
using Free.Shared.Drawing;
using Xunit;

namespace FreeP.App.Host.Tests;

public sealed class ParagraphBulletOpacityRasterTests
{
    [StaFact]
    public void EffectAndWordArtTabsFollowAuthoredSpacingAndDirection()
    {
        foreach (bool wordArt in new[] { false, true })
        foreach (bool rtl in new[] { false, true })
        {
            var deck = TabDeck(rtl, wordArt);
            byte[] Render() => Pixels(WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false));
            var narrow = Render();
            deck.Slides[0].Shapes[0].TextBody!.Paragraphs[0].DefaultTabSizeEmu = 120 * 9525;
            var wide = Render();
            double first = TabColorCenter(wide, false), second = TabColorCenter(wide, true);
            Assert.True(rtl ? second < first : second > first);
            Assert.True(Math.Abs(second - TabColorCenter(narrow, true)) > 30);
        }
    }

    private static Presentation TabDeck(bool rtl, bool wordArt)
    {
        var deck = Presentation.CreateEmpty();
        deck.SlideSizeCxEmu = 960 * 9525L;
        deck.SlideSizeCyEmu = 540 * 9525L;
        var slide = deck.Slides[0];
        slide.Background = new ShapeFill.Solid(SrgbColor.White);
        slide.Shapes.Clear();
        var body = new TextBody { WarpPreset = wordArt ? "textArchUp" : null };
        var paragraph = new Paragraph { RightToLeft = rtl, DefaultTabSizeEmu = 48 * 9525 };
        paragraph.Runs.Add(new Run { Text = "A\t", FontSizePt = 32,
            Color = new ThemeAwareColor(new SrgbColor(255, 0, 0)),
            TextShadow = wordArt ? null : new RunTextShadow { Alpha = 0 } });
        paragraph.Runs.Add(new Run { Text = "B", FontSizePt = 32,
            Color = new ThemeAwareColor(new SrgbColor(0, 180, 0)),
            TextShadow = wordArt ? null : new RunTextShadow { Alpha = 0 } });
        body.Paragraphs.Add(paragraph);
        slide.Shapes.Add(new SlideShape { Id = 7, Kind = SlideShapeKind.AutoShape,
            AutoShapeKind = DrawingShapeKind.Rectangle, OffsetXEmu = 100 * 9525,
            OffsetYEmu = 100 * 9525, ExtentCxEmu = 600 * 9525, ExtentCyEmu = 160 * 9525,
            Fill = ShapeFill.None.Instance, Outline = ShapeOutline.None.Instance, TextBody = body });
        return deck;
    }

    private static double TabColorCenter(byte[] pixels, bool green)
    {
        long sum = 0, count = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int other = Math.Max(pixels[i], pixels[i + 2]), g = pixels[i + 1];
            if (green ? g > other + 70 : other > g + 70)
            {
                sum += i / 4 % 960;
                count++;
            }
        }
        Assert.True(count > 0);
        return (double)sum / count;
    }

    [StaFact]
    public void BuildOverlaysHideWpfMathUntilItsParagraphIsVisible()
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        slide.Shapes.Clear();
        var shape = new SlideShape
        {
            Id = 7, OffsetXEmu = 80 * 9525, OffsetYEmu = 80 * 9525,
            ExtentCxEmu = 600 * 9525, ExtentCyEmu = 300 * 9525,
            Fill = ShapeFill.None.Instance, Outline = ShapeOutline.None.Instance,
            TextBody = new TextBody { Paragraphs = {
                new Paragraph { Runs = { new Run { Text = "First paragraph", FontSizePt = 24 } } },
                new Paragraph { Runs = { new Run { Text = "x+1", FontSizePt = 24,
                    Color = new ThemeAwareColor(new SrgbColor(255, 0, 0)),
                    Math = new MathRunInfo { RawXml = "<m:oMath xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"><m:r><m:t>x+1</m:t></m:r></m:oMath>" } } } }
            } }
        };
        var overlays = SlideShowAnimationBuildPlanner.CreateParagraphShapes(shape);
        slide.Shapes.Add(overlays[0]);
        byte[] Render() => Pixels(WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false));
        var hidden = Render();
        var reference = SlideCloner.CloneShape(overlays[0]);
        reference.TextBody!.Paragraphs[1].Runs[0].Math = null;
        slide.Shapes[0] = reference;
        Assert.Equal(Render(), hidden);
        slide.Shapes[0] = overlays[1];
        Assert.True(RedStrength(Render()) > 200);
    }

    [StaFact]
    public void BuildOverlaysKeepWpfParagraphPositions()
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        slide.Shapes.Clear();
        var shape = new SlideShape
        {
            Id = 7, OffsetXEmu = 80 * 9525, OffsetYEmu = 80 * 9525,
            ExtentCxEmu = 600 * 9525, ExtentCyEmu = 300 * 9525,
            Fill = ShapeFill.None.Instance, Outline = ShapeOutline.None.Instance,
            TextBody = new TextBody { Paragraphs = {
                new Paragraph { Runs = { new Run { Text = "First paragraph", FontSizePt = 24,
                    Color = new ThemeAwareColor(new SrgbColor(255, 0, 0)) } } },
                new Paragraph { Runs = { new Run { Text = "Second paragraph", FontSizePt = 24,
                    Color = new ThemeAwareColor(new SrgbColor(0, 180, 0)) } } }
            } }
        };
        slide.Shapes.Add(shape);
        byte[] Render() => Pixels(WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false));
        static int[] ColorPositions(byte[] pixels, bool red) =>
            Enumerable.Range(0, pixels.Length / 4).Where(i =>
            {
                int r = pixels[i * 4 + 2], g = pixels[i * 4 + 1], b = pixels[i * 4];
                return red ? r > g + 70 && r > b + 70 : g > r + 70 && g > b + 70;
            }).ToArray();
        var full = Render();
        var red = ColorPositions(full, true);
        var green = ColorPositions(full, false);
        Assert.NotEmpty(red);
        Assert.NotEmpty(green);
        var overlays = SlideShowAnimationBuildPlanner.CreateParagraphShapes(shape);
        slide.Shapes[0] = overlays[0];
        var first = Render();
        Assert.Equal(red, ColorPositions(first, true));
        Assert.Empty(ColorPositions(first, false));
        slide.Shapes[0] = overlays[1];
        var second = Render();
        Assert.Empty(ColorPositions(second, true));
        Assert.Equal(green, ColorPositions(second, false));
    }

    [StaFact]
    public void RotatedParagraphsFollowShapeTransformAndStacking()
    {
        foreach (double degrees in new[] { 90d, 37d })
            CheckRotatedParagraphs(degrees);
    }

    private static void CheckRotatedParagraphs(double degrees)
    {
        var deck = Presentation.CreateEmpty();
        var slide = deck.Slides[0];
        slide.Shapes.Clear();
        var shape = new SlideShape
        {
            Id = 7, OffsetXEmu = 160 * 9525, OffsetYEmu = 130 * 9525,
            ExtentCxEmu = 400 * 9525, ExtentCyEmu = 180 * 9525, RotationDeg = degrees,
            Fill = new ShapeFill.Solid(new SrgbColor(80, 80, 80)),
            Outline = new ShapeOutline.Visible(new SrgbColor(160, 160, 160), 4),
            TextBody = new TextBody { Paragraphs = {
                Marker(BulletKind.Char, new SrgbColor(255, 0, 0)),
                Marker(BulletKind.Auto, new SrgbColor(0, 180, 0)) } }
        };
        slide.Shapes.Add(shape);
        byte[] Render(double opacity) => Pixels(WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false,
            [new(7, 1, 0, 0, 1, 1) { ParagraphRanges = [new(0, 0, opacity)] }]));
        var shown = Render(1);
        Assert.Equal(Pixels(WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false)), shown);
        Assert.True(ColorCenterX(shown, red: true) > ColorCenterX(shown, red: false));
        Assert.True(RedStrength(Render(0)) < 30);
        Assert.InRange(RedStrength(Render(0.5)), 1, 150);
        var hidden = Render(0);
        var fill = shape.Fill;
        var outline = shape.Outline;
        shape.Fill = ShapeFill.None.Instance;
        Assert.NotEqual(hidden, Render(0));
        shape.Fill = fill;
        shape.Outline = ShapeOutline.None.Instance;
        Assert.NotEqual(hidden, Render(0));
        shape.Outline = outline;
        slide.Shapes.Add(new SlideShape { Id = 8, ExtentCxEmu = 2000 * 9525L, ExtentCyEmu = 2000 * 9525L,
            Fill = new ShapeFill.Solid(new SrgbColor(20, 40, 60)), Outline = ShapeOutline.None.Instance });
        var covered = Render(0.5);
        slide.Shapes.Remove(shape);
        Assert.Equal(Pixels(WpfPresentationSlideImageRenderer.RenderOnSta(deck, 0, 960, 540, false)), covered);
    }

    private static double ColorCenterX(byte[] pixels, bool red)
    {
        long sum = 0, count = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int r = pixels[i + 2], g = pixels[i + 1], b = pixels[i];
            if (red ? r > g + 70 && r > b + 70 : g > r + 70 && g > b + 70)
            {
                sum += i / 4 % 960;
                count++;
            }
        }
        Assert.True(count > 0);
        return (double)sum / count;
    }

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
