using SkiaSharp;

namespace Free.Shared.Pdf.Skia;

/// <summary>Creates matching fonts for fixed-layout text measurement and drawing in point units.</summary>
public static class SkiaPdfTextFont
{
    /// <summary>Uses linear, unhinted metrics so text advances retain fractional point widths.</summary>
    /// <returns>A new font owned by the caller, which must dispose it after use.</returns>
    public static SKFont Create(SKTypeface typeface, float sizePoints) => new(typeface, sizePoints)
    {
        LinearMetrics = true,
        Hinting = SKFontHinting.None
    };
}
