using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

using FreeX.App.Presentation.PageLayout;
using FreeX.App.Services;
using Free.Shared.Shell;
using Free.Shared.Shell.Avalonia;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia;

/// <summary>
/// Handlers for ribbon dropdown / split-button menu items that previously fell through to the
/// NoOpRibbonCommand seed because their canonical ids were never bound in the <c>ExtraCommands</c>
/// dictionary (see <c>MainWindow.cs</c>). Each handler reuses an existing shared command / shell
/// method; this file only adds the dispatch glue plus a few small View-tab surfaces (Ruler toggle,
/// Switch Windows, Reset Window Position) that had no shell entry point at all.
/// </summary>
public sealed partial class MainWindow
{
    // ── View ▸ Show ▸ Ruler ─────────────────────────────────────────────────────
    private void ToggleShowRulers()
    {
        if (_isOpening || _isSaving || _session.ViewMode != WorksheetViewMode.PageLayout)
            return;

        if (!TryCommitPendingFormulaEdit())
            return;

        ClearSelectedDrawingObject();
        var showRulers = !_session.IsShowingRulers;
        var result = _session.SetShowRulers(showRulers);
        if (!result.Success)
        {
            ShowEditIssue(result.ErrorMessage ?? UiText.Get("InsertLoc_RulerFailed"));
            return;
        }

        RefreshShell(showRulers ? UiText.Get("RibbonWire_RulerShown") : UiText.Get("RibbonWire_RulerHidden"));
    }

    // ── View ▸ Zoom split-button presets ────────────────────────────────────────
    private void ApplyZoomPercentPreset(int zoomPercent) =>
        ApplyZoomPercent(zoomPercent, UiText.Get("InsertLoc_ZoomFailed"));

    // ── View ▸ Window ▸ Switch Windows ──────────────────────────────────────────
    // Builds a chooser of every visible top-level window and activates the picked one. Self-contained
    // (uses AllTopLevelWindows from MainWindow.WindowManagement.cs) — no shared multi-window service.
    private void ShowSwitchWindowsDialog() => RunGuarded(ShowSwitchWindowsDialogAsync);

    private async Task ShowSwitchWindowsDialogAsync()
    {
        var windows = AllTopLevelWindows.Where(static w => w.IsVisible).ToList();
        if (windows.Count <= 1)
        {
            RefreshShell(UiText.Get("RibbonWire_SwitchWindowsNone"));
            return;
        }

        Window? picked = null;
        var labels = windows
            .Select((window, index) => string.IsNullOrWhiteSpace(window.Title)
                ? UiText.Format("InsertLoc_WindowLabel", index + 1)
                : window.Title!)
            .ToList();
        // The chooser follows the WPF ActivateSheetDialog chooser it is captured against: a labelled
        // 260px list above an [OK][Cancel] row in a 352x380 *outer* NoResize window (the client
        // area drops the Windows caption/frame), all in the 12px dialog font.
        var list = new ListBox
        {
            ItemsSource = labels,
            SelectedIndex = Math.Max(0, windows.FindIndex(window => ReferenceEquals(window, this))),
            SelectionMode = SelectionMode.Single,
            Height = 260,
            Margin = new Thickness(0, 0, 0, 16),
            Background = global::Avalonia.Media.Brushes.White,
        };
        AutomationProperties.SetName(list, UiText.Get("RibbonWire_SwitchWindowsTitle"));
        AutomationProperties.SetAutomationId(list, "SwitchWindowsList");

        var ok = new Button { Content = UiText.Get("Common_Ok"), IsDefault = true };
        var cancel = new Button { Content = UiText.Get("Common_Cancel"), IsCancel = true };
        ApplyDialogButtonChrome(ok, width: 90, isDefault: true);
        ApplyDialogButtonChrome(cancel, width: 90);
        AutomationProperties.SetAutomationId(ok, "SwitchWindowsOkButton");
        AutomationProperties.SetAutomationId(cancel, "SwitchWindowsCancelButton");

        var dialog = new Window
        {
            Title = UiText.Get("RibbonWire_SwitchWindowsTitle"),
            Width = 352 - WpfNoResizeFrameWidth,
            Height = 380 - WpfNoResizeClientFrameHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            CanResize = false,
            FontFamily = FormulaBarFontFamily,
            FontSize = 12,
        };
        AutomationProperties.SetAutomationId(dialog, "SwitchWindowsDialog");

        void Accept()
        {
            if (list.SelectedIndex < 0 || list.SelectedIndex >= windows.Count)
                return;

            picked = windows[list.SelectedIndex];
            dialog.Close();
        }

        list.SelectionChanged += (_, _) => ok.IsEnabled = list.SelectedIndex >= 0;
        list.DoubleTapped += (_, args) =>
        {
            Accept();
            args.Handled = true;
        };
        ok.Click += (_, _) => Accept();
        cancel.Click += (_, _) => dialog.Close();

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(10, 8, 10, 10),
            Children =
            {
                new TextBlock { Text = UiText.Get("RibbonWire_SwitchWindowsTitle") + ":", Margin = new Thickness(0, 0, 0, 4) },
                list,
                AvaloniaCompactDialogChrome.CreateActionRow([ok, cancel]),
            },
        };
        dialog.Opened += (_, _) => list.Focus();
        await dialog.ShowDialog(this);

        if (picked is null)
            return;

        if (picked.WindowState == WindowState.Minimized)
            picked.WindowState = WindowState.Normal;
        picked.Activate();
        RefreshShell(UiText.Get("RibbonWire_SwitchWindowsActivated"));
    }

    // ── View ▸ Window ▸ Reset Window Position ────────────────────────────────────
    private void ResetWindowPosition()
    {
        if (!SideBySideCoordinator.TryGetPairFor(this, out var primary, out var partner))
            return;

        var (workArea, scaling) = GetPrimaryWorkAreaMetrics();
        var (primaryBounds, partnerBounds) = SideBySideLayoutPlanner.Tile(
            AvaloniaWindowBoundsTranslator.PixelsToDips(workArea.Width, scaling),
            AvaloniaWindowBoundsTranslator.PixelsToDips(workArea.Height, scaling));
        var tiles = AvaloniaWindowBoundsTranslator.Translate(
            workArea,
            scaling,
            [primaryBounds, partnerBounds]);

        primary.TileThisWindowToWorkArea(tiles[0]);
        partner.TileThisWindowToWorkArea(tiles[1]);
        RefreshShell(UiText.Get("RibbonWire_WindowPositionReset"));
        RefreshSideBySideRibbonState();
    }

    // ── Formulas ▸ Calculation ▸ Calculate Sheet ─────────────────────────────────
    // Keep the native ribbon alias on the same shared action path as Shift+F9.
    private void CalculateSheet() => CalculateActiveSheet();

    // ── Formulas ▸ Formula Auditing ▸ Remove Arrows submenu ──────────────────────
    private void RemoveFormulaTraceArrowsOfKind(FormulaTraceArrowKind kind)
    {
        var removed = _formulaTraceArrows.RemoveAll(arrow => arrow.Kind == kind);
        if (removed == 0)
        {
            ShowFormulaTraceInfo(UiText.Get(_formulaTraceArrows.Count == 0
                    ? "MainWindowMessage_TraceArrowsNoneToRemove"
                    : "MainWindowMessage_TraceArrowsNoMatchingToRemove"),
                UiText.Get("MainWindow_Content_RemoveArrows"));
            return;
        }

        RefreshShell(kind == FormulaTraceArrowKind.Precedent
            ? UiText.Get("RibbonWire_RemovedPrecedentArrows")
            : UiText.Get("RibbonWire_RemovedDependentArrows"));
    }

    // ── Home ▸ Cells ▸ Insert / Delete sheet rows & columns ──────────────────────
    private void InsertSheetRows()
    {
        ApplyWorksheetStructureResult(
            () => _session.InsertSelectedRows(),
            UiText.Get("RibbonWire_InsertedSheetRows"),
            UiText.Get("RibbonWire_InsertSheetRowsFailed"),
            recalculateWorkbook: true);
    }

    private void InsertSheetColumns()
    {
        ApplyWorksheetStructureResult(
            () => _session.InsertSelectedColumns(),
            UiText.Get("RibbonWire_InsertedSheetColumns"),
            UiText.Get("RibbonWire_InsertSheetColumnsFailed"),
            recalculateWorkbook: true);
    }

    private void DeleteSheetRows()
    {
        ApplyWorksheetStructureResult(
            () => _session.DeleteSelectedRows(),
            UiText.Get("RibbonWire_DeletedSheetRows"),
            UiText.Get("RibbonWire_DeleteSheetRowsFailed"),
            recalculateWorkbook: true);
    }

    private void DeleteSheetColumns()
    {
        ApplyWorksheetStructureResult(
            () => _session.DeleteSelectedColumns(),
            UiText.Get("RibbonWire_DeletedSheetColumns"),
            UiText.Get("RibbonWire_DeleteSheetColumnsFailed"),
            recalculateWorkbook: true);
    }

    // Mirrors the WPF host's ClearFormulaTraceArrowsAfterStructuralEdit invalidation:
    // row/column insert/delete rewrites formulas and shifts cells (RowColumnShiftHelpers) but never
    // touches _formulaTraceArrows itself, so a stale arrow set would silently keep pointing at
    // pre-edit grid coordinates that, after the shift, belong to different cells than the formula's
    // actual (now-moved) precedents/dependents. Excel clears trace arrows outright on a structural
    // edit rather than trying to re-derive them, since the frontier the arrows were expanded from may
    // no longer even resolve to a formula cell; this mirrors that behavior. RefreshShell (called by
    // every caller right after) repaints the overlay, so no separate redraw is needed here.
    private void ClearFormulaTraceArrowsAfterStructuralEdit()
    {
        _formulaTraceArrows.Clear();
    }

    /// <summary>
    /// R76-render-freeze-scroll-4-1: Insert/Delete Rows renumbers every row at or below the edit
    /// point, so if the edit happens AT OR ABOVE the current viewport's top-left anchor
    /// (<see cref="Sheet.ViewTopRow"/>), the same anchor now points at DIFFERENT worksheet
    /// content -- the view visibly jumps even though nothing scrolled. Excel instead keeps the
    /// same content on screen by shifting the anchor by the inserted/deleted row count. Only
    /// applies when the edit is at/above the view; an edit strictly below the view never moves
    /// it. Mirrors the WPF host's ShiftScrollOriginForRowEdit (MainWindow.Viewport.cs); must run
    /// before the RefreshShell() call every caller already makes, since that is what rebuilds the
    /// grid from ActiveSheet.ViewTopRow.
    /// </summary>
    // The origin is passed in because it must be sampled BEFORE the structural edit (see
    // ApplyWorksheetStructureResult), and it is applied through the SESSION rather than
    // Sheet.ViewTopRow: the scroll origin is per-VIEW state that WorkbookSession keeps in
    // _viewViewportOrigins -- so sibling windows on one shared workbook scroll independently -- and
    // reads in preference to the sheet's persisted value. Writing the model directly left that cache
    // holding the pre-edit origin, so the shift was discarded the next time the grid asked the
    // session where the view starts.
    private void ShiftScrollOriginForRowEdit(
        uint editRow,
        int rowDelta,
        uint currentTopRow,
        uint currentLeftCol)
    {
        var newTopRow = WorkbookViewportScrollPlanner.PlanStructuralEditOriginShift(
            currentTopRow,
            editRow,
            rowDelta,
            CellAddress.MaxRow);
        if (newTopRow is not null)
            _session.SetViewportOrigin(newTopRow.Value, currentLeftCol);
    }

    /// <summary>
    /// Column counterpart of <see cref="ShiftScrollOriginForRowEdit"/> for Insert/Delete Columns.
    /// </summary>
    private void ShiftScrollOriginForColEdit(
        uint editCol,
        int colDelta,
        uint currentTopRow,
        uint currentLeftCol)
    {
        var newLeftCol = WorkbookViewportScrollPlanner.PlanStructuralEditOriginShift(
            currentLeftCol,
            editCol,
            colDelta,
            CellAddress.MaxCol);
        if (newLeftCol is not null)
            _session.SetViewportOrigin(currentTopRow, newLeftCol.Value);
    }

    // ── Home ▸ Cells ▸ Format ▸ Lock Cell ────────────────────────────────────────
    private void ToggleSelectedRangeLock()
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        var locked = _session.IsSelectedRangeStartLocked;
        var result = _session.ApplySelectedRangeCompactFormat(new StyleDiff(Locked: !locked), borderPreset: null);
        if (!result.Success)
        {
            ShowEditIssue(result.ErrorMessage ?? UiText.Get("InsertLoc_LockCellFailed"));
            return;
        }

        RefreshShell(!locked ? UiText.Get("RibbonWire_CellLocked") : UiText.Get("RibbonWire_CellUnlocked"));
    }

    // ── Data ▸ Outline ▸ Show / Hide Detail ──────────────────────────────────────
    // Mirrors WPF's blanket ExpandGroupBtn_Click/CollapseGroupBtn_Click (MainWindow.OutlineCommands.cs):
    // pick row vs. column outline based on whether the current selection is a whole-column
    // selection, so grouped columns can be expanded/collapsed from the ribbon too, not just rows.
    // (The per-group +/- boundary toggle that WPF's grid raises via OnOutlineGroupToggleRequested
    // has no Avalonia counterpart yet — the Avalonia shell has no outline-gutter click surface in
    // its grid rendering to wire it to; that remains a separate, grid-rendering-level gap.)
    // MainWindow.OutlineGrid.cs now supplies the Avalonia gutter and routes +/- through the same
    // undo-aware session command path.
    private void ShowOutlineDetail()
    {
        var result = _session.SetSelectedOutlineGroupsCollapsed(collapse: false);
        RefreshShell(result.Success
            ? UiText.Get("RibbonWire_ShownDetail")
            : result.ErrorMessage ?? UiText.Get("RibbonWire_ShowDetailFailed"));
    }

    private void HideOutlineDetail()
    {
        var result = _session.SetSelectedOutlineGroupsCollapsed(collapse: true);
        RefreshShell(result.Success
            ? UiText.Get("RibbonWire_HidDetail")
            : result.ErrorMessage ?? UiText.Get("RibbonWire_HideDetailFailed"));
    }

    // ── Page Layout ▸ Page Setup group quick presets ─────────────────────────────
    private void RegisterPageLayoutRibbonActions(IDictionary<string, Action> commands)
    {
        foreach (var descriptor in PageLayoutRibbonActionPlanner.RibbonActionDescriptors)
            commands[descriptor.CommandId] = CreatePageLayoutRibbonAction(descriptor);
    }

    private Action CreatePageLayoutRibbonAction(PageLayoutRibbonActionDescriptor descriptor) =>
        descriptor.Kind switch
        {
            PageLayoutRibbonActionKind.OpenPageSetupDialog => () => RunGuarded(() => ShowPageSetupDialogAsync(descriptor.PageSetupOpenSource)),
            PageLayoutRibbonActionKind.ShowPageBreaksMenu => ShowPageBreaksMenu,
            PageLayoutRibbonActionKind.ToggleViewGridlines => ToggleShowGridlines,
            PageLayoutRibbonActionKind.TogglePrintGridlines => TogglePrintGridlines,
            PageLayoutRibbonActionKind.ToggleViewHeadings => ToggleShowHeadings,
            PageLayoutRibbonActionKind.TogglePrintHeadings => TogglePrintHeadings,
            PageLayoutRibbonActionKind.ChooseBackground => ChooseSheetBackground,
            PageLayoutRibbonActionKind.DeleteBackground => DeleteSheetBackground,
            PageLayoutRibbonActionKind.SetPrintArea => SetPrintAreaFromSelection,
            PageLayoutRibbonActionKind.ClearPrintArea => ClearPrintArea,
            PageLayoutRibbonActionKind.ApplyMarginsPreset => () => ApplyPageMarginsPreset(descriptor.MarginPreset!.Value),
            PageLayoutRibbonActionKind.ApplyOrientationPreset => () => ApplyPageOrientationPreset(descriptor.OrientationPreset!.Value),
            PageLayoutRibbonActionKind.ApplyPaperSizePreset => () => ApplyPaperSizePreset(descriptor.PaperSizePreset!.Value),
            PageLayoutRibbonActionKind.ApplyPageBreakAction => () => ApplyPageBreakAction(descriptor.PageBreakAction!.Value),
            _ => throw new InvalidOperationException($"Unsupported Page Layout ribbon action: {descriptor.Kind}"),
        };

    private void ApplyPageMarginsPreset(PageLayoutMarginPreset preset)
        => ExecutePageLayoutCommandWithShellRefresh(
            CreatePageLayoutCommandSession().PlanMarginsPreset(preset));

    private void ApplyPageOrientationPreset(PageLayoutOrientationPreset preset)
        => ExecutePageLayoutCommandWithShellRefresh(
            CreatePageLayoutCommandSession().PlanOrientationPreset(preset));

    private void ApplyPaperSizePreset(PageLayoutPaperSizePreset preset)
        => ExecutePageLayoutCommandWithShellRefresh(
            CreatePageLayoutCommandSession().PlanPaperSizePreset(preset));

    private void SetPrintAreaFromSelection()
        => ExecutePageLayoutCommandWithShellRefresh(
            _session.SelectedRanges.Count > 1
                ? CreatePageLayoutCommandSession().PlanSetPrintAreas(_session.SelectedRanges)
                : CreatePageLayoutCommandSession().PlanSetPrintArea(_session.SelectedRange));

    private void ClearPrintArea()
        => ExecutePageLayoutCommandWithShellRefresh(
            CreatePageLayoutCommandSession().PlanClearPrintArea());

    // ── Page Layout ▸ Page Setup ▸ Background (Choose / Delete) ──────────────────
    private void ChooseSheetBackground() => RunGuarded(ChooseSheetBackgroundAsync);

    private async Task ChooseSheetBackgroundAsync()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;

        if (!CanPickInsertObjectFile())
        {
            ShowEditIssue(UiText.Get("RibbonWire_BackgroundUnavailable"));
            return;
        }

        using var lifetime = new InsertObjectPickerLifetime(this);
        var session = _session;
        var target = new PicturePickerTarget(session, session.ActiveSheet, session.SelectedRange.Start,
            session.GetCurrentGroupedEditSheetIds().ToArray(), lifetime);
        if (!IsPicturePickerTargetCurrent(target))
            return;

        var pickerPlan = SheetBackgroundPickerPlanner.BuildOpenPickerPlan();
        using var file = await PickInsertObjectFileAsync(
            AvaloniaFilePickerOpenRequest.FromDescriptors(
                UiText.Get("RibbonWire_BackgroundPickerTitle"),
                pickerPlan.FileTypes));

        if (file is null || !IsPicturePickerTargetCurrent(target))
            return;

        if (!SheetBackgroundPickerPlanner.IsSupportedImagePath(file.Name))
        {
            ShowEditIssue(UiText.Get("RibbonWire_BackgroundUnsupported"));
            return;
        }

        var readResult = await FileByteReadWorkflow.ReadStreamAsync(file.OpenReadAsync, lifetime.Token);
        if (!IsPicturePickerTargetCurrent(target))
            return;
        if (readResult.Outcome == FileByteReadOutcome.Canceled)
            return;
        if (readResult.Outcome == FileByteReadOutcome.Failed)
        {
            ShowEditIssue(UiText.Format("InsertLoc_CouldNotReadImage", readResult.FailureMessage));
            return;
        }

        if (readResult.Outcome == FileByteReadOutcome.Empty)
        {
            ShowEditIssue(UiText.Get("RibbonWire_BackgroundUnsupported"));
            return;
        }

        var imageBytes = readResult.Bytes;
        if (!SheetBackgroundPickerPlanner.TryBuildBackgroundImage(imageBytes, file.Name, out var background)
            || background is null)
        {
            ShowEditIssue(UiText.Get("RibbonWire_BackgroundUnsupported"));
            return;
        }

        ExecutePageLayoutCommandWithShellRefresh(
            CreatePageLayoutCommandSession().PlanSetBackground(background));
    }

    private void DeleteSheetBackground()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;

        ExecutePageLayoutCommandWithShellRefresh(
            CreatePageLayoutCommandSession().PlanClearBackground());
    }
}
