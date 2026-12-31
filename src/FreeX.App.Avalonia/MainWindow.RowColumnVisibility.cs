using System.Globalization;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Free.Shared.Ribbon;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation.Dialogs;
using FreeX.App.Presentation.GridInteraction;
using FreeX.App.Services.Ribbon;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using Free.Shared.Ribbon.Avalonia;
using AvaloniaHorizontalAlignment = Avalonia.Layout.HorizontalAlignment;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private static AvaloniaCompactDialogChromeStyle RowColumnDialogChromeStyle => new(FormulaBarFontFamily);

    // Hide / Unhide rows and columns (Excel parity: Ctrl+9 / Ctrl+Shift+9 / Ctrl+0 / Ctrl+Shift+0,
    // Home ▸ Cells ▸ Format ▸ Hide & Unhide, and the row/column header right-click menus). The
    // selection→span math and the undoable mutation are fully portable: span extraction lives in
    // FreeX.Core.Commands.SelectionRangeService and the edit runs through the shared
    // Set{Rows,Columns}HiddenCommand, executed via WorkbookSession.ExecuteReviewCommand (undo/redo).

    /// <summary>
    /// Matches the Windows host's hide/unhide grid shortcuts and runs the corresponding command:
    /// Ctrl+9 hides rows, Ctrl+Shift+9 unhides rows, Ctrl+0 hides columns, Ctrl+Shift+0 unhides
    /// columns. Uses the Control modifier specifically (not Meta) so Cmd+0 "Zoom 100%" is untouched.
    /// </summary>
    private bool TryHandleRowColumnVisibilityShortcut(KeyEventArgs e)
    {
        if (IsTextEditingEventSource(e) || _inlineCellEditAddress is not null)
            return false;

        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var otherModifiers = (e.KeyModifiers & ~(KeyModifiers.Control | KeyModifiers.Shift)) != 0;
        if (!control || otherModifiers)
            return false;

        if (e.Key is Key.D9 or Key.NumPad9)
        {
            if (shift)
                UnhideSelectedRows();
            else
                HideSelectedRows();
            e.Handled = true;
            return true;
        }

        if (e.Key is Key.D0 or Key.NumPad0)
        {
            if (shift)
                UnhideSelectedColumns();
            else
                HideSelectedColumns();
            e.Handled = true;
            return true;
        }

        return false;
    }

    private void HideSelectedRows() => SetSelectedRowsHidden(hidden: true);

    private void UnhideSelectedRows() => SetSelectedRowsHidden(hidden: false);

    private void HideSelectedColumns() => SetSelectedColumnsHidden(hidden: true);

    private void UnhideSelectedColumns() => SetSelectedColumnsHidden(hidden: false);

    private void SetSelectedRowsHidden(bool hidden)
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        var ranges = _session.SelectedRanges.Count > 0
            ? _session.SelectedRanges
            : [_session.SelectedRange];
        long totalRows = 0;
        foreach (var range in ranges)
        {
            var (startRow, endRow) = SelectionRangeService.GetRowSpan(range);
            totalRows += endRow - startRow + 1;
        }
        var result = _session.SetSelectedRowsHidden(hidden);
        if (result.Success)
            RefreshShell(hidden
                ? UiText.Format("RowColumn_RowsHidden", totalRows)
                : UiText.Get("RowColumn_RowsUnhidden"));
        else
            RefreshShell(result.ErrorMessage ?? UiText.Get(hidden ? "RowColumn_HideRowsFailed" : "RowColumn_UnhideRowsFailed"));
    }

    private void SetSelectedColumnsHidden(bool hidden)
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        var ranges = _session.SelectedRanges.Count > 0
            ? _session.SelectedRanges
            : [_session.SelectedRange];
        long totalColumns = 0;
        foreach (var range in ranges)
        {
            var (startCol, endCol) = SelectionRangeService.GetColumnSpan(range);
            totalColumns += endCol - startCol + 1;
        }
        var result = _session.SetSelectedColumnsHidden(hidden);
        if (result.Success)
            RefreshShell(hidden
                ? UiText.Format("RowColumn_ColumnsHidden", totalColumns)
                : UiText.Get("RowColumn_ColumnsUnhidden"));
        else
            RefreshShell(result.ErrorMessage ?? UiText.Get(hidden ? "RowColumn_HideColumnsFailed" : "RowColumn_UnhideColumnsFailed"));
    }

    /// <summary>
    /// Selects an entire row (every column) so subsequent row commands (hide/clear/etc.) target it.
    /// Extends the existing selection when <paramref name="extend"/> is set (Shift-click on a header).
    /// </summary>
    private void SelectEntireRow(uint row, bool extend = false)
    {
        var anchorRow = extend ? _session.ActiveCell.Row : row;
        SelectEntireRowRange(anchorRow, row);
    }

    private void SelectEntireRowFromHeaderDrag(uint targetRow, uint anchorRow) =>
        PreserveHeaderDragViewport(() => SelectEntireRowRange(anchorRow, targetRow));

    private void SelectEntireRowRange(uint anchorRow, uint targetRow)
    {
        var sheet = _session.ActiveSheet.Id;
        var range = GridSelectionNavigationPlanner.CreateWholeRowsRange(sheet, anchorRow, targetRow);

        // Match the WPF SelectRow route: a row-header click is a formula reference
        // while point mode is active, not a request to commit the edit first.
        if (TryApplyFormulaRangeSelection(
                range,
                new CellAddress(sheet, anchorRow, 1),
                new CellAddress(sheet, targetRow, CellAddress.MaxCol)))
            return;

        if (!TryCommitPendingFormulaEdit())
            return;

        ClearSelectedDrawingObject();
        range = MergedSelectionRangePlanner.ExpandToFullyContainMerges(_session.ActiveSheet, range);
        _session.SelectRange(range);
        RefreshTableContextualTab();
        ApplyFormatPainterAfterTargetSelection();
    }

    /// <summary>
    /// Row-header counterpart of <see cref="AddAdditionalColumnSelection"/>
    /// (R84-app-mouse-selection-5-1).
    /// </summary>
    private void AddAdditionalRowSelection(uint row)
    {
        var sheet = _session.ActiveSheet.Id;
        var newRange = GridSelectionNavigationPlanner.CreateWholeRowsRange(sheet, row, row);
        if (IsFormulaRangeEntryActiveForPointMode() &&
            TryAppendDisjointFormulaPointRange(newRange))
        {
            return;
        }

        if (!TryCommitPendingFormulaEdit())
            return;

        ClearSelectedDrawingObject();
        newRange = MergedSelectionRangePlanner.ExpandToFullyContainMerges(_session.ActiveSheet, newRange);
        var ranges = GridSelectionNavigationPlanner.AppendDisjointSelectionArea(
            _session.SelectedRanges,
            _session.SelectedRange,
            newRange);
        _session.SelectRanges(newRange, ranges, newRange.Start);
        RefreshTableContextualTab();
        ApplyFormatPainterAfterTargetSelection();
    }

    /// <summary>
    /// Selects an entire column (every row) so subsequent column commands target it. Extends the
    /// existing selection when <paramref name="extend"/> is set (Shift-click on a header).
    /// </summary>
    private void SelectEntireColumn(uint col, bool extend = false)
    {
        var anchorCol = extend ? _session.ActiveCell.Col : col;
        SelectEntireColumnRange(anchorCol, col);
    }

    private void SelectEntireColumnFromHeaderDrag(uint targetCol, uint anchorCol) =>
        PreserveHeaderDragViewport(() => SelectEntireColumnRange(anchorCol, targetCol));

    private void SelectEntireColumnRange(uint anchorCol, uint targetCol)
    {
        var sheet = _session.ActiveSheet.Id;
        var range = GridSelectionNavigationPlanner.CreateWholeColumnsRange(sheet, anchorCol, targetCol);

        // Keep column-header point selection on the shared formula-entry path, as WPF does.
        if (TryApplyFormulaRangeSelection(
                range,
                new CellAddress(sheet, 1, anchorCol),
                new CellAddress(sheet, CellAddress.MaxRow, targetCol)))
            return;

        if (!TryCommitPendingFormulaEdit())
            return;

        ClearSelectedDrawingObject();
        range = MergedSelectionRangePlanner.ExpandToFullyContainMerges(_session.ActiveSheet, range);
        _session.SelectRange(range);
        RefreshTableContextualTab();
        ApplyFormatPainterAfterTargetSelection();
    }

    /// <summary>
    /// Ctrl+clicking a column header adds the whole column as a disjoint SECOND (or later)
    /// selection area instead of collapsing the selection down to just this column, mirroring the
    /// WPF host's AddAdditionalColumnSelection (MainWindow.Selection.cs, R49-render-multiarea-
    /// selection-3-2) for the Avalonia shell (R84-app-mouse-selection-5-1).
    /// </summary>
    private void AddAdditionalColumnSelection(uint col)
    {
        var sheet = _session.ActiveSheet.Id;
        var newRange = GridSelectionNavigationPlanner.CreateWholeColumnsRange(sheet, col, col);
        if (IsFormulaRangeEntryActiveForPointMode() &&
            TryAppendDisjointFormulaPointRange(newRange))
        {
            return;
        }

        if (!TryCommitPendingFormulaEdit())
            return;

        ClearSelectedDrawingObject();
        newRange = MergedSelectionRangePlanner.ExpandToFullyContainMerges(_session.ActiveSheet, newRange);
        var ranges = GridSelectionNavigationPlanner.AppendDisjointSelectionArea(
            _session.SelectedRanges,
            _session.SelectedRange,
            newRange);
        _session.SelectRanges(newRange, ranges, newRange.Start);
        RefreshTableContextualTab();
        ApplyFormatPainterAfterTargetSelection();
    }

    /// <summary>
    /// Opens the row-header context menu (Hide/Unhide Rows, Row Height, Insert/Delete, etc.), built
    /// from the shared neutral <see cref="WorksheetContextMenuPlanner"/> RowSelection plan — the same
    /// plan the Windows host renders.
    /// </summary>
    private void OpenRowHeaderContextMenu(Control anchor)
    {
        var state = WorksheetContextMenuPlanner.ResolveWorksheetState(
            _session.Workbook, _session.ActiveSheet, _session.ActiveCell, _session.SelectedRanges);
        var commands = WorksheetContextMenuPlanner.BuildCommands(WorksheetContextMenuTargetKind.RowSelection, state);
        var ribbonMenu = WorksheetContextMenuRibbonAdapter.ToRibbonMenu(commands);
        BuildWorksheetContextMenu(ribbonMenu, DispatchWorksheetContextMenuCommand).Open(anchor);
    }

    /// <summary>
    /// Opens the column-header context menu (Hide/Unhide Columns, Column Width, Insert/Delete, etc.),
    /// built from the shared neutral ColumnSelection plan.
    /// </summary>
    private void OpenColumnHeaderContextMenu(Control anchor)
    {
        var state = WorksheetContextMenuPlanner.ResolveWorksheetState(
            _session.Workbook, _session.ActiveSheet, _session.ActiveCell, _session.SelectedRanges);
        var commands = WorksheetContextMenuPlanner.BuildCommands(WorksheetContextMenuTargetKind.ColumnSelection, state);
        var ribbonMenu = WorksheetContextMenuRibbonAdapter.ToRibbonMenu(commands);
        BuildWorksheetContextMenu(ribbonMenu, DispatchWorksheetContextMenuCommand).Open(anchor);
    }

    // Row Height / Column Width / AutoFit (Excel parity: Home ▸ Cells ▸ Format and the row/column
    // header right-click menus). Sizing math + the undoable mutation are portable: the session drives
    // the shared SetRowHeight/SetColumnWidth commands and AutoFitSizingService via WorkbookSession.

    /// <summary>
    /// Prompts for a row height in points and applies it to the selected rows via the shared
    /// <c>SetRowHeightCommand</c> (matching the Windows host's Row Height dialog).
    /// </summary>
    private async Task ShowRowHeightDialogAsync()
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        var current = _session.GetSelectedRowHeight();
        var value = await ShowDimensionInputDialogAsync(
            UiText.Get("Remaining_RowHeight"),
            UiText.Get("Remaining_RowHeight2"),
            current,
            WorksheetDimensionKind.RowHeight,
            automationId: "RowHeightValueBox");
        if (value is not { } height)
            return;

        var result = _session.SetSelectedRowsHeight(height);
        if (result.Success)
            RefreshShell(UiText.Format("RowColumn_RowHeightApplied", FormatDimension(height)));
        else
            RefreshShell(result.ErrorMessage ?? UiText.Get("RowColumn_RowHeightFailed"));
    }

    /// <summary>
    /// Prompts for a column width in characters and applies it to the selected columns via the shared
    /// <c>SetColumnWidthCommand</c> (matching the Windows host's Column Width dialog).
    /// </summary>
    private async Task ShowDefaultColumnWidthDialogAsync()
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        var value = await ShowDimensionInputDialogAsync(
            UiText.Get("Remaining_StandardWidth"),
            UiText.Get("Remaining_StandardColumnWidth"),
            _session.GetDefaultColumnWidth(),
            WorksheetDimensionKind.ColumnWidth,
            automationId: "StandardWidthValueBox");
        if (value is not { } width)
            return;

        var result = _session.SetDefaultColumnWidth(width);
        if (result.Success)
            RefreshShell(UiText.Format("RowColumn_ColumnWidthApplied", FormatDimension(width)));
        else
            RefreshShell(result.ErrorMessage ?? UiText.Get("RowColumn_ColumnWidthFailed"));
    }

    private async Task ShowColumnWidthDialogAsync()
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        var current = _session.GetSelectedColumnWidth();
        var value = await ShowDimensionInputDialogAsync(
            UiText.Get("Remaining_ColumnWidth"),
            UiText.Get("Remaining_ColumnWidth2"),
            current,
            WorksheetDimensionKind.ColumnWidth,
            automationId: "ColumnWidthValueBox");
        if (value is not { } width)
            return;

        var result = _session.SetSelectedColumnsWidth(width);
        if (result.Success)
            RefreshShell(UiText.Format("RowColumn_ColumnWidthApplied", FormatDimension(width)));
        else
            RefreshShell(result.ErrorMessage ?? UiText.Get("RowColumn_ColumnWidthFailed"));
    }

    /// <summary>
    /// AutoFits the selected rows' heights to their content using the shared content-based estimate
    /// (AutoFitSizingService — character/line counts, not true glyph metrics).
    /// </summary>
    private void AutoFitSelectedRowHeight()
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        var result = _session.AutoFitSelectedRowHeight();
        RefreshShell(result.Success
            ? UiText.Get("RowColumn_RowHeightAutoFitted")
            : result.ErrorMessage ?? UiText.Get("RowColumn_AutoFitRowFailed"));
    }

    /// <summary>
    /// AutoFits the selected columns' widths to their content using the shared content-based estimate
    /// (AutoFitSizingService — character/line counts, not true glyph metrics).
    /// </summary>
    private void AutoFitSelectedColumnWidth()
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        var result = _session.AutoFitSelectedColumnWidth();
        RefreshShell(result.Success
            ? UiText.Get("RowColumn_ColumnWidthAutoFitted")
            : result.ErrorMessage ?? UiText.Get("RowColumn_AutoFitColumnFailed"));
    }

    private static string FormatDimension(double value) =>
        value.ToString("0.##", CultureInfo.CurrentCulture);

    /// <summary>
    /// Single-numeric-input modal used by the Row Height / Column Width dialogs. Returns the parsed,
    /// validated value, or null on cancel. Validation is delegated to the same portable planner the
    /// WPF row-height and column-width dialogs use.
    /// </summary>
    private async Task<double?> ShowDimensionInputDialogAsync(
        string title,
        string prompt,
        double current,
        WorksheetDimensionKind dimensionKind,
        string automationId)
    {
        double? result = null;
        var dialog = new Window
        {
            Title = title,
            // WPF RowHeightDialog / ColumnWidthDialog are 320x150 *outer* NoResize windows (client
            // height 121): a 16px margin, the label 4px above the stretched box, 12px above the 72px
            // OK/Cancel row. The height follows the content so the inline validation line still fits.
            Width = 320 - WpfNoResizeFrameWidth,
            MinWidth = 320 - WpfNoResizeFrameWidth,
            MaxWidth = 320 - WpfNoResizeFrameWidth,
            MinHeight = 150 - WpfNoResizeClientFrameHeight,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };

        var valueBox = new TextBox
        {
            Text = current.ToString(CultureInfo.InvariantCulture),
            HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 0, 0, 12),
        };
        AvaloniaCompactDialogChrome.ApplyTextBox(valueBox, RowColumnDialogChromeStyle);
        AutomationProperties.SetName(valueBox, title);
        AutomationProperties.SetAutomationId(valueBox, automationId);

        var validationText = new TextBlock();
        AvaloniaCompactDialogChrome.ApplyValidationStatus(validationText, RowColumnDialogChromeStyle);
        validationText.Margin = new Thickness(0, 0, 0, 8);

        var okButton = new Button { Content = UiText.CreateAutomationName(UiText.Get("Common_Ok")), IsDefault = true };
        var cancelButton = new Button { Content = UiText.CreateAutomationName(UiText.Get("Common_Cancel")), IsCancel = true };
        AvaloniaCompactDialogChrome.ApplyButton(okButton, RowColumnDialogChromeStyle, 72, isDefault: true);
        AvaloniaCompactDialogChrome.ApplyButton(cancelButton, RowColumnDialogChromeStyle, 72);
        AutomationProperties.SetAutomationId(okButton, "DimensionDialogOkButton");
        AutomationProperties.SetAutomationId(cancelButton, "DimensionDialogCancelButton");

        void Accept()
        {
            if (!WorksheetDimensionDialogPlanner.TryCreateResult(
                    dimensionKind,
                    valueBox.Text,
                    out var parsed))
            {
                // WPF: an owned modal warning titled with the dialog, then focus back in the box.
                var error = UiText.Get(dimensionKind == WorksheetDimensionKind.RowHeight
                    ? "Remaining_EnterRowHeightFrom0To4095"
                    : "Remaining_EnterColumnWidthFrom0To255");
                RunGuarded(() => ShowDialogWarningAndFocusAsync(dialog, error, valueBox));
                return;
            }

            result = parsed.Value;
            dialog.Close();
        }

        okButton.Click += (_, _) => Accept();
        cancelButton.Click += (_, _) => dialog.Close();
        valueBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Accept();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                dialog.Close();
                e.Handled = true;
            }
        };

        // WPF DialogButtonRowFactory.Create: OK first, then Cancel.
        var buttonRow = AvaloniaCompactDialogChrome.CreateActionRow([okButton, cancelButton]);

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(16),
            Children =
            {
                new TextBlock
                {
                    Text = StripDisplayMnemonic(prompt),
                    FontSize = 12,
                    FontFamily = FormulaBarFontFamily,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 4),
                },
                valueBox,
                validationText,
                buttonRow,
            },
        };
        dialog.Opened += (_, _) =>
        {
            valueBox.Focus();
            valueBox.SelectAll();
        };

        await dialog.ShowDialog(this);
        return result;
    }
}
