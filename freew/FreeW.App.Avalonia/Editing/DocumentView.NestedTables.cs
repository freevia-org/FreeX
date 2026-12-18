using Avalonia;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private static IReadOnlyList<(int Offset, Table Table)> OrderedCellTables(TableCell cell) =>
        Enumerable.Range(0, cell.NestedTables.Count)
            .Select(index => (Offset: index < cell.NestedTableParagraphOffsets.Count
                ? Math.Clamp(cell.NestedTableParagraphOffsets[index], 0, cell.Paragraphs.Count)
                : 0, Table: cell.NestedTables[index], Index: index))
            .OrderBy(item => item.Offset)
            .ThenBy(item => item.Index)
            .Select(item => (item.Offset, item.Table))
            .ToArray();

    private double NestedTablesHeight(TableCell cell, int blockIndex, double width) =>
        OrderedCellTables(cell).Sum(item => LayoutNestedTable(item.Table, blockIndex, 0, 0, width, false, 0));

    private double LayoutNestedTable(Table table, int blockIndex, double left, double top, double width, bool paint, int depth)
    {
        // Bound recursion even for malformed or cyclic in-memory documents.
        if (depth >= 32)
            return 0;

        var columns = Math.Max(1, table.ColumnCount);
        var widths = ComputeColumnWidths(table, columns, width);
        var offsets = new double[columns + 1];
        for (var index = 0; index < columns; index++)
            offsets[index + 1] = offsets[index] + widths[index];

        var y = top;
        for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            var row = table.Rows[rowIndex];
            var cells = new List<(TableCell Cell, double X, double Width, double LeftPad, double TopPad, double InnerWidth)>();
            var rowHeight = Build("Ag", RunFormatting.Default).Height;
            foreach (var projected in TableGridProjection.ProjectRow(row))
            {
                if (projected.StartColumn >= columns || projected.Cell.VerticalMerge == VerticalMergeState.Continue)
                    continue;
                var span = TableGridProjection.SpanWithinWidth(projected, columns);
                var cellWidth = offsets[projected.StartColumn + span] - offsets[projected.StartColumn];
                var margins = projected.Cell.Margins ?? table.DefaultCellMargins ?? TableCellMargins.Default;
                var innerWidth = Math.Max(10, cellWidth - (margins.LeftPt + margins.RightPt) * PxPerPoint);
                var height = LayoutNestedCell(projected.Cell, blockIndex, 0, 0, innerWidth, false, depth)
                    + (margins.TopPt + margins.BottomPt) * PxPerPoint;
                rowHeight = Math.Max(rowHeight, height);
                cells.Add((projected.Cell, left + offsets[projected.StartColumn], cellWidth,
                    margins.LeftPt * PxPerPoint, margins.TopPt * PxPerPoint, innerWidth));
            }
            rowHeight = ApplyAuthoredTableRowHeight(row, rowHeight);
            if (paint)
            {
                foreach (var cell in cells)
                {
                    var border = TableCellBorderVisualPlanner.Build(cell.Cell.Borders, PxPerPoint);
                    _rects.Add((new Rect(cell.X, y, cell.Width, rowHeight), null,
                        table.Formatting.Borders || _showTableGridlines, border.HasVisibleEdges ? border : null));
                    LayoutNestedCell(cell.Cell, blockIndex, cell.X + cell.LeftPad, y + cell.TopPad,
                        cell.InnerWidth, true, depth);
                }
            }
            y += rowHeight;
        }
        return y - top;
    }

    private double LayoutNestedCell(TableCell cell, int blockIndex, double left, double top, double width, bool paint, int depth)
    {
        var tables = OrderedCellTables(cell);
        var nestedIndex = 0;
        var y = top;
        for (var paragraphIndex = 0; paragraphIndex <= cell.Paragraphs.Count; paragraphIndex++)
        {
            while (nestedIndex < tables.Count && tables[nestedIndex].Offset <= paragraphIndex)
                y += LayoutNestedTable(tables[nestedIndex++].Table, blockIndex, left, y, width, paint, depth + 1);
            if (paragraphIndex == cell.Paragraphs.Count)
                break;

            var paragraph = cell.Paragraphs[paragraphIndex];
            var fmt = paragraph.Runs.Count > 0 ? ResolveRunFmt(paragraph.Runs[0], paragraph) : RunFormatting.Default;
            var spacing = ResolveParagraphFmt(paragraph);
            if (spacing.SpaceBeforeIsSet)
                y += Math.Max(0, spacing.SpaceBeforePt) * PxPerPoint;
            foreach (var line in WrapCellLines(blockIndex, paragraph, fmt, width))
            {
                var x = left;
                foreach (var item in line.Items)
                {
                    if (paint && !item.Hidden && item.EmbeddedObject is null && !item.IsHardBreak)
                        _markers.Add((x, y, item.Ch.ToString(), fmt));
                    x += item.Width;
                }
                y += line.Height;
            }
            if (spacing.SpaceAfterIsSet)
                y += Math.Max(0, spacing.SpaceAfterPt) * PxPerPoint;
        }
        return y - top;
    }
}
