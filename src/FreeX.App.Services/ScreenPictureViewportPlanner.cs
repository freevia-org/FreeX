using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>
/// Bounds a cell-range screen-picture export before the viewport service materializes display
/// cells. The screen renderer uses current worksheet sizing and zoom, but never allocates a bitmap
/// or a dense cell grid until both output pixels and cell slots have passed these limits.
/// </summary>
public static class ScreenPictureViewportPlanner
{
    public const long MaxPixelCount = 16_000_000;
    public const int MaxAxisPixels = 8_192;
    public const long MaxCellSlots = 250_000;

    public static bool TryPlan(
        IViewportService viewportService,
        Workbook workbook,
        GridRange range,
        double zoomFactor,
        out ScreenPictureViewportPlan plan)
        => TryPlan(
            requestedRange => viewportService.ComputeRangeMetrics(workbook, requestedRange),
            range,
            zoomFactor,
            minimumColumnWidthDip: 0,
            minimumRowHeightDip: 0,
            out plan);

    public static bool TryPlan(
        Func<GridRange, (double Width, double Height, int VisibleRows, int VisibleColumns)> measureRange,
        GridRange range,
        double zoomFactor,
        double minimumColumnWidthDip,
        double minimumRowHeightDip,
        out ScreenPictureViewportPlan plan)
    {
        plan = default;
        var sourceRows = (long)range.End.Row - range.Start.Row + 1;
        var sourceColumns = (long)range.End.Col - range.Start.Col + 1;
        if (sourceRows <= 0 || sourceColumns <= 0 ||
            sourceRows * sourceColumns > MaxCellSlots ||
            !double.IsFinite(zoomFactor) || zoomFactor <= 0)
        {
            return false;
        }

        var metrics = measureRange(range);
        if (!double.IsFinite(metrics.Width) || !double.IsFinite(metrics.Height) ||
            metrics.Width <= 0 || metrics.Height <= 0 ||
            metrics.VisibleRows <= 0 || metrics.VisibleColumns <= 0 ||
            !double.IsFinite(minimumColumnWidthDip) || minimumColumnWidthDip < 0 ||
            !double.IsFinite(minimumRowHeightDip) || minimumRowHeightDip < 0 ||
            (long)metrics.VisibleRows * metrics.VisibleColumns > MaxCellSlots)
        {
            return false;
        }

        var widthDip = Math.Max(metrics.Width, metrics.VisibleColumns * minimumColumnWidthDip);
        var heightDip = Math.Max(metrics.Height, metrics.VisibleRows * minimumRowHeightDip);
        var pixelWidth = Math.Ceiling(widthDip * zoomFactor);
        var pixelHeight = Math.Ceiling(heightDip * zoomFactor);
        if (!double.IsFinite(pixelWidth) || !double.IsFinite(pixelHeight) ||
            pixelWidth <= 0 || pixelHeight <= 0 ||
            pixelWidth > MaxAxisPixels || pixelHeight > MaxAxisPixels ||
            pixelWidth * pixelHeight > MaxPixelCount)
        {
            return false;
        }

        plan = new ScreenPictureViewportPlan(
            range,
            widthDip,
            heightDip,
            (int)pixelWidth,
            (int)pixelHeight,
            metrics.VisibleRows,
            metrics.VisibleColumns);
        return true;
    }

    /// <summary>
    /// Builds a viewport that starts at the selected range and is sized from its metric-only
    /// measurement. One hundredth of a DIP is subtracted so the viewport service stops at the
    /// range boundary instead of including the next visible row or column.
    /// </summary>
    public static ViewportRequest BuildRequest(ScreenPictureViewportPlan plan) => new(
        TopRow: plan.Range.Start.Row,
        LeftCol: plan.Range.Start.Col,
        AvailableHeight: Math.Max(0.01, plan.HeightDip - 0.01),
        AvailableWidth: Math.Max(0.01, plan.WidthDip - 0.01),
        IncludeObjects: true,
        SplitPaneOffsets: null,
        FrozenRowsOverride: 0,
        FrozenColsOverride: 0,
        SplitOverride: new SplitPaneStateOverride(null, null),
        ShowOutlineSymbolsOverride: false,
        IncludeDrawingObjectBounds: true,
        IncludeIntersectingDrawingObjects: true);

    /// <summary>
    /// Removes any trailing metrics/cells that the viewport service had to visit to stop at the
    /// selected range boundary (for example after zero-height rows). Keeps range-anchored object
    /// bounds and workbook-wide chart source cells so screen-copy surfaces can reproduce the
    /// passive drawing layers that overlap the selected cells.
    /// </summary>
    public static ViewportModel TrimToRange(ViewportModel viewport, GridRange range)
    {
        var rows = viewport.RowMetrics.Where(metric => metric.Row >= range.Start.Row && metric.Row <= range.End.Row).ToArray();
        var columns = viewport.ColMetrics.Where(metric => metric.Col >= range.Start.Col && metric.Col <= range.End.Col).ToArray();
        var rowSet = rows.Select(metric => metric.Row).ToHashSet();
        var columnSet = columns.Select(metric => metric.Col).ToHashSet();
        var cells = viewport.Cells
            .Where(cell => rowSet.Contains(cell.Row) && columnSet.Contains(cell.Col))
            .ToArray();
        var borderFringe = viewport.BorderFringe is { Count: > 0 }
            ? viewport.BorderFringe.Where(entry => rowSet.Contains(entry.Key.Row) && columnSet.Contains(entry.Key.Col))
                .ToDictionary(entry => entry.Key, entry => entry.Value)
            : null;

        return viewport with
        {
            Cells = cells,
            RowMetrics = rows,
            ColMetrics = columns,
            FrozenPanes = null,
            SplitPanes = null,
            // Objects may overlap the selection from an anchor outside it. Clip against the
            // trimmed extent, which excludes the extra metric visited by the viewport builder.
            DrawingObjects = viewport.DrawingObjects is { Count: > 0 }
                ? viewport.DrawingObjects.Where(item => Intersects(item, rows, columns)).ToArray()
                : [],
            RowOutlineGroups = [],
            ColumnOutlineGroups = [],
            BorderFringe = borderFringe
        };
    }

    private static bool Intersects(DrawingObjectBounds item, RowMetric[] rows, ColMetric[] columns)
    {
        if (rows.Length == 0 || columns.Length == 0)
            return false;

        var radians = double.IsFinite(item.RotationDegrees) ? item.RotationDegrees * Math.PI / 180 : 0;
        var cos = Math.Abs(Math.Cos(radians));
        var sin = Math.Abs(Math.Sin(radians));
        var halfWidth = (item.Width * cos + item.Height * sin) / 2;
        var halfHeight = (item.Width * sin + item.Height * cos) / 2;
        var centerX = item.Left + item.Width / 2;
        var centerY = item.Top + item.Height / 2;
        return centerX + halfWidth > 0 && centerY + halfHeight > 0 &&
            centerX - halfWidth < columns[^1].LeftOffset + columns[^1].Width &&
            centerY - halfHeight < rows[^1].TopOffset + rows[^1].Height;
    }

}

public readonly record struct ScreenPictureViewportPlan(
    GridRange Range,
    double WidthDip,
    double HeightDip,
    int PixelWidth,
    int PixelHeight,
    int VisibleRows,
    int VisibleColumns);
