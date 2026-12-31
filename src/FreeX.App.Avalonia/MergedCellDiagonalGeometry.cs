using System;
using System.Collections.Generic;
using Avalonia;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

internal static class MergedCellDiagonalGeometry
{
    // Express the full logical merge in the coordinates of the visible fragment.
    // Hidden dimensions contribute no space, including when the anchor is hidden.
    internal static Rect GetBounds(
        Sheet sheet, GridRange merge, uint fragmentRow, uint fragmentColumn,
        double minimumRowHeight, double minimumColumnWidth, double zoom, bool showFormulas)
    {
        double RowSize(double height) => Math.Max(minimumRowHeight, height) * zoom;
        double ColumnSize(double width) => Math.Max(minimumColumnWidth,
            Math.Max(1, ExcelColumnWidthConverter.ColumnWidthToPixels(width)) * (showFormulas ? 2 : 1)) * zoom;

        var rowHidden = new HashSet<uint>(sheet.HiddenRows);
        rowHidden.UnionWith(sheet.FilterHiddenRows);
        rowHidden.UnionWith(sheet.GroupHiddenRows);
        var columnHidden = new HashSet<uint>(sheet.HiddenCols);
        columnHidden.UnionWith(sheet.GroupHiddenCols);

        static double Sum(uint first, uint endExclusive, double defaultSize,
            Dictionary<uint, double> sizes, HashSet<uint> hidden, Func<double, double> displaySize)
        {
            if (endExclusive <= first)
                return 0;
            var baseline = displaySize(defaultSize);
            var total = (endExclusive - first) * baseline;
            foreach (var (index, size) in sizes)
                if (index >= first && index < endExclusive && !hidden.Contains(index))
                    total += displaySize(size) - baseline;
            foreach (var index in hidden)
                if (index >= first && index < endExclusive)
                    total -= baseline;
            return total;
        }

        double Rows(uint first, uint end) =>
            Sum(first, end, sheet.DefaultRowHeight, sheet.RowHeights, rowHidden, RowSize);
        double Columns(uint first, uint end) =>
            Sum(first, end, sheet.DefaultColumnWidth, sheet.ColumnWidths, columnHidden, ColumnSize);

        return new Rect(
            -Columns(merge.Start.Col, fragmentColumn),
            -Rows(merge.Start.Row, fragmentRow),
            Columns(merge.Start.Col, merge.End.Col + 1),
            Rows(merge.Start.Row, merge.End.Row + 1));
    }
}
