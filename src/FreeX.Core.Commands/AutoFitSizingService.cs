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
public readonly record struct AutoFitCellText(string Text, bool WrapText = false, double ColumnWidth = 0, int TextRotation = 0, double FontSize = 0, string? FontName = null);

public static class AutoFitSizingService
{
    public const double MinimumColumnWidth = 3.0;
    public const double MaximumColumnWidth = 255.0;
    public const double MinimumRowHeight = 16.0;

    /// <summary>Excel's own row-height ceiling is 409.5 points; <see cref="Sheet.RowHeights"/> stores pixels at 96 DPI, so the pixel-unit clamp used here is that same cap converted (409.5 * 96/72).</summary>
    public const double MaximumRowHeight = 409.5 * (96.0 / 72.0);

    /// <summary>
    /// Pixels of line height per point of font size, from the line Excel 365 uses for Calibri 11:
    /// 14.5pt (19.33px at 96 DPI), so two Alt+Enter lines make a 29pt row as in Excel and a 16pt
    /// font about 21pt, i.e. ~1.758 px/pt. Used to scale a cell's own <see cref="AutoFitCellText.FontSize"/> into a line height when it
    /// differs from the row's default font, so a large-font cell grows the row even when
    /// unwrapped and unrotated.
    /// </summary>
    private const double DefaultFontSizePoints = 11.0;
    private const double DefaultLineHeightPixels = 14.5 * 96.0 / 72.0;
    private const double LineHeightPixelsPerFontPoint = DefaultLineHeightPixels / DefaultFontSizePoints;

    /// <summary>Characters of usable width per column-width unit, mirroring the "+2.0" padding used by <see cref="EstimateColumnWidth"/>.</summary>
    private const double ColumnWidthPadding = 2.0;

    /// <summary>
    /// Approximate glyph width as a fraction of line height, used only to project a rotated
    /// text run's on-screen bounding-box height in the absence of real font metrics (this
    /// service is character-count based throughout, never measuring actual glyphs).
    /// </summary>
    private const double CharacterWidthToLineHeightRatio = 0.6;

    private const double ExcelLinePoints = 14.5;
    private const double RotatedMarginPoints = 0.1;
    private const double RotatedMarginPointsPerSine = 5.1;
    private const double RotatedProjectionScale = 0.95;
    private const double StackedMarginPoints = 1.0;

    // Calibri advance widths in 1/2048 em for ASCII letters and space; digits and anything else
    // use the digit width (1038), which is close for most punctuation and wide for i/l-like ones.
    private static readonly Dictionary<char, int> CalibriAdvanceWidths = new()
    {
        [' '] = 463,
        ['a'] = 981, ['b'] = 1076, ['c'] = 866, ['d'] = 1076, ['e'] = 1019, ['f'] = 625, ['g'] = 964,
        ['h'] = 1076, ['i'] = 470, ['j'] = 490, ['k'] = 931, ['l'] = 470, ['m'] = 1636, ['n'] = 1076,
        ['o'] = 1080, ['p'] = 1076, ['q'] = 1076, ['r'] = 714, ['s'] = 801, ['t'] = 686, ['u'] = 1076,
        ['v'] = 925, ['w'] = 1464, ['x'] = 887, ['y'] = 927, ['z'] = 809,
        ['A'] = 1185, ['B'] = 1114, ['C'] = 1092, ['D'] = 1260, ['E'] = 1000, ['F'] = 941, ['G'] = 1292,
        ['H'] = 1276, ['I'] = 516, ['J'] = 653, ['K'] = 1064, ['L'] = 861, ['M'] = 1751, ['N'] = 1322,
        ['O'] = 1356, ['P'] = 1058, ['Q'] = 1378, ['R'] = 1112, ['S'] = 941, ['T'] = 998, ['U'] = 1314,
        ['V'] = 1162, ['W'] = 1822, ['X'] = 1063, ['Y'] = 998, ['Z'] = 959,
        ['.'] = 517, [','] = 511, [':'] = 548, [';'] = 548, ['\''] = 452, ['-'] = 627, ['('] = 621, [')'] = 621,
        ['/'] = 792,
    };

    /// <summary>
    /// The column width Excel widens a default-width column to when a typed, auto-formatted number
    /// would not fit ("$1,234.50" in an 8.43 column becomes 8.71), or null when it fits.
    /// </summary>
    public static double? EstimateEntryColumnWidth(string displayText, string numberFormat, double fontSize, double currentWidth)
    {
        if (string.IsNullOrEmpty(displayText))
            return null;

        // A "_)" in the format pads the text by the width of ")" (rendered here as a space).
        var text = displayText;
        if (numberFormat.Contains("_)", StringComparison.Ordinal) && text.EndsWith(' '))
            text = text[..^1] + ")";

        var points = fontSize > 0 ? fontSize : DefaultFontSizePoints;
        var neededPixels = Math.Ceiling(MeasureCalibriEm(text) * points * 96.0 / 72.0) + 2.0;
        var currentPixels = FreeX.Core.Model.ExcelColumnWidthConverter.ColumnWidthToPixels(currentWidth);
        if (neededPixels <= currentPixels)
            return null;

        return Math.Round(FreeX.Core.Model.ExcelColumnWidthConverter.PixelsToColumnWidth(neededPixels), 2);
    }

    private static double MeasuredTextColumnWidth(double em, double fontSize)
    {
        var points = fontSize > 0 ? fontSize : DefaultFontSizePoints;
        var pixels = em * points * 96.0 / 72.0;
        return Math.Round(Math.Max(0, (pixels - 2.0) / 7.0), 2);
    }

    /// <summary>Measures a line using the same Calibri advances used for column sizing.</summary>
    public static double MeasureTextWidthPixels(string text, double fontSize = 11) =>
        MeasureCalibriEm(text) * (fontSize > 0 ? fontSize : DefaultFontSizePoints) * 96.0 / 72.0;

    /// <summary>Width of a line of Calibri text in em (multiply by the font size in points).</summary>
    private static double MeasureCalibriEm(string line)
    {
        var units = 0;
        foreach (var ch in line)
            units += CalibriAdvanceWidths.TryGetValue(ch, out var width) ? width : ch > 0x2E7F ? 2048 : 1038;
        return units / 2048.0;
    }

    /// <summary>
    /// Estimates AutoFit column width from each cell's display text, narrowing the estimate for
    /// cells with a non-zero <see cref="AutoFitCellText.TextRotation"/> (255 for stacked/vertical
    /// text, or an angled -90..90 orientation) instead of measuring the unrotated string length --
    /// stacked text only needs one glyph's width per column, and an angled run's horizontal
    /// footprint is shorter than its full character count, matching Excel narrowing columns for
    /// rotated/stacked content rather than over-widening them.
    /// </summary>
    public static double EstimateColumnWidth(IEnumerable<AutoFitCellText> displayTexts, double defaultWidth)
    {
        var longestUnits = 0.0;
        foreach (var cellText in displayTexts)
        {
            var longestLine = 0;
            var longestEm = 0.0;
            foreach (var line in EnumerateLines(cellText.Text))
            {
                longestLine = Math.Max(longestLine, line.Length);
                longestEm = Math.Max(longestEm, MeasureCalibriEm(line));
            }

            // Unrotated text is measured in Calibri advance widths and converted to Excel's
            // column width (7px per character plus 5px of padding), leaving the 3px Excel adds:
            // "A much longer item name" AutoFits to 21.7 (157px).
            var widthUnits = cellText.TextRotation == 0
                ? (longestLine == 0 ? 0 : MeasuredTextColumnWidth(longestEm, cellText.FontSize) - ColumnWidthPadding)
                : EstimateRotatedWidthUnits(longestLine, cellText.TextRotation);
            longestUnits = Math.Max(longestUnits, widthUnits);
        }

        var estimate = longestUnits <= 0
            ? defaultWidth
            : Math.Max(defaultWidth, longestUnits + ColumnWidthPadding);

        return Math.Clamp(estimate, MinimumColumnWidth, MaximumColumnWidth);
    }

    /// <summary>Back-compat overload for callers without rotation information (no rotation applied).</summary>
    public static double EstimateColumnWidth(IEnumerable<string> displayTexts, double defaultWidth) =>
        EstimateColumnWidth(displayTexts.Select(text => new AutoFitCellText(text)), defaultWidth);

    /// <summary>
    /// Estimates AutoFit row height from each cell's display text and line count. When a cell has
    /// Wrap Text enabled, its text is additionally wrapped at its own <see cref="AutoFitCellText.ColumnWidth"/>
    /// (the same character-based metric used by <see cref="EstimateColumnWidth"/>) so long single-line
    /// content that visually wraps in a narrow column is sized to its wrapped line count, matching
    /// Excel's "AutoFit Row Height" behavior for wrapped cells. When a cell has a non-zero
    /// <see cref="AutoFitCellText.TextRotation"/> (an angled orientation, or 255 for
    /// stacked/vertical text), the row height instead grows from the rotated text's projected
    /// bounding-box height (an angled long string projects a taller box; stacked text needs one
    /// line-height per character) rather than the plain line count, matching Excel's AutoFit for
    /// rotated cells. A cell with no rotation is unaffected -- its height is computed exactly as
    /// before.
    /// </summary>
    public static double EstimateRowHeight(IEnumerable<AutoFitCellText> displayTexts, double defaultHeight)
    {
        var defaultLineHeight = Math.Max(defaultHeight, MinimumRowHeight);
        var estimate = 0.0;
        var hasCells = false;

        foreach (var cellText in displayTexts)
        {
            var heightUnits = cellText.TextRotation == 0
                ? EstimateLineCount(cellText.Text, cellText.WrapText, cellText.ColumnWidth, cellText.FontSize)
                : EstimateRotatedHeightUnits(cellText.Text, cellText.TextRotation);

            if (heightUnits <= 0)
                continue;

            // A cell's own font size (when larger/smaller than the row's default font) scales its
            // contribution's line height instead of always using the row's default -- otherwise a
            // large-font, unwrapped/unrotated cell (heightUnits == 1) would never grow the row past
            // defaultHeight, clipping the glyph.
            hasCells = true;
            var measured = ExcelAutoFitLineMetrics.TryGetHeight(
                cellText.FontName, cellText.FontSize, cellText.TextRotation == 0 ? heightUnits : 1, out var measuredHeight);
            var lineHeight = cellText.FontSize > 0 ? cellText.FontSize * LineHeightPixelsPerFontPoint : defaultLineHeight;
            var height = measured
                ? (cellText.TextRotation == 0 ? measuredHeight : heightUnits * measuredHeight)
                : heightUnits * lineHeight;
            estimate = Math.Max(estimate, measured ? height : Math.Max(defaultHeight, height));
        }

        return Math.Clamp(hasCells ? estimate : defaultHeight, MinimumRowHeight, MaximumRowHeight);
    }

    /// <summary>Back-compat overload for callers without wrap/column-width information (no wrapping applied).</summary>
    public static double EstimateRowHeight(IEnumerable<string> displayTexts, double defaultHeight) =>
        EstimateRowHeight(displayTexts.Select(text => new AutoFitCellText(text)), defaultHeight);

    private static int EstimateLineCount(string text, bool wrapText, double columnWidth, double fontSize = 0)
    {
        if (string.IsNullOrEmpty(text))
            return 1;

        var lineCount = 0;
        foreach (var line in EnumerateLines(text))
            lineCount += wrapText ? CountWordWrappedLines(line, columnWidth, fontSize) : 1;

        return lineCount;
    }

    /// <summary>Pixels Excel keeps clear inside a cell's left and right edges when it wraps text.</summary>
    private const double WrapHorizontalMarginPixels = 3.0;

    /// <summary>
    /// Counts the lines a logical line wraps onto, breaking at spaces the way Excel does and measuring
    /// each line in Calibri advance widths (a word wider than the cell breaks between characters).
    /// </summary>
    internal static int CountWordWrappedLines(string line, double columnWidth, double fontSize = 0)
    {
        if (line.Length == 0)
            return 1;

        var points = fontSize > 0 ? fontSize : DefaultFontSizePoints;
        var columnPixels = Math.Truncate(columnWidth * 7.0 + 5.0);
        var available = columnPixels - 2 * WrapHorizontalMarginPixels;
        if (available <= 0)
            return 1;

        double Width(string text) => MeasureCalibriEm(text) * points * 96.0 / 72.0;

        var lines = 1;
        var current = string.Empty;
        foreach (var word in line.Split(' '))
        {
            var candidate = current.Length == 0 ? word : current + " " + word;
            if (Width(candidate) <= available)
            {
                current = candidate;
                continue;
            }

            if (current.Length > 0)
            {
                lines++;
                current = string.Empty;
            }

            // A word wider than the cell breaks between characters.
            foreach (var ch in word)
            {
                var next = current + ch;
                if (current.Length > 0 && Width(next) > available)
                {
                    lines++;
                    current = ch.ToString();
                }
                else
                {
                    current = next;
                }
            }
        }

        return lines;
    }

    /// <summary>
    /// Estimates the row-height contribution (in multiples of one line-height) of a rotated or
    /// stacked cell's longest logical line, ignoring Wrap Text (Excel's rotated/vertical
    /// orientations are sized from the unwrapped run).
    /// </summary>
    private static double EstimateRotatedHeightUnits(string text, int textRotation)
    {
        if (string.IsNullOrEmpty(text))
            return 1;

        var longestLine = 0;
        foreach (var line in EnumerateLines(text))
            longestLine = Math.Max(longestLine, line.Length);

        if (longestLine == 0)
            return 1;

        // Stacked/vertical text (raw rotation 255): Excel stacks one glyph per line (see
        // CellTextOrientationLayoutPlanner.PrepareDisplayText, which splits the run onto one line
        // per character for rendering), so the row needs one line-height per character.
        // Excel adds 1pt to the stacked run: 3 glyphs AutoFit to 44.5pt, 5 to 73.5pt, 20 to 291pt
        // (Calibri 11, 14.5pt lines).
        if (textRotation == 255)
            return longestLine + StackedMarginPoints / ExcelLinePoints;

        // Any other out-of-range value (shouldn't occur for normalized model data) renders
        // unrotated, matching CellTextOrientationLayoutPlanner.NormalizeRotationForDisplay.
        if (textRotation is < -90 or > 90)
            return 1;

        // Angled text (Format Cells > Alignment > Angle, -90..90 degrees): project the run's
        // rotated bounding box, the same trig used by CellTextOrientationLayoutPlanner.CalculateLayout
        // for rendering, with the run measured in Calibri advance widths.
        //
        // Checked against Excel's own AutoFit for Calibri 11 (row heights in points, 14.5pt line):
        //   45 deg: "Item" 27, "Price" 29, "Quantity" 39.5, "A longer header text" 74.5
        //   90 deg: "Item" 24.5, "Quantity" 42.5, "A longer header text" 92.5
        //   30 deg: "Quantity" 34, "A longer header text" 59
        // Excel adds a margin of about 2pt to the projected box.
        var longestEm = 0.0;
        foreach (var line in EnumerateLines(text))
            longestEm = Math.Max(longestEm, MeasureCalibriEm(line));

        var radians = Math.Abs(textRotation) * Math.PI / 180.0;
        var runWidthUnits = longestEm * DefaultFontSizePoints / ExcelLinePoints;
        // Least-squares fit to Excel 365 AutoFit (Calibri 11) at 90 and 45 degrees: Excel scales the
        // projected box by about 0.95 and adds a margin that grows with the angle, about 5pt at 90
        // degrees ("Price" 27.5, "Quantity" 42.5, "A longer header text" 92.5) and 3.7pt at 45.
        var sine = Math.Sin(radians);
        var projectedHeightUnits = RotatedProjectionScale * (runWidthUnits * sine + Math.Cos(radians))
            + (RotatedMarginPointsPerSine * sine + RotatedMarginPoints) / ExcelLinePoints;
        return Math.Max(1, projectedHeightUnits);
    }

    /// <summary>
    /// Estimates the column-width contribution (in the same character-count unit as
    /// <see cref="EstimateColumnWidth"/>) of a rotated or stacked cell's longest logical line --
    /// the horizontal counterpart of <see cref="EstimateRotatedHeightUnits"/>.
    /// </summary>
    private static double EstimateRotatedWidthUnits(int longestLine, int textRotation)
    {
        if (longestLine <= 0)
            return 0;

        // Stacked/vertical text (raw rotation 255): Excel stacks one glyph per line (see
        // CellTextOrientationLayoutPlanner.PrepareDisplayText), so the column only needs to be as
        // wide as a single character, regardless of the string's length.
        if (textRotation == 255)
            return 1;

        // Any other out-of-range value (shouldn't occur for normalized model data) renders
        // unrotated, matching CellTextOrientationLayoutPlanner.NormalizeRotationForDisplay.
        if (textRotation is < -90 or > 90)
            return longestLine;

        // Angled text (Format Cells > Alignment > Angle, -90..90 degrees): project the run's
        // rotated bounding box onto the horizontal axis -- the inverse of
        // EstimateRotatedHeightUnits's vertical projection, using the same trig and
        // character/line-height ratio.
        var radians = Math.Abs(textRotation) * Math.PI / 180.0;
        var projectedWidthUnits = longestLine * Math.Cos(radians) + Math.Sin(radians) / CharacterWidthToLineHeightRatio;
        return Math.Max(1, projectedWidthUnits);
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
