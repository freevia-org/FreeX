using System.Collections.Generic;
using System.Linq;
using System.Windows;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public partial class MainWindow
{
    private void ShowCommandError(CommandOutcome outcome, string title)
    {
        if (outcome.Success) return;

        _messageService.ShowWarning(
            LocalizeCommandErrorMessage(outcome.ErrorMessage),
            UiText.Get("MainWindowMessage_CommandErrorTitle"));
    }

    internal static string LocalizeCommandErrorMessage(string? message)
    {
        var normalizedMessage = CommandFailureMessages.NormalizeForPresentation(message);
        return normalizedMessage switch
        {
            null => UiText.Get("MainWindowMessage_CommandCouldNotBeCompleted"),
            "Picture was not found." => UiText.Get("MainWindowMessage_PictureWasNotFound"),
            "Sheet not found." => UiText.Get("MainWindowMessage_SheetNotFound"),
            _ => normalizedMessage
        };
    }

    internal bool TryExecuteCommand(IWorkbookCommand command, string title, out CommandOutcome outcome)
    {
        SynchronizeWorkbookSessionSelection();
        var result = _session.ExecuteCommandPreservingSelection(command);
        outcome = ToCommandOutcome(result);
        RecordDiagnosticEvent("command_invoked", new Dictionary<string, string?>
        {
            ["command"] = title,
            ["status"] = outcome.Success ? "succeeded" : "failed"
        });
        if (outcome.Success)
        {
            if (outcome.IsNoOp)
                return true;

            ApplySuccessfulWorkbookSessionCommand();
            return true;
        }

        ShowCommandError(outcome, title);
        return false;
    }

    private bool TryExecuteCommand(IWorkbookCommand command, string title) =>
        TryExecuteCommand(command, title, out _);

    private bool TryExecuteRepeatableCommand(
        Func<IWorkbookCommand> commandFactory,
        string title,
        out CommandOutcome outcome)
    {
        SynchronizeWorkbookSessionSelection();
        var result = _session.ExecuteRepeatableCommandPreservingSelection(commandFactory);
        outcome = ToCommandOutcome(result);
        RecordDiagnosticEvent("command_invoked", new Dictionary<string, string?>
        {
            ["command"] = title,
            ["status"] = outcome.Success ? "succeeded" : "failed"
        });
        if (outcome.Success)
        {
            if (outcome.IsNoOp)
                return true;

            _repeatPostAction = null;
            ApplySuccessfulWorkbookSessionCommand();
            return true;
        }

        ShowCommandError(outcome, title);
        return false;
    }

    private CommandOutcome ExecuteDialogCommandPreservingSelection(IWorkbookCommand command)
    {
        SynchronizeWorkbookSessionSelection();
        var result = _session.ExecuteCommandPreservingSelection(command);
        if (result.Success && !result.IsNoOp)
        {
            ApplySuccessfulWorkbookSessionCommand();
            ApplyWorkbookSessionDocumentStateToRenderer();
        }
        return ToCommandOutcome(result);
    }

    private CommandOutcome ExecuteCustomViewDialogCommand(IWorkbookCommand command)
    {
        SynchronizeWorkbookSessionSelection();
        var result = _session.ExecuteCustomViewCommand(command);
        if (result.Success && !result.IsNoOp)
        {
            ApplySuccessfulWorkbookSessionCommand();
            ApplyWorkbookSessionDocumentStateToRenderer();
        }
        return ToCommandOutcome(result);
    }

    private void ApplySuccessfulWorkbookSessionCommand()
    {
        InvalidateNavigationCaches();
        ApplyWorkbookSessionSelectionToRenderer();
        // Commands can mutate view mode/zoom through generic or screenshot-tour paths. Resync
        // this window's view-state cache from the authoritative workbook after every real edit.
        SyncWindowViewState([_currentSheetId]);
        NotifyOtherWindowsOfWorkbookChange();
    }

    private void ApplyWorkbookSessionDocumentStateToRenderer()
    {
        UpdateTitleBar();
        _windowRegistry?.NotifyDocumentStateChanged(this);
    }

    private bool TryExecuteWorksheetStructure(
        Func<WorkbookWorksheetStructureResult> execute,
        out WorkbookWorksheetStructureResult result)
    {
        // R160-formula-editing-F2: Insert/Delete Rows/Columns/Cells (every caller of this shared
        // choke point) shift every cell address below/right of the target, so a still-open Formula
        // Bar/inline edit must commit to its CURRENT (pre-shift) address before that shift runs --
        // otherwise the SynchronizeWorkbookSessionSelection() call just below re-pushes the same
        // _formulaEditCell the edit started with, the structural command's own success path
        // (WorkbookSession.ApplySuccessfulPreservedSelectionCommandResult) correctly clears
        // WorkbookSession.FormulaEditAddress afterward, but the LATER commit (CommitEdit, once the
        // user finishes the still-open edit) synchronizes selection state again and resurrects that
        // same stale, never-invalidated address, landing the edit on whatever now occupies it
        // instead of the cell it actually belonged to. TryCommitPendingSpellCheckEdit already is the
        // established "commit whatever is pending, unless a formula-reference point-mode entry is
        // active" gate (used the same way before Spell Check runs); reusing it here mirrors Excel,
        // which always finishes an in-progress edit before a ribbon structural command can run, so
        // the edit's value shifts along with everything else instead of being silently resurrected
        // onto the wrong cell afterwards.
        //
        // freex-formula-edit-refs-F1: TryCommitPendingSpellCheckEdit()'s return value used to be
        // discarded here. It returns false in exactly the two cases where nothing was committed: (1)
        // a formula-reference point-mode entry is active (leaving that edit deliberately open, same
        // as the inline-editor LostFocus skip in MainWindow.Editing.cs), or (2) CommitEdit() itself
        // failed (e.g. a data-validation rejection). Ignoring that meant the structural shift ran
        // regardless, and its own success path (ApplySuccessfulWorkbookSessionCommand ->
        // ApplyWorkbookSessionSelectionToRenderer -> SetFormulaBarSelectionText) then overwrote the
        // still-open Formula Bar text with the post-shift ActiveCell's content while _formulaEditCell
        // kept pointing at the stale pre-shift address -- silently discarding whatever the user had
        // typed and, once they finished the edit, committing blank/wrong content to a cell that was
        // never the one they were editing. Real Excel simply will not run a ribbon structural command
        // while a cell edit is in progress, so bailing out here (matching the existing "do nothing"
        // pattern every other early-exit in this method's callers already uses, e.g.
        // TryShowCellShiftDialog returning false) is the closest in-scope equivalent: the edit is left
        // completely untouched -- text, point-mode state, and _formulaEditCell all unchanged -- for
        // the user to finish or cancel themselves.
        if (!TryCommitPendingSpellCheckEdit())
        {
            result = null!;
            return false;
        }

        SynchronizeWorkbookSessionSelection();
        result = execute();
        return CompleteWorksheetSessionCommand(result.EditResult, result.CommandTitle);
    }

    private IReadOnlyList<SheetId> CurrentGroupedEditSheetIds()
    {
        var groupedVisibleSheets = _workbook.Sheets
            .Where(sheet => !sheet.IsHidden && _groupedSheetIds.Contains(sheet.Id))
            .Select(sheet => sheet.Id)
            .ToList();

        return groupedVisibleSheets.Count > 1 && groupedVisibleSheets.Contains(_currentSheetId)
            ? groupedVisibleSheets
            : [_currentSheetId];
    }

    internal bool TryExecuteEditCells(
        IReadOnlyList<(CellAddress Address, Cell NewCell)> edits,
        string title,
        out CommandOutcome outcome)
    {
        // A formula edit can remain open while the user switches to a referenced worksheet. In
        // that state the displayed sheet is the pointing surface, while the edit addresses still
        // belong to the original formula sheet; route the command by the addresses instead of
        // accidentally writing the formula into the visible target sheet.
        var editSheetId = edits.Count > 0 ? edits[0].Address.Sheet : _currentSheetId;
        var targetSheetIds = CurrentGroupedEditSheetIds();
        IWorkbookCommand command = editSheetId == _currentSheetId && targetSheetIds.Count > 1
            ? new GroupedEditCellsCommand(targetSheetIds, _currentSheetId, edits)
            : new EditCellsCommand(editSheetId, edits);
        var executed = TryExecuteCommand(command, title, out outcome);

        // R54-render-copy-cut-marquee-4-1: Excel cancels an active Copy/Cut marching-ants mode
        // as soon as an ordinary cell edit is committed -- a subsequent Paste must not silently
        // move/copy a source range that the user has since overwritten. TryExecuteCommand itself
        // is a generic low-level executor shared by many unrelated command kinds (charts, styles,
        // print settings, ...), so the cancellation is scoped here, at the specific "committing a
        // normal cell edit" call site, rather than in the generic executor.
        // R143-remediation (clip-2-regression): committing an unrelated cell edit carries no
        // clipboard intent, so this must only cancel a marquee/session THIS window owns -- see
        // ClearClipboardMarqueeIfOwnedByThisWindow.
        if (executed && !outcome.IsNoOp)
            ClearClipboardMarqueeIfOwnedByThisWindow();

        return executed;
    }

    private bool TryExecuteEditCells(
        IReadOnlyList<(CellAddress Address, Cell NewCell)> edits,
        string title) =>
        TryExecuteEditCells(edits, title, out _);

    private bool TryExecuteApplyStyle(GridRange range, StyleDiff diff, string title)
    {
        var command = SelectionStyleCommandPlanner.CreateApplyStyleCommand(
            CurrentGroupedEditSheetIds(),
            [range],
            diff,
            title);
        return TryExecuteCommand(command, title);
    }

    private bool TryExecuteRepeatableApplyStyle(StyleDiff diff, string title)
    {
        IWorkbookCommand CreateCommand()
        {
            var fallbackRange = new GridRange(
                new CellAddress(_currentSheetId, 1, 1),
                new CellAddress(_currentSheetId, 1, 1));
            var ranges = GetCurrentSelectionRanges(fallbackRange);
            var sheetIds = CurrentGroupedEditSheetIds();
            var apply = SelectionStyleCommandPlanner.CreateApplyStyleCommand(sheetIds, ranges, diff, title);
            var widen = SelectionStyleCommandPlanner.CreateNumberFormatColumnWidenCommands(_workbook, sheetIds, ranges, diff);
            return widen.Count == 0 ? apply : new CompositeWorkbookCommand(title, [apply, .. widen]);
        }

        return TryExecuteRepeatableCommand(CreateCommand, title, out _);
    }

    private IReadOnlyList<GridRange> GetCurrentSelectionRanges(GridRange? fallbackRange = null)
    {
        var ranges = SelectionStyleCommandPlanner.ResolveRanges(SheetGrid.SelectedRange, SheetGrid.SelectedRanges);
        if (ranges.Count > 0)
            return ranges;

        return fallbackRange is { } range ? [range] : [];
    }

    private bool TryExecuteRepeatableGroupedSheetCommand(
        string title,
        Func<SheetId, IWorkbookCommand> createCommand,
        out CommandOutcome outcome)
    {
        IWorkbookCommand CreateRepeatCommand()
        {
            var targetSheetIds = CurrentGroupedEditSheetIds();
            return targetSheetIds.Count > 1
                ? new CompositeWorkbookCommand(title, targetSheetIds.Select(createCommand).ToList())
                : createCommand(_currentSheetId);
        }

        return TryExecuteRepeatableCommand(CreateRepeatCommand, title, out outcome);
    }

    private bool TryExecuteRepeatableGroupedSheetCommand(
        string title,
        Func<SheetId, IWorkbookCommand> createCommand) =>
        TryExecuteRepeatableGroupedSheetCommand(title, createCommand, out _);

    private bool TryExecuteRepeatableCurrentSelectionRangesCommand(
        string title,
        GridRange fallbackRange,
        Func<SheetId, GridRange, IWorkbookCommand> createCommand,
        out CommandOutcome outcome)
    {
        IWorkbookCommand CreateRepeatCommand()
        {
            var ranges = GetCurrentSelectionRanges(fallbackRange);
            return SelectionStyleCommandPlanner.CreateRangeCommand(
                CurrentGroupedEditSheetIds(),
                ranges,
                createCommand,
                title);
        }

        return TryExecuteRepeatableCommand(CreateRepeatCommand, title, out outcome);
    }

    private bool TryExecuteRepeatableCurrentSelectionRangesCommand(
        string title,
        GridRange fallbackRange,
        Func<SheetId, GridRange, IWorkbookCommand> createCommand) =>
        TryExecuteRepeatableCurrentSelectionRangesCommand(title, fallbackRange, createCommand, out _);

    private bool TryExecuteRepeatableCurrentRangeCommand(
        string title,
        GridRange fallbackRange,
        Func<GridRange, IWorkbookCommand> createCommand,
        out CommandOutcome outcome)
    {
        IWorkbookCommand CreateRepeatCommand()
        {
            var range = SheetGrid.SelectedRange ?? fallbackRange;
            return createCommand(range);
        }

        return TryExecuteRepeatableCommand(CreateRepeatCommand, title, out outcome);
    }

    private bool TryExecuteRepeatableCurrentRangeCommand(
        string title,
        GridRange fallbackRange,
        Func<GridRange, IWorkbookCommand> createCommand) =>
        TryExecuteRepeatableCurrentRangeCommand(title, fallbackRange, createCommand, out _);

    private bool TryExecuteRepeatablePlannedRangeCommand(
        string title,
        GridRange initialRange,
        Func<GridRange, IWorkbookCommand> createCommand)
    {
        var isInitialExecution = true;
        return TryExecuteRepeatableCommand(
            () =>
            {
                var range = isInitialExecution
                    ? initialRange
                    : SheetGrid.SelectedRange ?? initialRange;
                isInitialExecution = false;
                return createCommand(range);
            },
            title,
            out _);
    }

    private bool TryExecuteRepeatableChartLayout(
        string caption,
        string missingMessage,
        Func<ChartModel, bool>? canApply,
        string? unsupportedMessage,
        Func<ChartModel, ChartLayoutOptions> optionsFactory) =>
        TryExecuteRepeatableChartLayout(
            caption,
            missingMessage,
            unsupportedMessage,
            (sheetId, sheet, selectedChartId) => ChartCommandWorkflowPlanner.PlanLayoutCommand(
                sheetId,
                sheet,
                selectedChartId,
                ChartWorkflowTargetPolicy.SelectedOrFirst,
                optionsFactory,
                canApply));

    private bool TryExecuteRepeatableChartQuickCommand(
        string caption,
        string missingMessage,
        string? unsupportedMessage,
        ChartQuickCommandDescriptor command) =>
        TryExecuteRepeatableChartLayout(
            caption,
            missingMessage,
            unsupportedMessage,
            (sheetId, sheet, selectedChartId) => PlanSelectedChartQuickCommand(
                sheetId, sheet, selectedChartId, command, SheetGrid.SelectedChartElement));

    internal static ChartLayoutCommandPlan PlanSelectedChartQuickCommand(
        SheetId sheetId, Sheet? sheet, Guid? selectedChartId,
        ChartQuickCommandDescriptor command, ChartElementRef? selectedElement)
    {
        var plan = ChartCommandWorkflowPlanner.PlanQuickCommand(
            sheetId, sheet, selectedChartId, ChartWorkflowTargetPolicy.SelectedOrFirst, command);
        if (plan.Chart is not { } chart || selectedChartId != chart.Id ||
            command.Command is not (ChartQuickCommand.SeriesWidth or ChartQuickCommand.SeriesDash or ChartQuickCommand.SeriesMarkerSize) ||
            selectedElement is not { Kind: ChartElementKind.Series or ChartElementKind.DataPoint, SeriesIndex: > 0 } element ||
            element.SeriesIndex >= ChartTypeSupport.GetDataSeriesCount(chart))
            return plan;

        return ChartCommandWorkflowPlanner.PlanQuickCommand(
            sheetId, sheet, selectedChartId, ChartWorkflowTargetPolicy.SelectedOrFirst, command, element.SeriesIndex);
    }

    private bool TryExecuteRepeatableChartLayout(
        string caption,
        string missingMessage,
        string? unsupportedMessage,
        Func<SheetId, Sheet?, Guid?, ChartLayoutCommandPlan> planFactory)
    {
        IWorkbookCommand CreateCommand()
        {
            var sheet = _workbook.GetSheet(_currentSheetId);
            var plan = planFactory(_currentSheetId, sheet, GetSelectedChartIdOnCurrentSheet());
            if (plan.Command is not null)
                return plan.Command;

            return new FailedWorkbookCommand(
                plan.Issue == ChartLayoutCommandIssue.MissingChart
                    ? missingMessage
                    : unsupportedMessage ?? UiText.Get("MainWindowMessage_UnsupportedChartCommand"));
        }

        return TryExecuteRepeatableCommand(CreateCommand, caption, out _);
    }

    private ChartModel? GetFirstChartOnCurrentSheet()
    {
        var sheet = _workbook.GetSheet(_currentSheetId);
        return ChartWorkflowTargetPlanner.FindSelectedOrFirstChart(sheet, GetSelectedChartIdOnCurrentSheet());
    }

    private ChartModel? GetSelectedChartOnCurrentSheet()
    {
        var sheet = _workbook.GetSheet(_currentSheetId);
        return ChartWorkflowTargetPlanner.FindSelectedChart(sheet, GetSelectedChartIdOnCurrentSheet());
    }

    private Guid? GetSelectedChartIdOnCurrentSheet()
    {
        if (SheetGrid.SelectedObjectKind != FreeX.App.UI.ObjectKind.Chart ||
            SheetGrid.SelectedObjectId == Guid.Empty)
            return null;

        return SheetGrid.SelectedObjectId;
    }

    private bool TryGetFirstChartForDialog(string caption, string missingMessage, out ChartModel chart)
    {
        chart = GetFirstChartOnCurrentSheet()!;
        if (chart is not null)
            return true;

        ShowCommandError(new CommandOutcome(false, missingMessage), caption);
        return false;
    }

    private bool ApplyChartLayoutDialogResult(string caption, ChartModel chart, ChartLayoutOptions options)
    {
        if (!TryExecuteCommand(
                ChartCommandWorkflowPlanner.BuildLayoutCommand(_currentSheetId, chart, options),
                caption))
            return false;

        UpdateViewport();
        return true;
    }

    private bool TryExecuteGroupedSheetCommand(
        string title,
        Func<SheetId, IWorkbookCommand> createCommand,
        out CommandOutcome outcome)
    {
        var targetSheetIds = CurrentGroupedEditSheetIds();
        IWorkbookCommand command = targetSheetIds.Count > 1
            ? new CompositeWorkbookCommand(title, targetSheetIds.Select(createCommand).ToList())
            : createCommand(_currentSheetId);
        return TryExecuteCommand(command, title, out outcome);
    }

    private bool TryExecuteGroupedSheetCommand(
        string title,
        Func<SheetId, IWorkbookCommand> createCommand) =>
        TryExecuteGroupedSheetCommand(title, createCommand, out _);

    private static CommandOutcome ToCommandOutcome(WorkbookCellEditResult result) =>
        new(
            result.Success,
            result.ErrorMessage,
            result.AffectedCells,
            result.IsNoOp);

    internal bool ExecuteUndo()
        => ApplyWorkbookSessionHistoryResult(_session.UndoLastEdit());

    internal bool ExecuteRedo()
        => ApplyWorkbookSessionHistoryResult(_session.RedoLastEdit());

    private void ExecuteRepeatLast()
    {
        // R71-services-undo-redo-4-1: Excel treats F4/Ctrl+Y as REDO whenever a redo is pending
        // (redo takes priority over repeat). Without this gate, F4 after an Undo would re-invoke
        // the stale repeatable factory against whatever is now selected AND destroy the pending
        // redo entry (Execute clears the redo stack), permanently losing the undone change.
        if (_session.CanRedo)
        {
            ExecuteRedo();
            return;
        }

        SynchronizeWorkbookSessionSelection();
        var postAction = _repeatPostAction;
        var result = _session.RepeatLastAction();
        ApplyWorkbookSessionHistoryResult(
            result,
            () => postAction?.Invoke(new CommandOutcome(
                true,
                AffectedCells: result.AffectedCells,
                IsNoOp: result.IsNoOp)));
    }

    private IWorkbookCommand CreateSingleCellEditCommand(CellAddress address, Cell cell)
    {
        var edits = new List<(CellAddress Address, Cell NewCell)> { (address, cell) };
        var targetSheetIds = CurrentGroupedEditSheetIds();
        return targetSheetIds.Count > 1
            ? new GroupedEditCellsCommand(targetSheetIds, _currentSheetId, edits)
            : new EditCellsCommand(_currentSheetId, edits);
    }

    private bool ApplyWorkbookSessionHistoryResult(
        WorkbookCellEditResult result,
        Action? afterSelectionApplied = null,
        bool preservePasteCopy = false)
    {
        if (!result.Success)
            return false;

        if (!result.IsNoOp && !preservePasteCopy)
            ClearClipboardMarqueeAfterStructuralEdit();

        ApplyDrawingObjectSelectionHint(result.DrawingObjectSelection);
        UpdateTitleBar();
        _windowRegistry?.NotifyDocumentStateChanged(this);
        if (!_session.IsDirty)
            NotifyAutosaveSaved();

        InvalidateNavigationCaches();
        ApplyWorkbookSessionSelectionToRenderer();
        afterSelectionApplied?.Invoke();
        // Undo/Redo of a metadata-only command (e.g. a grouped Zoom/Gridlines/ViewMode/Show
        // Formulas change fanned out across every grouped sheet as one CompositeWorkbookCommand,
        // MainWindow.ViewCommands.cs's SetWorksheetViewMode et al.) reports no AffectedCells, and
        // WorkbookCellEditResult never exposes the command's own sheet-id set here -- so, mirroring
        // the Avalonia shell's WorkbookSession.ApplySuccessfulHistoryResult (which loops every
        // Workbook.Sheets entry through InvalidateAllPerViewOverridesForSheet in exactly this
        // "no affected cells" branch, for exactly this reason), refresh this window's per-window
        // view-state cache for EVERY sheet rather than only the currently active one. Otherwise a
        // grouped sheet that wasn't active when Undo/Redo ran keeps returning its stale pre-
        // undo/redo Zoom/ViewMode/etc. snapshot the next time the user switches to its tab, and
        // that stale snapshot gets written back into the saved file by ReconcileViewStateForSave.
        // A plain cell-edit Undo/Redo (AffectedCells.Count > 0, including a grouped cell edit)
        // never touches view-setting fields, so it keeps refreshing only the active sheet's cache.
        SyncWindowViewState(result.AffectedCells.Count == 0
            ? _workbook.Sheets.Select(sheet => sheet.Id).ToList()
            : [_currentSheetId]);
        UpdateViewport();
        RefreshToolbar();
        RefreshStatusBar();
        NotifyOtherWindowsOfWorkbookChange();
        return true;
    }

    private void ApplyDrawingObjectSelectionHint(DrawingObjectSelectionHint? hint)
    {
        if (hint is not { } value)
            return;

        if (value.Exists)
        {
            SheetGrid.SelectedObjectId = value.ObjectId;
            SheetGrid.SelectedObjectKind = ToUiObjectKind(value.Kind);
        }
        else if (SheetGrid.SelectedObjectId == value.ObjectId)
        {
            SheetGrid.SelectedObjectId = Guid.Empty;
            SheetGrid.SelectedObjectKind = FreeX.App.UI.ObjectKind.None;
        }
    }

    private static FreeX.App.UI.ObjectKind ToUiObjectKind(SelectionPaneObjectKind kind) => kind switch
    {
        SelectionPaneObjectKind.Chart => FreeX.App.UI.ObjectKind.Chart,
        SelectionPaneObjectKind.Picture => FreeX.App.UI.ObjectKind.Picture,
        SelectionPaneObjectKind.TextBox => FreeX.App.UI.ObjectKind.TextBox,
        SelectionPaneObjectKind.Shape => FreeX.App.UI.ObjectKind.Shape,
        _ => FreeX.App.UI.ObjectKind.None,
    };

}
