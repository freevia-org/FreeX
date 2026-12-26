using Free.Shared.Drawing;
using FreeX.App.Presentation.ConditionalFormatting;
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
        var underline = cfStyle?.UnderlineOverride ?? ((!style.AccountingUnderline && style.Underline) || (cfStyle?.Underline ?? false));
        var doubleUnderline = cfStyle?.UnderlineOverride != false && !style.AccountingUnderline && style.DoubleUnderline;
        var strikethrough = cfStyle?.StrikethroughOverride ?? style.Strikethrough;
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

        var contentAddress = cell.MergeContentAddress ?? new CellAddress(sheet.Id, cell.Row, cell.Column);
        var rawValue = sheet.GetValue(contentAddress);

        // The layout itself is shared with the macOS/Linux print preview
        // (PrintedCellTextLayoutPlanner), so the preview shows exactly what the PDF prints. It works
        // y-down; the PDF page is y-up, so the cell is passed with its y negated and every planned
        // y is negated back.
        // Match print preview's icon gutter on the sheet's leading edge.
        var gutter = Math.Min(w, iconGutterPt);
        var textBounds = new LayoutRect(x + (sheet.IsRightToLeft ? 0 : gutter), -(y + h), Math.Max(0, w - gutter), h);
        if (!isMerged && style.HorizontalAlignment == HorizontalAlignment.CenterAcrossSelection &&
            pageGrid.TryGetCenterAcrossBounds(cell.Row, cell.Column, out var spanLeft, out var spanWidth))
            textBounds = new LayoutRect(spanLeft, -(y + h), spanWidth, h);
        var layout = PrintedCellTextLayoutPlanner.Plan(
            cell.DisplayText,
            style,
            rawValue,
            cfStyle?.NumberFormat ?? style.NumberFormat,
            workbook,
            new PrintedCellTextFont(fontName, fontSize, bold, italic, underline, doubleUnderline, strikethrough),
            textBounds,
            textScale,
            unitsPerPoint: 1.0,
            0,
            isMerged,
            isEffectivelyRightToLeft,
            (toRight, edge) => pageGrid.ExtendOverEmptyCells(cell.Row, cell.Column, toRight, edge),
            measurer,
            applyCellScript: !sheet.RichTextRuns.TryGetValue(contentAddress, out var printRuns) ||
                printRuns.Count == 0 || string.Concat(printRuns.Select(run => run.Text)) != cell.DisplayText);
        if (layout is null)
            return null;

        void AppendTextOps(IReadOnlyList<PdfDrawOp> textOps, PrintedCellTextRotation? textRotation, LayoutRect? clipBounds)
        {
            IReadOnlyList<PdfDrawOp> transformed = textRotation is { } rotation
                ? [new PdfRotationGroup(rotation.Origin.X, -rotation.Origin.Y, rotation.Degrees, textOps)]
                : textOps;
            if (clipBounds is { } clip)
                ops.Add(new PdfClipGroup(clip.Left, -clip.Bottom, clip.Width, clip.Height, transformed));
            else
                ops.AddRange(transformed);
        }

        void AddAccountingUnderline()
        {
            if (!style.AccountingUnderline || cfStyle?.UnderlineOverride == false)
                return;
            foreach (var stroke in AccountingUnderlineLayout.Plan(new LayoutRect(x, -(y + h), w, h),
                         style.DoubleUnderline, textScale))
                ops.Add(new PdfLine(stroke.X1, -stroke.Y, stroke.X2, -stroke.Y, color, stroke.Thickness));
        }

        var hasRichRuns = sheet.RichTextRuns.TryGetValue(contentAddress, out var rawRuns);
        var runs = hasRichRuns
            ? CellRichRunLayoutPlanner.Resolve(rawRuns, style, workbook.Theme, workbook.IndexedColors, suppressAccountingUnderline: true)
            : PrintedRichCellTextPlanner.CreateExpandedPlainRuns(cell.DisplayText, style, isEffectivelyRightToLeft, measurer, workbook.Theme);
        if (runs is not null)
        {
            var forceColor = !hasRichRuns || sheet.PrintBlackAndWhite || cfStyle?.FontColor is not null ||
                cell.NumberFormatColorHex is { Length: > 0 };
            PresentationRgb? forced = null;
            if (forceColor)
            {
                var resolved = sheet.PrintBlackAndWhite ? CellColor.Black :
                    cfStyle?.FontColor ?? style.ResolveFontColor(workbook.Theme);
                if (!sheet.PrintBlackAndWhite && cell.NumberFormatColorHex is { Length: > 0 } hex &&
                    hex.TrimStart('#') is { Length: 6 } rgbHex &&
                    uint.TryParse(rgbHex.AsSpan(), System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out var rgb))
                    resolved = new CellColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                forced = PresentationRgb.FromCellColor(resolved);
            }
            var rich = PrintedRichCellTextPlanner.Plan(cell.DisplayText, runs, layout, style,
                isEffectivelyRightToLeft, forced, measurer, textBounds, textScale, 0, cfStyle, fontSize);
            if (rich is not null)
            {
                var richOps = new List<PdfDrawOp>();
                foreach (var span in rich.Spans)
                {
                    var spanColor = ToPdfColor(span.Font.Color);
                    var text = new PdfText(span.X, -span.Baseline, span.Font.FontSize,
                        ToPdfFontFace(span.Font.Bold, span.Font.Italic), spanColor, span.Text, span.Font.FontFamily);
                    if (span.DirectionResolved && measurer is IPdfDirectionalTextClusterShaper directional)
                    {
                        var clusters = directional.ShapeDirectionalClusters(span.Text, span.Font.FontFamily, text.Face,
                            span.Font.FontSize, span.RightToLeft);
                        if (clusters.Count > 0 && clusters.All(cluster => cluster.Glyphs.Count > 0))
                            text = PositionPdfGlyphs(text, clusters, span.Font.FontSize, 1);
                    }
                    else if (span.RightToLeft)
                        text = ShapePdfText(text, span.Font.FontSize, 1, measurer);
                    richOps.Add(text);
                    var thickness = Math.Max(0.5, span.Font.FontSize / 16);
                    if (span.Underline || span.DoubleUnderline)
                        richOps.Add(new PdfLine(span.X, -span.Baseline - span.Font.FontSize * 0.1,
                            span.X + span.Width, -span.Baseline - span.Font.FontSize * 0.1, spanColor, thickness));
                    if (span.DoubleUnderline)
                    {
                        var secondUnderlineY = -span.Baseline - span.Font.FontSize * 0.1 - thickness * 2.5;
                        richOps.Add(new PdfLine(span.X, secondUnderlineY, span.X + span.Width, secondUnderlineY, spanColor, thickness));
                    }
                    if (span.Strikethrough)
                        richOps.Add(new PdfLine(span.X, -span.Baseline + span.Font.FontSize * 0.3,
                            span.X + span.Width, -span.Baseline + span.Font.FontSize * 0.3, spanColor, thickness));
                }
                AppendTextOps(richOps, rich.Rotation, rich.Clip);
                AddAccountingUnderline();
                return layout;
            }
        }

        var lineOps = new List<PdfDrawOp>();
        foreach (var line in layout.Lines)
        {
            var text = new PdfText(line.X, -line.Baseline, layout.FontSize, face, color, line.Text, fontName);
            if (TryAddBidiCellText(lineOps, text, isEffectivelyRightToLeft, measurer, out _))
                continue;
            lineOps.Add(TextDirection.IsRightToLeftOnly(line.Text) ? ShapePdfText(text, layout.FontSize, 1, measurer) : text);
        }
        foreach (var decoration in layout.Decorations)
            lineOps.Add(new PdfLine(decoration.X1, -decoration.Y, decoration.X2, -decoration.Y, color, decoration.Thickness));

        // Text stays inside its (possibly widened) cell, and inside the row: Excel never lets
        // text bleed into the row above or below. Only text that would cross the boundary is clipped.
        AppendTextOps(lineOps, layout.Rotation, layout.Clip);
        AddAccountingUnderline();
        return layout;
    }

    private static bool TryAddBidiCellText(List<PdfDrawOp> output, PdfText text, bool rightToLeft, ITextMeasurer measurer, out double totalWidth)
    {
        totalWidth = 0;
        if (measurer is not IPdfBidirectionalTextShaper shaper || text.FontSize <= 0 ||
            shaper.GetVisualRuns(text.Text, rightToLeft) is not { Count: > 1 } runs)
            return false;

        // Finish shaping every run before emitting anything so an unavailable font backend
        // leaves the original line intact.
        var positioned = new List<PdfText>(runs.Count);
        var x = text.X;
        foreach (var run in runs)
        {
            var content = text.Text.Substring(run.Start, run.Length);
            var clusters = shaper.ShapeDirectionalClusters(content, text.FontFamily, text.Face, text.FontSize, run.RightToLeft);
            if (clusters.Count == 0 || clusters.Any(cluster => cluster.Glyphs.Count == 0))
                return false;
            var width = clusters.Sum(cluster => cluster.Width);
            if (!double.IsFinite(width) || width < 0) return false;
            positioned.Add(PositionPdfGlyphs(text with { X = x, Text = content }, clusters, text.FontSize, 1));
            x += width;
        }
        totalWidth = x - text.X;
        output.AddRange(positioned);
        return true;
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
        private readonly Workbook _workbook;
        private readonly double[] _colXs;
        private readonly double[] _colWidths;
        private readonly double[] _rowYs;
        private readonly double[] _rowHeights;
        private readonly List<GridRange> _merges;
        private readonly GridRange? _printRange;

        public bool TryGetCenterAcrossBounds(uint row, uint column, out double left, out double width)
        {
            left = width = 0;
            if (!_columnIndex.TryGetValue(column, out var index) ||
                CenterAcrossSelectionPlanner.FindSpan(_workbook, _sheet, row, column) is not { } span ||
                span.Start != column)
                return false;
            var right = _colXs[index] + _colWidths[index];
            left = _colXs[index];
            while (index + 1 < _columns.Count && _columns[index + 1].Column == _columns[index].Column + 1 &&
                _columns[index + 1].Column <= span.End)
            {
                index++;
                left = Math.Min(left, _colXs[index]);
                right = Math.Max(right, _colXs[index] + _colWidths[index]);
            }
            width = right - left;
            return true;
        }

        public PdfPageCellGrid(
            PortablePdfPageContentPlan plan,
            Workbook workbook,
            Sheet sheet,
            double[] colXs,
            double[] colWidths,
            double[] rowYs,
            double[] rowHeights)
        {
            _sheet = sheet;
            _workbook = workbook;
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

            x = Math.Min(_colXs[c0], _colXs[c1]);
            w = Math.Max(_colXs[c0] + _colWidths[c0], _colXs[c1] + _colWidths[c1]) - x;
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
            var forward = toRight != _sheet.IsRightToLeft;
            var step = forward ? 1 : -1;
            for (var next = index + step; next >= 0 && next < _columns.Count && next < _colWidths.Length; next += step)
            {
                var neighbor = _columns[next].Column;
                // Title columns repeat at the page's left edge; spilling stops where the page's
                // column sequence jumps.
                if (forward ? neighbor <= column : neighbor >= column)
                    break;
                if (IsOccupied(row, neighbor))
                    break;
                edge = toRight ? _colXs[next] + _colWidths[next] : _colXs[next];
                index = next;
            }

            // Ran off the page: unbounded when this is the printed range's own edge.
            var atRangeEdge = forward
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
            return raw?.FormulaText is not null || _sheet.GetValue(row, column) is not BlankValue;
        }

    }
}
