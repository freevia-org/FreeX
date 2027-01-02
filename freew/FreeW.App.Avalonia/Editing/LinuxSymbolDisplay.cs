using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

/// <summary>Maps Symbol-encoded private-use glyphs to Unicode for Linux font fallback.</summary>
internal static class LinuxSymbolDisplay
{
    // Adobe Symbol to Unicode: https://www.unicode.org/Public/MAPPINGS/VENDORS/ADOBE/symbol.txt
    // Copyright (c) 1991-2011 Unicode, Inc. All Rights reserved.
    // This file is provided as-is by Unicode, Inc. (The Unicode Consortium).
    // No claims are made as to fitness for any particular purpose. No
    // warranties of any kind are expressed or implied. The recipient
    // agrees to determine applicability of information provided. If this
    // file has been provided on magnetic media by Unicode, Inc., the sole
    // remedy for any claim will be exchange of defective media within 90
    // days of receipt.
    // Unicode, Inc. hereby grants the right to freely use the information
    // supplied in this file in the creation of products supporting the
    // Unicode Standard, and to make copies of this file in any form for
    // internal or external distribution as long as this notice remains
    // attached.
    // Private-use entries in the source table are deliberately not remapped.
    private const string UnicodeByByte =
        "\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000" +
        "\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000" +
        "\u0020\u0021\u2200\u0023\u2203\u0025\u0026\u220b\u0028\u0029\u2217\u002b\u002c\u2212\u002e\u002f" +
        "\u0030\u0031\u0032\u0033\u0034\u0035\u0036\u0037\u0038\u0039\u003a\u003b\u003c\u003d\u003e\u003f" +
        "\u2245\u0391\u0392\u03a7\u0394\u0395\u03a6\u0393\u0397\u0399\u03d1\u039a\u039b\u039c\u039d\u039f" +
        "\u03a0\u0398\u03a1\u03a3\u03a4\u03a5\u03c2\u03a9\u039e\u03a8\u0396\u005b\u2234\u005d\u22a5\u005f" +
        "\u0000\u03b1\u03b2\u03c7\u03b4\u03b5\u03c6\u03b3\u03b7\u03b9\u03d5\u03ba\u03bb\u00b5\u03bd\u03bf" +
        "\u03c0\u03b8\u03c1\u03c3\u03c4\u03c5\u03d6\u03c9\u03be\u03c8\u03b6\u007b\u007c\u007d\u223c\u0000" +
        "\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000" +
        "\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000" +
        "\u20ac\u03d2\u2032\u2264\u2044\u221e\u0192\u2663\u2666\u2665\u2660\u2194\u2190\u2191\u2192\u2193" +
        "\u00b0\u00b1\u2033\u2265\u00d7\u221d\u2202\u2022\u00f7\u2260\u2261\u2248\u2026\u0000\u0000\u21b5" +
        "\u2135\u2111\u211c\u2118\u2297\u2295\u2205\u2229\u222a\u2283\u2287\u2284\u2282\u2286\u2208\u2209" +
        "\u2220\u2207\u0000\u0000\u0000\u220f\u221a\u22c5\u00ac\u2227\u2228\u21d4\u21d0\u21d1\u21d2\u21d3" +
        "\u25ca\u2329\u0000\u0000\u0000\u2211\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000" +
        "\u0000\u232a\u222b\u2320\u0000\u2321\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000\u0000";

    internal static char Glyph(char value, RunFormatting format, bool enabled)
    {
        if (!enabled)
            return value;
        var original = value;
        var font = Font(format);
        // Explicit w:sym runs may encode the font's byte directly instead of in F0xx.
        if (value is >= '\u0020' and <= '\u00ff' && !string.IsNullOrEmpty(format.SymbolFont)
            && string.Equals(font, format.SymbolFont, StringComparison.OrdinalIgnoreCase))
            value = (char)(0xf000 + value);
        if (value is < '\uf020' or > '\uf0ff')
            return value;
        if (LinuxDingbatMap.Table(font) is { } table)
        {
            var glyph = LinuxDingbatMap.Glyph(value, table);
            return glyph == value ? original : glyph;
        }
        if (!string.Equals(font, "Symbol", StringComparison.OrdinalIgnoreCase)) return original;
        var mapped = UnicodeByByte[value - 0xf000];
        return mapped == '\0' ? original : mapped;
    }

    internal static RunFormatting Formatting(RunFormatting format, bool enabled)
    {
        var font = Font(format);
        return enabled && font is not null
            ? format with { FontFamily = "DejaVu Sans", SymbolFont = font }
            : format;
    }

    private static string? Font(RunFormatting format)
    {
        static bool Supported(string? font) => string.Equals(font, "Symbol", StringComparison.OrdinalIgnoreCase)
            || LinuxDingbatMap.Table(font) is not null;
        return Supported(format.SymbolFont) ? format.SymbolFont : Supported(format.FontFamily) ? format.FontFamily : null;
    }
}
