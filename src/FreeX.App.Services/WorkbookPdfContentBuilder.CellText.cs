using FreeX.App.Presentation;
using FreeX.App.Presentation.PageLayout;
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
    private static PrintedCellTextLayout? AddCellTextOps(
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

        // The layout itself is shared with the macOS/Linux print preview
        // (PrintedCellTextLayoutPlanner), so the preview shows exactly what the PDF prints. It works
        // y-down; the PDF page is y-up, so the cell is passed with its y negated and every planned
        // y is negated back.
        var layout = PrintedCellTextLayoutPlanner.Plan(
            cell.DisplayText,
            style,
            rawValue,
            cfStyle?.NumberFormat ?? style.NumberFormat,
            workbook,
            new PrintedCellTextFont(fontName, fontSize, bold, italic, underline, doubleUnderline, strikethrough),
            new LayoutRect(x, -(y + h), w, h),
            textScale,
            unitsPerPoint: 1.0,
            iconGutterPt,
            isMerged,
            isEffectivelyRightToLeft,
            (toRight, edge) => pageGrid.ExtendOverEmptyCells(cell.Row, cell.Column, toRight, edge),
            measurer);
        if (layout is null)
            return null;

        var lineOps = new List<PdfDrawOp>();
        foreach (var line in layout.Lines)
            lineOps.Add(new PdfText(line.X, -line.Baseline, layout.FontSize, face, color, line.Text, fontName));
        foreach (var decoration in layout.Decorations)
            lineOps.Add(new PdfLine(decoration.X1, -decoration.Y, decoration.X2, -decoration.Y, color, decoration.Thickness));

        // Text stays inside its (possibly widened) cell, and inside the row: Excel never lets
        // text bleed into the row above or below. Only text that would cross the boundary is clipped.
        if (layout.Clip is { } clip)
            ops.Add(new PdfClipGroup(clip.Left, -clip.Bottom, clip.Width, clip.Height, lineOps));
        else
            ops.AddRange(lineOps);
        return layout;
    }

    /// <summary>
    /// Greedy word wrap the way Excel wraps cell text (shared with the print preview).
    /// </summary>
    internal static IReadOnlyList<string> WrapCellText(string text, double maxWidth, Func<string, double> measure) =>
        PrintedCellTextLayoutPlanner.WrapCellText(text, maxWidth, measure);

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
