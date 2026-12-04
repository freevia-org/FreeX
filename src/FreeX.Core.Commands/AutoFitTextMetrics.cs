using System.Globalization;

namespace FreeX.Core.Commands;

/// <summary>
/// Headless text measurement for AutoFit, calibrated against real Excel (autofit probes of ten-
/// and twenty-character runs of every printable ASCII glyph in Aptos Narrow, Calibri and Arial at
/// 11 pt). Widths are in Excel column-width units (one unit is the width of a digit of the default
/// font), which scale linearly with the point size; row line heights are in points.
/// </summary>
public static class AutoFitTextMetrics
{
    /// <summary>Constant Excel adds to a measured text width when it sizes a column to fit.</summary>
    public const double ColumnFitPadding = 0.1;

    /// <summary>Width of one indent level in column-width units (Excel: about 1.7 per level).</summary>
    public const double IndentWidthUnits = 1.7;

    /// <summary>Points of text per column-width unit (a 7 px digit at 96 DPI).</summary>
    public const double PointsPerWidthUnit = 5.25;

    private const double BoldFactor = 1.046;
    private const double BaselinePointSize = 11.0;

    private static readonly double[] AptosNarrowTable = Parse("0.700 0.700 1.027 1.027 1.582 1.263 0.409 0.700 0.700 1.027 1.027 0.545 0.700 0.545 0.700 1.027 1.027 1.027 1.027 1.027 1.027 1.027 1.027 1.027 1.027 0.545 0.545 1.027 1.027 1.027 1.000 1.691 1.137 1.137 1.300 1.300 1.027 1.027 1.300 1.300 0.545 0.700 1.137 0.928 1.555 1.418 1.418 1.137 1.418 1.137 1.027 1.000 1.300 1.137 1.691 1.137 1.027 1.000 0.545 0.700 0.545 1.137 0.846 1.027 1.137 1.137 1.027 1.137 1.027 0.545 1.000 1.137 0.545 0.545 1.000 0.545 1.691 1.137 1.137 1.137 1.137 0.700 1.000 0.645 1.137 0.846 1.418 0.846 0.846 0.846 0.545 1.000 0.545 1.027");
    private static readonly double[] CalibriTable = Parse("0.700 0.846 1.027 1.027 1.555 1.418 0.455 0.700 0.700 1.027 1.027 0.545 0.700 0.545 0.846 1.027 1.027 1.027 1.027 1.027 1.027 1.027 1.027 1.027 1.027 0.545 0.545 1.027 1.027 1.027 1.000 1.863 1.263 1.137 1.137 1.300 1.027 1.000 1.300 1.300 0.545 0.700 1.137 0.846 1.763 1.418 1.418 1.137 1.418 1.137 1.000 1.027 1.300 1.263 1.863 1.137 1.027 1.000 0.700 0.846 0.700 1.027 1.027 0.545 1.027 1.137 0.846 1.137 1.137 0.700 1.000 1.137 0.545 0.545 1.000 0.545 1.691 1.137 1.137 1.137 1.137 0.737 0.846 0.700 1.137 1.000 1.555 1.000 1.000 0.846 0.700 1.000 0.700 1.027");
    private static readonly double[] ArialTable = Parse("0.700 0.737 1.137 1.137 1.863 1.418 0.409 0.700 0.700 0.846 1.263 0.545 0.700 0.545 0.545 1.137 1.137 1.137 1.137 1.137 1.137 1.137 1.137 1.137 1.137 0.545 0.545 1.263 1.263 1.263 1.137 2.109 1.391 1.418 1.555 1.555 1.418 1.263 1.582 1.491 0.545 1.027 1.418 1.137 1.763 1.491 1.691 1.418 1.691 1.555 1.418 1.300 1.491 1.391 2.109 1.391 1.300 1.209 0.545 0.545 0.545 1.027 1.137 0.700 1.137 1.137 1.137 1.137 1.137 0.645 1.137 1.137 0.454 0.409 1.000 0.409 1.846 1.137 1.209 1.137 1.137 0.700 1.137 0.545 1.137 1.027 1.555 1.000 1.027 1.137 0.700 0.545 0.700 1.263");

    private static double[] Parse(string values) =>
        values.Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();

    private enum Family { AptosNarrow, Calibri, Arial, Monospace, Other }

    private static Family Classify(string? fontName)
    {
        if (string.IsNullOrWhiteSpace(fontName))
            return Family.Calibri;
        if (fontName.Contains("aptos", StringComparison.OrdinalIgnoreCase))
            return Family.AptosNarrow;
        if (fontName.Contains("arial", StringComparison.OrdinalIgnoreCase) ||
            fontName.Contains("helvetica", StringComparison.OrdinalIgnoreCase) ||
            fontName.Contains("verdana", StringComparison.OrdinalIgnoreCase) ||
            fontName.Contains("segoe", StringComparison.OrdinalIgnoreCase) ||
            fontName.Contains("tahoma", StringComparison.OrdinalIgnoreCase))
        {
            return Family.Arial;
        }

        if (fontName.Contains("courier", StringComparison.OrdinalIgnoreCase) ||
            fontName.Contains("consolas", StringComparison.OrdinalIgnoreCase) ||
            fontName.Contains("mono", StringComparison.OrdinalIgnoreCase))
        {
            return Family.Monospace;
        }

        return Family.Calibri;
    }

    private static double SpaceWidth(Family family) => family switch
    {
        Family.AptosNarrow => 0.42,
        Family.Arial => 0.56,
        _ => 0.45,
    };

    /// <summary>Width of one glyph at 11 pt in column-width units.</summary>
    public static double GlyphWidth(char ch, string? fontName)
    {
        var family = Classify(fontName);
        if (family == Family.Monospace)
            return 1.257;
        if (ch == ' ')
            return SpaceWidth(family);
        if (ch == '	')
            return 0;

        if (ch is >= '!' and <= '~')
        {
            var table = family switch
            {
                Family.AptosNarrow => AptosNarrowTable,
                Family.Arial => ArialTable,
                _ => CalibriTable,
            };
            return table[ch - '!'];
        }

        // East Asian wide glyphs take two digit widths; everything else is close to a digit.
        return ch >= 0x2E80 && (ch < 0xA000 || ch is >= (char)0xAC00 and <= (char)0xD7AF || ch is >= (char)0xFF00 and <= (char)0xFFEF)
            ? 2.0
            : 1.027;
    }

    private static double ScaleFor(double fontSize, bool bold)
    {
        var scale = (fontSize > 0 ? fontSize : BaselinePointSize) / BaselinePointSize;
        return bold ? scale * BoldFactor : scale;
    }

    /// <summary>Width of one line of text in column-width units (no padding).</summary>
    public static double MeasureLine(string line, string? fontName, double fontSize, bool bold)
    {
        var total = 0.0;
        foreach (var ch in line)
            total += GlyphWidth(ch, fontName);

        return total * ScaleFor(fontSize, bold);
    }

    /// <summary>Width of one unbroken word, used to wrap text.</summary>
    public static double MeasureWord(string word, string? fontName, double fontSize, bool bold) =>
        MeasureLine(word, fontName, fontSize, bold);

    /// <summary>
    /// Greedy word wrap of one logical line into the available width (column-width units); a word
    /// wider than the line breaks between characters, as Excel does. Returns the visual line count.
    /// </summary>
    public static int CountWrappedLines(string line, double availableWidth, string? fontName, double fontSize, bool bold)
    {
        if (line.Length == 0)
            return 1;

        var lines = 1;
        var used = 0.0;
        var space = GlyphWidth(' ', fontName) * ScaleFor(fontSize, bold);
        var first = true;
        foreach (var word in line.Split(' '))
        {
            var wordWidth = MeasureWord(word, fontName, fontSize, bold);
            var needed = first ? wordWidth : used + space + wordWidth;
            if (needed <= availableWidth)
            {
                used = needed;
                first = false;
                continue;
            }

            if (!first)
            {
                lines++;
                used = 0;
            }

            if (wordWidth <= availableWidth)
            {
                used = wordWidth;
                first = false;
                continue;
            }

            // Break the long word between characters.
            used = 0;
            foreach (var ch in word)
            {
                var glyph = GlyphWidth(ch, fontName) * ScaleFor(fontSize, bold);
                if (used + glyph > availableWidth && used > 0)
                {
                    lines++;
                    used = 0;
                }

                used += glyph;
            }

            first = false;
        }

        return lines;
    }

    /// <summary>Height of one text line in points (probed: Excel autofit row heights per font and size).</summary>
    public static double LineHeightPoints(string? fontName, double fontSize)
    {
        var size = fontSize > 0 ? fontSize : BaselinePointSize;
        var family = Classify(fontName);
        var height = family switch
        {
            Family.AptosNarrow => 1.30 * size,
            Family.Arial => 1.255 * size,
            Family.Monospace => 1.28 * size,
            _ => 1.271 * size + 0.5,
        };

        if (fontName is not null && fontName.Contains("segoe", StringComparison.OrdinalIgnoreCase))
            height = 1.40 * size + 1.5;
        else if (fontName is not null && fontName.Contains("verdana", StringComparison.OrdinalIgnoreCase))
            height = 1.215 * size + 0.9;

        return Math.Round(height * 2, MidpointRounding.AwayFromZero) / 2;
    }
}
