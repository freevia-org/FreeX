using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.Rendering;
using FreeX.Core.Calc;
using FreeX.Core.Model;
using CellHAlign = FreeX.Core.Model.HorizontalAlignment;
using CellVAlign = FreeX.Core.Model.VerticalAlignment;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private static bool TryGetCenterAcrossWidth(
        DisplayCell cell, IReadOnlyList<ColMetric> columns, double zoom, out double width)
    {
        width = 0;
        if (cell.CenterAcrossSelectionSpan is not { } span || span.End.Col <= span.Start.Col ||
            string.IsNullOrEmpty(cell.DisplayText) ||
            cell.Style is { WrapText: true } or { ShrinkToFit: true } ||
            (cell.Style?.TextRotation ?? 0) != 0)
            return false;

        var index = ViewportGeometryPlanner.GetColumnIndex(columns, span.Start.Col);
        return CenterAcrossSelectionPlanner.TryGetWidth(span, column =>
        {
            if (index < 0 || index >= columns.Count || columns[index].Col != column)
                return null;
            return GetDisplayedColumnWidth(columns[index++], zoom);
        }, out width);
    }

    private void AddCenterAcrossSelectionText(
        Canvas layer, DisplayCell cell, CellAddress address, double left, double top,
        double width, double height, double zoom)
    {
        var style = cell.Style;
        var flow = MapCellFlowDirection(CellTextOrientationLayoutPlanner.ResolveIsEffectivelyRightToLeft(
            style?.ReadingOrder ?? CellReadingOrder.Context, _session.ActiveSheet.IsRightToLeft));
        var font = ResolveAvaloniaCellFontFamily(style, _session.Workbook.Theme);
        var weight = style?.Bold == true ? FontWeight.Bold : FontWeight.Normal;
        var fontStyle = style?.Italic == true ? FontStyle.Italic : FontStyle.Normal;
        var size = Math.Max(1, ToWorksheetDisplayFontSize(style?.FontSize) * zoom);
        IReadOnlyList<ResolvedCellTextRun>? runs = null;
        if (_session.ActiveSheet.RichTextRuns.TryGetValue(address, out var rawRuns))
            runs = ResolveWorksheetRichRuns(rawRuns, style ?? CellStyle.Default, _session.Workbook, zoom, cell.DisplayText);
        var materialization = CellTextMaterializationPlanner.Plan(cell.DisplayText, false, style, size, runs,
            CellTextMaterializationProfile.Avalonia);
        var formatted = new FormattedText(cell.DisplayText, System.Globalization.CultureInfo.CurrentCulture, flow,
            new Typeface(font, fontStyle, weight), materialization.RenderedFontSize, Brushes.Black);
        var (textWidth, textHeight) = CellRichTextInlinesBuilder.HasRuns(runs)
            ? MeasureRichRuns(runs!, flow) : (formatted.Width, formatted.Height);
        var inset = _session.IsShowingGridlines ? Math.Max(1, zoom) : 0;
        var slot = Math.Max(0, height - 2 * inset);
        var textTop = top + inset + materialization.BaselineOffset + (style?.VerticalAlignment switch
        {
            CellVAlign.Top => 0,
            CellVAlign.Center => Math.Max(0, (slot - textHeight) / 2),
            _ => Math.Max(0, slot - textHeight)
        });
        AddCellTextOverflowExtension(layer, cell, style, font, weight, fontStyle, materialization.RenderedFontSize,
            style is null ? Brushes.Black : Brush(style.ResolveFontColor(_session.Workbook.Theme)), flow,
            left + (width - textWidth) / 2, textTop, top, height, left, left + width, runs);
    }

    private Sheet? _overflowIndexSheet;
    private int _overflowIndexVersion;
    private Dictionary<uint, List<uint>> _overflowColumnsByRow = [];

    private void AddScrolledCellTextOverflow(
        Canvas layer,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> cells,
        IReadOnlyList<RowMetric> rows,
        IReadOnlyList<ColMetric> columns,
        IReadOnlyDictionary<uint, double> rowTops,
        IReadOnlyDictionary<uint, double> columnLefts,
        double zoom,
        bool splitBand = false)
    {
        var sheet = _session.ActiveSheet;
        if (sheet.GetContentUsedRange() is not { } used)
            return;

        // Overflow cannot cross a frozen or split divider. Only the scrolling band can
        // have a source beyond the displayed columns.
        var pinned = splitBand ? 0 : _session.Viewport.SplitPanes?.LeftColumns.Count ?? 0;
        var frozen = splitBand ? 0 : _session.GetEffectiveFrozenCols();
        var first = 0;
        while (first < columns.Count && (first < pinned || columns[first].Col <= frozen))
            first++;
        if (first == columns.Count)
            return;

        var firstCol = columns[first].Col;
        var lastCol = columns[^1].Col;
        var minimumCol = splitBand
            ? _session.Viewport.SplitPanes?.Column ?? 1u
            : Math.Max(frozen, pinned > 0 ? columns[pinned - 1].Col : 0u) + 1;
        var searchLeft = firstCol > minimumCol && used.Start.Col < firstCol;
        var searchRight = lastCol < used.End.Col;
        if (!searchLeft && !searchRight)
            return;

        // Avoid rebuilding a sheet-wide index after each edit on large worksheets.
        var useIndex = (long)sheet.CellCount + sheet.SpillValueCount <= 100_000;
        if (useIndex)
            EnsureOverflowColumnIndex(sheet);
        foreach (var row in rows)
        {
            if (sheet.IsRowEffectivelyHidden(row.Row))
                continue;
            List<uint>? candidates = null;
            if (useIndex && !_overflowColumnsByRow.TryGetValue(row.Row, out candidates))
                continue;

            if (searchLeft)
                AddFringe(row, candidates, fromLeft: true);
            if (searchRight)
                AddFringe(row, candidates, fromLeft: false);
        }

        void AddFringe(RowMetric row, List<uint>? candidates, bool fromLeft)
        {
            var boundary = fromLeft ? firstCol : lastCol;
            uint? found = null;
            if (candidates is not null)
            {
                var index = candidates.BinarySearch(boundary);
                index = index >= 0 ? index + (fromLeft ? -1 : 1) : fromLeft ? ~index - 1 : ~index;
                while (index >= 0 && index < candidates.Count && sheet.IsColEffectivelyHidden(candidates[index]))
                    index += fromLeft ? -1 : 1;
                if (index >= 0 && index < candidates.Count)
                    found = candidates[index];
            }
            else
            {
                var occupied = sheet.GetOccupiedCellMap();
                var lower = Math.Max(minimumCol, used.Start.Col);
                var upper = used.End.Col;
                var col = fromLeft ? Math.Min(boundary - 1, upper) : Math.Max(boundary + 1, lower);
                while (col >= lower && col <= upper)
                {
                    if (!sheet.IsColEffectivelyHidden(col) &&
                        (occupied.TryGetValue((row.Row, col), out var value)
                            ? value.HasFormula || value.Value is not BlankValue
                            : sheet.HasSpillValues && sheet.GetValue(row.Row, col) is not BlankValue))
                    {
                        found = col;
                        break;
                    }
                    if (fromLeft && col == lower)
                        break;
                    col = fromLeft ? col - 1 : col + 1;
                }
            }
            if (found is not { } sourceCol)
                return;
            if (fromLeft && sourceCol < minimumCol)
                return;
            var address = new CellAddress(sheet.Id, row.Row, sourceCol);
            if (Equals(_inlineCellEditAddress, address) || sheet.GetMergeRegion(address) is not null)
                return;

            // The nearest occupied cell is the only one whose text can reach this edge.
            // Account for hidden columns and stop at merges or the live editor in the gap.
            var distance = 0d;
            var low = Math.Min(sourceCol, boundary);
            var high = Math.Max(sourceCol, boundary);
            for (var col = low; col <= high; col++)
            {
                if (col == boundary || sheet.IsColEffectivelyHidden(col))
                    continue;
                var at = new CellAddress(sheet.Id, row.Row, col);
                if (col != sourceCol && (sheet.GetMergeRegion(at) is not null || Equals(_inlineCellEditAddress, at)))
                    return;
                distance += LogicalColumnWidth(col);
            }

            if (_session.ResolveDisplayCell(address) is not { } cell || cell.ConditionalIcon is not null ||
                !CellTextOverflowPlanner.CanOverflowCellText(cell.Style, cell.RawValue, cell.DisplayText, null))
                return;

            var style = cell.Style;
            var flow = MapCellFlowDirection(CellTextOrientationLayoutPlanner.ResolveIsEffectivelyRightToLeft(
                style?.ReadingOrder ?? CellReadingOrder.Context, sheet.IsRightToLeft));
            var alignment = CellTextOrientationLayoutPlanner.ResolveEffectiveHorizontalAlignment(
                CellTextOrientationLayoutPlanner.ResolveGeneralValueAlignment(style?.HorizontalAlignment ?? CellHAlign.General, cell.RawValue),
                isNumeric: false, flow == FlowDirection.RightToLeft);
            if (fromLeft ? alignment is CellHAlign.Right : alignment is not (CellHAlign.Right or CellHAlign.Center))
                return;

            var font = ResolveAvaloniaCellFontFamily(style, _session.Workbook.Theme);
            var weight = style?.Bold == true ? FontWeight.Bold : FontWeight.Normal;
            var fontStyle = style?.Italic == true ? FontStyle.Italic : FontStyle.Normal;
            var baseSize = Math.Max(1, ToWorksheetDisplayFontSize(style?.FontSize) * zoom);
            IReadOnlyList<ResolvedCellTextRun>? runs = null;
            if (sheet.RichTextRuns.TryGetValue(address, out var rawRuns))
                runs = ResolveWorksheetRichRuns(rawRuns, style ?? CellStyle.Default, _session.Workbook, zoom, cell.DisplayText);
            var materialization = CellTextMaterializationPlanner.Plan(cell.DisplayText, false, style, baseSize, runs,
                CellTextMaterializationProfile.Avalonia);
            var formatted = new FormattedText(cell.DisplayText, System.Globalization.CultureInfo.CurrentCulture, flow,
                new Typeface(font, fontStyle, weight), materialization.RenderedFontSize, Brushes.Black);
            var measured = CellRichTextInlinesBuilder.HasRuns(runs) ? MeasureRichRuns(runs!, flow) : (formatted.Width, formatted.Height);
            var (textWidth, textHeight) = measured;
            var edge = fromLeft ? columnLefts[firstCol] : columnLefts[lastCol] + GetDisplayedColumnWidth(columns[^1], zoom);
            var sourceWidth = LogicalColumnWidth(sourceCol);
            var sourceLeft = fromLeft ? edge - distance : edge + distance - sourceWidth;
            var padding = CellTextHorizontalPadding * zoom;
            var indent = GetCellIndentPadding(style, alignment) * zoom;
            var textLeft = alignment switch
            {
                CellHAlign.Right => sourceLeft + sourceWidth - padding - indent - textWidth,
                CellHAlign.Center => sourceLeft + (sourceWidth - textWidth) / 2,
                _ => sourceLeft + padding + indent
            };

            var limit = edge;
            for (var i = fromLeft ? first : columns.Count - 1; i >= first && i < columns.Count; i += fromLeft ? 1 : -1)
            {
                if (IsOverflowOccupied(row.Row, columns[i].Col, cells))
                    break;
                limit += (fromLeft ? 1 : -1) * GetDisplayedColumnWidth(columns[i], zoom);
            }
            var clipLeft = fromLeft ? edge : Math.Max(limit, textLeft);
            var clipRight = fromLeft ? Math.Min(limit, textLeft + textWidth) : edge;
            if (clipRight <= clipLeft || (fromLeft && textLeft >= edge) || (!fromLeft && textLeft + textWidth <= edge))
                return;

            var top = rowTops[row.Row];
            var height = GetDisplayedRowHeight(row, zoom);
            var inset = _session.IsShowingGridlines ? Math.Max(1, zoom) : 0;
            var slot = Math.Max(0, height - 2 * inset);
            var textTop = top + inset + materialization.BaselineOffset + (style?.VerticalAlignment switch
            {
                CellVAlign.Top => 0,
                CellVAlign.Center => Math.Max(0, (slot - textHeight) / 2),
                _ => Math.Max(0, slot - textHeight)
            });
            AddSpilledTextGridlineErasers(layer, row.Row, columns, columnLefts, top, height, clipLeft, clipRight, cells, zoom);
            AddCellTextOverflowExtension(layer, cell, style, font, weight, fontStyle, materialization.RenderedFontSize,
                style is null ? Brushes.Black : Brush(style.ResolveFontColor(_session.Workbook.Theme)), flow,
                textLeft, textTop, top, height, clipLeft, clipRight, runs);
        }

        double LogicalColumnWidth(uint col)
        {
            var width = ColumnWidthPixelMapper.ColumnWidthToPixels(sheet.ColumnWidths.GetValueOrDefault(col, sheet.DefaultColumnWidth));
            var scale = _session.IsShowingFormulas ? 2 : 1;
            return Math.Max(MinimumDisplayedColumnWidth, Math.Max(1, width) * scale) * zoom;
        }
    }

    private void EnsureOverflowColumnIndex(Sheet sheet)
    {
        if (ReferenceEquals(sheet, _overflowIndexSheet) && sheet.ContentVersion == _overflowIndexVersion)
            return;

        var byRow = new Dictionary<uint, List<uint>>();
        void Add(uint row, uint col)
        {
            if (!byRow.TryGetValue(row, out var columns))
                byRow[row] = columns = [];
            columns.Add(col);
        }
        foreach (var (address, cell) in sheet.EnumerateCells())
            if (cell.HasFormula || cell.Value is not BlankValue)
                Add(address.Row, address.Col);
        foreach (var address in sheet.EnumerateSpillTargetCells())
            if (sheet.GetCell(address) is null && sheet.GetValue(address) is not BlankValue)
                Add(address.Row, address.Col);
        foreach (var columns in byRow.Values)
            columns.Sort();
        _overflowColumnsByRow = byRow;
        _overflowIndexSheet = sheet;
        _overflowIndexVersion = sheet.ContentVersion;
    }
}
