using FreeW.App.Avalonia.Editing;
using FreeW.Core.Model;
using Free.Shared.Pdf.Skia;
using SkiaSharp;

namespace FreeW.App.Avalonia.Tests;

public sealed class PdfBidiFontResolverTests
{
    [Fact]
    public void ReusesFaceForSupportedGraphemesAndVariationSelectors()
    {
        using var resolver = new PdfBidiFontResolver();
        var format = RunFormatting.Default;
        var face = resolver.Resolve(format, "A");
        using var font = new SKFont(face);
        Assert.NotEqual(0, font.GetGlyph('A'));
        Assert.Same(face, resolver.Resolve(format, "A"));
        Assert.Same(face, resolver.Resolve(format, "A\uFE0F"));
    }

    [Fact]
    public void UsesOneFallbackFaceForAnEntireGraphemeWhenAvailable()
    {
        const string element = "\u05E9\u05B8";
        foreach (var family in new[] { "Liberation Sans", "Lato", "Arial", "DejaVu Math TeX Gyre", "Courier New" })
        {
            using var primary = SkiaTypefaceResolver.Resolve(family, SKFontStyleWeight.Normal, SKFontStyleSlant.Upright);
            using var primaryFont = new SKFont(primary);
            if (primaryFont.GetGlyph(0x05E9) != 0 && primaryFont.GetGlyph(0x05B8) != 0) continue;
            using var match = SKFontManager.Default.MatchCharacter(primary.FamilyName,
                primaryFont.GetGlyph(0x05E9) == 0 ? 0x05E9 : 0x05B8);
            if (match is null) continue;
            using var matchFont = new SKFont(match);
            if (matchFont.GetGlyph(0x05E9) == 0 || matchFont.GetGlyph(0x05B8) == 0) continue;

            using var resolver = new PdfBidiFontResolver();
            var face = resolver.Resolve(RunFormatting.Default with { FontFamily = family }, element);
            using var font = new SKFont(face);
            Assert.NotEqual(0, font.GetGlyph(0x05E9));
            Assert.NotEqual(0, font.GetGlyph(0x05B8));
            return;
        }
        // Some hosts have no suitable installed fallback pair.
    }
}
