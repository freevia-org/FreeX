using System.Text;
using SkiaSharp;
using Free.Shared.Pdf.Skia;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

// Keep a grapheme on one face so shaping can still attach its combining marks.
internal sealed class PdfBidiFontResolver : IDisposable
{
    private readonly Dictionary<(string Family, bool Bold, bool Italic), SKTypeface> _faces = new();
    private readonly Dictionary<(string Family, bool Bold, bool Italic, string Element), SKTypeface> _elements = new();

    public SKTypeface Resolve(RunFormatting format, string element)
    {
        var family = format.FontFamily ?? string.Empty;
        var key = (family, format.Bold, format.Italic, element);
        if (_elements.TryGetValue(key, out var cached)) return cached;

        var face = Face(family, format.Bold, format.Italic);
        using var font = new SKFont(face);
        foreach (var rune in element.EnumerateRunes())
        {
            if (IsIgnorable(rune.Value) || font.GetGlyph(rune.Value) != 0) continue;
            using var match = SKFontManager.Default.MatchCharacter(face.FamilyName, rune.Value);
            if (match is not null && !string.IsNullOrEmpty(match.FamilyName))
            {
                var candidate = Face(match.FamilyName, format.Bold, format.Italic);
                using var candidateFont = new SKFont(candidate);
                if (Supports(candidateFont, element))
                {
                    face = candidate;
                    break;
                }
            }
        }
        _elements[key] = face;
        return face;
    }

    private static bool Supports(SKFont font, string element)
    {
        foreach (var rune in element.EnumerateRunes())
            if (!IsIgnorable(rune.Value) && font.GetGlyph(rune.Value) == 0) return false;
        return true;
    }

    private static bool IsIgnorable(int value) =>
        value is 0x200C or 0x200D or >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF;

    private SKTypeface Face(string family, bool bold, bool italic)
    {
        var key = (family, bold, italic);
        if (!_faces.TryGetValue(key, out var face))
        {
            face = SkiaTypefaceResolver.Resolve(family,
                bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal,
                italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
            _faces[key] = face;
        }
        return face;
    }

    public void Dispose()
    {
        foreach (var face in _faces.Values.Distinct())
            if (!ReferenceEquals(face, SKTypeface.Default)) face.Dispose();
        _faces.Clear();
        _elements.Clear();
    }
}
