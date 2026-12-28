using System.Collections.Generic;
using System.Linq;
using System.Windows;
using FreeX.App.Presentation.Editing;
using FreeX.App.Presentation.FillSeries;
using FreeX.App.Services;
using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public partial class MainWindow
{
    // ── Editing group (pickers) ──────────────────────────────────────────────

    private void AutoSumPickerBtn_Click(object sender, RoutedEventArgs e)
    {
        InsertAutoSumFormula("SUM");
    }
    private void FormulasAutoSumPickerBtn_Click(object sender, RoutedEventArgs e) { AutoSumPickerBtn_Click(sender, e); }

    private void InsertAutoSumFormula(string func)
    {
        if (SheetGrid.SelectedRange is not { } range) return;
        if (!TryExecuteRepeatableCurrentRangeCommand(
                "AutoSum",
                range,
                currentRange =>
                {
                    if (!AutoSumFormulaPlanner.TryCreatePlans(_workbook.GetSheet(_currentSheetId), func, currentRange, out var plans))
                        return new FailedWorkbookCommand(UiText.Get("MainWindowMessage_AutoSumTargetOutOfBounds"));

                    var edits = plans.Select(plan => (Address: plan.Target, NewCell: Cell.FromFormula(plan.Formula))).ToList();
                    var targetSheetIds = CurrentGroupedEditSheetIds();
                    return targetSheetIds.Count > 1
                        ? new GroupedEditCellsCommand(targetSheetIds, _currentSheetId, edits)
                        : new EditCellsCommand(_currentSheetId, edits);
                },
                out var outcome))
            return;

        SetActiveCell(outcome.AffectedCells is { Count: > 0 }
            ? outcome.AffectedCells[0]
            : range.Start);
        UpdateViewport();
    }

    private void AutoSumSumMenuItem_Click(object sender, RoutedEventArgs e)   => InsertAutoSumFormula("SUM");
    private void AutoSumAvgMenuItem_Click(object sender, RoutedEventArgs e)   => InsertAutoSumFormula("AVERAGE");
    private void AutoSumCountMenuItem_Click(object sender, RoutedEventArgs e) => InsertAutoSumFormula("COUNT");
    private void AutoSumCountAllMenuItem_Click(object sender, RoutedEventArgs e) => InsertAutoSumFormula("COUNTA");
    private void AutoSumMaxMenuItem_Click(object sender, RoutedEventArgs e)   => InsertAutoSumFormula("MAX");
    private void AutoSumMinMenuItem_Click(object sender, RoutedEventArgs e)   => InsertAutoSumFormula("MIN");
    private void AutoSumMoreMenuItem_Click(object sender, RoutedEventArgs e)  => InsertFunctionBtn_Click(sender, e);

    private void FillPickerBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.ContextMenu is { } cm)
            OpenRibbonContextMenu(btn, cm);
    }
    private void FillJustifyMenuItem_Click(object sender, RoutedEventArgs e)
    {
        SynchronizeWorkbookSessionSelection();
        var plan = _session.PlanFillJustify();
        if (plan.Error is { } error)
        {
            _messageService.ShowWarning(error.Resolve(UiText.Get, UiText.Format), UiText.Get("FillJustify_Title"));
            return;
        }
        if (plan.Command is null || plan.ExtendsSelection &&
            !_messageService.AskYesNo(UiText.Get(plan.OverwritesBelowSelection
                ? "FillJustify_OverwritePrompt" : "FillJustify_Overflow"), UiText.Get("FillJustify_Title")))
            return;
        if (TryExecuteWorksheetLayout(() => _session.ExecuteCommandPreservingSelection(plan.Command), "Fill Justify"))
            UpdateViewport();
    }

    private void FillDownMenuItem_Click(object sender, RoutedEventArgs e)
        => ExecuteFillCells(FillCellsDirection.Down);

    private void FillRightMenuItem_Click(object sender, RoutedEventArgs e)
        => ExecuteFillCells(FillCellsDirection.Right);

    private void FillUpMenuItem_Click(object sender, RoutedEventArgs e)
        => ExecuteFillCells(FillCellsDirection.Up);

    private void FillLeftMenuItem_Click(object sender, RoutedEventArgs e)
        => ExecuteFillCells(FillCellsDirection.Left);

    private void ExecuteFillCells(FillCellsDirection direction)
    {
        if (SheetGrid.SelectedRange is null)
            return;

        SynchronizeWorkbookSessionSelection();
        if (!_session.CanFillSelectedRange(direction))
            return;

        var title = WorksheetCommandPresentationCatalog.DescribeFill(direction).CommandTitle;

        if (!TryExecuteWorksheetLayout(() => _session.FillSelectedRange(direction), title))
            return;

        UpdateViewport();
    }

    /// <summary>
    /// Whether the Fill ▸ Series dialog is worth opening for the selection's leading cell.
    /// Linear/Growth/Date only ever operate on a Number/Date seed (FillSeriesPlanner's
    /// BuildLinearSeriesEdits/BuildGrowthSeriesEdits/BuildDateSeriesEdits each require one), but
    /// AutoFill also supports a text seed -- it replays a fill-handle-style text-list/pattern
    /// detection (e.g. "Item 1" -&gt; "Item 2") via BuildAutoFillSeriesEdits /
    /// AutofillCommand.TryCreateAutoFillTextSeries. The type picker only appears inside the
    /// dialog itself, so the entry gate must admit every seed type any series type can act on --
    /// Number, Date, or Text -- rather than requiring Number/Date before the user has even had a
    /// chance to choose AutoFill.
    /// </summary>
    internal static bool CanStartFillSeries(ScalarValue? startValue) =>
        FillSeriesPlanner.CanStartFillSeries(startValue);

    private void FillSeriesMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (SheetGrid.SelectedRange is not { } range) return;
        var sheet = _workbook.GetSheet(_currentSheetId); if (sheet is null) return;
        var startValue = sheet.GetValue(range.Start.Row, range.Start.Col);
        if (!CanStartFillSeries(startValue))
        {
            _messageService.ShowWarning(
                UiText.Get("FillSeriesStep_SelectNumericOrDateStartMessage"),
                UiText.Get("FillSeriesStep_Title"));
            return;
        }


        var dialog = new FillSeriesStepDialog { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        // round-164 meta-F4: Fill > Series builds one edit per destination cell with no ceiling
        // of its own (BuildSeriesEdits), so a full-column/whole-sheet selection must be rejected
        // here -- before FillSeriesPlanner.BuildSeriesEdits ever runs -- rather than relying on its
        // internal empty-list fallback, which would otherwise close this dialog having silently
        // done nothing.
        if (FillSeriesPlanner.IsRangeTooLargeToFill(range))
        {
            _messageService.ShowWarning(
                FillSeriesPlanner.DescribeRangeTooLarge(range).Resolve(UiText.Get, UiText.Format),
                UiText.Get("FillSeriesStep_Title"));
            return;
        }

        if (!TryExecuteRepeatableCurrentRangeCommand(
                "Fill Series",
                range,
                currentRange =>
                {
                    var currentSheet = _workbook.GetSheet(_currentSheetId);
                    List<(CellAddress Address, Cell NewCell)> edits = currentSheet is null
                        ? []
                        : FillSeriesPlanner.BuildSeriesEdits(
                            currentSheet,
                            // From one selected cell Excel runs the series out to the Stop value.
                            FillSeriesPlanner.ExtendSingleCellToStopValue(currentRange, dialog.Result),
                            dialog.Result,
                            _workbook.Uses1904DateSystem);
                    var targetSheetIds = CurrentGroupedEditSheetIds();
                    return targetSheetIds.Count > 1
                        ? new GroupedEditCellsCommand(targetSheetIds, _currentSheetId, edits)
                        : new EditCellsCommand(_currentSheetId, edits);
                },
                out var outcome))
            return;

        UpdateViewport();
    }

    private void FlashFillMenuItem_Click(object sender, RoutedEventArgs e) => TryFlashFill();

    private void TryFlashFill()
    {
        var range = SheetGrid.SelectedRange;
        if (range is null) return;

        var command = CreateFlashFillCommand(range.Value, out var hasExamples, out var hasFillTargets);
        if (command is null)
        {
            if (!hasExamples)
            {
                _messageService.ShowWarning(
                    UiText.Get("MainWindowMessage_FlashFillNoExamples"),
                    UiText.Get("MainWindowMessage_FlashFillTitle"));
            }
            else if (!hasFillTargets)
            {
                _messageService.ShowInfo(
                    UiText.Get("MainWindowMessage_FlashFillNoBlankAdjacentCells"),
                    UiText.Get("MainWindowMessage_FlashFillTitle"));
            }

            return;
        }

        if (!TryExecuteRepeatableCurrentRangeCommand(
                "Flash Fill",
                range.Value,
                currentRange => CreateFlashFillCommand(currentRange, out _, out _) ?? new FailedWorkbookCommand(UiText.Get("MainWindowMessage_FlashFillNoBlankAdjacentCells")),
                out var outcome))
            return;

        UpdateViewport();
    }

    private IWorkbookCommand? CreateFlashFillCommand(
        GridRange range,
        out bool hasExamples,
        out bool hasFillTargets)
    {
        hasExamples = false;
        hasFillTargets = false;

        var commands = new List<IWorkbookCommand>();
        foreach (var sheetId in CurrentGroupedEditSheetIds())
        {
            var sheet = _workbook.GetSheet(sheetId);
            if (sheet is null)
                continue;

            var sheetRange = GroupedSheetRangePlanner.RemapRangeToSheet(range, sheetId);
            var plan = FlashFillRangePlanner.Plan(sheet, sheetRange);
            hasExamples |= FlashFillRangePlanner.HasExamples(sheet, plan);
            if (!FlashFillRangePlanner.HasFillTargets(sheet, plan))
                continue;

            hasFillTargets = true;
            commands.Add(plan.CreateCommand(sheetId));
        }

        return commands.Count switch
        {
            0 => null,
            1 => commands[0],
            _ => new CompositeWorkbookCommand("Flash Fill", commands)
        };
    }

    private void SortFilterPickerBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.ContextMenu is { } cm)
            OpenRibbonContextMenu(btn, cm);
    }
    private void SortAZMenuItem_Click(object sender, RoutedEventArgs e)    => SortAscButton_Click(sender, e);
    private void SortZAMenuItem_Click(object sender, RoutedEventArgs e)    => SortDescButton_Click(sender, e);
    private void SortCustomMenuItem_Click(object sender, RoutedEventArgs e) => SortCustomButton_Click(sender, e);
    private void FilterToggleMenuItem_Click(object sender, RoutedEventArgs e) => FilterButton_Click(sender, e);
    private void FilterClearMenuItem_Click(object sender, RoutedEventArgs e)  => ClearFilterButton_Click(sender, e);
    private void FilterReapplyMenuItem_Click(object sender, RoutedEventArgs e) => ReapplyAutoFilter();

    private void FindSelectPickerBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.ContextMenu is { } cm)
            OpenRibbonContextMenu(btn, cm);
    }
    private void FindFindMenuItem_Click(object sender, RoutedEventArgs e)       => FindButton_Click(sender, e);
    private void FindReplaceMenuItem_Click(object sender, RoutedEventArgs e)    => ReplaceButton_Click(sender, e);
    internal void FindGoToMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var defaultAddress = SheetGrid.SelectedRange is { } selectionForDefault
            ? FormatCellReference(selectionForDefault.Start)
            : FormatCellReference(new CellAddress(_currentSheetId, 1, 1));
        // Sheet-scope-aware defined names (global + names local to the active sheet, matching the Name
        // Box's own list) and resolution (resolveScopedName lets a sheet-scoped name beat a same-named
        // workbook-global name here, matching WorkbookSession.GoToReference/TryResolveReferenceRange and
        // the Name Box's TryParseNameBoxReferenceRange -- without these the F5 Go To dialog silently
        // rejected a valid sheet-scoped name as "Reference is not valid").
        var goToDefinedNames = GoToDialogPlanner.BuildDefinedNamesForSheet(_workbook, _currentSheetId);
        var dialogSheetId = _currentSheetId;
        var dialog = new GoToDialog(
            _currentSheetId,
            defaultAddress,
            goToDefinedNames,
            resolveSheetId: ResolveSheetIdByName,
            resolveScopedName: (name, sheetId) => _workbook.TryGetNamedRange(name, sheetId, out var scoped) ? scoped : null,
            listedDefinedNames: GoToDialogPlanner.BuildListedDefinedNamesForSheet(_workbook, _currentSheetId))
        { Owner = this };
        if (dialog.ShowDialog() != true) return;

        if (dialog.SelectedSpecialKind is { } specialKind)
        {
            SelectGoToSpecialMatches(specialKind, dialog.SelectedSpecialOptions, showEmptyMessage: true);
            return;
        }

        if (dialog.SelectedRange is { } dialogRange &&
            GoToDialogPlanner.ResolveAgainstLiveWorkbook(
                dialogRange,
                dialogSheetId,
                _currentSheetId,
                sheetId => _workbook.GetSheet(sheetId) is not null) is { } selectedRange)
        {
            // Cross-sheet Go To (a "Sheet2!B5" reference, or a name scoped to another sheet) must
            // switch the active sheet the same way the Name Box's NavigateNameBoxTo does: update
            // _currentSheetId before touching anything that reads it (the Formula Bar lookup below
            // via Sheet.GetCell ignores the address's own Sheet field), then UpdateViewport so
            // SheetGrid.ActiveSheetId/the rendered grid follow, and RefreshSheetTabs so the tab
            // strip highlight follows too.
            var previousSheetId = _currentSheetId;
            _currentSheetId = selectedRange.Start.Sheet;
            SheetGrid.SelectedRange = selectedRange;
            SheetGrid.SelectedRanges = null;
            _selectionAnchor = selectedRange.Start;
            _selectionCursor = selectedRange.End;
            CellAddressBox.Text = FormatNameBoxSelectionText(selectedRange);
            FormulaBar.Text = FormatFormulaBarText(_workbook.GetSheet(_currentSheetId)?.GetCell(selectedRange.Start), selectedRange.Start);
            EnsureCellVisible(selectedRange.Start);
            UpdateViewport();
            FocusSheetGridIfNeeded();
            RefreshToolbar();
            RefreshStatusBar();
            RefreshValidationDropdown();
            RefreshDvInputMessage();
            if (!_currentSheetId.Equals(previousSheetId))
                RefreshSheetTabs();
            // Excel pastes a waiting Format Painter onto the range Go To selects.
            TryApplyFormatPainter(selectedRange);
            return;
        }

        SetActiveCell(dialog.SelectedAddress);
        EnsureCellVisible(dialog.SelectedAddress);
        TryApplyFormatPainter(new GridRange(dialog.SelectedAddress, dialog.SelectedAddress));
    }
    private void FindGoToSpecialMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var sheet = _workbook.GetSheet(_currentSheetId);
        if (sheet is null) return;
        var range = ResolveGoToSpecialSearchRange(sheet);
        var dialog = new GoToSpecialDialog { Owner = this };
        if (dialog.ShowDialog() != true) return;

        SelectGoToSpecialMatches(dialog.SelectedKind, dialog.SelectedOptions, showEmptyMessage: true, sheet, range);
    }

    internal void FindFormulasMenuItem_Click(object sender, RoutedEventArgs e) =>
        SelectGoToSpecialMatches(GoToSpecialKind.Formulas, showEmptyMessage: true);

    private void FindNotesMenuItem_Click(object sender, RoutedEventArgs e) =>
        SelectGoToSpecialMatches(GoToSpecialKind.Comments, showEmptyMessage: true);

    private void FindConditionalFormattingMenuItem_Click(object sender, RoutedEventArgs e) =>
        SelectGoToSpecialMatches(GoToSpecialKind.ConditionalFormats, showEmptyMessage: true);

    private void FindConstantsMenuItem_Click(object sender, RoutedEventArgs e) =>
        SelectGoToSpecialMatches(GoToSpecialKind.Constants, showEmptyMessage: true);

    private void FindDataValidationMenuItem_Click(object sender, RoutedEventArgs e) =>
        SelectGoToSpecialMatches(GoToSpecialKind.DataValidation, showEmptyMessage: true);

    // Excel's Select Objects switches to object selection without a message when the sheet has
    // no objects; only Go To Special reports "No cells found".
    private void FindSelectObjectsMenuItem_Click(object sender, RoutedEventArgs e) =>
        SelectGoToSpecialMatches(GoToSpecialKind.Objects, showEmptyMessage: false);

    private void FindSelectionPaneMenuItem_Click(object sender, RoutedEventArgs e) =>
        SelectionPaneBtn_Click(sender, e);

    internal void SelectGoToSpecialMatches(GoToSpecialKind kind, bool showEmptyMessage)
        => SelectGoToSpecialMatches(kind, null, showEmptyMessage);

    private void SelectGoToSpecialMatches(GoToSpecialKind kind, GoToSpecialOptions? options, bool showEmptyMessage)
    {
        var sheet = _workbook.GetSheet(_currentSheetId);
        if (sheet is null) return;
        var range = ResolveGoToSpecialSearchRange(sheet);

        SelectGoToSpecialMatches(kind, options, showEmptyMessage, sheet, range);
    }

    /// <summary>
    /// Determines the range that Go To Special / the Find-family shortcuts (Formulas, Notes,
    /// Conditional Formatting, Constants, Data Validation, Objects) should search. Matching Excel,
    /// a single active cell (the ordinary result of clicking one cell) searches the whole used
    /// range of the sheet; an explicit multi-cell selection is honored as-is.
    /// </summary>
    private GridRange ResolveGoToSpecialSearchRange(Sheet sheet)
    {
        var selected = SheetGrid.SelectedRange;
        if (selected is { } range && range.Start != range.End)
            return range;

        return sheet.GetUsedRange() ??
            new GridRange(new CellAddress(_currentSheetId, 1, 1), new CellAddress(_currentSheetId, 1, 1));
    }

    private void SelectGoToSpecialMatches(GoToSpecialKind kind, bool showEmptyMessage, Sheet sheet, GridRange range)
        => SelectGoToSpecialMatches(kind, null, showEmptyMessage, sheet, range);

    private void SelectGoToSpecialMatches(GoToSpecialKind kind, GoToSpecialOptions? options, bool showEmptyMessage, Sheet sheet, GridRange range)
    {
        // CurrentRegion/Precedents/Dependents trace relationships from the user's true active
        // cell/selection, not the (possibly auto-expanded-to-used-range) content search range;
        // otherwise a single-cell selection whose used-range corner is blank falsely reports
        // "No cells found", and Precedents/Dependents would trace the whole used range instead
        // of the cell the user actually selected.
        var trueSelection = SheetGrid.SelectedRange ?? new GridRange(range.Start, range.Start);
        var activeCell = _selectionAnchor is { } anchor && trueSelection.Contains(anchor)
            ? anchor
            : trueSelection.Start;
        IReadOnlyList<GridRange> selectedAreas = SheetGrid.SelectedRanges is { Count: > 1 } areas
            ? areas
            : [trueSelection];
        IReadOnlyList<GridRange> searchAreas = kind is GoToSpecialKind.CurrentRegion or GoToSpecialKind.CurrentArray or GoToSpecialKind.LastCell
            ? [trueSelection]
            : selectedAreas.Count > 1 || kind is GoToSpecialKind.Precedents or GoToSpecialKind.Dependents
                ? selectedAreas
                : [range];
        var matches = searchAreas
            .SelectMany(area => GoToSpecialService.Find(_workbook, sheet, area, kind, activeCell, options))
            .Distinct()
            .ToArray();
        if (matches.Length == 0)
        {
            if (showEmptyMessage)
            {
                _messageService.ShowInfo(
                    UiText.Get("GoToSpecial_NoCellsFoundMessage"),
                    UiText.Get("GoToSpecial_GoToSpecial"));
            }

            return;
        }

        var compressedRanges = SelectionRangeService.CompressAddresses(matches);
        _selectionAnchor = matches[0];
        _selectionCursor = matches[0];
        SheetGrid.SelectedRange = new GridRange(matches[0], matches[0]);
        SheetGrid.SelectedRanges = compressedRanges;
        CellAddressBox.Text = compressedRanges.Count == 1
            ? FormatRangeReference(compressedRanges[0].Start, compressedRanges[0].End)
            : $"{matches.Length} cells";
        EnsureCellVisible(matches[0]);
        UpdateViewport();
        RefreshStatusBar();
    }

    private void ClearPickerBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button btn && btn.ContextMenu is { } cm)
            OpenRibbonContextMenu(btn, cm);
    }
    private void ClearAllMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (SheetGrid.SelectedRange is not { } range) return;
        if (!TryExecuteRepeatableCurrentSelectionRangesCommand(
                "Clear All",
                range,
                (sheetId, currentRange) =>
                {
                    return new CompositeWorkbookCommand(
                        "Clear All",
                        [
                            new ClearContentsCommand(sheetId, currentRange),
                            new ApplyStyleCommand(sheetId, currentRange, CellStyleDiffPlanner.ClearFormatsDiff()),
                            new ClearConditionalFormatsCommand(sheetId, currentRange),
                            new ClearDataValidationCommand(sheetId, currentRange),
                            new ClearCommentsCommand(sheetId, currentRange),
                            new ClearHyperlinksCommand(sheetId, currentRange)
                        ]);
                },
                out var outcome))
            return;

        UpdateViewport();
    }
    private void ClearFormatsMenuItem_Click(object sender, RoutedEventArgs e) => ClearFormats();
    private void ClearValuesMenuItem_Click(object sender, RoutedEventArgs e)  => ClearValues();
    private void ClearCommentsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (SheetGrid.SelectedRange is not { } range) return;
        if (!TryExecuteRepeatableCurrentSelectionRangesCommand(
                "Clear Comments and Notes",
                range,
                (sheetId, currentRange) => new ClearCommentsCommand(sheetId, currentRange)))
            return;

        UpdateViewport();
    }

    /// <summary>
    /// Home&gt;Clear&gt;Clear Hyperlinks (Alt H E L). Excel removes the link targets and keeps the
    /// cells' blue/underline formatting; Home&gt;Clear&gt;Remove Hyperlinks (Alt H E R) also strips
    /// that formatting, see RemoveHyperlinksAndFormatsMenuItem_Click.
    /// </summary>
    private void ClearHyperlinksMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (SheetGrid.SelectedRange is not { } range) return;
        if (!TryExecuteRepeatableCurrentSelectionRangesCommand(
                "Clear Hyperlinks",
                range,
                (sheetId, currentRange) => new ClearHyperlinksCommand(sheetId, currentRange)))
            return;
        UpdateViewport();
    }

    private void RemoveHyperlinksAndFormatsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (SheetGrid.SelectedRange is not { } range) return;
        if (!TryExecuteRepeatableCurrentSelectionRangesCommand(
                "Remove Hyperlinks",
                range,
                (sheetId, currentRange) => new RemoveHyperlinksCommand(sheetId, currentRange)))
            return;
        UpdateViewport();
    }

    /// <summary>
    /// The worksheet right-click "Remove Hyperlink" top-level item
    /// (WorksheetContextMenuAction.RemoveHyperlinks) routes here. Matching Excel, this removes
    /// only the hyperlink target and preserves the cell's visible formatting (blue/underline) via
    /// ClearHyperlinksCommand; it does not strip formatting the way Home&gt;Clear&gt;Clear
    /// Hyperlinks (ClearHyperlinksMenuItem_Click above) does.
    /// </summary>
    private void RemoveHyperlinkMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (SheetGrid.SelectedRange is not { } range) return;
        if (!TryExecuteRepeatableCurrentSelectionRangesCommand(
                "Remove Hyperlink",
                range,
                (sheetId, currentRange) => new ClearHyperlinksCommand(sheetId, currentRange)))
            return;
        UpdateViewport();
    }

    private void ClearValues()
    {
        if (SheetGrid.SelectedRange is not { } range) return;
        if (!TryExecuteRepeatableCurrentSelectionRangesCommand(
                "Clear Contents",
                range,
                (sheetId, currentRange) => new ClearContentsCommand(sheetId, currentRange),
                out var outcome))
            return;

        UpdateViewport();
    }
    /// <summary>
    /// Home&gt;Clear&gt;Clear Formats. Matching Excel (and this app's own Clear All), clearing formats
    /// also removes any conditional-formatting rules on the selection -- CF is itself a form of
    /// formatting, so a plain <see cref="CellStyleDiffPlanner.ClearFormatsDiff"/> style-only apply
    /// left stale CF rules behind (R66-commands-clear-delete-6-1). Composed the same way
    /// <see cref="ClearAllMenuItem_Click"/> combines <c>ApplyStyleCommand</c> with
    /// <c>ClearConditionalFormatsCommand</c>, minus the contents/validation/comments/hyperlinks
    /// clears that Clear All (but not Clear Formats) also performs.
    /// </summary>
    private void ClearFormats()
    {
        if (SheetGrid.SelectedRange is not { } range) return;
        if (!TryExecuteRepeatableCurrentSelectionRangesCommand(
                "Clear Formats",
                range,
                (sheetId, currentRange) => new CompositeWorkbookCommand(
                    "Clear Formats",
                    [
                        new ApplyStyleCommand(sheetId, currentRange, CellStyleDiffPlanner.ClearFormatsDiff()),
                        new ClearConditionalFormatsCommand(sheetId, currentRange)
                    ])))
            return;

        UpdateViewport();
        RefreshToolbar();
        RefreshStatusBar();
    }
}
