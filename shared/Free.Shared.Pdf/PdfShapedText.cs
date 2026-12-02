using System.Buffers;
using System.Buffers.Binary;
using System.Collections.ObjectModel;
using System.Text;

namespace Free.Shared.Pdf;

/// <summary>One painted glyph. Distances are em fractions; Y offsets increase upward.</summary>
public readonly record struct PdfShapedGlyph(
    ushort GlyphId, int Utf16Cluster, double AdvanceEm, double OffsetXEm = 0, double OffsetYEm = 0);

/// <summary>
/// An owned snapshot of an already-shaped LTR run. Text remains on PdfText in its original Unicode
/// form. FontSha256 binds glyph IDs to the exact bytes supplied through the writer's font resolver.
/// </summary>
public sealed class PdfShapedText : IEquatable<PdfShapedText>
{
    private readonly PdfShapedGlyph[] _glyphs;
    public string FontSha256 { get; }
    public IReadOnlyList<PdfShapedGlyph> Glyphs { get; }

    public PdfShapedText(string fontSha256, IEnumerable<PdfShapedGlyph> glyphs)
    {
        ArgumentNullException.ThrowIfNull(fontSha256);
        ArgumentNullException.ThrowIfNull(glyphs);
        if (fontSha256.Length != 64 || !fontSha256.All(Uri.IsHexDigit))
            throw new ArgumentException("A shaped font source requires a SHA256 identity.", nameof(fontSha256));
        FontSha256 = fontSha256.ToLowerInvariant();
        _glyphs = glyphs.ToArray();
        Glyphs = new ReadOnlyCollection<PdfShapedGlyph>(_glyphs);
    }

    /// <summary>Maps validated UTF-16 cluster boundaries to UTF-8 byte offsets without normalization.</summary>
    public uint[] GetUtf8Clusters(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0 || _glyphs.Length == 0)
            throw new InvalidDataException("Shaped text requires both Unicode text and glyphs.");
        var boundaries = new int[text.Length + 1];
        Array.Fill(boundaries, -1);
        var offset = 0;
        var byteOffset = 0;
        while (offset < text.Length)
        {
            boundaries[offset] = byteOffset;
            if (Rune.DecodeFromUtf16(text.AsSpan(offset), out var rune, out var consumed) != OperationStatus.Done)
                throw new InvalidDataException("Shaped text contains invalid UTF-16.");
            offset += consumed;
            byteOffset += rune.Utf8SequenceLength;
        }
        boundaries[text.Length] = byteOffset;
        var clusters = new uint[_glyphs.Length];
        var previous = 0;
        for (var index = 0; index < _glyphs.Length; index++)
        {
            var glyph = _glyphs[index];
            if (glyph.Utf16Cluster < previous || glyph.Utf16Cluster >= text.Length
                || boundaries[glyph.Utf16Cluster] < 0 || index == 0 && glyph.Utf16Cluster != 0
                || !double.IsFinite(glyph.AdvanceEm) || !double.IsFinite(glyph.OffsetXEm)
                || !double.IsFinite(glyph.OffsetYEm))
                throw new InvalidDataException("Shaped LTR glyphs require finite geometry and ordered scalar-boundary clusters.");
            previous = glyph.Utf16Cluster;
            clusters[index] = (uint)boundaries[glyph.Utf16Cluster];
        }
        return clusters;
    }

    /// <summary>The first glyph transport supports static single-face TrueType outlines.</summary>
    public static bool IsStaticTrueTypeFont(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12 || BinaryPrimitives.ReadUInt32BigEndian(bytes) != 0x00010000)
            return false;
        var count = BinaryPrimitives.ReadUInt16BigEndian(bytes[4..]);
        if (count == 0 || 12L + count * 16L > bytes.Length) return false;
        var hasOutlines = false;
        for (var index = 0; index < count; index++)
        {
            var record = bytes.Slice(12 + index * 16, 16);
            var tag = record[..4];
            if (tag.SequenceEqual("fvar"u8) || tag.SequenceEqual("COLR"u8) || tag.SequenceEqual("CBDT"u8)
                || tag.SequenceEqual("sbix"u8) || tag.SequenceEqual("SVG "u8)) return false;
            var offset = BinaryPrimitives.ReadUInt32BigEndian(record[8..]);
            var length = BinaryPrimitives.ReadUInt32BigEndian(record[12..]);
            if ((long)offset + length > bytes.Length) return false;
            if (tag.SequenceEqual("glyf"u8)) hasOutlines = true;
        }
        return hasOutlines;
    }

    public bool Equals(PdfShapedText? other) => other is not null
        && FontSha256 == other.FontSha256 && _glyphs.AsSpan().SequenceEqual(other._glyphs);
    public override bool Equals(object? obj) => obj is PdfShapedText other && Equals(other);
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(FontSha256, StringComparer.Ordinal);
        foreach (var glyph in _glyphs) hash.Add(glyph);
        return hash.ToHashCode();
    }
}
