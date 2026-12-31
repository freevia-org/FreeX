using Avalonia.Threading;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation.SheetUI;
using FreeX.App.Presentation.Shell;
using FreeX.Core.Model;
using FreeX.App.Services;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private const double SheetTabNavScrollAmount = 140;
    private const double SheetTabDragThreshold = 4;

    private SheetId? _sheetTabDragId;
    private Point _sheetTabDragStart;
    private int? _sheetTabDragPendingToIndex;
    private IPointer? _sheetTabDragPointer;
    private SheetId? _sheetTabDeferredClickId;
    private bool _sheetTabDragMoved;
    private Point? _sheetTabDragViewportPoint;
    private DispatcherTimer? _sheetTabDragScrollTimer;
    private SheetId? _sheetTabModifierClickSuppressionId;
    private bool _activateSheetDialogOpenOrPending;

    private void BeginSheetTabPointer(SheetId sheetId, PointerPressedEventArgs args)
    {
        // The in-place rename editor owns the pointer while it is open (caret placement, selection).
        if (IsInlineSheetTabRenameActiveFor(sheetId))
            return;

        var point = args.GetCurrentPoint(this);
        if (IsInlineSheetTabRenameActive)
        {
            var modifiers = args.KeyModifiers;
            var contextClick = IsContextClick(point, args);
            if (CommitInlineSheetTabRename(restoreTabFocus: false))
                Dispatcher.UIThread.Post(() =>
                {
                    if (contextClick)
                        HandleSheetTabRightPress(sheetId);
                    else
                        BeginSheetTabPointer(sheetId, modifiers);
                }, DispatcherPriority.Input);
            args.Handled = true;
            return;
        }
        if (IsContextClick(point, args))
        {
            // WPF selects the tab before ContextMenuOpening. Preserve an existing group when the
            // clicked tab is already in it, but make an outside tab current before its menu opens.
            // The refresh rebuilds the tab buttons, so the menu is opened on the refreshed tab.
            if (HandleSheetTabRightPress(sheetId))
                args.Handled = true;
            return;
        }

        if (!point.Properties.IsLeftButtonPressed)
            return;

        if (TryBeginFormulaSheetSpanTabPointer(sheetId, args.KeyModifiers))
        {
            args.Handled = true;
            return;
        }

        if (args.ClickCount >= 2)
        {
            args.Handled = true;
            // WPF f7abb1094f: double-click edits the tab name inline; Rename... keeps the dialog.
            BeginInlineSheetTabRename(sheetId);
            return;
        }

        ClearSheetTabDragState();
        _sheetTabModifierClickSuppressionId = null;
        var hasSelectionModifier = (args.KeyModifiers &
            (KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (!hasSelectionModifier && _session.IsSheetInActiveGroupSelection(sheetId))
        {
            // Defer a plain click on a grouped tab until release. A drag must retain the
            // group even when the pressed tab was not the active sheet.
            _sheetTabDeferredClickId = sheetId;
            args.Handled = true;
        }
        else if (BeginSheetTabPointer(sheetId, args.KeyModifiers))
            args.Handled = true;

        _sheetTabDragId = sheetId;
        _sheetTabDragStart = args.GetPosition(_sheetTabsScroller);
        _sheetTabDragPendingToIndex = null;
        _sheetTabDragPointer = args.Pointer;
        _sheetTabsHost.PointerMoved += SheetTabDragPointerMoved;
        _sheetTabsHost.PointerReleased += SheetTabDragPointerReleased;
        _sheetTabsHost.PointerCaptureLost += SheetTabDragPointerCaptureLost;
        args.Pointer.Capture(_sheetTabsHost);
    }

    private bool BeginSheetTabPointer(SheetId sheetId, KeyModifiers modifiers)
    {
        if (TryBeginFormulaSheetSpanTabPointer(sheetId, modifiers))
            return true;

        var selectRange = modifiers.HasFlag(KeyModifiers.Shift);
        var toggle = modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Meta);
        SelectSheet(sheetId, selectRange, toggle);
        _sheetTabModifierClickSuppressionId = selectRange || toggle ? sheetId : null;
        return selectRange || toggle;
    }

    private bool TryBeginFormulaSheetSpanTabPointer(SheetId sheetId, KeyModifiers modifiers)
    {
        // WPF keeps an existing formula Edit session alive while sheet tabs seed the next
        // cross-sheet point reference. Point mode may be entered afterward with F2, so the
        // shared span planner must see both lifecycle states.
        if (GetFormulaReferenceHighlightEditor() is null ||
            _session.Workbook.GetSheet(sheetId) is not { } clickedSheet)
        {
            return false;
        }

        _formulaRangeEditingSession.ApplySheetTabSelection(
            _session.ActiveSheet.Name,
            clickedSheet.Name,
            modifiers.HasFlag(KeyModifiers.Shift));
        SelectSheet(
            sheetId,
            selectRange: modifiers.HasFlag(KeyModifiers.Shift),
            toggle: modifiers.HasFlag(KeyModifiers.Control) || modifiers.HasFlag(KeyModifiers.Meta));
        _sheetTabModifierClickSuppressionId = sheetId;
        return true;
    }

    private void SheetTabDragPointerMoved(object? sender, PointerEventArgs args)
    {
        if (_sheetTabDragId is not { } draggedId)
            return;

        var point = args.GetCurrentPoint(_sheetTabsHost);
        if (!point.Properties.IsLeftButtonPressed)
        {
            CompleteSheetTabPointerRelease();
            return;
        }

        var viewportPoint = args.GetPosition(_sheetTabsScroller);
        // Discard the previous target when the pointer leaves the tab strip or
        // returns to the dragged tab.
        _sheetTabDragPendingToIndex = null;
        if (Math.Abs(viewportPoint.X - _sheetTabDragStart.X) < SheetTabDragThreshold)
        {
            StopSheetTabDragScrolling();
            return;
        }

        _sheetTabDragMoved = true;
        _sheetTabModifierClickSuppressionId = null;
        _sheetTabDragViewportPoint = viewportPoint;
        if (IsInsideSheetTabViewport(viewportPoint))
            UpdateSheetTabDragTarget(args.GetPosition(_sheetTabsHost), draggedId);
        UpdateSheetTabDragScrolling(viewportPoint);
    }

    private bool IsInsideSheetTabViewport(Point point) =>
        point.X >= 0 && point.X <= _sheetTabsScroller.Viewport.Width &&
        point.Y >= 0 && point.Y <= _sheetTabsScroller.Bounds.Height;

    private void UpdateSheetTabDragTarget(Point current, SheetId draggedId)
    {
        _sheetTabDragPendingToIndex = null;
        var target = FindSheetTabDragTarget(current, draggedId);
        if (target is not { } dragTarget)
            return;

        var fromIndex = FindSheetIndex(draggedId);
        var targetIndex = FindSheetIndex(dragTarget.SheetId);
        var insertAfterTarget = current.X >= dragTarget.Bounds.Left + dragTarget.Bounds.Width / 2;
        var toIndex = SheetTabPointerPlanner.CalculateDropIndex(fromIndex, targetIndex, insertAfterTarget);
        if (fromIndex < 0 || toIndex < 0 || fromIndex == toIndex)
            return;

        _sheetTabDragPendingToIndex = toIndex;
    }

    private void UpdateSheetTabDragScrolling(Point point)
    {
        if (GetSheetTabDragScrollDirection(point) == 0)
        {
            _sheetTabDragScrollTimer?.Stop();
            return;
        }

        if (_sheetTabDragScrollTimer is null)
        {
            _sheetTabDragScrollTimer = new DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(80),
            };
            _sheetTabDragScrollTimer.Tick += (_, _) => ScrollSheetTabsDuringDrag();
            Closed += (_, _) => StopSheetTabDragScrolling();
        }
        _sheetTabDragScrollTimer.Start();
    }

    private int GetSheetTabDragScrollDirection(Point point)
    {
        const double edgeWidth = 24;
        var width = _sheetTabsScroller.Viewport.Width;
        if (width <= 0 || !IsInsideSheetTabViewport(point))
            return 0;
        if (point.X < Math.Min(edgeWidth, width / 2) &&
            SheetTabPointerPlanner.CanScrollLeft(_sheetTabsScroller.Offset.X))
            return -1;
        if (point.X > width - Math.Min(edgeWidth, width / 2) &&
            SheetTabPointerPlanner.CanScrollRight(_sheetTabsScroller.Offset.X,
                _sheetTabsScroller.Extent.Width, width))
            return 1;
        return 0;
    }

    private void ScrollSheetTabsDuringDrag()
    {
        if (_sheetTabDragId is not { } draggedId || _sheetTabDragViewportPoint is not { } point)
        {
            StopSheetTabDragScrolling();
            return;
        }

        var direction = GetSheetTabDragScrollDirection(point);
        if (direction == 0)
        {
            _sheetTabDragScrollTimer?.Stop();
            return;
        }

        var offset = SheetTabPointerPlanner.CalculateHorizontalScrollOffset(
            _sheetTabsScroller.Offset.X, _sheetTabsScroller.Extent.Width,
            _sheetTabsScroller.Viewport.Width, direction * 24);
        _sheetTabsScroller.Offset = new Vector(offset, _sheetTabsScroller.Offset.Y);
        // The scroll presenter updates its visual transform during layout.
        Dispatcher.UIThread.Post(() =>
        {
            if (_sheetTabDragId == draggedId && _sheetTabDragViewportPoint == point &&
                _sheetTabsScroller.TranslatePoint(point, _sheetTabsHost) is { } current)
                UpdateSheetTabDragTarget(current, draggedId);
        }, DispatcherPriority.Background);
    }

    private void StopSheetTabDragScrolling()
    {
        _sheetTabDragScrollTimer?.Stop();
        _sheetTabDragViewportPoint = null;
    }

    private void SheetTabDragPointerReleased(object? sender, PointerReleasedEventArgs args)
    {
        if (_sheetTabDragPointer is not null && args.Pointer != _sheetTabDragPointer)
            return;

        CompleteSheetTabPointerRelease();
    }

    private void CompleteSheetTabPointerRelease()
    {
        var deferredClick = _sheetTabDeferredClickId;
        var draggedId = _sheetTabDragId;
        var moved = _sheetTabDragMoved;
        CommitSheetTabDragDrop();
        ClearSheetTabDragState();
        if (deferredClick is { } clicked && !moved)
            SelectSheet(clicked);

        // A captured drag or deferred click must not be interpreted as a second plain click
        // by the tab button when the pointer is released.
        if (draggedId is { } id && (moved || deferredClick.HasValue))
        {
            _sheetTabModifierClickSuppressionId = id;
            global::Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_sheetTabModifierClickSuppressionId == id)
                    _sheetTabModifierClickSuppressionId = null;
            });
        }
        else
            _sheetTabModifierClickSuppressionId = null;
    }

    private void SheetTabDragPointerCaptureLost(object? sender, PointerCaptureLostEventArgs args)
    {
        // A normal drop already commits and detaches via CompleteSheetTabPointerRelease before
        // Capture(null) can re-raise this event, so reaching here always means capture was
        // revoked out from under an in-progress drag (Alt-Tab, a system dialog/context menu
        // stealing capture, etc.) -- not a completed drop. Abort without committing, mirroring
        // CellSelectionCapturePointerCaptureLost and the pivot-field drag's capture-lost cleanup.
        _sheetTabModifierClickSuppressionId = null;
        ClearSheetTabDragState(releasePointer: false);
    }

    private void CompleteSheetTabClick(SheetId sheetId)
    {
        if (IsInlineSheetTabRenameActive)
            return;

        if (_sheetTabModifierClickSuppressionId == sheetId)
        {
            _sheetTabModifierClickSuppressionId = null;
            return;
        }

        _sheetTabModifierClickSuppressionId = null;
        SelectSheet(sheetId);
    }

    private void CommitSheetTabDragDrop()
    {
        if (_sheetTabDragId is not { } draggedId || _sheetTabDragPendingToIndex is not { } toIndex)
            return;

        if (FindSheetIndex(draggedId) < 0)
            return;

        var fromIndex = FindSheetIndex(draggedId);
        if (fromIndex == toIndex)
            return;

        WorkbookCellEditResult result;
        if (_session.IsSheetInActiveGroupSelection(draggedId))
        {
            // The pointer planner returns a final single-sheet index. The group command
            // expects an insertion boundary in the original workbook order.
            var insertBeforeIndex = toIndex > fromIndex ? toIndex + 1 : toIndex;
            result = _session.MoveOrCopySelectedSheets(draggedId, insertBeforeIndex, createCopy: false);
        }
        else
        {
            if (_session.ActiveSheet.Id != draggedId)
                SelectSheet(draggedId);
            result = _session.MoveActiveSheetTo(toIndex);
        }
        if (!result.Success)
        {
            ShowEditIssue(result.ErrorMessage ?? UiText.Get("ShellLoc_MoveSheetFailed"));
            return;
        }

        RefreshShell(UiText.Format("MoveCopySheet_MovedStatus", _session.ActiveSheet.Name));
    }

    private void ClearSheetTabDragState(bool releasePointer = true)
    {
        StopSheetTabDragScrolling();
        _sheetTabsHost.PointerMoved -= SheetTabDragPointerMoved;
        _sheetTabsHost.PointerReleased -= SheetTabDragPointerReleased;
        _sheetTabsHost.PointerCaptureLost -= SheetTabDragPointerCaptureLost;

        var pointer = _sheetTabDragPointer;
        _sheetTabDragPointer = null;
        _sheetTabDragId = null;
        _sheetTabDragPendingToIndex = null;
        _sheetTabDeferredClickId = null;
        _sheetTabDragMoved = false;
        if (releasePointer)
            pointer?.Capture(null);
    }

    private (SheetId SheetId, Rect Bounds)? FindSheetTabDragTarget(Point position, SheetId draggedId)
    {
        if (_sheetTabsHost.Content is not Panel panel)
            return null;

        foreach (var child in panel.Children)
        {
            if (child is not Button button || button.Tag is not SheetId sheetId || sheetId == draggedId)
                continue;

            if (button.Bounds.Width <= 0 || button.Bounds.Height <= 0)
                continue;

            var origin = button.TranslatePoint(new Point(0, 0), _sheetTabsHost);
            if (origin is not { } topLeft)
                continue;

            var bounds = new Rect(topLeft, button.Bounds.Size);
            if (bounds.Contains(position))
                return (sheetId, bounds);
        }

        return null;
    }

    private int FindSheetIndex(SheetId sheetId)
    {
        for (var index = 0; index < _session.SheetTabs.Count; index++)
            if (_session.SheetTabs[index].Id == sheetId)
                return index;

        return -1;
    }

    private void ScrollSheetTabs(int direction)
    {
        var delta = Math.Sign(direction) * SheetTabNavScrollAmount;
        var offset = SheetTabPointerPlanner.CalculateHorizontalScrollOffset(
            _sheetTabsScroller.Offset.X,
            _sheetTabsScroller.Extent.Width,
            _sheetTabsScroller.Viewport.Width,
            delta);
        _sheetTabsScroller.Offset = new Vector(offset, _sheetTabsScroller.Offset.Y);
        UpdateSheetTabNavigationVisibility();
    }

    private void BeginShowActivateSheetDialogFromSheetNav()
    {
        if (_activateSheetDialogOpenOrPending)
            return;

        _activateSheetDialogOpenOrPending = true;
        RunGuarded(ShowActivateSheetDialogFromSheetNavAsync);
    }

    private async Task ShowActivateSheetDialogFromSheetNavAsync()
    {
        try
        {
            var targets = SheetDialogPlanner.BuildActivateSheetTargets(_session.Workbook);
            // WPF ActivateSheetDialog preselects the first sheet in the list, not the active one.
            var selected = targets.Count > 0 ? targets[0] : null;
            var list = new ListBox
            {
                ItemsSource = targets,
                SelectedItem = selected,
                SelectionMode = SelectionMode.Single,
                // WPF ActivateSheetDialog: the list is exactly 260 tall, 16px above OK/Cancel.
                Height = 260,
                Margin = new Thickness(0, 0, 0, 16),
                Background = Brushes.White,
            };
            AutomationProperties.SetName(list, UiText.Get("ActivateSheet_ListAutomationName"));
            AutomationProperties.SetAutomationId(list, FreeXAutomationIdCatalog.ActivateSheetList);
            AutomationProperties.SetHelpText(list, UiText.Get("ActivateSheet_ListHelpText"));

            var ok = new Button { Content = UiText.Get("Common_Ok"), IsDefault = true, IsEnabled = selected is not null };
            var cancel = new Button { Content = UiText.Get("Common_Cancel"), IsCancel = true };
            ApplyDialogButtonChrome(ok, width: 90, isDefault: true);
            ApplyDialogButtonChrome(cancel, width: 90);
            AutomationProperties.SetName(ok, UiText.Get("ActivateSheet_OkAutomationName"));
            AutomationProperties.SetAutomationId(ok, FreeXAutomationIdCatalog.ActivateSheetOkButton);
            AutomationProperties.SetHelpText(ok, UiText.Get("ActivateSheet_OkHelpText"));
            AutomationProperties.SetName(cancel, UiText.Get("ActivateSheet_CancelAutomationName"));
            AutomationProperties.SetAutomationId(cancel, FreeXAutomationIdCatalog.ActivateSheetCancelButton);
            AutomationProperties.SetHelpText(cancel, UiText.Get("ActivateSheet_CancelHelpText"));

            var dialog = new Window
            {
                Title = UiText.Get("ActivateSheet_Title"),
                // WPF: 352x380 NoResize (outer size); the client area drops the caption/frame.
                Width = 352 - WpfNoResizeFrameWidth,
                Height = 380 - WpfNoResizeClientFrameHeight,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                // WPF dialogs inherit the 12px UI font; the Avalonia window default is 14px.
                FontFamily = FormulaBarFontFamily,
                FontSize = 12,
            };
            void Accept()
            {
                if (list.SelectedItem is not SheetDialogTarget target)
                    return;

                dialog.Close();
                _session.SelectSheet(target.SheetId);
                RefreshShell(UiText.Format("MainLoc_SelectedX", _session.ActiveSheet.Name));
            }

            list.SelectionChanged += (_, _) => ok.IsEnabled = list.SelectedItem is SheetDialogTarget;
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
                    new TextBlock { Text = UiText.Get("ActivateSheet_Title") + ":", Margin = new Thickness(0, 0, 0, 4) },
                    list,
                    AvaloniaCompactDialogChrome.CreateActionRow([ok, cancel]),
                },
            };
            dialog.Opened += (_, _) => list.Focus();
            await dialog.ShowDialog(this);
        }
        finally
        {
            _activateSheetDialogOpenOrPending = false;
        }
    }

    private void HandleSheetTabNavigationPointerPressed(Button button, PointerPressedEventArgs args)
    {
        var point = args.GetCurrentPoint(button);
        if (!IsContextClick(point, args))
            return;

        args.Handled = true;
        BeginShowActivateSheetDialogFromSheetNav();
    }
}
