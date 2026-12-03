using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using SkiaSharp;
using DrawingGroup = Avalonia.Media.DrawingGroup;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class PlainTextBoxNativeTextTransformTests
{
    private const string BoxText = "textbox source";
    private const string BodyText = "body after textbox clip";
    private static readonly Color BoxColor = Color.Parse("#602B80");
    private static readonly Color BodyColor = Color.Parse("#16713D");
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public Task PlainTextBoxClipPreservesFollowingBodyTextAtNativeScale(int scale) => Session.Dispatch(() =>
    {
        var fixture = Document();
        var beforeSource = Snapshot(fixture);
        using var view = BodyTableGlyphPdfSaveTests.Layout(fixture.Document);
        var logicalBefore = LogicalGlyphs(view);
        var controlPng = NativePixels(view, 1);
        var highPng = NativePixels(view, scale);
        var logicalAfter = LogicalGlyphs(view);
        using var control = SKBitmap.Decode(controlPng);
        using var high = SKBitmap.Decode(highPng);
        var boxControl = Ink(control, 1, IsBoxPigment);
        var bodyControl = Ink(control, 1, IsBodyPigment);
        var boxHigh = Ink(high, scale, IsBoxPigment);
        var bodyHigh = Ink(high, scale, IsBodyPigment);
        var boxBounds = Bounds(logicalBefore.Runs.Where(run => run.Pigment == "textbox"));
        var bodyBounds = Bounds(logicalBefore.Runs.Where(run => run.Pigment == "body"));
        Observe(scale, controlPng, highPng, new
        {
            logicalBefore, logicalAfter, boxBounds, bodyBounds,
            boxControl, bodyControl, boxHigh, bodyHigh,
            sourceFontSHA256 = beforeSource.RegularFontSHA256,
        });

        // First establish the actual unrotated branch, correct font, stable logical draw and
        // native 1x content. A non-painting box cannot masquerade as a clipping regression.
        fixture.Shape.RotationAngle.Should().Be(0);
        fixture.Shape.FlipH.Should().BeFalse(); fixture.Shape.FlipV.Should().BeFalse();
        fixture.Shape.TextDirection.Should().Be(ShapeTextDirection.Horizontal);
        fixture.Shape.Placement!.Wrapping.Should().Be(ImageWrapping.Behind);
        logicalBefore.Runs.Should().NotBeEmpty();
        logicalBefore.Runs.Should().OnlyContain(run => run.FontSHA256 == beforeSource.RegularFontSHA256);
        string.Concat(logicalBefore.Runs.Where(run => run.Pigment == "textbox").Select(run => run.Text)).Should().Be(BoxText);
        string.Concat(logicalBefore.Runs.Where(run => run.Pigment == "body").Select(run => run.Text)).Should().Be(BodyText);
        logicalAfter.Runs.Should().Equal(logicalBefore.Runs,
            "native raster scale must not change source glyph IDs, font, em size or logical positions");
        boxControl.Count.Should().BeGreaterThan(20); bodyControl.Count.Should().BeGreaterThan(20);
        AssertWithinLogicalBounds(boxControl, boxBounds);
        AssertWithinLogicalBounds(bodyControl, bodyBounds);
        fixture.Document.Blocks.Single().Should().BeSameAs(fixture.Anchor);
        fixture.Anchor.Runs.Should().HaveCount(2);
        fixture.Anchor.Runs[1].Shape.Should().BeSameAs(fixture.Shape);
        Snapshot(fixture).Should().Be(beforeSource);

        // These are actual native pixels from the SAME view at 1x and 2x/3x. Coordinates come
        // from that control and the recorded logical glyphs, never PDF or guessed font metrics.
        AssertNativePlacement(boxHigh, boxControl, boxBounds, scale, "textbox");
        AssertNativePlacement(bodyHigh, bodyControl, bodyBounds, scale, "body after the textbox clip");
    }, CancellationToken.None);

    private sealed record Fixture(TextDocument Document, Paragraph Anchor, Shape Shape);

    private static Fixture Document()
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear();
        var format = DocumentEmbeddedFontTests.Formatting() with { FontSizePt = 18 };
        var text = new Paragraph(); text.Runs.Clear();
        text.Runs.Add(new Run(BoxText, format with { ColorHex = "#602B80" }));
        var box = new Shape(ShapeKind.TextBox, 180, 60, "#FFFFFF")
        {
            OutlineColorHex = "#000000", OutlineWidthPt = 0.5,
            RotationAngle = 0, FlipH = false, FlipV = false, TextDirection = ShapeTextDirection.Horizontal,
            Placement = new FloatingPlacement
            {
                Wrapping = ImageWrapping.Behind,
                HorizontalAnchor = HorizontalAnchor.Page, VerticalAnchor = VerticalAnchor.Page,
                HorizontalOffsetPt = 200, VerticalOffsetPt = 240,
            },
        };
        box.TextParagraphs.Add(text);
        var anchor = new Paragraph(); anchor.Runs.Clear();
        anchor.Runs.Add(new Run(BodyText, format with { ColorHex = "#16713D" }));
        anchor.Runs.Add(Run.FromShape(box)); document.Blocks.Add(anchor);
        return new(document, anchor, box);
    }

    private sealed record GlyphObservation(string Pigment, string Text, string GlyphSignature,
        string FontSHA256, Rect Bounds, Point Baseline, double EmSize);
    private sealed record LogicalCapture(GlyphObservation[] Runs, int HashedTypefaceCount);

    private static LogicalCapture LogicalGlyphs(DocumentView view)
    {
        var copied = new Dictionary<GlyphRunDrawing, GlyphObservation>(ReferenceEqualityComparer.Instance);
        // Text boxes draw per-character runs: hash each actual face once per capture, not per glyph.
        var fonts = new Dictionary<GlyphTypeface, string>(ReferenceEqualityComparer.Instance);
        var drawing = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } glyph || node.Foreground is not ISolidColorBrush brush) return;
            var pigment = brush.Color == BoxColor ? "textbox" : brush.Color == BodyColor ? "body" : null;
            if (pigment is null) return;
            if (!fonts.TryGetValue(glyph.GlyphTypeface, out var fontHash))
                fonts.Add(glyph.GlyphTypeface, fontHash = DocumentEmbeddedFontTests.FontHash(glyph.GlyphTypeface));
            var signature = string.Join(";", glyph.GlyphInfos.Select(info =>
                FormattableString.Invariant($"{info.GlyphIndex}:{info.GlyphCluster}:{info.GlyphAdvance:R}:{info.GlyphOffset.X:R}:{info.GlyphOffset.Y:R}")));
            copied[node] = new(pigment, glyph.Characters.Span.ToString(), signature, fontHash,
                glyph.Bounds, glyph.BaselineOrigin, glyph.FontRenderingEmSize);
        }))
        {
            using var context = drawing.Open(); view.Render(context);
        }
        var observations = Drawings(drawing, Matrix.Identity)
            .Where(item => item.Drawing is GlyphRunDrawing glyph && copied.ContainsKey(glyph))
            .Select(item =>
            {
                var value = copied[(GlyphRunDrawing)item.Drawing];
                return value with { Bounds = value.Bounds.TransformToAABB(item.Transform),
                    Baseline = value.Baseline.Transform(item.Transform) };
            }).ToArray();
        return new(observations, fonts.Count);
    }

    private static IEnumerable<(Drawing Drawing, Matrix Transform)> Drawings(DrawingGroup group, Matrix parent)
    {
        var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
        foreach (var child in group.Children)
            if (child is DrawingGroup nested)
                foreach (var item in Drawings(nested, transform)) yield return item;
            else yield return (child, transform);
    }

    private static Rect Bounds(IEnumerable<GlyphObservation> source)
    {
        var runs = source.ToArray();
        if (runs.Length == 0) return default;
        var left = runs.Min(run => run.Bounds.Left); var top = runs.Min(run => run.Bounds.Top);
        return new Rect(left, top, runs.Max(run => run.Bounds.Right) - left, runs.Max(run => run.Bounds.Bottom) - top);
    }

    private static byte[] NativePixels(DocumentView view, int scale)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(816 * scale, 1200 * scale),
            new Vector(96 * scale, 96 * scale));
        using (var context = bitmap.CreateDrawingContext()) view.Render(context);
        using var output = new MemoryStream(); bitmap.Save(output); return output.ToArray();
    }

    private sealed record NativeInk(int Count, Rect Bounds);
    private static bool IsBoxPigment(SKColor p) => p.Alpha == 255 && p.Red > p.Green + 15 && p.Blue > p.Red + 10 && p.Red < 220;
    private static bool IsBodyPigment(SKColor p) => p.Alpha == 255 && p.Green > p.Blue + 15 && p.Blue > p.Red + 10 && p.Green < 220;

    private static NativeInk Ink(SKBitmap image, int scale, Func<SKColor, bool> matches)
    {
        var count = 0; var left = image.Width; var top = image.Height; var right = -1; var bottom = -1;
        for (var y = 0; y < image.Height; y++)
        for (var x = 0; x < image.Width; x++)
        {
            if (!matches(image.GetPixel(x, y))) continue;
            count++; left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x); bottom = Math.Max(bottom, y);
        }
        return new(count, right < 0 ? default : new Rect(left / (double)scale, top / (double)scale,
            (right - left + 1) / (double)scale, (bottom - top + 1) / (double)scale));
    }

    private static void AssertWithinLogicalBounds(NativeInk ink, Rect bounds)
    {
        bounds.Width.Should().BeGreaterThan(0); bounds.Height.Should().BeGreaterThan(0);
        ink.Bounds.Left.Should().BeGreaterThanOrEqualTo(bounds.Left - 2);
        ink.Bounds.Top.Should().BeGreaterThanOrEqualTo(bounds.Top - 2);
        ink.Bounds.Right.Should().BeLessThanOrEqualTo(bounds.Right + 2);
        ink.Bounds.Bottom.Should().BeLessThanOrEqualTo(bounds.Bottom + 2);
    }

    private static void AssertNativePlacement(NativeInk high, NativeInk control, Rect logical, int scale, string pigment)
    {
        high.Count.Should().BeGreaterThan(20 * scale * scale, "actual {0}x {1} text must paint", scale, pigment);
        AssertWithinLogicalBounds(high, logical);
        high.Bounds.Left.Should().BeApproximately(control.Bounds.Left, 1.5);
        high.Bounds.Top.Should().BeApproximately(control.Bounds.Top, 1.5);
        high.Bounds.Right.Should().BeApproximately(control.Bounds.Right, 1.5);
        high.Bounds.Bottom.Should().BeApproximately(control.Bounds.Bottom, 1.5);
        (high.Count / (double)(scale * scale)).Should().BeInRange(control.Count * 0.65, control.Count * 1.45,
            "native coverage may rasterize differently but must retain the same source text");
    }

    private sealed record SourceState(string BodyText, RunFormatting BodyFormat, string BoxText, RunFormatting BoxFormat,
        double Width, double Height, string? Fill, string? Outline, double OutlineWidth,
        double Rotation, bool FlipH, bool FlipV, ShapeTextDirection Direction, ImageWrapping Wrap,
        HorizontalAnchor HorizontalAnchor, VerticalAnchor VerticalAnchor, double X, double Y,
        int FontCount, string RegularFontSHA256, string BoldFontSHA256);

    private static SourceState Snapshot(Fixture fixture)
    {
        var shape = fixture.Shape; var place = shape.Placement!;
        return new(fixture.Anchor.Runs[0].Text, fixture.Anchor.Runs[0].Formatting,
            shape.TextParagraphs.Single().Runs.Single().Text, shape.TextParagraphs.Single().Runs.Single().Formatting,
            shape.WidthPt, shape.HeightPt, shape.FillColorHex, shape.OutlineColorHex, shape.OutlineWidthPt,
            shape.RotationAngle, shape.FlipH, shape.FlipV, shape.TextDirection, place.Wrapping,
            place.HorizontalAnchor, place.VerticalAnchor, place.HorizontalOffsetPt, place.VerticalOffsetPt,
            fixture.Document.EmbeddedFonts.Count,
            DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(fixture.Document, false)),
            DocumentEmbeddedFontTests.Hash(DocumentEmbeddedFontTests.FontBytes(fixture.Document, true)));
    }

    private static void Observe(int scale, byte[] control, byte[] high, object scalar)
    {
        if (Environment.GetEnvironmentVariable("FREEX_TEXTBOX_TRANSFORM_EVIDENCE") is not { Length: > 0 } directory) return;
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, $"textbox-{scale}x-control1x.png"), control);
        File.WriteAllBytes(Path.Combine(directory, $"textbox-{scale}x-native.png"), high);
        File.WriteAllText(Path.Combine(directory, $"textbox-{scale}x-observations.json"),
            JsonSerializer.Serialize(scalar, new JsonSerializerOptions { WriteIndented = true }));
    }
}
