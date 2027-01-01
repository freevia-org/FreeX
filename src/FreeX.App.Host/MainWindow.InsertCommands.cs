using System;
using System.Linq;
using System.Windows;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.SparklineUI;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public partial class MainWindow
{
    private void InsertCurrentDateOrTime(bool insertTime)
    {
        if (SheetGrid.SelectedRange is not { } range) return;
        var now = DateTime.Now;
        if (!TryExecuteRepeatableCurrentRangeCommand(
                insertTime ? "Insert Time" : "Insert Date",
                range,
                currentRange =>
                {
                    // The active cell can differ from the normalized range's top-left
                    // after extending a selection upwards or leftwards.
                    var activeCell = SheetGrid.ActiveCell ?? currentRange.Start;
                    var cell = insertTime
                        ? Cell.FromValue(DateTimeEntryService.CurrentTime(now))
                        : DateTimeEntryService.CreateCurrentDateShortcutCell(_workbook, activeCell, now);
                    var edit = CreateSingleCellEditCommand(activeCell, cell);
                    // Like a typed date, Excel widens a default-width column the date does not fit.
                    return edit is EditCellsCommand &&
                        WorkbookCellEditService.PlanEntryColumnWiden(_workbook, activeCell, [(activeCell, cell)]) is { } widen
                        ? new CompositeWorkbookCommand(edit.Label, [edit, widen])
                        : edit;
                },
                out var outcome))
            return;

        UpdateViewport();
        var activeAddress = SheetGrid.ActiveCell ?? SheetGrid.SelectedRange?.Start ?? range.Start;
        var activeSheet = _workbook.GetSheet(activeAddress.Sheet);
        SetFormulaBarSelectionText(FormatFormulaBarText(activeSheet?.GetCell(activeAddress), activeAddress));
        RefreshToolbar();
        RefreshStatusBar();
    }

    private void TableBtn_Click(object sender, RoutedEventArgs e) =>
        ApplyTableFormat(TableStyleGalleryPlanner.GetDefaultOption(_workbook.Theme));

    private void PicturesBtn_Click(object sender, RoutedEventArgs e) => InsertPictureBtn_Click(sender, e);

    private void ShapesBtn_Click(object sender, RoutedEventArgs e) => DrawRectBtn_Click(sender, e);

    private void SparklineLineBtn_Click(object sender, RoutedEventArgs e) => InsertSparkline("line");
    private void SparklineColumnBtn_Click(object sender, RoutedEventArgs e) => InsertSparkline("column");
    private void SparklineWinLossBtn_Click(object sender, RoutedEventArgs e) => InsertSparkline("winloss");

    internal void InsertSparkline(string type)
    {
        var selected = SheetGrid.SelectedRange;
        SparklineDialog? dialog = null;
        dialog = new SparklineDialog(
            selected?.ToString() ?? "",
            "",
            SparklinePlanner.ParseKind(type),
            request => ApplySparklineRangeSelection(dialog, request),
            sheetId: _currentSheetId)
        { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        // The Location field accepts either a single cell (one sparkline) or a multi-row/column range
        // that expands into a sparkline group, matching Excel's "Insert Sparklines" dialog.
        var validation = SparklinePlanner.ValidateInsertGroup(
            dialog.Result.DataRangeText,
            dialog.Result.LocationText,
            _currentSheetId,
            out var members);
        if (validation == SparklineInputValidation.InvalidDataRange)
        {
            ShowOwnedMessage(
                UiText.Get("MainWindowMessage_InsertSparklineInvalidDataRange"),
                UiText.Get("MainWindowMessage_InsertSparklineTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        if (validation == SparklineInputValidation.InvalidLocation || members.Count == 0)
        {
            ShowOwnedMessage(
                UiText.Get("MainWindowMessage_InsertSparklineInvalidLocation"),
                UiText.Get("MainWindowMessage_InsertSparklineTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        var kind = dialog.Result.Kind;
        var firstLocation = members[0].Location;

        var fallbackLocationRange = new GridRange(firstLocation, firstLocation);
        var useDialogLocationForInitialInsert = true;
        IWorkbookCommand CreateCommand()
        {
            var currentRange = useDialogLocationForInitialInsert
                ? fallbackLocationRange
                : SheetGrid.SelectedRange ?? fallbackLocationRange;
            var sheet = _workbook.GetSheet(_currentSheetId);
            if (sheet is null)
            {
                return SparklinePlanner.BuildInsertCommand(
                    _currentSheetId,
                    [members[0]],
                    kind,
                    [],
                    members.Count == 1 ? currentRange.Start : null);
            }

            var insertCommand = SparklinePlanner.BuildInsertCommand(
                _currentSheetId,
                members,
                kind,
                sheet.Sparklines,
                currentRange.Start);

            // WPF has no separate edit/clear affordance for an existing sparkline (unlike the
            // Avalonia shell, which routes a re-insert at an occupied cell to an edit dialog), so
            // clicking Insert Sparkline again over a cell that already carries one is the only
            // way a WPF user can change its type or range. Without this, AddSparklineCommand would
            // stack a second SparklineModel on the same cell instead of replacing the first, which
            // both shells then render on top of each other and round-trip as two overlapping
            // <x14:sparklineGroup> entries naming the same cell. Clear any sparkline already
            // anchored at one of this insert's target locations as part of the same undoable
            // operation before adding the new one.
            var targetLocations = members.Count == 1
                ? (IReadOnlyCollection<CellAddress>)[currentRange.Start]
                : members.Select(m => m.Location).ToArray();
            var replacedCommands = sheet.Sparklines
                .Where(existing => targetLocations.Contains(existing.Location))
                .Select(existing => (IWorkbookCommand)new ClearSparklineCommand(_currentSheetId, existing.Id))
                .ToList();
            if (replacedCommands.Count == 0)
                return insertCommand;

            replacedCommands.Add(insertCommand);
            return new CompositeWorkbookCommand("Insert Sparkline", replacedCommands);
        }

        var executed = TryExecuteRepeatableCommand(CreateCommand, "Insert Sparkline", out _);
        useDialogLocationForInitialInsert = false;
        if (!executed)
            return;

        SetActiveCell(firstLocation);
        EnsureCellVisible(firstLocation);
        UpdateViewport();
    }

    private void ApplySparklineRangeSelection(
        SparklineDialog? dialog,
        SparklineRangeSelectionRequest request)
    {
        if (dialog is null)
            return;

        BeginDialogRangeSelection(
            dialog,
            request.CollapseDialog,
            selectedRange =>
            {
                var rangeText = request.Target == SparklineRangeSelectionTarget.Location
                    ? FormatCellReference(SheetGrid.ActiveCell is { } active && selectedRange.Contains(active) ? active : selectedRange.Start)
                    : FormatWorkbookRange(selectedRange);
                dialog.ApplyRangeSelection(request.Target, rangeText);
            });
    }

    private void InsertLinkBtn_Click(object sender, RoutedEventArgs e)
    {
        if (SheetGrid.SelectedRange is not { } selectedRange) return;
        var target = HyperlinkDialogPlanner.ResolveCellTarget(selectedRange, SheetGrid.ActiveCell);
        var prefill = HyperlinkDialogPrefill.FromCell(_workbook.GetSheet(_currentSheetId), target);
        var dialog = new HyperlinkDialog(prefill.Target, prefill.DisplayText, _currentFilePath) { Owner = this };
        dialog.ApplyPrefill(prefill, _workbook);
        if (dialog.ShowDialog() != true) return;
        if (!TryExecuteRepeatableGroupedSheetCommand(
                "Insert Link",
                sheetId =>
                {
                    var currentRange = SheetGrid.SelectedRange ?? selectedRange;
                    var currentTarget = HyperlinkDialogPlanner.ResolveCellTarget(currentRange, SheetGrid.ActiveCell);
                    var address = new CellAddress(sheetId, currentTarget.Row, currentTarget.Col);
                    return new SetHyperlinkCommand(
                        sheetId,
                        address,
                        dialog.Result.Target,
                        dialog.Result.DisplayText,
                        new HyperlinkMetadata(
                            dialog.Result.LinkType,
                            dialog.Result.ScreenTip,
                            dialog.Result.Bookmark));
                }))
            return;
        UpdateViewport();
    }

    private bool TryOpenHyperlink(CellAddress address)
    {
        var sheet = _workbook.GetSheet(_currentSheetId);
        if (!HyperlinkNavigationPlanner.TryCreatePlan(sheet, address, _currentFilePath, out var plan) || plan is null)
            return false;

        if (plan.Kind == HyperlinkNavigationKind.WorksheetCell)
        {
            if (TryNavigateToWorkbookReference(plan.Target))
                return true;

            ShowOwnedMessage(
                UiText.Get("MainWindowMessage_OpenHyperlinkTargetNotFound"),
                UiText.Get("MainWindowMessage_OpenHyperlinkTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return true;
        }

        if (plan.Kind == HyperlinkNavigationKind.LocalFile)
        {
            OpenLocalFileHyperlink(plan);
            return true;
        }

        switch (DesktopExternalUriLauncher.Open(plan.Target))
        {
            case ExternalUriLaunchResult.BlockedScheme:
                ShowOwnedMessage(
                    UiText.Get("MainWindowMessage_OpenHyperlinkBlockedScheme"),
                    UiText.Get("MainWindowMessage_OpenHyperlinkTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                break;
            case ExternalUriLaunchResult.LaunchFailed:
                ShowOwnedMessage(
                    UiText.Get("MainWindowMessage_OpenHyperlinkOpenFailed"),
                    UiText.Get("MainWindowMessage_OpenHyperlinkTitle"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                break;
        }

        return true;
    }

    private void OpenLocalFileHyperlink(HyperlinkNavigationPlan plan)
    {
        // The shared planner already resolved the (absolute) local path; only open it when it
        // maps to a supported workbook adapter, mirroring the cross-platform port's guard.
        if (string.IsNullOrWhiteSpace(plan.LocalPath) ||
            WorkbookOpenIngressPlanner.SelectOpenableFile(new[] { plan.LocalPath }, _fileAdapters) is not { } openablePath)
        {
            ShowOwnedMessage(
                UiText.Get("MainWindowMessage_OpenHyperlinkOpenFailed"),
                UiText.Get("MainWindowMessage_OpenHyperlinkTitle"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        RunGuardedUiCommand("Open Hyperlink Workbook", () => OpenStartupFileAsync(openablePath));
    }

    // Excel opens the ACTIVE cell's hyperlink, not the selection's normalized top-left. The two
    // differ whenever the selection was made upward/leftward (e.g. dragging D4 -> A1 pins the
    // active cell at D4 while SelectedRange.Start normalizes to A1). Read the true active/anchor
    // cell (SheetGrid.ActiveCell, mirrored from _selectionAnchor) and fall back to Start only when
    // it is unset, matching the shared WorkbookSession members
    // (CanOpenSelectedHyperlink/TryGetSelectedHyperlinkPlan/OpenSelectedHyperlink), the Avalonia
    // shell's OpenSelectedHyperlinkAsync, and the ribbon-toggle-state precedent in
    // MainWindow.WorkbookUiState.cs (R112-model-active-cell-vs-selection-1-1 sibling fix).
    private bool TryOpenSelectedHyperlink()
    {
        if (SheetGrid.SelectedRange is not { } selectedRange)
            return false;

        return TryOpenHyperlink(SheetGrid.ActiveCell ?? selectedRange.Start);
    }

    // O26: hyperlink 'Place in This Document' targets can be a bare defined name (no '!' /
    // sheet qualifier) as well as a SheetName!CellRef address. Delegate to the shared
    // WorkbookReferenceNavigator (the same helper the Name Box and the Avalonia shell's
    // GoToReference use) so both a sheet-qualified cell ref AND a defined-name-only target
    // resolve correctly, matching Excel and matching the Avalonia shell's behavior.
    private bool TryNavigateToWorkbookReference(string reference)
    {
        if (!WorkbookReferenceNavigator.TryParseReferenceRange(
                reference,
                _currentSheetId,
                name => _workbook.Sheets.FirstOrDefault(sheet =>
                    string.Equals(sheet.Name, name, StringComparison.OrdinalIgnoreCase))?.Id,
                _workbook.NamedRanges,
                (name, sheetId) => _workbook.TryGetNamedRange(name, sheetId, out var scoped) ? scoped : null,
                out var range))
            return false;

        // A hyperlink target can be a multi-cell range (e.g. "Sheet2!B2:D5"); select the whole
        // range - not just its top-left cell - to match the WPF host's own Name-Box navigation
        // (NavigateNameBoxTo) and the shared WorkbookSession.GoToReference->GoToRange behavior.
        NavigateNameBoxTo(range);
        return true;
    }

    private void InsertCommentBtn_Click(object sender, RoutedEventArgs e) => ReviewNewThreadedCommentBtn_Click(sender, e);

    private void HeaderFooterBtn_Click(object sender, RoutedEventArgs e)
    {
        var sheet = _workbook.GetSheet(_currentSheetId);
        if (sheet is null) return;

        var dialog = new HeaderFooterDialog(sheet) { Owner = this };
        if (dialog.ShowDialog() != true)
            return;

        if (!TryExecuteGroupedSheetCommand(
                "Header & Footer",
                sheetId => PageSetupCommandFactory.BuildHeaderFooterCommand(
                    sheetId,
                    dialog.ResultState)))
            return;

        UpdateViewport();
        RefreshStatusBar();
    }

    private void SymbolPickerBtn_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SymbolPickerDialog { Owner = this };
        if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.SelectedSymbol)) return;
        InsertSelectedSymbol(dlg.SelectedSymbol);
    }

    internal void InsertSelectedSymbol(string selectedSymbol)
    {
        if (string.IsNullOrEmpty(selectedSymbol)) return;
        if (SheetGrid.SelectedRange is null) return;
        if (!TryExecuteRepeatableCurrentRangeCommand(
                "Insert Symbol",
                SheetGrid.SelectedRange.Value,
                currentRange =>
                {
                    var currentAddress = SheetGrid.ActiveCell ?? currentRange.Start;
                    var currentSheet = _workbook.GetSheet(_currentSheetId);
                    var currentExisting = currentSheet?.GetCell(currentAddress)?.Value as TextValue;
                    var currentText = (currentExisting?.Value ?? "") + selectedSymbol;
                    return CreateSingleCellEditCommand(currentAddress, Cell.FromValue(new TextValue(currentText)));
                }))
            return;
        UpdateViewport();
    }
}
