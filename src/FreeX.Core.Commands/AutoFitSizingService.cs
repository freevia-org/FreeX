using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// One cell's contribution to an AutoFit measurement: its display text, whether Wrap Text is
/// enabled for it, its own column's width (in the same character-based unit as
/// <see cref="AutoFitSizingService.EstimateColumnWidth"/>), its TextRotation (Format Cells >
/// Alignment > Orientation; -90..90 degrees, or 255 for stacked/vertical text, matching the
/// normalized range used by <c>CellStyle.TextRotation</c> and
/// <c>CellTextOrientationLayoutPlanner</c>), and its own font size in points (<c>CellStyle.FontSize</c>;
/// 0/unset falls back to the row's default line height). <see cref="AutoFitSizingService.EstimateRowHeight"/>
/// uses the wrap flag and column width together to size wrapped multi-line text to the number of
/// visual lines it occupies at that column's width, uses TextRotation to grow the row for angled
/// or stacked text, and scales each cell's own line height by its FontSize so a single large-font
/// cell (e.g. a heading) grows the row even when unwrapped and unrotated, matching Excel.
/// </summary>
public readonly record struct AutoFitCellText(string Text, bool WrapText = false, double ColumnWidth = 0, int TextRotation = 0, double FontSize = 0)
{
    /// <summary>Font family of the cell (null/empty measures as Calibri).</summary>
    public string? FontName { get; init; }

    public bool Bold { get; init; }

    /// <summary>Indent level (Format Cells > Alignment > Indent); adds about 1.7 width units per level.</summary>
    public int IndentLevel { get; init; }

    /// <summary>
    /// True for numbers, dates, times and booleans: Excel never wraps these onto extra lines, so a
    /// numeric cell with Wrap Text on still sizes to a single line.
    /// </summary>
    public bool IsNumeric { get; init; }
}

public static class AutoFitSizingService
{
    /// <summary>Lowest width AutoFit returns (Excel shrinks a column to its content, down to a single narrow glyph).</summary>
    public const double MinimumColumnWidth = 1.0;
    public const double MaximumColumnWidth = 255.0;
    public const double MinimumRowHeight = 16.0;

    /// <summary>Excel's own row-height ceiling is 409.5 points; <see cref="Sheet.RowHeights"/> stores pixels at 96 DPI, so the pixel-unit clamp used here is that same cap converted (409.5 * 96/72).</summary>
    public const double MaximumRowHeight = 409.5 * (96.0 / 72.0);

    private const double PixelsPerPoint = 96.0 / 72.0;

    /// <summary>Builds the AutoFit input for a cell from its display text, style and value.</summary>
    public static AutoFitCellText CreateCellText(string text, CellStyle style, ScalarValue? value) =>
        new(text, style.WrapText, TextRotation: style.TextRotation, FontSize: style.FontSize)
        {
            FontName = style.FontName,
            Bold = style.Bold,
            IndentLevel = style.IndentLevel,
            IsNumeric = value is NumberValue or DateTimeValue or BoolValue or ErrorValue,
        };

    /// <summary>Extra points Excel adds around rotated text (probed).</summary>
    private const double RotatedTextPaddingPoints = 1.5;

    /// <summary>
    /// Sizes a column to its content the way Excel's AutoFit does: each cell's display text is
    /// measured per line with per-font glyph widths (scaled by point size and bold), plus a small
    /// constant, and the widest wins. Unlike the old behaviour there is no floor at the default
    /// width -- Excel shrinks a column of short text below the default. A wrapped cell contributes its
    /// longest word (it will wrap), an indented cell adds its indent, and rotated or stacked text
    /// contributes the width of its rotated bounding box.
    /// </summary>
    public static double EstimateColumnWidth(IEnumerable<AutoFitCellText> displayTexts, double defaultWidth)
    {
        var longestUnits = 0.0;
        foreach (var cellText in displayTexts)
        {
            var widthUnits = MeasureColumnContribution(cellText);
            longestUnits = Math.Max(longestUnits, widthUnits);
        }

        var estimate = longestUnits <= 0 ? defaultWidth : longestUnits;
        return Math.Clamp(estimate, MinimumColumnWidth, MaximumColumnWidth);
    }

    private static double MeasureColumnContribution(AutoFitCellText cellText)
    {
        var rotation = cellText.TextRotation;
        var longestLineUnits = 0.0;
        var longestWordUnits = 0.0;
        var longestLineLength = 0;
        foreach (var line in EnumerateLines(cellText.Text))
        {
            longestLineLength = Math.Max(longestLineLength, line.Length);
            longestLineUnits = Math.Max(longestLineUnits, AutoFitTextMetrics.MeasureLine(line, cellText.FontName, cellText.FontSize, cellText.Bold));
            foreach (var word in line.Split(' '))
                longestWordUnits = Math.Max(longestWordUnits, AutoFitTextMetrics.MeasureLine(word, cellText.FontName, cellText.FontSize, cellText.Bold));
        }

        if (longestLineLength == 0)
            return 0;

        if (rotation != 0 && !cellText.IsNumeric)
            return EstimateRotatedWidthUnits(cellText, longestLineUnits, longestLineLength, rotation);

        var units = cellText.WrapText && !cellText.IsNumeric ? longestWordUnits : longestLineUnits;
        units += AutoFitTextMetrics.ColumnFitPadding + cellText.IndentLevel * AutoFitTextMetrics.IndentWidthUnits;
        return units;
    }

    /// <summary>Back-compat overload for callers without font information (measured as Calibri 11).</summary>
    public static double EstimateColumnWidth(IEnumerable<string> displayTexts, double defaultWidth) =>
        EstimateColumnWidth(displayTexts.Select(text => new AutoFitCellText(text)), defaultWidth);

    /// <summary>
    /// Sizes a row to its tallest cell. Each cell contributes its line count times the line height of
    /// its own font and size (a probed per-font table). A cell with Wrap Text breaks its text into
    /// the visual lines that fit its column (greedy word wrap with per-glyph widths); without Wrap
    /// Text a cell is always one line, even if it contains line breaks, and a numeric cell never wraps.
    /// Rotated cells grow the row from the rotated bounding box.
    /// </summary>
    public static double EstimateRowHeight(IEnumerable<AutoFitCellText> displayTexts, double defaultHeight)
    {
        var estimate = defaultHeight;
        var defaultLineHeight = Math.Max(defaultHeight, MinimumRowHeight);

        foreach (var cellText in displayTexts)
        {
            var lineHeightPoints = cellText.FontSize > 0
                ? AutoFitTextMetrics.LineHeightPoints(cellText.FontName, cellText.FontSize)
                : defaultLineHeight / PixelsPerPoint;
            var lineHeight = lineHeightPoints * PixelsPerPoint;

            double heightPixels;
            if (cellText.TextRotation != 0 && !cellText.IsNumeric)
            {
                var units = EstimateRotatedHeightUnits(cellText);
                if (units <= 0)
                    continue;
                heightPixels = cellText.TextRotation == 255 ? units * lineHeight : units * PixelsPerPoint;
            }
            else
            {
                heightPixels = EstimateLineCount(cellText) * lineHeight;
            }

            estimate = Math.Max(estimate, heightPixels);
        }

        return Math.Clamp(estimate, MinimumRowHeight, MaximumRowHeight);
    }

    /// <summary>Back-compat overload for callers without wrap/column-width information (no wrapping applied).</summary>
    public static double EstimateRowHeight(IEnumerable<string> displayTexts, double defaultHeight) =>
        EstimateRowHeight(displayTexts.Select(text => new AutoFitCellText(text)), defaultHeight);

    private static int EstimateLineCount(AutoFitCellText cellText)
    {
        if (string.IsNullOrEmpty(cellText.Text) || !cellText.WrapText || cellText.IsNumeric)
            return 1;

        // Text fits a line while it is no wider than the column (plus Excel's small slack) less its indent.
        var available = cellText.ColumnWidth + 0.15 - cellText.IndentLevel * AutoFitTextMetrics.IndentWidthUnits;
        if (cellText.ColumnWidth <= 0 || available <= 0)
            return EnumerateLines(cellText.Text).Count();

        var lineCount = 0;
        foreach (var line in EnumerateLines(cellText.Text))
            lineCount += AutoFitTextMetrics.CountWrappedLines(line, available, cellText.FontName, cellText.FontSize, cellText.Bold);

        return lineCount;
    }

    /// <summary>
    /// Row-height contribution of a rotated or stacked cell: for stacked text (255) the number of
    /// glyph lines; for an angled run the height in points of its rotated bounding box (probed
    /// against Excel: a 90 degree run is its text width plus a little padding).
    /// </summary>
    private static double EstimateRotatedHeightUnits(AutoFitCellText cellText)
    {
        var longestLine = 0;
        var longestUnits = 0.0;
        foreach (var line in EnumerateLines(cellText.Text))
        {
            longestLine = Math.Max(longestLine, line.Length);
            longestUnits = Math.Max(longestUnits, AutoFitTextMetrics.MeasureLine(line, cellText.FontName, cellText.FontSize, cellText.Bold));
        }

        if (longestLine == 0)
            return 1;

        if (cellText.TextRotation == 255)
            return longestLine;

        var rotation = cellText.TextRotation;
        if (rotation is < -90 or > 90)
            return 1;

        var lineHeightPoints = AutoFitTextMetrics.LineHeightPoints(cellText.FontName, cellText.FontSize > 0 ? cellText.FontSize : 11);
        var textPoints = longestUnits * AutoFitTextMetrics.PointsPerWidthUnit;
        var radians = Math.Abs(rotation) * Math.PI / 180.0;
        return textPoints * Math.Sin(radians) + lineHeightPoints * Math.Cos(radians) + RotatedTextPaddingPoints;
    }

    private static double EstimateRotatedWidthUnits(AutoFitCellText cellText, double longestLineUnits, int longestLine, int rotation)
    {
        var lineHeightPoints = AutoFitTextMetrics.LineHeightPoints(cellText.FontName, cellText.FontSize > 0 ? cellText.FontSize : 11);
        if (rotation == 255)
        {
            // Stacked text: one glyph wide.
            return AutoFitTextMetrics.GlyphWidth(cellText.Text.Trim().FirstOrDefault('0'), cellText.FontName) + AutoFitTextMetrics.ColumnFitPadding;
        }

        if (rotation is < -90 or > 90)
            return longestLineUnits + AutoFitTextMetrics.ColumnFitPadding;

        var textPoints = longestLineUnits * AutoFitTextMetrics.PointsPerWidthUnit;
        var radians = Math.Abs(rotation) * Math.PI / 180.0;
        var widthPoints = textPoints * Math.Cos(radians) + lineHeightPoints * Math.Sin(radians);
        if (Math.Abs(rotation) == 90)
            widthPoints += 7;

        return Math.Max(1, widthPoints / AutoFitTextMetrics.PointsPerWidthUnit);
    }

    private static IEnumerable<string> EnumerateLines(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            yield return "";
            yield break;
        }

        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) is not null)
            yield return line;
    }
}
