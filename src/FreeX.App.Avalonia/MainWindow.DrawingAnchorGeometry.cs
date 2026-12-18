using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using FreeX.App.Presentation.Rendering;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    internal static bool TryResolveDrawingAnchorBounds(
        Sheet sheet,
        ViewportModel viewport,
        DrawingAnchorRange anchor,
        bool showHeadings,
        double zoomFactor,
        bool wholeCells,
        double minimumWidth,
        double minimumHeight,
        out (double Left, double Top, double Width, double Height) bounds)
    {
        bounds = default;
        if (zoomFactor <= 0 ||
            anchor.From.Row >= CellAddress.MaxRow || anchor.To.Row >= CellAddress.MaxRow ||
            anchor.From.Column >= CellAddress.MaxCol || anchor.To.Column >= CellAddress.MaxCol)
            return false;

        var settings = CreateAvaloniaViewportGeometrySettings(viewport, showHeadings, zoomFactor);
        var rows = ViewportGeometryPlanner.ProjectRows(viewport);
        var columns = ViewportGeometryPlanner.ProjectColumns(viewport);
        if (!TryProjectDrawingAxis(rows, r => r.Row, settings.GetRowHeight,
                (start, end) => SumDrawingRows(sheet, start, end) * zoomFactor,
                anchor.From.Row + 1, settings.ColumnHeaderHeight, out var top, out _) ||
            !TryProjectDrawingAxis(rows, r => r.Row, settings.GetRowHeight,
                (start, end) => SumDrawingRows(sheet, start, end) * zoomFactor,
                anchor.To.Row + 1, settings.ColumnHeaderHeight, out var endTop, out var endHeight) ||
            !TryProjectDrawingAxis(columns, c => c.Col, settings.GetColumnWidth,
                (start, end) => SumDrawingColumns(sheet, start, end) * zoomFactor,
                anchor.From.Column + 1, settings.RowHeaderWidth, out var left, out _) ||
            !TryProjectDrawingAxis(columns, c => c.Col, settings.GetColumnWidth,
                (start, end) => SumDrawingColumns(sheet, start, end) * zoomFactor,
                anchor.To.Column + 1, settings.RowHeaderWidth, out var endLeft, out var endWidth))
            return false;

        // Imported anchors use EMU offsets. Whole-cell controls cover both endpoint cells in full.
        double right, bottom;
        if (!wholeCells)
        {
            left += EmusToPixels(anchor.From.ColumnOffsetEmu) * zoomFactor;
            top += EmusToPixels(anchor.From.RowOffsetEmu) * zoomFactor;
            right = endLeft + EmusToPixels(anchor.To.ColumnOffsetEmu) * zoomFactor;
            bottom = endTop + EmusToPixels(anchor.To.RowOffsetEmu) * zoomFactor;
        }
        else
        {
            right = endLeft + endWidth;
            bottom = endTop + endHeight;
        }

        bounds = (left, top, Math.Max(minimumWidth, right - left), Math.Max(minimumHeight, bottom - top));
        var viewportRight = ViewportGeometryPlanner.CalculateProjectedWidth(viewport, settings);
        var viewportBottom = ViewportGeometryPlanner.CalculateProjectedHeight(viewport, settings);
        return bounds.Left + bounds.Width > settings.RowHeaderWidth && bounds.Top + bounds.Height > settings.ColumnHeaderHeight &&
            bounds.Left < viewportRight && bounds.Top < viewportBottom;
    }

    internal static IReadOnlyList<((double Left, double Top, double Width, double Height) Bounds, DrawingPaneClip? Clip)>
        ResolveDrawingPaneBounds(
            Sheet sheet, ViewportModel viewport, DrawingAnchorRange anchor, bool showHeadings,
            double zoomFactor, bool wholeCells, double minimumWidth, double minimumHeight, bool showFormulas = false)
    {
        var hasPanes = viewport.FrozenPanes is not null || viewport.SplitPanes is not null;
        var columnScale = showFormulas ? 2d : 1d;
        if (zoomFactor <= 0 || anchor.From.Row >= CellAddress.MaxRow || anchor.To.Row >= CellAddress.MaxRow ||
            anchor.From.Column >= CellAddress.MaxCol || anchor.To.Column >= CellAddress.MaxCol)
            return [];

        var settings = CreateAvaloniaViewportGeometrySettings(viewport, showHeadings, zoomFactor);
        var frozenRows = viewport.FrozenPanes?.Rows ?? 0;
        var frozenCols = viewport.FrozenPanes?.Cols ?? 0;
        if (viewport.SplitPanes?.Row is > 0 and var splitRow)
            frozenRows = Math.Max(frozenRows, splitRow - 1);
        if (viewport.SplitPanes?.Column is > 0 and var splitCol)
            frozenCols = Math.Max(frozenCols, splitCol - 1);

        var rows = ViewportGeometryPlanner.ProjectRows(viewport);
        var cols = ViewportGeometryPlanner.ProjectColumns(viewport);
        var vertical = new List<(double Start, double Size, double SheetStart)>();
        var horizontal = new List<(double Start, double Size, double SheetStart)>();
        double cursor = 0;
        foreach (var group in rows.Where(row => row.Height > 0).GroupBy(row => row.Row <= frozenRows)
                     .OrderByDescending(group => group.Key))
        {
            var first = group.First().Row;
            var size = group.Sum(settings.GetRowHeight);
            vertical.Add((cursor, size, SumDrawingRows(sheet, 1, first) * zoomFactor));
            cursor += size;
        }
        cursor = 0;
        foreach (var group in cols.Where(col => col.Width > 0).GroupBy(col => col.Col <= frozenCols)
                     .OrderByDescending(group => group.Key))
        {
            var first = group.First().Col;
            var size = group.Sum(settings.GetColumnWidth);
            horizontal.Add((cursor, size, SumDrawingColumns(sheet, 1, first) * columnScale * zoomFactor));
            cursor += size;
        }

        var x = SumDrawingColumns(sheet, 1, anchor.From.Column + 1) * columnScale * zoomFactor;
        var y = SumDrawingRows(sheet, 1, anchor.From.Row + 1) * zoomFactor;
        var right = SumDrawingColumns(sheet, 1, anchor.To.Column + (wholeCells ? 2u : 1u)) * columnScale * zoomFactor;
        var bottom = SumDrawingRows(sheet, 1, anchor.To.Row + (wholeCells ? 2u : 1u)) * zoomFactor;
        if (!wholeCells)
        {
            x += EmusToPixels(anchor.From.ColumnOffsetEmu) * zoomFactor;
            y += EmusToPixels(anchor.From.RowOffsetEmu) * zoomFactor;
            right += EmusToPixels(anchor.To.ColumnOffsetEmu) * zoomFactor;
            bottom += EmusToPixels(anchor.To.RowOffsetEmu) * zoomFactor;
        }
        var width = Math.Max(minimumWidth, right - x);
        var height = Math.Max(minimumHeight, bottom - y);
        var result = new List<((double Left, double Top, double Width, double Height), DrawingPaneClip?)>();
        foreach (var h in horizontal)
        foreach (var v in vertical)
        {
            var left = h.Start + x - h.SheetStart;
            var top = v.Start + y - v.SheetStart;
            if (left + width <= h.Start || top + height <= v.Start ||
                left >= h.Start + h.Size || top >= v.Start + v.Size)
                continue;
            result.Add(((settings.RowHeaderWidth + left, settings.ColumnHeaderHeight + top, width, height),
                hasPanes ? new DrawingPaneClip(h.Start / zoomFactor, v.Start / zoomFactor, h.Size / zoomFactor, v.Size / zoomFactor) : null));
        }
        return result;
    }

    private static bool TryProjectDrawingAxis<T>(
        IReadOnlyList<T> metrics, Func<T, uint> index, Func<T, double> size,
        Func<uint, uint, double> distance, uint target, double origin,
        out double position, out double extent)
    {
        position = extent = 0;
        if (metrics.Count == 0)
            return false;

        var cursor = origin;
        foreach (var metric in metrics)
        {
            var current = index(metric);
            if (current == target)
            {
                position = cursor;
                extent = size(metric);
                return true;
            }
            if (current > target)
            {
                position = cursor - distance(target, current);
                extent = distance(target, target + 1);
                return true;
            }
            cursor += size(metric);
        }

        var last = index(metrics[^1]);
        position = cursor + distance(last + 1, target);
        extent = distance(target, target + 1);
        return true;
    }

    private static double SumDrawingRows(Sheet sheet, uint start, uint end)
    {
        var defaultHeight = Math.Max(MinimumDisplayedRowHeight, sheet.DefaultRowHeight);
        var total = (end - start) * defaultHeight;
        foreach (var (row, height) in sheet.RowHeights)
            if (row >= start && row < end)
                total += Math.Max(MinimumDisplayedRowHeight, height) - defaultHeight;

        var hidden = new HashSet<uint>(sheet.HiddenRows);
        hidden.UnionWith(sheet.FilterHiddenRows);
        hidden.UnionWith(sheet.GroupHiddenRows);
        foreach (var row in hidden)
            if (row >= start && row < end)
                total -= Math.Max(MinimumDisplayedRowHeight, sheet.RowHeights.GetValueOrDefault(row, sheet.DefaultRowHeight));
        return total;
    }

    private static void ClipDrawingToWorksheet(
        Control visual, ViewportModel viewport, bool showHeadings, double zoomFactor,
        (double Left, double Top, double Width, double Height) bounds)
    {
        var clipLeft = Math.Max(0, (showHeadings ? GetRowHeaderWidth(viewport, zoomFactor) : 0) - bounds.Left);
        var clipTop = Math.Max(0, (showHeadings ? GetColumnHeaderHeight(viewport, zoomFactor) : 0) - bounds.Top);
        if (clipLeft > 0 || clipTop > 0)
            visual.Clip = new RectangleGeometry(new Rect(clipLeft, clipTop,
                Math.Max(0, bounds.Width - clipLeft), Math.Max(0, bounds.Height - clipTop)));
    }

    private static double SumDrawingColumns(Sheet sheet, uint start, uint end)
    {
        static double Width(double characters) =>
            Math.Max(MinimumDisplayedColumnWidth, ExcelColumnWidthConverter.ColumnWidthToPixels(characters));

        var defaultWidth = Width(sheet.DefaultColumnWidth);
        double total = (end - start) * defaultWidth;
        foreach (var (column, width) in sheet.ColumnWidths)
            if (column >= start && column < end)
                total += Width(width) - defaultWidth;
        var hidden = new HashSet<uint>(sheet.HiddenCols);
        hidden.UnionWith(sheet.GroupHiddenCols);
        foreach (var column in hidden)
            if (column >= start && column < end)
                total -= Width(sheet.ColumnWidths.GetValueOrDefault(column, sheet.DefaultColumnWidth));
        return total;
    }

}
