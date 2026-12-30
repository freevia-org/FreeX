using SkiaSharp;

namespace Free.Shared.Pdf.Skia;

/// <summary>
/// Resolves a family name plus weight/slant to an <see cref="SKTypeface"/> for PDF drawing and the
/// matching text measurement (<c>SkiaPdfWriter.PdfTypefaceSet</c> and FreeX's <c>SkiaPdfTextMeasurer</c>
/// share it so they always size and draw with the same face).
/// <para>
/// SkiaSharp 4 returns the plain default typeface, ignoring the requested weight and slant, when the
/// family is null or not installed; SkiaSharp 3 returned the default family in the requested style.
/// When the first match does not carry the requested style, this asks again for the matched family
/// by name, which restores the italic/bold face (e.g. DejaVu Serif Italic) where one exists.
/// </para>
/// </summary>
public static class SkiaTypefaceResolver
{
    private static readonly Lazy<HashSet<string>> InstalledFamilies = new(() =>
        new HashSet<string>(SKFontManager.Default.FontFamilies, StringComparer.OrdinalIgnoreCase));

    /// <summary>Choose an installed metric substitute only when the requested Office face is absent.</summary>
    public static string? ResolveFamilyName(string? fontFamily) =>
        SelectFamily(fontFamily, InstalledFamilies.Value);

    public static string? SelectFamily(string? fontFamily, IReadOnlySet<string> installed)
    {
        var family = string.IsNullOrWhiteSpace(fontFamily) ? null : fontFamily.Trim();
        if (family is null || installed.Contains(family))
            return family;

        string[] substitutes = family.ToUpperInvariant() switch
        {
            "CALIBRI" or "CALIBRI LIGHT" or "APTOS" or "APTOS DISPLAY" => ["Carlito", "Liberation Sans"],
            "CAMBRIA" => ["Caladea", "Liberation Serif"],
            "ARIAL" => ["Liberation Sans"],
            "TIMES NEW ROMAN" => ["Liberation Serif"],
            "COURIER NEW" => ["Liberation Mono"],
            _ => []
        };
        return substitutes.FirstOrDefault(installed.Contains) ?? family;
    }

    public static SKTypeface Resolve(string? fontFamily, SKFontStyleWeight weight, SKFontStyleSlant slant)
    {
        var family = ResolveFamilyName(fontFamily);
        var typeface = SKTypeface.FromFamilyName(family, weight, SKFontStyleWidth.Normal, slant)
            ?? SKTypeface.FromFamilyName(null, weight, SKFontStyleWidth.Normal, slant)
            ?? SKTypeface.Default;
        if (HasStyle(typeface, weight, slant) || string.IsNullOrEmpty(typeface.FamilyName))
            return typeface;

        var restyled = SKTypeface.FromFamilyName(typeface.FamilyName, weight, SKFontStyleWidth.Normal, slant);
        if (restyled is null)
            return typeface;
        if (ReferenceEquals(restyled, typeface) || !IsCloser(restyled, typeface, weight, slant))
        {
            if (!ReferenceEquals(restyled, typeface) && !ReferenceEquals(restyled, SKTypeface.Default))
                restyled.Dispose();
            return typeface;
        }

        if (!ReferenceEquals(typeface, SKTypeface.Default))
            typeface.Dispose();
        return restyled;
    }

    private static bool HasStyle(SKTypeface typeface, SKFontStyleWeight weight, SKFontStyleSlant slant)
        => IsItalic(typeface.FontStyle.Slant) == IsItalic(slant)
           && IsBold(typeface.FontStyle.Weight) == IsBold((int)weight);

    private static bool IsCloser(SKTypeface candidate, SKTypeface current, SKFontStyleWeight weight, SKFontStyleSlant slant)
        => Score(candidate, weight, slant) > Score(current, weight, slant);

    private static int Score(SKTypeface typeface, SKFontStyleWeight weight, SKFontStyleSlant slant)
        => (IsItalic(typeface.FontStyle.Slant) == IsItalic(slant) ? 2 : 0)
           + (IsBold(typeface.FontStyle.Weight) == IsBold((int)weight) ? 1 : 0);

    private static bool IsItalic(SKFontStyleSlant slant) => slant != SKFontStyleSlant.Upright;

    private static bool IsBold(int weight) => weight >= (int)SKFontStyleWeight.SemiBold;
}
