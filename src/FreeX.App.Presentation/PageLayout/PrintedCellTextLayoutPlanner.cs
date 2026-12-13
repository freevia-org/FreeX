using FreeX.App.Presentation.Text;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>Font attributes of one printed cell's text, with the size already in layout units.</summary>
public readonly record struct PrintedCellTextFont(
    string FontName,
    double FontSize,
    bool Bold,
    bool Italic,
    bool Underline,
    bool DoubleUnderline,
    bool Strikethrough);

/// <summary>One laid-out line of printed cell text: left edge, baseline (y grows downward) and width.</summary>
public readonly record struct PrintedCellTextLine(string Text, double X, double Baseline, double Width);

/// <summary>A horizontal underline/strikethrough stroke (y grows downward).</summary>
public readonly record struct PrintedCellTextDecoration(double X1, double X2, double Y, double Thickness);

/// <summary>
/// The printed layout of one cell's text: its lines, the decoration strokes, the font size used
/// (after Shrink to fit), and the clip rectangle when some line would cross the cell (or the run of
/// empty neighbors it spills into). A null <see cref="Clip"/> means everything already fits.
/// </summary>
public sealed record PrintedCellTextLayout(
    IReadOnlyList<PrintedCellTextLine> Lines,
    IReadOnlyList<PrintedCellTextDecoration> Decorations,
    double FontSize,
    LayoutRect? Clip);

/// <summary>
/// Lays out printed cell text the way Excel prints it, for every print surface (the portable PDF
/// export and the macOS/Linux print preview): wrapped text breaks into lines across the cell width,
/// vertical alignment places the line block, text wider than its cell spills into empty neighbors
/// (and is clipped at the first occupied one), numbers that don't fit print as a run of '#',
/// Fill repeats the text, Shrink to fit scales the font, and underline/strikethrough are drawn.
///
/// Geometry is in any one unit (PDF points, or preview pixels with the font size converted to
/// pixels) with y growing downward. Insets are given in points and multiplied by
/// <c>unitsPerPoint * textScale</c>.
/// </summary>
public static class PrintedCellTextLayoutPlanner
{
    /// <summary>Line ascent as a fraction of the font size (Calibri/Arial/Verdana are close to this).</summary>
    public const double AscentRatio = 0.95;

    /// <summary>Line descent as a fraction of the font size.</summary>
    public const double DescentRatio = 0.25;

    /// <summary>Line height as a fraction of the font size.</summary>
    public const double LineHeightRatio = AscentRatio + DescentRatio;

    /// <summary>
    /// Plans one cell's printed text. <paramref name="extendOverEmptyCells"/> is called with
    /// (toRight, edge) and returns the far edge the text may spill to across empty neighbors
    /// (infinite when it may run off the printed range's own edge).
    /// </summary>
    public static PrintedCellTextLayout? Plan(
        string text,
        CellStyle style,
        ScalarValue? rawValue,
        string? effectiveNumberFormat,
        Workbook workbook,
        PrintedCellTextFont font,
        LayoutRect cell,
        double textScale,
        double unitsPerPoint,
        double iconGutter,
        bool isMerged,
        bool isEffectivelyRightToLeft,
        Func<bool, double, double> extendOverEmptyCells,
        ITextMeasurer measurer)
    {
        ArgumentNullException.ThrowIfNull(style);
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(measurer);
        if (string.IsNullOrEmpty(text))
            return null;

        var x = cell.Left;
        var top = cell.Top;
        var w = cell.Width;
        var h = cell.Height;
        var inset = unitsPerPoint * textScale;
        var fontSize = font.FontSize;
        var isNumeric = rawValue is NumberValue or DateTimeValue;
        var align = CellTextOrientationLayoutPlanner.ResolveEffectiveHorizontalAlignment(
            style.HorizontalAlignment, isNumeric, isEffectivelyRightToLeft);

        double Measure(string value, double size) =>
            measurer.Measure(value, font.FontName, size, font.Bold, font.Italic).Width;

        var pad = 2.0 * inset;
        // Format Cells > Alignment > Indent: 8 px per level (the on-screen grid's unit).
        var indent = align is HorizontalAlignment.Fill or HorizontalAlignment.Center
            ? 0
            : style.IndentLevel * 8.0 * (72.0 / 96.0) * inset;
        var available = Math.Max(1, w - (2 * pad) - indent - iconGutter);

        if (style.ShrinkToFit && !style.WrapText)
        {
            var width = Measure(text, fontSize);
            if (width > available && width > 0)
                fontSize = Math.Max(1 * unitsPerPoint, fontSize * available / width);
        }

        // Fill repeats the text across the cell width.
        if (align == HorizontalAlignment.Fill && !isNumeric && text.Length > 0)
        {
            var unit = Measure(text, fontSize);
            if (unit > 0)
            {
                var repeats = Math.Max(1, (int)Math.Floor(available / unit));
                text = string.Concat(Enumerable.Repeat(text, repeats));
            }
        }

        // A number or date never spills into its neighbors: when it doesn't fit, Excel shows a run
        // of '#' that fills the cell. General numbers first drop digits to fit. A number may run
        // right up to the cell's far edge (only the alignment-side inset applies).
        if (isNumeric && !style.ShrinkToFit && !style.WrapText)
        {
            var size = fontSize;
            text = FitNumericText(text, rawValue!, effectiveNumberFormat, workbook,
                Math.Max(1, w - pad - indent - iconGutter), value => Measure(value, size));
        }

        var lines = style.WrapText
            ? WrapCellText(text, available, value => Measure(value, fontSize))
            : [text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ')];
        if (lines.Count == 0)
            return null;

        // Clip region: the cell itself, widened over empty neighbors for spilling text.
        var clipLeft = x;
        var clipRight = x + w;
        var singleLineWidth = lines.Count == 1 ? Measure(lines[0], fontSize) : 0;
        var canOverflow = !isMerged && !style.WrapText && !isNumeric && !style.ShrinkToFit &&
            style.TextRotation == 0 &&
            align is HorizontalAlignment.General or HorizontalAlignment.Left or
                HorizontalAlignment.Right or HorizontalAlignment.Center;
        if (canOverflow && singleLineWidth > available)
        {
            var spillRight = align is HorizontalAlignment.Center ||
                (align is HorizontalAlignment.General or HorizontalAlignment.Left) != isEffectivelyRightToLeft;
            var spillLeft = align is HorizontalAlignment.Center ||
                (align is HorizontalAlignment.Right) != isEffectivelyRightToLeft && align != HorizontalAlignment.Center;
            if (spillRight)
                clipRight = extendOverEmptyCells(true, x + w);
            if (spillLeft)
                clipLeft = extendOverEmptyCells(false, x);
        }

        var textLeft = double.PositiveInfinity;
        var textRight = double.NegativeInfinity;

        var lineHeight = fontSize * LineHeightRatio;
        var blockHeight = lines.Count * lineHeight;
        var bottom = top + h;
        double firstBaseline;
        switch (style.VerticalAlignment)
        {
            case VerticalAlignment.Top:
            case VerticalAlignment.Justify:
            case VerticalAlignment.Distributed:
                firstBaseline = top + (1.0 * inset) + (fontSize * AscentRatio);
                break;
            case VerticalAlignment.Center:
                firstBaseline = top + (h / 2) - (blockHeight / 2) + (fontSize * AscentRatio);
                break;
            default:
                // Bottom (Excel's default): the last line's baseline sits just above the cell's
                // bottom edge.
                firstBaseline = bottom - (3.0 * inset) - ((lines.Count - 1) * lineHeight);
                break;
        }

        var placed = new List<PrintedCellTextLine>(lines.Count);
        var decorations = new List<PrintedCellTextDecoration>();
        var needsClip = false;
        var tolerance = 0.5 * unitsPerPoint;
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            if (line.Length == 0)
                continue;
            var lineWidth = lines.Count == 1 ? singleLineWidth : Measure(line, fontSize);
            var lineX = align switch
            {
                // Right: the text's right edge sits inside the cell (minus pad and indent); a
                // too-wide right-aligned value spills leftward, exactly like Excel.
                HorizontalAlignment.Right => x + w - lineWidth - pad - indent,
                HorizontalAlignment.Center
                    or HorizontalAlignment.Justify
                    or HorizontalAlignment.Distributed => x + ((w - lineWidth) / 2.0),
                HorizontalAlignment.Fill => x + pad,
                // An icon-set glyph with ShowValue reserves a left gutter so text doesn't overlap it.
                _ => x + pad + indent + iconGutter
            };
            var baseline = firstBaseline + (index * lineHeight);
            textLeft = Math.Min(textLeft, lineX);
            textRight = Math.Max(textRight, lineX + lineWidth);
            if ((double.IsFinite(clipLeft) && lineX < clipLeft - tolerance) ||
                (double.IsFinite(clipRight) && lineX + lineWidth > clipRight + tolerance) ||
                baseline - (fontSize * AscentRatio) < top - tolerance ||
                baseline > bottom + tolerance)
                needsClip = true;
            placed.Add(new PrintedCellTextLine(line, lineX, baseline, lineWidth));
            AddDecorations(decorations, lineX, baseline, lineWidth, fontSize, unitsPerPoint, font);
        }

        if (placed.Count == 0)
            return null;

        // Text stays inside its (possibly widened) cell, and inside the row: Excel never lets text
        // bleed into the row above or below. Only text that would cross the boundary gets a clip.
        LayoutRect? clip = null;
        if (needsClip)
        {
            if (!double.IsFinite(clipLeft))
                clipLeft = Math.Min(x, textLeft);
            if (!double.IsFinite(clipRight))
                clipRight = Math.Max(x + w, textRight);
            clip = new LayoutRect(clipLeft, top, Math.Max(0, clipRight - clipLeft), h);
        }

        return new PrintedCellTextLayout(placed, decorations, fontSize, clip);
    }

    /// <summary>
    /// Shortens a number or date that doesn't fit its cell: General numbers drop digits first, and
    /// anything still too wide prints as a run of '#' filling the cell.
    /// </summary>
    public static string FitNumericText(
        string text,
        ScalarValue rawValue,
        string? effectiveNumberFormat,
        Workbook workbook,
        double available,
        Func<string, double> measure)
    {
        if (measure(text) <= available)
            return text;

        if (rawValue is NumberValue && (string.IsNullOrEmpty(effectiveNumberFormat) ||
                string.Equals(effectiveNumberFormat, "General", StringComparison.OrdinalIgnoreCase)))
        {
            for (var budget = Math.Max(1, text.Length - 1); budget >= 1; budget--)
            {
                var candidate = NumberFormatter.FormatWithColor(rawValue, "General", budget,
                    workbook.IndexedColors, workbook.Theme).Text;
                if (candidate.Length > 0 && candidate[0] != '#' && measure(candidate) <= available)
                    return candidate;
            }
        }

        var hashWidth = measure("#");
        var count = hashWidth > 0 ? (int)Math.Floor(available / hashWidth) : 1;
        return new string('#', Math.Max(1, count));
    }

    /// <summary>
    /// Greedy word wrap the way Excel wraps cell text: hard line breaks always break, lines break
    /// at spaces, and a single word wider than the cell is broken between characters.
    /// </summary>
    public static IReadOnlyList<string> WrapCellText(string text, double maxWidth, Func<string, double> measure)
    {
        var lines = new List<string>();
        var width = Math.Max(1, maxWidth);
        foreach (var hardLine in text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n'))
        {
            var words = hardLine.Split(' ');
            var current = "";
            foreach (var word in words)
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (measure(candidate) <= width || candidate.Length == 0)
                {
                    current = candidate;
                    continue;
                }

                if (current.Length > 0)
                    lines.Add(current);
                current = word;
                while (current.Length > 1 && measure(current) > width)
                {
                    var take = current.Length - 1;
                    while (take > 1 && measure(current[..take]) > width)
                        take--;
                    lines.Add(current[..take]);
                    current = current[take..];
                }
            }

            lines.Add(current);
        }

        return lines;
    }

    private static void AddDecorations(
        List<PrintedCellTextDecoration> decorations,
        double x,
        double baseline,
        double width,
        double fontSize,
        double unitsPerPoint,
        PrintedCellTextFont font)
    {
        if (width <= 0)
            return;
        var thickness = Math.Max(0.5 * unitsPerPoint, fontSize / 16.0);
        if (font.DoubleUnderline)
        {
            var first = baseline + (fontSize * 0.10);
            decorations.Add(new PrintedCellTextDecoration(x, x + width, first, thickness));
            decorations.Add(new PrintedCellTextDecoration(x, x + width, first + (thickness * 2.5), thickness));
        }
        else if (font.Underline)
        {
            decorations.Add(new PrintedCellTextDecoration(x, x + width, baseline + (fontSize * 0.12), thickness));
        }

        if (font.Strikethrough)
            decorations.Add(new PrintedCellTextDecoration(x, x + width, baseline - (fontSize * 0.30), thickness));
    }
}
