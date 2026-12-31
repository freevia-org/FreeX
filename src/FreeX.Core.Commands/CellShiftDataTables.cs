using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// What-If Data Tables under an Insert Cells or Delete Cells that shifts one band of cells. Excel
/// moves a table that lies wholly in the shifted band with it, removes one whose cells are all
/// deleted, and refuses an edit that would take only part of a table ("Can't change part of a data
/// table").
/// </summary>
internal static class CellShiftDataTables
{
    /// <param name="deleted">The cells a Delete Cells removes; null for Insert Cells.</param>
    public static CommandOutcome? RejectIfSplits(Sheet sheet, CellShiftRegion region, GridRange? deleted)
    {
        if (!sheet.HasDataTableRanges)
            return null;

        foreach (var table in sheet.DataTableRegistrations)
        {
            var range = table.TableRange;
            var whollyShifted = region.Contains(range.Start) && region.Contains(range.End);
            if (Overlaps(region, range) && !whollyShifted)
                return CommandGuards.RejectChangesPartOfDataTable();
            if (deleted is { } cells && cells.Overlaps(range) && !cells.Contains(range))
                return CommandGuards.RejectChangesPartOfDataTable();
        }

        return null;
    }

    /// <summary>Moves the tables (and their input cells) in <paramref name="region"/> by the shift,
    /// and drops a table that was deleted or whose input cell was.</summary>
    public static void Shift(Sheet sheet, CellShiftRegion region, int rows, int columns, GridRange? deleted)
    {
        if (!sheet.HasDataTableRanges)
            return;

        CellAddress? Move(CellAddress address)
        {
            if (deleted is { } cells && cells.Contains(address))
                return null;
            return region.Contains(address)
                ? new CellAddress(address.Sheet, (uint)(address.Row + rows), (uint)(address.Col + columns))
                : address;
        }

        var shifted = new List<DataTableRegistration>();
        foreach (var table in sheet.DataTableRegistrations)
        {
            if (Move(table.TableRange.Start) is not { } start ||
                Move(table.TableRange.End) is not { } end ||
                Move(table.FormulaCell) is not { } formulaCell ||
                Move(table.InputCell) is not { } inputCell)
            {
                continue;
            }

            CellAddress? secondInput = null;
            if (table.SecondInputCell is { } second && (secondInput = Move(second)) is null)
                continue;

            shifted.Add(table with
            {
                TableRange = new GridRange(start, end),
                FormulaCell = formulaCell,
                InputCell = inputCell,
                SecondInputCell = secondInput,
            });
        }

        sheet.ReplaceDataTableRanges(shifted);
    }

    private static bool Overlaps(CellShiftRegion region, GridRange range) =>
        range.Start.Row <= region.EndRow && range.End.Row >= region.StartRow &&
        range.Start.Col <= region.EndCol && range.End.Col >= region.StartCol;
}
