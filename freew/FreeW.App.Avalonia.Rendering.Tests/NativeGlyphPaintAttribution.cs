using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.TextFormatting;
using Avalonia.Platform;
using FreeW.App.Avalonia.Editing;
using SkiaSharp;

namespace FreeW.App.Avalonia.Rendering.Tests;

// Test-only differential oracle. An unrelated LCD fringe cannot impersonate the target:
// only that target's source foreground changes between the two complete native scenes.
internal static class NativeGlyphPaintAttribution
{
    private sealed record Glyph(string Text, Color Color, double Opacity, string FontHash,
        FontSimulations Simulations, double EmSize, int BidiLevel, Point Baseline,
        Rect Ink, Matrix Transform, Rect[] Clips, GlyphInfo[] Glyphs);

    internal sealed record Observation(string Target, int Scale, int Width, int Height, int ReferencePixels, int ActualPixels,
        int MissingPixels, int UnexpectedPixels, int[] FirstMissing, int[] FirstUnexpected,
        string ReferenceSupportSHA256, string ActualSupportSHA256);

    internal static Color Alternate(Color original) => Color.FromRgb(
        (byte)(255 - original.R), (byte)(255 - original.G), (byte)(255 - original.B));

    internal static Observation AssertPlacement(DocumentView original, DocumentView alternate,
        byte[] originalPng, byte[] sourceFont, Color target, int scale, string name, string? evidenceDirectory)
    {
        var first = Capture(original);
        var second = Capture(alternate);
        var replacement = Alternate(target);
        second.Should().HaveCount(first.Length);
        foreach (var (before, after) in first.Zip(second))
        {
            after.Text.Should().Be(before.Text); after.FontHash.Should().Be(before.FontHash);
            after.Simulations.Should().Be(before.Simulations); after.EmSize.Should().Be(before.EmSize);
            after.BidiLevel.Should().Be(before.BidiLevel); after.Baseline.Should().Be(before.Baseline);
            after.Ink.Should().Be(before.Ink); after.Transform.Should().Be(before.Transform);
            after.Clips.Should().Equal(before.Clips); after.Glyphs.Should().Equal(before.Glyphs);
            after.Opacity.Should().Be(before.Opacity);
            after.Color.Should().Be(before.Color == target ? replacement : before.Color,
                "the paired scene changes only this source target's foreground");
        }
        var selected = first.Where(glyph => glyph.Color == target).ToArray();
        selected.Should().NotBeEmpty();
        var expectedHash = DocumentEmbeddedFontTests.Hash(sourceFont);
        foreach (var glyph in selected)
        {
            glyph.FontHash.Should().Be(expectedHash);
            glyph.Opacity.Should().Be(1); glyph.Color.A.Should().Be(255);
            glyph.Transform.M11.Should().Be(1); glyph.Transform.M22.Should().Be(1);
            glyph.Transform.M12.Should().Be(0); glyph.Transform.M21.Should().Be(0);
        }

        var pairedPng = NativePixels(alternate, scale);
        var referencePng = Reference(selected, sourceFont, target, scale);
        var referenceAlternatePng = Reference(selected, sourceFont, replacement, scale);
        using var actual = SKBitmap.Decode(originalPng);
        using var paired = SKBitmap.Decode(pairedPng);
        using var reference = SKBitmap.Decode(referencePng);
        using var referenceAlternate = SKBitmap.Decode(referenceAlternatePng);
        var actualSupport = Difference(actual, paired);
        var referenceSupport = Difference(reference, referenceAlternate);
        var actualSet = actualSupport.ToHashSet();
        var referenceSet = referenceSupport.ToHashSet();
        var missing = referenceSupport.Where(pixel => !actualSet.Contains(pixel)).ToArray();
        var unexpected = actualSupport.Where(pixel => !referenceSet.Contains(pixel)).ToArray();
        var observation = new Observation(name, scale, actual.Width, actual.Height, referenceSupport.Length, actualSupport.Length,
            missing.Length, unexpected.Length, missing.Take(12).ToArray(), unexpected.Take(12).ToArray(),
            SupportHash(referenceSupport), SupportHash(actualSupport));
        if (!string.IsNullOrEmpty(evidenceDirectory))
        {
            Directory.CreateDirectory(evidenceDirectory);
            File.WriteAllBytes(Path.Combine(evidenceDirectory, name + "-paired.png"), pairedPng);
            File.WriteAllBytes(Path.Combine(evidenceDirectory, name + "-reference.png"), referencePng);
            File.WriteAllBytes(Path.Combine(evidenceDirectory, name + "-reference-alternate.png"), referenceAlternatePng);
            SaveMask(Path.Combine(evidenceDirectory, name + "-actual-mask.png"), actual.Width, actual.Height, actualSupport);
            SaveMask(Path.Combine(evidenceDirectory, name + "-reference-mask.png"), actual.Width, actual.Height, referenceSupport);
            File.WriteAllText(Path.Combine(evidenceDirectory, name + "-attribution.json"),
                JsonSerializer.Serialize(new { observation, original = first.Select(EvidenceGlyph), alternate = second.Select(EvidenceGlyph) },
                    new JsonSerializerOptions { WriteIndented = true }));
        }
        referenceSupport.Length.Should().BeGreaterThan(10, "the independent owned native glyphs must paint");
        actualSupport.Length.Should().BeGreaterThan(10, "the original renderer must paint the source target");
        missing.Length.Should().Be(0, "{0} is missing native reference paint at {1}x (first pixel indexes: {2})",
            name, scale, string.Join(",", observation.FirstMissing));
        unexpected.Length.Should().Be(0, "{0} has native target paint outside the independent reference at {1}x (first pixel indexes: {2})",
            name, scale, string.Join(",", observation.FirstUnexpected));
        return observation;
    }

    // Empty glyph ink is legitimate. Serialize its coordinates rather than computed
    // Rect.Size.AspectRatio, which is NaN for an empty space and is not part of this oracle.
    private static object EvidenceGlyph(Glyph glyph) => new
    {
        glyph.Text, glyph.Color, glyph.Opacity, glyph.FontHash, glyph.Simulations,
        glyph.EmSize, glyph.BidiLevel, glyph.Baseline,
        Ink = new { glyph.Ink.X, glyph.Ink.Y, glyph.Ink.Width, glyph.Ink.Height },
        glyph.Transform,
        Clips = glyph.Clips.Select(rect => new { rect.X, rect.Y, rect.Width, rect.Height }),
        glyph.Glyphs,
    };

    private static Glyph[] Capture(DocumentView view)
    {
        var frozen = new Dictionary<GlyphRunDrawing, Glyph>(ReferenceEqualityComparer.Instance);
        var hashes = new Dictionary<GlyphTypeface, string>(ReferenceEqualityComparer.Instance);
        var recording = new DrawingGroup();
        using (GlyphRunDrawing.GlyphRunProperty.Changed.AddClassHandler<GlyphRunDrawing>((node, _) =>
        {
            if (node.GlyphRun is not { } glyph || node.Foreground is not ISolidColorBrush brush) return;
            if (!hashes.TryGetValue(glyph.GlyphTypeface, out var hash))
                hashes.Add(glyph.GlyphTypeface, hash = DocumentEmbeddedFontTests.FontHash(glyph.GlyphTypeface));
            frozen[node] = new(glyph.Characters.Span.ToString(), brush.Color, brush.Opacity, hash,
                glyph.GlyphTypeface.FontSimulations, glyph.FontRenderingEmSize, glyph.BiDiLevel,
                glyph.BaselineOrigin, glyph.InkBounds, Matrix.Identity, [], glyph.GlyphInfos.ToArray());
        }))
        { using var context = recording.Open(); view.Render(context); }
        return Visit(recording, Matrix.Identity, [], 1).ToArray();

        IEnumerable<Glyph> Visit(DrawingGroup group, Matrix parent, Rect[] inheritedClips, double parentOpacity)
        {
            group.OpacityMask.Should().BeNull(); group.Effect.Should().BeNull();
            var transform = (group.Transform?.Value ?? Matrix.Identity) * parent;
            var clips = group.ClipGeometry is { } clip
                ? inheritedClips.Append(clip.Bounds.TransformToAABB(transform)).ToArray() : inheritedClips;
            var opacity = parentOpacity * group.Opacity;
            foreach (var child in group.Children)
                if (child is DrawingGroup nested)
                    foreach (var glyph in Visit(nested, transform, clips, opacity)) yield return glyph;
                else if (child is GlyphRunDrawing glyph && frozen.TryGetValue(glyph, out var item))
                    yield return item with { Baseline = item.Baseline.Transform(transform),
                        Ink = item.Ink.TransformToAABB(transform), Transform = transform, Clips = clips,
                        Opacity = item.Opacity * opacity };
        }
    }

    private static byte[] Reference(Glyph[] glyphs, byte[] sourceFont, Color color, int scale)
    {
        var faces = new Dictionary<FontSimulations, GlyphTypeface>();
        var streams = new List<MemoryStream>();
        var owned = new List<GlyphRun>();
        try
        {
            foreach (var glyph in glyphs)
            {
                if (!faces.TryGetValue(glyph.Simulations, out var face))
                {
                    var bytes = new MemoryStream(sourceFont, writable: false);
                    streams.Add(bytes);
                    AvaloniaLocator.Current.GetRequiredService<IFontManagerImpl>()
                        .TryCreateGlyphTypeface(bytes, glyph.Simulations, out var platform).Should().BeTrue();
                    platform.Should().NotBeNull();
                    try { face = new GlyphTypeface(platform!, glyph.Simulations); }
                    catch { platform!.Dispose(); throw; }
                    faces.Add(glyph.Simulations, face);
                    DocumentEmbeddedFontTests.FontHash(face).Should().Be(DocumentEmbeddedFontTests.Hash(sourceFont));
                }
                owned.Add(new GlyphRun(face, glyph.EmSize, glyph.Text.AsMemory(), glyph.Glyphs,
                    glyph.Baseline, glyph.BidiLevel));
            }
            using var bitmap = new RenderTargetBitmap(new PixelSize(816 * scale, 1200 * scale),
                new Vector(96 * scale, 96 * scale));
            using (var context = bitmap.CreateDrawingContext())
            {
                context.FillRectangle(Brushes.White, new Rect(0, 0, 816, 1200));
                var brush = new SolidColorBrush(color);
                // Absolute baselines are baked into owned runs. No clip/opacity/transform
                // push or restore can reproduce the production cache failure in this reference.
                foreach (var glyph in owned) context.DrawGlyphRun(brush, glyph);
            }
            using var output = new MemoryStream(); bitmap.Save(output); return output.ToArray();
        }
        finally
        {
            try { foreach (var glyph in owned) glyph.Dispose(); }
            finally
            {
                try { foreach (var face in faces.Values) face.Dispose(); }
                finally { foreach (var stream in streams) stream.Dispose(); }
            }
        }
    }

    private static byte[] NativePixels(DocumentView view, int scale)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(816 * scale, 1200 * scale), new Vector(96 * scale, 96 * scale));
        using (var context = bitmap.CreateDrawingContext()) view.Render(context);
        using var bytes = new MemoryStream(); bitmap.Save(bytes); return bytes.ToArray();
    }

    private static int[] Difference(SKBitmap first, SKBitmap second)
    {
        second.Width.Should().Be(first.Width); second.Height.Should().Be(first.Height);
        var a = first.Pixels; var b = second.Pixels; var changed = new List<int>();
        for (var index = 0; index < a.Length; index++) if (a[index] != b[index]) changed.Add(index);
        return changed.ToArray();
    }

    private static string SupportHash(int[] support) => Convert.ToHexStringLower(
        SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(support.AsSpan())));

    private static void SaveMask(string path, int width, int height, int[] support)
    {
        using var bitmap = new SKBitmap(width, height); bitmap.Erase(SKColors.White);
        foreach (var index in support) bitmap.SetPixel(index % width, index / width, SKColors.Black);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path); data.SaveTo(stream);
    }
}
