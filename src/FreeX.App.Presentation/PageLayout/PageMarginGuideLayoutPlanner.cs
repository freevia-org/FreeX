using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Rendering;
using FreeX.Core.Model;
using FreeX.Core.Calc;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>
/// The Page Layout view margin guide in pixel space: the outer print-range rectangle
/// (<see cref="Top"/>/<see cref="Left"/>/<see cref="Bottom"/>/<see cref="Right"/>) plus the four
/// draggable margin lines positioned inside it by the paper-relative margin fractions.
/// </summary>
public readonly record struct PageMarginGuideLayout(
    double Top,
    double Left,
    double Bottom,
    double Right,
    double MarginLeft,
    double MarginRight,
    double MarginTop,
    double MarginBottom);

/// <summary>
/// Pure margin-guide geometry for the Page Layout view, shared by the desktop hosts. Maps the print
/// range to its pixel rectangle, places the four margin lines inside it using the paper-relative
/// fractions from <see cref="WorksheetPageLayout"/>, and provides hit-testing plus drag-to-margin math.
/// </summary>
public static class PageMarginGuideLayoutPlanner
{
    public static PageMarginGuideLayout? CalculateGuide(
        ViewportModel viewport,
        GridRange printArea,
        double rowHeaderWidth,
        double columnHeaderHeight,
        WorksheetPaperSize paperSize,
        WorksheetPageOrientation orientation,
        WorksheetPageMargins margins)
    {
        if (!ViewportMetricEndpointLookup.TryFindRows(viewport.RowMetrics, printArea.Start.Row, printArea.End.Row, out var topRow, out var bottomRow) ||
            !ViewportMetricEndpointLookup.TryFindColumns(viewport.ColMetrics, printArea.Start.Col, printArea.End.Col, out var leftColumn, out var rightColumn))
            return null;

        var top = topRow.TopOffset + columnHeaderHeight;
        var bottom = bottomRow.TopOffset + bottomRow.Height + columnHeaderHeight;
        var left = leftColumn.LeftOffset + rowHeaderWidth;
        var right = rightColumn.LeftOffset + rightColumn.Width + rowHeaderWidth;
        return CalculateGuide(LayoutRect.FromCorners(left, top, right, bottom), paperSize, orientation, margins);
    }

    /// <summary>Positions margin guides within one complete printed page in display coordinates.</summary>
    public static PageMarginGuideLayout? CalculateGuide(
        LayoutRect bounds, WorksheetPaperSize paperSize, WorksheetPageOrientation orientation, WorksheetPageMargins margins)
    {
        var left = bounds.Left;
        var right = bounds.Right;
        var top = bounds.Top;
        var bottom = bounds.Bottom;
        var width = right - left;
        var height = bottom - top;
        if (width <= 0 || height <= 0)
            return null;

        var guide = WorksheetPageLayout.GetMarginGuideFractions(paperSize, orientation, margins);
        return new PageMarginGuideLayout(
            top,
            left,
            bottom,
            right,
            left + width * guide.Left,
            left + width * guide.Right,
            top + height * guide.Top,
            top + height * guide.Bottom);
    }

    /// <summary>
    /// Resolves the complete page rectangle from a visible cell on each axis. The viewport metrics
    /// are already projected into display coordinates. Offscreen cells use the same size rules.
    /// </summary>
    public static LayoutRect? CalculatePageBounds(
        ViewportModel displayViewport, Sheet sheet, GridRange range,
        double rowHeaderWidth, double columnHeaderHeight, double zoom,
        double minimumColumnWidth, double minimumRowHeight)
    {
        var row = displayViewport.RowMetrics.FirstOrDefault(m => m.Row >= range.Start.Row && m.Row <= range.End.Row);
        var col = displayViewport.ColMetrics.FirstOrDefault(m => m.Col >= range.Start.Col && m.Col <= range.End.Col);
        if (row is null || col is null)
            return null;

        double RowSize(uint start, uint end)
        {
            if (end < start) return 0;
            var hidden = sheet.HiddenRows.Concat(sheet.FilterHiddenRows).Concat(sheet.GroupHiddenRows)
                .Where(i => i >= start && i <= end).Distinct().Count();
            var size = ((double)end - start + 1 - hidden) * Math.Max(minimumRowHeight, sheet.DefaultRowHeight);
            foreach (var (index, height) in sheet.RowHeights)
                if (index >= start && index <= end && !sheet.IsRowEffectivelyHidden(index))
                    size += Math.Max(minimumRowHeight, height) - Math.Max(minimumRowHeight, sheet.DefaultRowHeight);
            return size * zoom;
        }

        double ColumnSize(uint start, uint end)
        {
            if (end < start) return 0;
            var hidden = sheet.HiddenCols.Concat(sheet.GroupHiddenCols)
                .Where(i => i >= start && i <= end).Distinct().Count();
            double Width(double chars) => Math.Max(minimumColumnWidth, Math.Max(1, ColumnWidthPixelMapper.ColumnWidthToPixels(chars)));
            var defaultWidth = Width(sheet.DefaultColumnWidth);
            var size = ((double)end - start + 1 - hidden) * defaultWidth;
            foreach (var (index, width) in sheet.ColumnWidths)
                if (index >= start && index <= end && !sheet.IsColEffectivelyHidden(index))
                    size += Width(width) - defaultWidth;
            return size * zoom;
        }

        var left = rowHeaderWidth + col.LeftOffset - ColumnSize(range.Start.Col, col.Col - 1);
        var top = columnHeaderHeight + row.TopOffset - RowSize(range.Start.Row, row.Row - 1);
        var width = ColumnSize(range.Start.Col, range.End.Col);
        var height = RowSize(range.Start.Row, range.End.Row);
        return width > 0 && height > 0 ? new LayoutRect(left, top, width, height) : null;
    }

    /// <summary>
    /// Returns the margin edge under <paramref name="pointer"/>, preferring a ruler handle (when rulers
    /// are shown) and falling back to the in-grid guide lines within <paramref name="guideHitZone"/>
    /// pixels. Returns null when the pointer is not on a margin control.
    /// </summary>
    public static WorksheetPageMarginEdge? HitTestGuide(
        PageMarginGuideLayout guide,
        LayoutPoint pointer,
        PageMarginRulerHandles handles,
        bool showRulers,
        double guideHitZone)
    {
        if (PageMarginRulerLayoutPlanner.HitTestHandles(handles, pointer, showRulers) is { } handleEdge)
            return handleEdge;

        if (pointer.Y >= guide.Top && pointer.Y <= guide.Bottom)
        {
            if (Math.Abs(pointer.X - guide.MarginLeft) <= guideHitZone)
                return WorksheetPageMarginEdge.Left;
            if (Math.Abs(pointer.X - guide.MarginRight) <= guideHitZone)
                return WorksheetPageMarginEdge.Right;
        }

        if (pointer.X >= guide.Left && pointer.X <= guide.Right)
        {
            if (Math.Abs(pointer.Y - guide.MarginTop) <= guideHitZone)
                return WorksheetPageMarginEdge.Top;
            if (Math.Abs(pointer.Y - guide.MarginBottom) <= guideHitZone)
                return WorksheetPageMarginEdge.Bottom;
        }

        return null;
    }

    /// <summary>
    /// Converts a pointer position on a dragged margin line into the new margins, by turning the
    /// pointer's offset within the guide rectangle into a paper-relative fraction and feeding it to
    /// <see cref="WorksheetPageLayout.GetMarginsFromGuideFraction"/>.
    /// </summary>
    public static WorksheetPageMargins CalculateDraggedMargins(
        WorksheetPaperSize paperSize,
        WorksheetPageOrientation orientation,
        WorksheetPageMargins currentMargins,
        WorksheetPageMarginEdge edge,
        PageMarginGuideLayout guide,
        LayoutPoint pointer)
    {
        var fraction = edge is WorksheetPageMarginEdge.Left or WorksheetPageMarginEdge.Right
            ? (pointer.X - guide.Left) / Math.Max(1.0, guide.Right - guide.Left)
            : (pointer.Y - guide.Top) / Math.Max(1.0, guide.Bottom - guide.Top);

        return WorksheetPageLayout.GetMarginsFromGuideFraction(
            paperSize,
            orientation,
            currentMargins,
            edge,
            fraction);
    }

}
