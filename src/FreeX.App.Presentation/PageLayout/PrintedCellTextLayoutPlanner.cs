using FreeX.App.Presentation.Text;
using FreeX.App.Presentation.Rendering;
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
public sealed record PrintedCellTextRotation(LayoutPoint Origin, double Degrees)
{
    public LayoutPoint Transform(LayoutPoint point)
    {
        var radians = Degrees * Math.PI / 180;
        var dx = point.X - Origin.X;
        var dy = point.Y - Origin.Y;
        return new(Origin.X + dx * Math.Cos(radians) - dy * Math.Sin(radians),
            Origin.Y + dx * Math.Sin(radians) + dy * Math.Cos(radians));
    }
}

public sealed record PrintedCellTextLayout(
    IReadOnlyList<PrintedCellTextLine> Lines,
    IReadOnlyList<PrintedCellTextDecoration> Decorations,
    double FontSize,
    LayoutRect? Clip)
{
    public PrintedCellTextRotation? Rotation { get; init; }
}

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
        ITextMeasurer measurer,
        bool applyCellScript = true)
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
        var script = applyCellScript
            ? style.Superscript ? CellTextBaselineKind.Superscript
                : style.Subscript ? CellTextBaselineKind.Subscript : CellTextBaselineKind.Baseline
            : CellTextBaselineKind.Baseline;
        var scriptFactor = script == CellTextBaselineKind.Baseline ? 1 : CellTextMaterializationPlanner.ScriptFontSizeFactor;
        var fontSize = font.FontSize * scriptFactor;
        var isNumeric = rawValue is NumberValue or DateTimeValue;
        var align = CellTextOrientationLayoutPlanner.ResolveEffectiveHorizontalAlignment(
            CellTextOrientationLayoutPlanner.ResolveGeneralValueAlignment(style.HorizontalAlignment, rawValue),
            isNumeric, isEffectivelyRightToLeft);

        double Measure(string value, double size) =>
            measurer.Measure(value, font.FontName, size, font.Bold, font.Italic).Width;

        var pad = 2.0 * inset;
        // Format Cells > Alignment > Indent: 8 px per level (the on-screen grid's unit).
        var indent = align is HorizontalAlignment.Fill or HorizontalAlignment.Center or HorizontalAlignment.Justify
            ? 0
            : style.IndentLevel * 8.0 * (72.0 / 96.0) * inset;
        var available = Math.Max(1, w - (2 * pad) - (align == HorizontalAlignment.Distributed ? 2 * indent : indent) - iconGutter);

        if (style.ShrinkToFit && !style.WrapText && align is not (HorizontalAlignment.Justify or HorizontalAlignment.Distributed))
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

        var justify = align == HorizontalAlignment.Justify && !isNumeric;
        var wrap = style.WrapText || justify || align == HorizontalAlignment.Distributed;
        var stacked = CellTextOrientationLayoutPlanner.IsStackedTextRotation(style.TextRotation);
        if (stacked)
            text = CellTextOrientationLayoutPlanner.PrepareDisplayText(text, style.TextRotation);
        var lines = stacked
            ? text.Split('\n')
            : wrap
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

        var baseFontSize = fontSize / scriptFactor;
        var scriptShift = script switch
        {
            CellTextBaselineKind.Superscript => -baseFontSize * CellTextMaterializationPlanner.SuperscriptBaselineRatio,
            CellTextBaselineKind.Subscript => baseFontSize * CellTextMaterializationPlanner.SubscriptBaselineRatio,
            _ => 0
        };
        var lineHeight = baseFontSize * LineHeightRatio;
        var blockHeight = lines.Count * lineHeight;
        var lineGap = PrintedCellVerticalSpacing.Gap(style.VerticalAlignment, h, blockHeight, lines.Count, inset);
        var bottom = top + h;
        double firstBaseline;
        switch (style.VerticalAlignment)
        {
            case VerticalAlignment.Top:
            case VerticalAlignment.Justify:
                firstBaseline = top + (1.0 * inset) + (baseFontSize * AscentRatio);
                break;
            case VerticalAlignment.Distributed when lines.Count > 1:
                firstBaseline = top + inset + baseFontSize * AscentRatio;
                break;
            case VerticalAlignment.Distributed:
            case VerticalAlignment.Center:
                firstBaseline = top + (h / 2) - (blockHeight / 2) + (baseFontSize * AscentRatio);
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
        var sourceOffset = 0;
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var sourceStart = justify ? text.IndexOf(line, sourceOffset, StringComparison.Ordinal) : -1;
            if (sourceStart >= 0)
                sourceOffset = sourceStart + line.Length;
            if (line.Length == 0)
                continue;
            var lineWidth = lines.Count == 1 ? singleLineWidth : Measure(line, fontSize);
            var distribute = align == HorizontalAlignment.Distributed && style.TextRotation == 0 &&
                line.Trim(' ').Contains(' ') && lineWidth < available;
            var lineX = align switch
            {
                // Right: the text's right edge sits inside the cell (minus pad and indent); a
                // too-wide right-aligned value spills leftward, exactly like Excel.
                HorizontalAlignment.Right => x + w - lineWidth - pad - indent,
                HorizontalAlignment.Center => x + ((w - lineWidth) / 2.0),
                HorizontalAlignment.Distributed when !distribute => x + ((w - lineWidth) / 2.0),
                HorizontalAlignment.Fill => x + pad,
                // An icon-set glyph with ShowValue reserves a left gutter so text doesn't overlap it.
                _ => x + pad + indent + iconGutter
            };
            var baseline = firstBaseline + (index * (lineHeight + lineGap)) + scriptShift;
            textLeft = Math.Min(textLeft, lineX);
            textRight = Math.Max(textRight, lineX + lineWidth);
            if ((double.IsFinite(clipLeft) && lineX < clipLeft - tolerance) ||
                (double.IsFinite(clipRight) && lineX + lineWidth > clipRight + tolerance) ||
                baseline - (fontSize * AscentRatio) < top - tolerance ||
                baseline > bottom + tolerance)
                needsClip = true;
            var extraSpace = 0d;
            if (distribute)
                extraSpace = Math.Max(0, available - lineWidth) / line.Count(c => c == ' ');
            if (justify && style.TextRotation == 0 && index + 1 < lines.Count)
            {
                // A hard line break ends a paragraph and leaves its final line unexpanded.
                var next = sourceStart < 0 || lines[index + 1].Length == 0 ? -1
                    : text.IndexOf(lines[index + 1], sourceStart + line.Length, StringComparison.Ordinal);
                var spaces = line.Count(c => c == ' ');
                if (next >= 0 && spaces > 0 && !text.AsSpan(sourceStart + line.Length, next - sourceStart - line.Length).ContainsAny('\r', '\n'))
                    extraSpace = Math.Max(0, available - lineWidth) / spaces;
            }
            if (extraSpace > 0)
            {
                var offset = 0;
                var advance = 0d;
                while (offset < line.Length)
                {
                    var space = line.IndexOf(' ', offset);
                    var end = space < 0 ? line.Length : space + 1;
                    var fragment = line[offset..end];
                    var width = Measure(fragment, fontSize);
                    placed.Add(new PrintedCellTextLine(fragment, lineX + advance, baseline, width));
                    advance += width + (space < 0 ? 0 : extraSpace);
                    offset = end;
                }
                lineWidth = available;
            }
            else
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

        var rotation = CellTextOrientationLayoutPlanner.NormalizeRotationForDisplay(style.TextRotation);
        if (rotation != 0)
        {
            var maxWidth = placed.Max(line => line.Width);
            var orientation = CellTextOrientationLayoutPlanner.CalculateLayout(
                new CellTextLayoutRect(x, top, w, h), maxWidth, blockHeight, style.HorizontalAlignment,
                style.VerticalAlignment, isNumeric, indent, style.TextRotation, isEffectivelyRightToLeft);
            var origin = new LayoutPoint(orientation.TextPoint.X, orientation.TextPoint.Y);
            placed.Clear();
            decorations.Clear();
            for (var index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                if (line.Length == 0) continue;
                var width = Measure(line, fontSize);
                var lineX = origin.X + (align switch
                {
                    HorizontalAlignment.Right => maxWidth - width,
                    HorizontalAlignment.Center or HorizontalAlignment.Justify or HorizontalAlignment.Distributed =>
                        (maxWidth - width) / 2,
                    _ => 0
                });
                var baseline = origin.Y + baseFontSize * AscentRatio + index * lineHeight + scriptShift;
                placed.Add(new(line, lineX, baseline, width));
                AddDecorations(decorations, lineX, baseline, width, fontSize, unitsPerPoint, font);
            }
            return new PrintedCellTextLayout(placed, decorations, fontSize, new LayoutRect(x, top, w, h))
            {
                Rotation = new PrintedCellTextRotation(origin, orientation.TransformAngle)
            };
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
