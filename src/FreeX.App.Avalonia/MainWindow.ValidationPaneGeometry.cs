using Avalonia;
using FreeX.App.Presentation.Rendering;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    internal static bool TryGetValidationOverlayBounds(
        ViewportModel viewport, Sheet sheet, CellAddress address, bool showHeadings, double zoomFactor,
        (CellAddress Address, Point Position)? pointer,
        out double left, out double top, out double width, out double height)
    {
        if (viewport.SplitPanes is not { } split || pointer is not { } preferred || preferred.Address != address)
            return TryGetDisplayedCellOverlayBounds(viewport, sheet, address, showHeadings, zoomFactor,
                out left, out top, out width, out height);

        var settings = CreateAvaloniaViewportGeometrySettings(viewport, showHeadings, zoomFactor);
        var range = sheet.GetMergeRegion(address) ?? new GridRange(address, address);
        IReadOnlyList<RowMetric>[] rowBands = [split.TopRows ?? [], viewport.RowMetrics];
        IReadOnlyList<ColMetric>[] columnBands = [split.LeftColumns ?? [], viewport.ColMetrics];
        var rowOrigin = settings.ColumnHeaderHeight;
        var bestDistance = double.PositiveInfinity;
        left = top = width = height = 0;
        foreach (var rows in rowBands)
        {
            var columnOrigin = settings.RowHeaderWidth;
            foreach (var columns in columnBands)
            {
                var band = viewport with { RowMetrics = rows, ColMetrics = columns, SplitPanes = null };
                var bandSettings = settings with { ColumnHeaderHeight = rowOrigin, RowHeaderWidth = columnOrigin };
                if (ViewportGeometryPlanner.TryGetVisibleRangeBounds(band, range, bandSettings, out var bounds))
                {
                    var dx = preferred.Position.X - Math.Clamp(preferred.Position.X, bounds.Left, bounds.Right);
                    var dy = preferred.Position.Y - Math.Clamp(preferred.Position.Y, bounds.Top, bounds.Bottom);
                    var distance = dx * dx + dy * dy;
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        (left, top, width, height) = (bounds.Left, bounds.Top, bounds.Width, bounds.Height);
                    }
                }
                foreach (var column in columns)
                    columnOrigin += settings.GetColumnWidth(column);
            }
            foreach (var row in rows)
                rowOrigin += settings.GetRowHeight(row);
        }

        return double.IsFinite(bestDistance) ||
            TryGetDisplayedCellOverlayBounds(viewport, sheet, address, showHeadings, zoomFactor,
                out left, out top, out width, out height);
    }
}
