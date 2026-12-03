using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using SkiaSharp;

namespace FreeW.App.Avalonia.Rendering.Tests;

public sealed class WatermarkNativeTextTransformTests
{
    private const string Sentinel = "Native purple body sentinel";
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(EmbeddedFontSkiaApp).Assembly);

    [Theory]
    [InlineData(WatermarkLayout.Horizontal, 2)]
    [InlineData(WatermarkLayout.Horizontal, 3)]
    [InlineData(WatermarkLayout.Diagonal, 2)]
    [InlineData(WatermarkLayout.Diagonal, 3)]
    public Task NativeWatermarkKeepsBodyTextAtItsControlPlacement(WatermarkLayout layout, int pixelsPerDip) =>
        Session.Dispatch(() =>
        {
            var controlDocument = Document(null);
            var options = new WatermarkOptions("DRAFT")
            {
                Layout = layout, FontFamily = "Carlito", FontColorHex = "#808080", Opacity = 0.35,
            };
            var markedDocument = Document(options);
            var controlBefore = Snapshot(controlDocument);
            var markedBefore = Snapshot(markedDocument);
            using var controlView = BodyTableGlyphPdfSaveTests.Layout(controlDocument);
            using var markedView = BodyTableGlyphPdfSaveTests.Layout(markedDocument);
            var controlPng = NativePixels(controlView, pixelsPerDip);
            var markedPng = NativePixels(markedView, pixelsPerDip);
            using var control = SKBitmap.Decode(controlPng);
            using var marked = SKBitmap.Decode(markedPng);
            var controlText = PurpleInk(control, pixelsPerDip);
            var markedText = PurpleInk(marked, pixelsPerDip);
            var paper = WhitePaper(control, pixelsPerDip);
            var center = new Rect(paper.Left + paper.Width * 0.3, paper.Top + paper.Height * 0.35,
                paper.Width * 0.4, paper.Height * 0.3);
            var addedWatermarkPixels = AddedNeutralInk(control, marked, center, pixelsPerDip);
            Observe(layout, pixelsPerDip, controlPng, markedPng,
                new { controlText, markedText, paper, center, addedWatermarkPixels,
                    sourceFontSHA256 = markedBefore.FontSHA256 });

            // The native control establishes coordinates and actual text, not PDF geometry or
            // assumed exact font metrics. Gray watermark pigment cannot pass the purple oracle.
            controlText.Count.Should().BeGreaterThan(40 * pixelsPerDip * pixelsPerDip);
            paper.Width.Should().BeGreaterThan(400);
            paper.Height.Should().BeGreaterThan(600);
            addedWatermarkPixels.Should().BeGreaterThan(20 * pixelsPerDip * pixelsPerDip,
                "a real neutral-gray watermark must be painted in its separate center region");
            markedText.Count.Should().BeGreaterThan(40 * pixelsPerDip * pixelsPerDip,
                "the actual {0}x native render must retain body text after watermark clipping", pixelsPerDip);
            markedText.Bounds.Left.Should().BeApproximately(controlText.Bounds.Left, 1d / pixelsPerDip);
            markedText.Bounds.Top.Should().BeApproximately(controlText.Bounds.Top, 1d / pixelsPerDip);
            markedText.Bounds.Right.Should().BeApproximately(controlText.Bounds.Right, 1d / pixelsPerDip);
            markedText.Bounds.Bottom.Should().BeApproximately(controlText.Bounds.Bottom, 1d / pixelsPerDip);
            markedText.Count.Should().BeInRange((int)(controlText.Count * 0.9), (int)(controlText.Count * 1.1),
                "the same-scale native body pigment must remain intact, without requiring full-page pixel identity");
            AssertSourceUnchanged(controlDocument, controlBefore);
            AssertSourceUnchanged(markedDocument, markedBefore);
        }, CancellationToken.None);

    private static TextDocument Document(WatermarkOptions? watermark)
    {
        var document = DocumentEmbeddedFontTests.Document();
        document.Blocks.Clear();
        var paragraph = new Paragraph();
        paragraph.Runs.Clear();
        paragraph.Runs.Add(new Run(Sentinel, DocumentEmbeddedFontTests.Formatting() with
        { ColorHex = "#602B80", FontSizePt = 20 }));
        document.Blocks.Add(paragraph);
        document.Page.WatermarkOptions = watermark;
        return document;
    }

    private static byte[] NativePixels(DocumentView view, int scale)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(816 * scale, 1200 * scale),
            new Vector(96 * scale, 96 * scale));
        using (var context = bitmap.CreateDrawingContext()) view.Render(context);
        using var output = new MemoryStream();
        bitmap.Save(output);
        return output.ToArray();
    }

    private sealed record Ink(int Count, Rect Bounds);

    private static Ink PurpleInk(SKBitmap bitmap, int scale)
    {
        var count = 0; var left = bitmap.Width; var top = bitmap.Height; var right = -1; var bottom = -1;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.Alpha != 255 || pixel.Red <= pixel.Green + 15 || pixel.Blue <= pixel.Red + 10 || pixel.Red >= 200)
                continue;
            count++; left = Math.Min(left, x); top = Math.Min(top, y);
            right = Math.Max(right, x); bottom = Math.Max(bottom, y);
        }
        return new(count, right < 0 ? default : new Rect(left / (double)scale, top / (double)scale,
            (right - left + 1) / (double)scale, (bottom - top + 1) / (double)scale));
    }

    private static Rect WhitePaper(SKBitmap control, int scale)
    {
        var left = control.Width; var top = control.Height; var right = -1; var bottom = -1;
        for (var y = 0; y < control.Height; y++)
        for (var x = 0; x < control.Width; x++)
        {
            var pixel = control.GetPixel(x, y);
            if (pixel.Alpha != 255 || pixel.Red < 250 || pixel.Green < 250 || pixel.Blue < 250) continue;
            left = Math.Min(left, x); top = Math.Min(top, y);
            right = Math.Max(right, x); bottom = Math.Max(bottom, y);
        }
        return right < 0 ? default : new Rect(left / (double)scale, top / (double)scale,
            (right - left + 1) / (double)scale, (bottom - top + 1) / (double)scale);
    }

    private static int AddedNeutralInk(SKBitmap control, SKBitmap marked, Rect center, int scale)
    {
        var count = 0;
        for (var y = Math.Max(0, (int)Math.Ceiling(center.Top * scale)); y < Math.Min(control.Height, center.Bottom * scale); y++)
        for (var x = Math.Max(0, (int)Math.Ceiling(center.Left * scale)); x < Math.Min(control.Width, center.Right * scale); x++)
        {
            var before = control.GetPixel(x, y); var after = marked.GetPixel(x, y);
            if (before.Alpha != 255 || before.Red < 250 || before.Green < 250 || before.Blue < 250) continue;
            if (after.Alpha == 255 && after.Red is >= 80 and < 245
                && Math.Abs(after.Red - after.Green) <= 3 && Math.Abs(after.Red - after.Blue) <= 3)
                count++;
        }
        return count;
    }

    private sealed record SourceState(string Text, RunFormatting Formatting, WatermarkOptions? Watermark,
        string? LegacyWatermark, string FontSHA256, int EmbeddedFontCount);

    private static SourceState Snapshot(TextDocument document)
    {
        var paragraph = document.Blocks.OfType<Paragraph>().Single();
        var run = paragraph.Runs.Single();
        return new(run.Text, run.Formatting, document.Page.WatermarkOptions, document.Page.Watermark,
            Convert.ToHexString(SHA256.HashData(DocumentEmbeddedFontTests.FontBytes(document, false))),
            document.EmbeddedFonts.Count);
    }

    private static void AssertSourceUnchanged(TextDocument document, SourceState before)
    {
        document.Blocks.Should().ContainSingle();
        Snapshot(document).Should().Be(before);
    }

    private static void Observe(WatermarkLayout layout, int scale, byte[] control, byte[] marked, object scalar)
    {
        if (Environment.GetEnvironmentVariable("FREEX_WATERMARK_TRANSFORM_EVIDENCE") is not { Length: > 0 } directory)
            return;
        var name = $"{layout.ToString().ToLowerInvariant()}-{scale}x";
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, name + "-control.png"), control);
        File.WriteAllBytes(Path.Combine(directory, name + "-marked.png"), marked);
        File.WriteAllText(Path.Combine(directory, name + "-native-ink.json"),
            JsonSerializer.Serialize(scalar, new JsonSerializerOptions { WriteIndented = true }));
    }
}
