using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Insert Cells and Delete Cells inside a table act on the table, as in Excel: deleting cells in the
/// data body with shift up deletes those table rows, deleting with shift left deletes those table
/// columns, inserting across the table's full width with shift down inserts table rows, and inserting
/// down the table's full height with shift right inserts table columns. Other shifts through a table
/// stay with <see cref="InsertCellsCommand"/> and <see cref="DeleteCellsCommand"/>, which refuse them.
/// </summary>
public static class StructuredTableCellShiftPlanner
{
    public enum Shift
    {
        InsertDown,
        InsertRight,
        DeleteUp,
        DeleteLeft,
    }

    public static IWorkbookCommand? TryPlan(Sheet sheet, GridRange range, Shift shift)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        foreach (var table in sheet.StructuredTables)
        {
            var tableRange = table.Range;
            if (!tableRange.Overlaps(range))
                continue;

            var withinColumns = range.Start.Col >= tableRange.Start.Col && range.End.Col <= tableRange.End.Col;
            var withinRows = range.Start.Row >= tableRange.Start.Row && range.End.Row <= tableRange.End.Row;
            var (firstData, lastData) = StructuredTableEditEffects.GetDataBodyRowBounds(table);
            var withinBody = range.Start.Row >= firstData && range.End.Row <= lastData && firstData <= tableRange.End.Row;
            var columnIndex = (int)(range.Start.Col - tableRange.Start.Col);
            var dataRowIndex = (int)(range.Start.Row - firstData);

            return shift switch
            {
                Shift.DeleteUp when withinColumns && withinBody =>
                    new DeleteTableRowsCommand(sheet.Id, table.Id, dataRowIndex, range.RowCount),
                Shift.DeleteLeft when withinColumns && withinRows && range.ColCount < tableRange.ColCount =>
                    new DeleteTableColumnsCommand(sheet.Id, table.Id, columnIndex, range.ColCount),
                Shift.InsertDown when range.Start.Col == tableRange.Start.Col && range.End.Col == tableRange.End.Col && withinBody =>
                    new InsertTableRowsCommand(sheet.Id, table.Id, dataRowIndex, range.RowCount),
                Shift.InsertRight when range.Start.Row == tableRange.Start.Row && range.End.Row == tableRange.End.Row &&
                                       range.Start.Col > tableRange.Start.Col && withinColumns =>
                    new InsertTableColumnsCommand(sheet.Id, table.Id, columnIndex, range.ColCount),
                _ => null,
            };
        }

        return null;
    }
}
