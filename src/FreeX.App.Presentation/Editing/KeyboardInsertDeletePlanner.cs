using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Editing;

public enum KeyboardInsertDeletePlan
{
    Rows,
    Columns,
    CellShiftDialog
}

public enum KeyboardInsertDeleteDialogChoice
{
    ShiftRight,
    ShiftDown,
    ShiftLeft,
    ShiftUp,
    EntireRow,
    EntireColumn
}

public static class KeyboardInsertDeletePlanner
{
    public static KeyboardInsertDeletePlan PlanInsert(GridRange range) => Plan(range);

    public static KeyboardInsertDeletePlan PlanDelete(GridRange range) => Plan(range);

    /// <summary>
    /// Insert Cut Cells moves the cells without asking when the direction is plain, as Excel does:
    /// cut cells inserted in the same columns push the destination down, in the same rows push it
    /// right. Anything else asks which way to shift (null).
    /// </summary>
    public static KeyboardInsertDeleteDialogChoice? PlanInsertCutCells(GridRange source, GridRange destination)
    {
        if (source.Start.Sheet != destination.Start.Sheet)
            return null;
        if (source.Start.Col == destination.Start.Col && source.ColCount == destination.ColCount)
            return KeyboardInsertDeleteDialogChoice.ShiftDown;
        if (source.Start.Row == destination.Start.Row && source.RowCount == destination.RowCount)
            return KeyboardInsertDeleteDialogChoice.ShiftRight;
        return null;
    }

    public static bool TryParseInsertDialogChoice(string input, out KeyboardInsertDeleteDialogChoice choice) =>
        TryParseDialogChoice(input, insert: true, out choice);

    public static bool TryParseDeleteDialogChoice(string input, out KeyboardInsertDeleteDialogChoice choice) =>
        TryParseDialogChoice(input, insert: false, out choice);

    private static KeyboardInsertDeletePlan Plan(GridRange range)
    {
        if (SelectionRangeService.IsWholeRowSelection(range))
            return KeyboardInsertDeletePlan.Rows;

        if (SelectionRangeService.IsWholeColumnSelection(range))
            return KeyboardInsertDeletePlan.Columns;

        return KeyboardInsertDeletePlan.CellShiftDialog;
    }

    private static bool TryParseDialogChoice(
        string input,
        bool insert,
        out KeyboardInsertDeleteDialogChoice choice)
    {
        switch (input.Trim().ToLowerInvariant())
        {
            case "right" or "r" or "shift right" or "shift cells right" when insert:
                choice = KeyboardInsertDeleteDialogChoice.ShiftRight;
                return true;
            case "down" or "d" or "shift down" or "shift cells down" when insert:
                choice = KeyboardInsertDeleteDialogChoice.ShiftDown;
                return true;
            case "left" or "l" or "shift left" or "shift cells left" when !insert:
                choice = KeyboardInsertDeleteDialogChoice.ShiftLeft;
                return true;
            case "up" or "u" or "shift up" or "shift cells up" when !insert:
                choice = KeyboardInsertDeleteDialogChoice.ShiftUp;
                return true;
            case "r" or "row" or "rows" or "entire row" or "entire rows" when !insert:
                choice = KeyboardInsertDeleteDialogChoice.EntireRow;
                return true;
            case "row" or "rows" or "entire row" or "entire rows":
                choice = KeyboardInsertDeleteDialogChoice.EntireRow;
                return true;
            case "c" or "column" or "columns" or "col" or "cols" or "entire column" or "entire columns":
                choice = KeyboardInsertDeleteDialogChoice.EntireColumn;
                return true;
            default:
                choice = default;
                return false;
        }
    }
}
