using FreeX.Core.Model;

namespace FreeX.App.Presentation.Dialogs;

public static class GoalSeekPickerReference
{
    // Goal Seek accepts a single cell on the dialog's original worksheet. Keep a
    // multi-cell selection intact so the input parser can report it as invalid.
    public static string? Format(GridRange selection, SheetId sourceSheet) =>
        selection.Start.Sheet != sourceSheet
            ? null
            : selection.CellCount == 1 ? selection.Start.ToA1() : selection.ToString();
}
