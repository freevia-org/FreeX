using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public sealed partial class WorkbookSession
{
    private AutofillOptionsState? _lastAutofill;
    private long _lastAutofillUndoVersion = -1;
    private SheetId[] _lastAutofillSheetIds = [];

    /// <summary>
    /// The fill the Auto Fill Options button belongs to, or null once anything else has been done
    /// (the fill is no longer the newest undo entry).
    /// </summary>
    public AutofillOptionsState? AutofillOptions =>
        _lastAutofill is { } state && _lastAutofillUndoVersion == UndoStackVersion &&
        state.Source.Start.Sheet == ActiveSheet.Id &&
        _lastAutofillSheetIds.SequenceEqual(CurrentGroupedEditSheetIds()) ? state : null;

    /// <summary>
    /// Remembers a fill-handle drag that a host just ran itself. Dragging back inside the source only
    /// clears cells, so it offers no options, as in Excel.
    /// </summary>
    public void NoteAutofill(GridRange source, GridRange fill, bool ctrlHeld)
    {
        if (source.Contains(fill))
        {
            _lastAutofill = null;
            return;
        }

        _lastAutofill = new AutofillOptionsState(source, fill, ctrlHeld, AutofillMode.Default);
        _lastAutofillUndoVersion = UndoStackVersion;
        _lastAutofillSheetIds = CurrentGroupedEditSheetIds().ToArray();
    }

    /// <summary>Undoes the last fill and redoes the same drag as the chosen Auto Fill Option.</summary>
    public WorkbookCellEditResult ApplyAutofillOption(AutofillMode mode)
    {
        if (AutofillOptions is not { } state)
            return SuccessfulNoOpEditResult();

        // Check protection before undoing the original fill. A protected destination can also
        // prevent the original command from being redone.
        foreach (var sheetId in _lastAutofillSheetIds)
        {
            var sheet = Workbook.GetSheet(sheetId);
            if (sheet is null)
                return new WorkbookCellEditResult(false, "The worksheet was not found.", [], RecalcReport: null);
            if (sheet.IsProtected && RemapRangeToSheet(state.Fill, sheetId).AllCells()
                    .Any(address => !CommandGuards.CanEditCell(Workbook, sheet, address)))
                return new WorkbookCellEditResult(false, CommandGuards.RejectSheetProtected().ErrorMessage, [], RecalcReport: null);
        }

        var undo = UndoLastEdit();
        if (!undo.Success)
            return undo;

        var commands = _lastAutofillSheetIds.Select(sheetId => (IWorkbookCommand)new AutofillCommand(
                sheetId,
                RemapRangeToSheet(state.Source, sheetId),
                RemapRangeToSheet(state.Fill, sheetId))
            { Mode = mode }).ToArray();
        var command = ToCommand("Autofill", commands);
        var result = _cellEditService.ExecuteEditCommand(Workbook, command);
        if (!result.Success)
        {
            // The replacement failed after the original fill was undone. Restore it when possible.
            var restored = RedoLastEdit();
            if (restored.Success)
                _lastAutofillUndoVersion = UndoStackVersion;
            else
            {
                _lastAutofill = null;
                return result with { ErrorMessage = $"{result.ErrorMessage} The original fill could not be restored. {restored.ErrorMessage}" };
            }
            return result;
        }

        if (result.IsNoOp)
        {
            // There is no replacement undo entry to associate with the options button.
            _lastAutofill = null;
            return result;
        }

        ApplySuccessfulRangeEditResult(
            result,
            FreeX.App.Presentation.GridInteraction.GridAutofillPlanner.CalculateCompletedSelectionRange(state.Source, state.Fill));
        _lastAutofill = state with { Mode = mode, CtrlHeld = false };
        _lastAutofillUndoVersion = UndoStackVersion;
        RefitRowsAfterCellChanges(result.AffectedCells);
        return result;
    }
}
