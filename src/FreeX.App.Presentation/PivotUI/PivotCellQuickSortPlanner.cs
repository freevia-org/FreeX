using FreeX.Core.Model;

namespace FreeX.App.Presentation.PivotUI;

/// <summary>
/// Data &gt; Sort A to Z / Z to A with the active cell inside a pivot report. Excel sorts the pivot,
/// not the cells: on a row or column label it sorts that field's items by label, and on a value it
/// sorts the items of that row's field by the value field of that column. Sorting the cells as plain
/// rows would move header and total rows into the body and break the report.
/// </summary>
public static class PivotCellQuickSortPlanner
{
    /// <summary>The pivot whose rendered report contains <paramref name="cell"/>, if any.</summary>
    public static PivotTableModel? FindRenderedPivot(Sheet sheet, CellAddress cell)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        return sheet.PivotTables.FirstOrDefault(pivot =>
            pivot.LastRenderedRange is { } rendered && rendered.Contains(cell));
    }

    /// <summary>
    /// The pivot's sorts after sorting at <paramref name="cell"/>, or null when the cell is not a label
    /// or value Excel can sort from (a caption, a filter or an empty report).
    /// </summary>
    public static IReadOnlyList<PivotSortModel>? Plan(
        Workbook workbook,
        Sheet sheet,
        PivotTableModel pivotTable,
        CellAddress cell,
        PivotSortDirection direction)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(pivotTable);

        if (pivotTable.LastRenderedRange is not { } rendered || PivotHeaderLayout.IsEmptyReport(pivotTable))
            return null;

        var bodyStart = PivotHeaderLayout.BodyStartRow(pivotTable);
        var firstItemRow = bodyStart + (uint)PivotHeaderLayout.HeaderRowCount(pivotTable);
        var startCol = rendered.Start.Col;
        var valueStartCol = startCol + (uint)PivotHeaderLayout.LabelColumnCount(pivotTable);
        if (cell.Row < bodyStart || cell.Row > rendered.End.Row)
            return null;

        PivotSortModel? sort = null;
        if (cell.Row >= firstItemRow - 1 && cell.Col < valueStartCol && pivotTable.RowFields.Count > 0)
        {
            // A row label, or the Row Labels caption above them.
            var level = cell.Row == firstItemRow - 1
                ? (int)(cell.Col - startCol)
                : RowLevel(workbook, sheet, pivotTable, cell.Row, startCol, valueStartCol, cell.Col);
            var field = pivotTable.RowFields[Math.Clamp(level, 0, pivotTable.RowFields.Count - 1)];
            sort = new PivotSortModel(PivotSortTarget.Label, direction, FieldIndex: field.SourceFieldIndex);
        }
        else if (cell.Row < firstItemRow && cell.Col >= valueStartCol && pivotTable.ColumnFields.Count > 0)
        {
            // A column item: one row per column field below the caption row.
            var level = (int)(cell.Row - bodyStart) - PivotHeaderLayout.FirstColumnItemRowOffset(pivotTable);
            if (level >= 0 && level < pivotTable.ColumnFields.Count)
            {
                sort = new PivotSortModel(
                    PivotSortTarget.Label,
                    direction,
                    FieldIndex: pivotTable.ColumnFields[level].SourceFieldIndex);
            }
        }
        else if (cell.Row >= firstItemRow && cell.Col >= valueStartCol && pivotTable.DataFields.Count > 0)
        {
            var axis = pivotTable.RowFields.Count > 0
                ? pivotTable.RowFields[Math.Clamp(
                    RowLevel(workbook, sheet, pivotTable, cell.Row, startCol, valueStartCol, valueStartCol),
                    0,
                    pivotTable.RowFields.Count - 1)]
                : pivotTable.ColumnFields.FirstOrDefault();
            if (axis is not null)
            {
                sort = new PivotSortModel(
                    PivotSortTarget.Value,
                    direction,
                    DataFieldIndex: DataFieldIndexAt(pivotTable, cell.Col - valueStartCol),
                    FieldIndex: axis.SourceFieldIndex);
            }
        }

        return sort is null ? null : PivotSortPlanner.ReplaceFieldSort(pivotTable.Sorts, sort);
    }

    // The row field a body row belongs to: from the label's indent in compact form, otherwise from
    // the rightmost label column (at or left of the cell) that has text.
    private static int RowLevel(
        Workbook workbook,
        Sheet sheet,
        PivotTableModel pivotTable,
        uint row,
        uint startCol,
        uint valueStartCol,
        uint cellCol)
    {
        if (pivotTable.RowFields.Count <= 1)
            return 0;

        if (pivotTable.ReportLayout == PivotReportLayout.Compact)
        {
            var indent = sheet.GetCell(row, startCol) is { } labelCell
                ? workbook.GetStyle(labelCell.StyleId).IndentLevel
                : 0;
            return indent / Math.Max(1, pivotTable.CompactRowLabelIndent);
        }

        var lastLabelCol = Math.Min(cellCol, valueStartCol - 1);
        for (var col = lastLabelCol; col >= startCol; col--)
        {
            if (sheet.GetCell(row, col)?.Value is { } value and not BlankValue &&
                value is not TextValue { Value: "" })
            {
                return (int)(col - startCol);
            }

            if (col == 0)
                break;
        }

        return 0;
    }

    private static int DataFieldIndexAt(PivotTableModel pivotTable, uint offset)
    {
        var count = pivotTable.DataFields.Count;
        if (count <= 1)
            return 0;

        // Values side by side under each column item, or one column per value with no column fields.
        return (int)(offset % (uint)count);
    }
}
