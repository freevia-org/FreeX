using Avalonia.Media;

namespace FreeW.App.Avalonia.Editing;

/// <summary>Resolves document faces without changing the font names stored in a document.</summary>
public static class DocumentFontFamilyResolver
{
    // A composite family tries installed Calibri first. The resource candidate works in the app,
    // exports and rendering tools without installing a font or changing the global UI font.
    private static readonly FontFamily Calibri = new(
        "Calibri, avares://FreeW/Assets/Fonts/Carlito#Carlito");

    // Preserve the original platform-default glyph fallback after the limited Latin font.
    private static readonly FontFamily Cambria = new(
        "Cambria, avares://FreeW/Assets/Fonts/Caladea#Caladea, " + FontFamily.DefaultFontFamilyName);

    internal static bool IsExactCambria(string? family) =>
        string.Equals(family?.Trim(), "Cambria", StringComparison.OrdinalIgnoreCase);

    internal static string? PdfFamilyForSelectedGlyphs(string? authoredFamily, string? selectedFamily) =>
        IsExactCambria(authoredFamily) && string.Equals(selectedFamily, "Caladea", StringComparison.OrdinalIgnoreCase)
            ? authoredFamily : selectedFamily;

    public static FontFamily Resolve(string? authoredFamily)
    {
        if (string.IsNullOrWhiteSpace(authoredFamily))
            return FontFamily.Default;
        var family = authoredFamily.Trim();
        if (string.Equals(family, "Calibri", StringComparison.OrdinalIgnoreCase))
            return Calibri;
        if (IsExactCambria(authoredFamily))
            return Cambria;
        return new FontFamily(authoredFamily);
    }
}
