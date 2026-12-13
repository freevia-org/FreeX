using FreeX.App.Presentation.Text;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using Free.Shared.Pdf;

namespace FreeX.App.Services;

/// <summary>
/// Cell text for the page-setup-aware PDF export, laid out the way Excel prints it: wrapped text
/// breaks into lines across the cell width, vertical alignment places the line block, text that is
/// wider than its cell spills into empty neighbors (and is clipped at the first occupied one),
/// numbers that don't fit print as a run of '#', number-format colors ("[Red]") apply, and
/// underline/strikethrough are drawn.
/// </summary>
public static partial class WorkbookPdfContentBuilder
{
    // Line metrics as fractions of the font size: ascent + descent = line height. These match the
    // usual Office fonts (Calibri, Arial, Verdana) closely enough for line placement.
    private const double CellTextAscentRatio = 0.95;
    private const double CellTextDescentRatio = 0.25;
    private const double CellTextLineHeightRatio = CellTextAscentRatio + CellTextDescentRatio;

    private static void AddCellTextOps(
        List<PdfDrawOp> ops,
        Workbook workbook,
        Sheet sheet,
        PortablePdfPageCell cell,
        CellStyle style,
        PdfPageCellGrid pageGrid,
        bool isMerged,
        double x,
        double y,
        double w,
        double h,
        double textScale,
        double iconGutterPt,
        bool isEffectivelyRightToLeft,
        ITextMeasurer measurer)
    {
        // Font size honors the sheet's Scale%/Fit-to-pages ratio in both directions (shrink AND
        // grow, matching the grid geometry), like Excel's Page Setup scaling. A matched CF rule's
        // Bold/Italic/FontColor override the cell's raw style the same way the on-screen grid does
        // (ViewportConditionalFormatEvaluator.MergeStyles); an explicit CF decision wins, including
        // false.
        var cfStyle = cell.ConditionalStyle;
        var bold = cell.IsTitle || (cfStyle?.BoldOverride ?? (style.Bold || (cfStyle?.Bold ?? false)));
        var italic = cfStyle?.ItalicOverride ?? (style.Italic || (cfStyle?.Italic ?? false));
        var underline = style.Underline || (cfStyle?.Underline ?? false);
        var doubleUnderline = style.DoubleUnderline;
        var strikethrough = style.Strikethrough;
        var fontSize = (double.IsFinite(style.FontSize) && style.FontSize > 0
            ? style.FontSize : CellStyle.Default.FontSize) * textScale;
        var fontName = style.ResolveEffectiveFontName(workbook.Theme);
        var face = ToPdfFontFace(bold, italic);

        // Black-and-white printing forces black text. Otherwise the number format's color section
        // ("[Red]") wins over the font color, then a CF font color, then the style's own color --
        // the same precedence Excel uses on screen and on paper.
        var color = sheet.PrintBlackAndWhite
            ? PdfColor.Black
            : cell.NumberFormatColorHex is { Length: > 0 } formatColor
                ? ParseHexColor(formatColor)
                : ToPdfColor(cfStyle?.FontColor ?? style.ResolveFontColor(workbook.Theme));

        var rawValue = sheet.GetCell(cell.Row, cell.Column)?.Value;
        var isNumeric = rawValue is NumberValue or DateTimeValue;
        var text = cell.DisplayText;
        var align = CellTextOrientationLayoutPlanner.ResolveEffectiveHorizontalAlignment(
            style.HorizontalAlignment, isNumeric, isEffectivelyRightToLeft);

        double Measure(string value, double size) => measurer.Measure(value, fontName, size, bold, italic).Width;

        var pad = 2.0 * textScale;
        // Format Cells > Alignment > Indent: 8 px per level (the on-screen grid's unit) in points.
        var indentPt = align is HorizontalAlignment.Fill or HorizontalAlignment.Center
            ? 0
            : style.IndentLevel * 8.0 * (SheetPdfPageSetupResolver.PdfPointsPerInch / 96.0) * textScale;
        var available = Math.Max(1, w - (2 * pad) - indentPt - iconGutterPt);

        if (style.ShrinkToFit && !style.WrapText)
        {
            var width = Measure(text, fontSize);
            if (width > available && width > 0)
                fontSize = Math.Max(1, fontSize * available / width);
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
        // of '#' that fills the cell. General numbers first drop digits to fit (as the width-aware
        // formatter already does for the estimated character budget).
        if (isNumeric && !style.ShrinkToFit && !style.WrapText)
            // A number may run right up to the cell's far edge (only the alignment-side inset
            // applies), so it is tested against the width less one inset.
            text = FitNumericText(text, rawValue!, cell, style, workbook,
                Math.Max(1, w - pad - indentPt - iconGutterPt), value => Measure(value, fontSize));

        var lines = style.WrapText
            ? WrapCellText(text, available, value => Measure(value, fontSize))
            : [text.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\n', ' ').Replace('\r', ' ')];
        if (lines.Count == 0)
            return;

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
                clipRight = pageGrid.ExtendOverEmptyCells(cell.Row, cell.Column, toRight: true, x + w);
            if (spillLeft)
                clipLeft = pageGrid.ExtendOverEmptyCells(cell.Row, cell.Column, toRight: false, x);
        }

        // Spilling text that reaches the edge of the printed range itself (not a page break inside
        // it) prints in full, the way Excel's default print range takes in overflowing text.
        var textLeft = double.PositiveInfinity;
        var textRight = double.NegativeInfinity;

        var lineHeight = fontSize * CellTextLineHeightRatio;
        var blockHeight = lines.Count * lineHeight;
        var top = y + h;
        double firstBaseline;
        switch (style.VerticalAlignment)
        {
            case VerticalAlignment.Top:
            case VerticalAlignment.Justify:
            case VerticalAlignment.Distributed:
                firstBaseline = top - (1.0 * textScale) - (fontSize * CellTextAscentRatio);
                break;
            case VerticalAlignment.Center:
                firstBaseline = y + (h / 2) + (blockHeight / 2) - (fontSize * CellTextAscentRatio);
                break;
            default:
                // Bottom (Excel's default): the last line's baseline sits just above the cell's
                // bottom edge, as the single-line layout has always placed it.
                firstBaseline = y + (3.0 * textScale) + ((lines.Count - 1) * lineHeight);
                break;
        }

        var lineOps = new List<PdfDrawOp>();
        var needsClip = false;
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
                HorizontalAlignment.Right => x + w - lineWidth - pad - indentPt,
                HorizontalAlignment.Center
                    or HorizontalAlignment.Justify
                    or HorizontalAlignment.Distributed => x + ((w - lineWidth) / 2.0),
                HorizontalAlignment.Fill => x + pad,
                // An icon-set glyph with ShowValue reserves a left gutter so text doesn't overlap it.
                _ => x + pad + indentPt + iconGutterPt
            };
            var baseline = firstBaseline - (index * lineHeight);
            textLeft = Math.Min(textLeft, lineX);
            textRight = Math.Max(textRight, lineX + lineWidth);
            const double tolerance = 0.5;
            if ((double.IsFinite(clipLeft) && lineX < clipLeft - tolerance) ||
                (double.IsFinite(clipRight) && lineX + lineWidth > clipRight + tolerance) ||
                baseline + (fontSize * CellTextAscentRatio) > top + tolerance ||
                baseline < y - tolerance)
                needsClip = true;
            lineOps.Add(new PdfText(lineX, baseline, fontSize, face, color, line, fontName));
            AddTextDecorationOps(lineOps, lineX, baseline, lineWidth, fontSize, color,
                underline, doubleUnderline, strikethrough);
        }

        // Text stays inside its (possibly widened) cell, and inside the row: Excel never lets
        // text bleed into the row above or below.
        // Text that already fits is emitted as is; only text that would cross the boundary gets
        // a clip.
        if (needsClip)
        {
            if (!double.IsFinite(clipLeft))
                clipLeft = Math.Min(x, textLeft);
            if (!double.IsFinite(clipRight))
                clipRight = Math.Max(x + w, textRight);
            ops.Add(new PdfClipGroup(clipLeft, y, Math.Max(0, clipRight - clipLeft), h, lineOps));
        }
        else
            ops.AddRange(lineOps);
    }

    private static string FitNumericText(
        string text,
        ScalarValue rawValue,
        PortablePdfPageCell cell,
        CellStyle style,
        Workbook workbook,
        double available,
        Func<string, double> measure)
    {
        if (measure(text) <= available)
            return text;

        var format = cell.ConditionalStyle?.NumberFormat ?? style.NumberFormat;
        if (rawValue is NumberValue && (string.IsNullOrEmpty(format) ||
                string.Equals(format, "General", StringComparison.OrdinalIgnoreCase)))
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
    internal static IReadOnlyList<string> WrapCellText(string text, double maxWidth, Func<string, double> measure)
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

    private static void AddTextDecorationOps(
        List<PdfDrawOp> ops,
        double x,
        double baseline,
        double width,
        double fontSize,
        PdfColor color,
        bool underline,
        bool doubleUnderline,
        bool strikethrough)
    {
        if (width <= 0)
            return;
        var thickness = Math.Max(0.5, fontSize / 16.0);
        if (doubleUnderline)
        {
            var first = baseline - (fontSize * 0.10);
            ops.Add(new PdfLine(x, first, x + width, first, color, thickness));
            ops.Add(new PdfLine(x, first - (thickness * 2.5), x + width, first - (thickness * 2.5), color, thickness));
        }
        else if (underline)
        {
            var underlineY = baseline - (fontSize * 0.12);
            ops.Add(new PdfLine(x, underlineY, x + width, underlineY, color, thickness));
        }

        if (strikethrough)
        {
            var strikeY = baseline + (fontSize * 0.30);
            ops.Add(new PdfLine(x, strikeY, x + width, strikeY, color, thickness));
        }
    }

    /// <summary>
    /// Page-local lookup of the printed cells: which cells are occupied (for text spill), which
    /// merged areas touch the page, and the page geometry of a merged area.
    /// </summary>
    private sealed class PdfPageCellGrid
    {
        private readonly Dictionary<(uint Row, uint Column), PortablePdfPageCell> _cells = new();
        private readonly Dictionary<uint, int> _rowIndex = new();
        private readonly Dictionary<uint, int> _columnIndex = new();
        private readonly IReadOnlyList<PortablePdfPageColumn> _columns;
        private readonly IReadOnlyList<PortablePdfPageRow> _rows;
        private readonly Sheet _sheet;
        private readonly double[] _colXs;
        private readonly double[] _colWidths;
        private readonly double[] _rowYs;
        private readonly double[] _rowHeights;
        private readonly List<GridRange> _merges;
        private readonly GridRange? _printRange;

        public PdfPageCellGrid(
            PortablePdfPageContentPlan plan,
            Sheet sheet,
            double[] colXs,
            double[] colWidths,
            double[] rowYs,
            double[] rowHeights)
        {
            _sheet = sheet;
            // Only the default (used-range) print range grows to take in spilling text; an explicit
            // print area is a hard edge.
            _printRange = plan.PageRequest is { RangeSource: WorkbookExportPrintRangeSource.UsedRange } request
                ? request.PrintRange
                : null;
            _rows = plan.Rows;
            _columns = plan.Columns;
            _colXs = colXs;
            _colWidths = colWidths;
            _rowYs = rowYs;
            _rowHeights = rowHeights;
            foreach (var cell in plan.Cells)
                _cells.TryAdd((cell.Row, cell.Column), cell);
            for (var index = 0; index < plan.Rows.Count; index++)
                _rowIndex.TryAdd(plan.Rows[index].Row, index);
            for (var index = 0; index < plan.Columns.Count; index++)
                _columnIndex.TryAdd(plan.Columns[index].Column, index);

            _merges = [];
            if (sheet.MergedRegions.Count > 0 && plan.Rows.Count > 0 && plan.Columns.Count > 0)
            {
                var minRow = plan.Rows.Min(r => r.Row);
                var maxRow = plan.Rows.Max(r => r.Row);
                var minCol = plan.Columns.Min(c => c.Column);
                var maxCol = plan.Columns.Max(c => c.Column);
                foreach (var merge in sheet.MergedRegions)
                {
                    if (merge.Start.Sheet != sheet.Id || merge.End.Row < minRow || merge.Start.Row > maxRow ||
                        merge.End.Col < minCol || merge.Start.Col > maxCol)
                        continue;
                    if (merge.Start.Row == merge.End.Row && merge.Start.Col == merge.End.Col)
                        continue;
                    _merges.Add(merge);
                }
            }
        }

        public GridRange? GetMerge(uint row, uint column)
        {
            foreach (var merge in _merges)
            {
                if (row >= merge.Start.Row && row <= merge.End.Row &&
                    column >= merge.Start.Col && column <= merge.End.Col)
                    return merge;
            }

            return null;
        }

        /// <summary>The page rectangle (PDF y-up) covered by the part of a merge printed on this page.</summary>
        public bool TryGetMergeBounds(GridRange merge, out double x, out double y, out double w, out double h)
        {
            int? firstCol = null, lastCol = null, firstRow = null, lastRow = null;
            for (var index = 0; index < _columns.Count && index < _colWidths.Length; index++)
            {
                var column = _columns[index].Column;
                if (column < merge.Start.Col || column > merge.End.Col)
                    continue;
                firstCol ??= index;
                lastCol = index;
            }

            for (var index = 0; index < _rows.Count && index < _rowHeights.Length; index++)
            {
                var row = _rows[index].Row;
                if (row < merge.Start.Row || row > merge.End.Row)
                    continue;
                firstRow ??= index;
                lastRow = index;
            }

            if (firstCol is not { } c0 || lastCol is not { } c1 || firstRow is not { } r0 || lastRow is not { } r1)
            {
                x = y = w = h = 0;
                return false;
            }

            x = _colXs[c0];
            w = _colXs[c1] + _colWidths[c1] - x;
            y = _rowYs[r1];
            h = _rowYs[r0] + _rowHeights[r0] - y;
            return true;
        }

        /// <summary>
        /// Walks from a cell across neighboring page columns that hold nothing, returning the far
        /// edge the cell's text may spill to. Hidden columns are not on the page, so they're skipped.
        /// </summary>
        public double ExtendOverEmptyCells(uint row, uint column, bool toRight, double edge)
        {
            if (!_columnIndex.TryGetValue(column, out var index))
                return edge;
            var step = toRight ? 1 : -1;
            for (var next = index + step; next >= 0 && next < _columns.Count && next < _colWidths.Length; next += step)
            {
                var neighbor = _columns[next].Column;
                // Title columns repeat at the page's left edge; spilling stops where the page's
                // column sequence jumps.
                if (toRight ? neighbor <= column : neighbor >= column)
                    break;
                if (IsOccupied(row, neighbor))
                    break;
                edge = toRight ? _colXs[next] + _colWidths[next] : _colXs[next];
                index = next;
            }

            // Ran off the page: unbounded when this is the printed range's own edge.
            var atRangeEdge = toRight
                ? index == _columns.Count - 1 && _printRange is { } right && _columns[index].Column >= right.End.Col
                : index == 0 && _printRange is { } left && _columns[index].Column <= left.Start.Col;
            if (atRangeEdge)
                return toRight ? double.PositiveInfinity : double.NegativeInfinity;
            return edge;
        }

        private bool IsOccupied(uint row, uint column)
        {
            if (GetMerge(row, column) is not null)
                return true;
            if (_cells.TryGetValue((row, column), out var cell) &&
                (!string.IsNullOrEmpty(cell.DisplayText) || cell.IconSet is not null || cell.DataBar is not null))
                return true;
            var raw = _sheet.GetCell(row, column);
            return raw is not null && (raw.FormulaText is not null || raw.Value is not null and not BlankValue);
        }

        /// <summary>
        /// A copy of a merged cell's style that keeps only the border edges lying on the merged
        /// area's outline -- Excel never prints borders inside a merged area.
        /// </summary>
        public static CellStyle OuterEdgesOnly(CellStyle style, GridRange merge, uint row, uint column)
        {
            var keepTop = row == merge.Start.Row;
            var keepBottom = row == merge.End.Row;
            var keepLeft = column == merge.Start.Col;
            var keepRight = column == merge.End.Col;
            if (keepTop && keepBottom && keepLeft && keepRight)
                return style;
            var copy = style.Clone();
            if (!keepTop) copy.BorderTop = default;
            if (!keepBottom) copy.BorderBottom = default;
            if (!keepLeft) copy.BorderLeft = default;
            if (!keepRight) copy.BorderRight = default;
            return copy;
        }
    }
}
