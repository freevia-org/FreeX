using System.Text;
using System.Runtime.InteropServices;
using Free.Shared.Pdf;
using HarfBuzzSharp;
using SkiaSharp;
using Buffer = HarfBuzzSharp.Buffer;

namespace Free.Shared.Pdf.Skia;

/// <summary>Shapes a single directional line with the same font used by the PDF writer.</summary>
public static class SkiaTextClusterShaper
{
    public static IReadOnlyList<PdfTextCluster> Shape(string text, SKTypeface typeface, double size)
    {
        try
        {
            return ShapeCore(text, typeface, size);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or NotSupportedException)
        {
            // The caller can still render the original text if native shaping is unavailable.
            return [];
        }
    }

    public static IReadOnlyList<PdfTextCluster> ShapeDirectional(string text, SKTypeface typeface, double size, bool rightToLeft)
    {
        try
        {
            return ShapeCore(text, typeface, size, rightToLeft);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or NotSupportedException)
        {
            return [];
        }
    }

    private static IReadOnlyList<PdfTextCluster> ShapeCore(string text, SKTypeface typeface, double size, bool? rightToLeft = null)
    {
        if (string.IsNullOrEmpty(text) || size <= 0 || !double.IsFinite(size))
            return [];

        // HarfBuzz shapes a directional run. Leave mixed-direction paragraphs to the
        // existing fallback until paragraph bidi itemization is available here.
        var rtl = false;
        var ltr = false;
        foreach (var rune in text.EnumerateRunes())
        {
            if (!System.Text.Rune.IsLetter(rune)) continue;
            if (rune.Value is >= 0x0590 and <= 0x08ff or >= 0xfb1d and <= 0xfdff or >= 0xfe70 and <= 0xfeff)
                rtl = true;
            else
                ltr = true;
        }
        if (rightToLeft is null && rtl && ltr) return [];

        using var stream = typeface.OpenStream(out var faceIndex);
        if (stream is null || !stream.HasLength || stream.Length <= 0) return [];
        var bytes = new byte[stream.Length];
        var read = 0;
        while (read < bytes.Length)
        {
            // SKStream.Read writes from the start of its destination.
            var chunk = new byte[Math.Min(65536, bytes.Length - read)];
            var count = stream.Read(chunk, chunk.Length);
            if (count <= 0) return [];
            chunk.AsSpan(0, count).CopyTo(bytes.AsSpan(read));
            read += count;
        }
        using var blob = CreateOwnedBlob(bytes);
        using var face = new Face(blob, Math.Max(0, faceIndex));
        var units = face.UnitsPerEm;
        if (units <= 0) return [];
        using var font = new Font(face);
        font.SetFunctionsOpenType();
        font.SetScale(units, units);
        using var buffer = new Buffer();
        buffer.AddUtf16(text);
        buffer.GuessSegmentProperties();
        if (rightToLeft is { } direction)
            buffer.Direction = direction ? HarfBuzzSharp.Direction.RightToLeft : HarfBuzzSharp.Direction.LeftToRight;
        font.Shape(buffer);
        var infos = buffer.GlyphInfos;
        var positions = buffer.GlyphPositions;
        if (infos.Length == 0 || infos.Length != positions.Length) return [];
        var boundaries = infos.Select(info => (int)info.Cluster).Append(text.Length).Distinct().Order().ToArray();
        if (boundaries[0] < 0 || boundaries[^1] != text.Length) return [];
        var ends = boundaries.Zip(boundaries.Skip(1)).ToDictionary(pair => pair.First, pair => pair.Second);
        var clusters = new List<PdfTextCluster>();
        for (var start = 0; start < infos.Length;)
        {
            var index = (int)infos[start].Cluster;
            if (!ends.TryGetValue(index, out var endIndex)) return [];
            var end = start + 1;
            while (end < infos.Length && infos[end].Cluster == infos[start].Cluster) end++;
            var glyphs = new List<PdfGlyphPlacement>(end - start);
            double x = 0, y = 0;
            for (var i = start; i < end; i++)
            {
                if (infos[i].Codepoint > ushort.MaxValue) return [];
                var position = positions[i];
                glyphs.Add(new((ushort)infos[i].Codepoint, (x + position.XOffset) / units, (y + position.YOffset) / units));
                x += position.XAdvance;
                y += position.YAdvance;
            }
            clusters.Add(new(text[index..endIndex], x / units * size, glyphs) { TextOffset = index });
            start = end;
        }
        return clusters;
    }

    private static Blob CreateOwnedBlob(byte[] bytes)
    {
        // HarfBuzz must retain the font data for the lifetime of the face. Duplicate
        // it while the managed array is pinned, then release the pin immediately.
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            return new Blob(pin.AddrOfPinnedObject(), bytes.Length, MemoryMode.Duplicate);
        }
        finally
        {
            pin.Free();
        }
    }
}
