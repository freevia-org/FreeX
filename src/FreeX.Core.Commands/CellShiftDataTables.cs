using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// What-If Data Tables under an Insert Cells or Delete Cells that shifts one band of cells. Excel
/// moves a table that lies wholly in the shifted band with it, removes one whose cells are all
/// deleted, and refuses an edit that would take only part of a table ("Can't change part of a data
/// table"). A table whose input cell is deleted stays, as <c>=TABLE(,#REF!)</c> with #REF! in every
/// result cell.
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
    /// drops a table that was deleted, and marks an input cell that was.</summary>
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
                Move(table.TableRange.End) is not { } end)
            {
                continue;
            }

            // The formula cell is the table's corner (or a header cell beside the body), so it goes
            // only with the table; an input cell can go on its own.
            var formulaCell = Move(table.FormulaCell) ?? table.FormulaCell;
            var inputCell = table.InputCellDeleted ? null : Move(table.InputCell);
            var secondInput = table.SecondInputCell is { } second && !table.SecondInputCellDeleted ? Move(second) : null;
            shifted.Add(table with
            {
                TableRange = new GridRange(start, end),
                FormulaCell = formulaCell,
                InputCell = inputCell ?? table.InputCell,
                InputCellDeleted = table.InputCellDeleted || inputCell is null,
                SecondInputCell = table.SecondInputCell is null ? null : secondInput ?? table.SecondInputCell,
                SecondInputCellDeleted = table.SecondInputCell is not null && (table.SecondInputCellDeleted || secondInput is null),
            });
        }

        sheet.ReplaceDataTableRanges(shifted);
    }

    /// <summary>
    /// Puts #REF! in each result cell of a table whose input cell was deleted, as Excel shows them
    /// (the results held before are not what the table now gives). Returns the cells it replaced, as
    /// they were, for undo; null when it changed none.
    /// </summary>
    public static List<(CellAddress Address, Cell? OldCell)>? ShowDeletedInputs(Sheet sheet)
    {
        if (!sheet.HasDataTableRanges)
            return null;

        List<(CellAddress Address, Cell? OldCell)>? replaced = null;
        foreach (var table in sheet.DataTableRegistrations)
        {
            if (!table.HasDeletedInput)
                continue;

            foreach (var address in table.BodyRange.AllCells())
            {
                var cell = sheet.GetCell(address);
                if (cell is { FormulaText: null, Value: ErrorValue { Code: "#REF!" } })
                    continue;

                (replaced ??= []).Add((address, cell?.Clone()));
                // A plain #REF!, keeping the cell's style.
                sheet.SetCell(address, new Cell { Value = ErrorValue.Ref, StyleId = cell?.StyleId ?? StyleId.Default });
            }
        }

        return replaced;
    }

    /// <summary>Undoes <see cref="ShowDeletedInputs"/>.</summary>
    public static void Restore(Sheet sheet, List<(CellAddress Address, Cell? OldCell)>? replaced)
    {
        if (replaced is null)
            return;

        for (var index = replaced.Count - 1; index >= 0; index--)
        {
            var (address, oldCell) = replaced[index];
            if (oldCell is null)
                sheet.ClearCell(address);
            else
                sheet.SetCell(address, oldCell);
        }
    }

    private static bool Overlaps(CellShiftRegion region, GridRange range) =>
        range.Start.Row <= region.EndRow && range.End.Row >= region.StartRow &&
        range.Start.Col <= region.EndCol && range.End.Col >= region.StartCol;
}
