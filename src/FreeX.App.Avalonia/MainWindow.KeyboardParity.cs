using Free.Shared.Shell;
using System.Runtime.InteropServices;

using Avalonia.Controls;
using Avalonia.Input;

using FreeX.App.Presentation;
using FreeX.App.Presentation.Backstage;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Charts.Editing;
using FreeX.App.Presentation.Editing;
using FreeX.App.Presentation.FormatCells;
using FreeX.App.Presentation.GridInteraction;
using FreeX.App.Presentation.Shell;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using CellHAlign = FreeX.Core.Model.HorizontalAlignment;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    internal enum AvaloniaLocalShortcut
    {
        SelectCurrentRegion,
        ToggleExtendSelection,
        ToggleAddSelection,
        InsertCells,
        DeleteCells,
    }

    internal readonly record struct AvaloniaLocalShortcutRule(
        Key Key,
        KeyModifiers Modifiers,
        AvaloniaLocalShortcut Shortcut);

    internal static IReadOnlyList<AvaloniaLocalShortcutRule> AvaloniaLocalShortcutRules { get; } =
    [
        R(Key.D8, CtrlShift, AvaloniaLocalShortcut.SelectCurrentRegion),
        R(Key.F8, None, AvaloniaLocalShortcut.ToggleExtendSelection),
        R(Key.F8, Shift, AvaloniaLocalShortcut.ToggleAddSelection),
        R(Key.OemPlus, Ctrl, AvaloniaLocalShortcut.InsertCells),
        R(Key.OemPlus, CtrlShift, AvaloniaLocalShortcut.InsertCells),
        R(Key.OemMinus, Ctrl, AvaloniaLocalShortcut.DeleteCells),
        // R140-avalonia-missing-ctrl-numpad-insert-delete-cells: the numeric-keypad rows of the same
        // Excel shortcuts. WPF's KeyboardShortcutMatcher.IsCtrlPlus/IsCtrlMinus (src/FreeX.App.Host/
        // KeyboardShortcutMatcher.cs) match Key.Add/Key.Subtract alongside Key.OemPlus/Key.OemMinus,
        // but only for the plain-Ctrl chord -- WPF's Ctrl+Shift row is OemPlus-only (no Ctrl+Shift+Add
        // alias), so this mirrors that exactly rather than adding a third rule here.
        R(Key.Add, Ctrl, AvaloniaLocalShortcut.InsertCells),
        R(Key.Subtract, Ctrl, AvaloniaLocalShortcut.DeleteCells),
    ];

    private ExcelSelectionMode _keyboardSelectionMode;

    internal static bool HasReorderModifier(KeyModifiers modifiers, bool isMacOS) =>
        modifiers.HasFlag(KeyModifiers.Control) || isMacOS && modifiers.HasFlag(KeyModifiers.Meta);

    /// <summary>
    /// Windows copies on Ctrl+drag (fill handle and selection move). On macOS Ctrl+click is the
    /// context click and Option is the platform's copy-drag modifier, so Option copies there too.
    /// </summary>
    internal static bool IsCellDragCopyModifier(KeyModifiers modifiers) =>
        modifiers.HasFlag(KeyModifiers.Control) ||
        OperatingSystem.IsMacOS() && modifiers.HasFlag(KeyModifiers.Alt);

    /// <summary>Ctrl+Enter commits a comment/note editor on Windows; Cmd+Enter is the macOS equivalent.</summary>
    internal static bool IsCommandEnterCommit(KeyEventArgs e) =>
        e.Key == Key.Enter &&
        (e.KeyModifiers == KeyModifiers.Control ||
         OperatingSystem.IsMacOS() && e.KeyModifiers == KeyModifiers.Meta);

    /// <summary>Ctrl+wheel zooms on Windows; macOS Office zooms on Cmd+wheel (Ctrl still works).</summary>
    internal static bool IsWheelZoomModifier(KeyModifiers modifiers) =>
        modifiers.HasFlag(KeyModifiers.Control) ||
        OperatingSystem.IsMacOS() && modifiers.HasFlag(KeyModifiers.Meta);

    private bool ShouldHandleEscapeLocallyBeforeFormulaPointMode(Key key) =>
        key == Key.Escape &&
        (_keyboardSelectionMode != ExcelSelectionMode.Normal ||
         _ribbonKeyTipSession.IsActive ||
         _ribbonKeyTipsVisible ||
         _backstageOverlay.IsVisible);

    private static bool TryResolveApplicationShortcut(
        Key key,
        KeyModifiers modifiers,
        out KeyboardCommandShortcut shortcut)
    {
        shortcut = default;
        if (TryMapMacExcelShortcutAlias(OperatingSystem.IsMacOS(), key, modifiers, out var aliasKey, out var aliasModifiers))
        {
            key = aliasKey;
            modifiers = aliasModifiers;
        }

        if (TryGetWorkbookShortcutKey(key, out var shortcutKey) &&
            WorkbookKeyboardShortcutCatalog.TryGetApplicationCommand(
                shortcutKey,
                ToWorkbookShortcutModifiers(modifiers),
                out shortcut))
        {
            return true;
        }

        // Excel for Mac documents Cmd+T (alongside Ctrl+T) for Create Table; the shared catalog only
        // carries the Windows Ctrl chord, so project that one Cmd chord here.
        if (OperatingSystem.IsMacOS() && key == Key.T && modifiers == KeyModifiers.Meta)
        {
            shortcut = KeyboardCommandShortcut.CreateTable;
            return true;
        }

        shortcut = default;
        return false;
    }

    private static AvaloniaLocalShortcutRule R(
        Key key,
        KeyModifiers modifiers,
        AvaloniaLocalShortcut shortcut) => new(key, modifiers, shortcut);

    private static bool TryResolveAvaloniaLocalShortcut(
        Key key,
        KeyModifiers modifiers,
        out AvaloniaLocalShortcut shortcut)
    {
        foreach (var rule in AvaloniaLocalShortcutRules)
        {
            if (rule.Key != key || rule.Modifiers != modifiers)
                continue;

            shortcut = rule.Shortcut;
            return true;
        }

        shortcut = default;
        return false;
    }

    private void WorkbookWindowSwitch_KeyDown(object? sender, KeyEventArgs args)
    {
        // TopLevel's default Tab traversal runs before our bubbling window handler. Workbook
        // cycling must win even when a text box or toolbar control currently has focus.
        if (args.Handled || args.Key != Key.Tab ||
            args.KeyModifiers is not (KeyModifiers.Control or (KeyModifiers.Control | KeyModifiers.Shift)) ||
            IsKeyForOpenBackstage())
        {
            return;
        }

        SwitchWorkbookWindow(forward: args.KeyModifiers == KeyModifiers.Control);
        args.Handled = true;
    }

    private bool TryHandleWorkbookWindowSwitchShortcut(KeyEventArgs args)
    {
        // WPF returns before workbook shortcuts when a TextBox or ComboBox owns focus. Let its
        // editor/navigation behavior handle Ctrl+Tab and Ctrl+F6 too.
        if (IsTextEditingEventSource(args) ||
            args.Key is not (Key.F6 or Key.Tab) ||
            args.KeyModifiers is not (KeyModifiers.Control or (KeyModifiers.Control | KeyModifiers.Shift)))
        {
            return false;
        }

        args.Handled = true;
        SwitchWorkbookWindow(forward: args.KeyModifiers == KeyModifiers.Control);
        return true;
    }

    private const KeyModifiers None = KeyModifiers.None;
    private const KeyModifiers Ctrl = KeyModifiers.Control;
    private const KeyModifiers Shift = KeyModifiers.Shift;
    private const KeyModifiers Alt = KeyModifiers.Alt;
    private const KeyModifiers CtrlShift = KeyModifiers.Control | KeyModifiers.Shift;
    private const KeyModifiers CtrlAlt = KeyModifiers.Control | KeyModifiers.Alt;
    private const KeyModifiers AltShift = KeyModifiers.Alt | KeyModifiers.Shift;
    private const KeyModifiers CtrlAltShift = KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Shift;

    private async Task<bool> TryHandleApplicationOrLocalShortcutAsync(KeyEventArgs args)
    {
        // WPF handles the Ctrl+F1 ribbon toggle before its text-box focus check, so it also works
        // while a cell/formula editor has focus.
        if (IsToggleRibbonVisibilityShortcut(args.Key, args.KeyModifiers))
        {
            args.Handled = true;
            ToggleRibbonVisibility();
            return true;
        }

        // The formula bar expansion shortcut also applies while the bar has keyboard focus.
        if (TryResolveApplicationShortcut(args.Key, args.KeyModifiers, out var focusedShortcut) &&
            focusedShortcut == KeyboardCommandShortcut.ToggleFormulaBarExpansion)
        {
            args.Handled = true;
            ToggleFormulaBarExpansion();
            return true;
        }

        if (TryHandleFocusedEditorShortcut(args))
            return true;

        // Shift+Backspace collapses the worksheet selection without clearing a cell.
        // Leave selected drawing objects alone, as for plain Backspace.
        if (args.Key == Key.Back && args.KeyModifiers == KeyModifiers.Shift && !IsTextEditingEventSource(args))
        {
            args.Handled = true;
            if ((_selectedDrawingObjectKind is null || _selectedDrawingObjectId is null) && TryCommitPendingFormulaEdit())
            {
                ClearSelectionExtensionState();
                var active = _session.ActiveCell;
                _session.SelectAnchoredRange(active, active);
                RefreshShell(UiText.Get("MainLoc_Ready"));
            }
            return true;
        }

        // Mac Excel uses Cmd+Option+arrows for the corresponding outside edge.
        if (!IsTextEditingEventSource(args) &&
            GetMacBorderPreset(OperatingSystem.IsMacOS(), args.Key, args.KeyModifiers) is { } borderPreset)
        {
            args.Handled = true;
            ApplySelectedRangeBorderPreset(borderPreset);
            return true;
        }

        // Excel for Mac uses Cmd+E and Cmd+L for alignment, and Cmd+Shift+R for Sort.
        // Resolve these before the shared Windows shortcuts, where Ctrl+E is Flash Fill.
        if (!IsTextEditingEventSource(args) &&
            GetMacWorksheetCommand(OperatingSystem.IsMacOS(), args.Key, args.KeyModifiers) is { } macCommand)
        {
            args.Handled = true;
            switch (macCommand)
            {
                case MacWorksheetCommand.AlignCenter:
                    ApplySelectedRangeHorizontalAlignment(CellHAlign.Center);
                    break;
                case MacWorksheetCommand.AlignLeft:
                    ApplySelectedRangeHorizontalAlignment(CellHAlign.Left);
                    break;
                case MacWorksheetCommand.Sort:
                    await ShowSortDialogAsync();
                    break;
            }
            return true;
        }

        // Excel for Mac: Control+U edits the active cell (underline is Cmd+U there), so the Windows
        // Ctrl+U underline chord is not routed on macOS.
        if (!IsTextEditingEventSource(args) &&
            TryMapMacExcelShortcutAlias(OperatingSystem.IsMacOS(), args.Key, args.KeyModifiers, out var editKey, out var editModifiers) &&
            editKey == Key.F2 && editModifiers == KeyModifiers.None)
        {
            args.Handled = true;
            BeginActiveCellEditFromKeyboard();
            return true;
        }

        if (_keyboardSelectionMode != ExcelSelectionMode.Normal &&
            args.Key == Key.Escape &&
            args.KeyModifiers == KeyModifiers.None)
        {
            _keyboardSelectionMode = ExcelSelectionMode.Normal;
            args.Handled = true;
            RefreshShell(UiText.Get(ExcelSelectionModePlanner.StatusBarModeResourceKey(_keyboardSelectionMode)));
            return true;
        }

        // Route the shared workbook catalog before the worksheet-navigation fallback. This is what
        // lets non-command-modifier aliases such as Shift+F12, Shift+Insert, and Alt+Backspace reach
        // the same production handlers as Ctrl+S, Ctrl+V, and Ctrl+Z.
        if (!IsTextEditingEventSource(args) && await TryHandleWorkbookShortcutRouteAsync(args))
            return true;

        // WPF keeps plain F12 as a local Save As command, separate from the shared Shift+F12
        // Save route. X11 may report Shift+F12 as the logical F24 key, so use the physical-key
        // normalization here as well as in the shared route dispatcher.
        var effectiveShortcut = GetEffectiveWorkbookShortcut(args);
        if (!IsTextEditingEventSource(args) &&
            effectiveShortcut.Key == Key.F12 &&
            effectiveShortcut.Modifiers == KeyModifiers.None)
        {
            args.Handled = true;
            await SaveWorkbookAsAsync();
            return true;
        }

        if (!TryResolveApplicationShortcut(args.Key, args.KeyModifiers, out var shortcut))
        {
            if (!TryResolveAvaloniaLocalShortcut(args.Key, args.KeyModifiers, out var localShortcut) ||
                IsTextEditingEventSource(args))
            {
                return false;
            }

            args.Handled = true;
            switch (localShortcut)
            {
                case AvaloniaLocalShortcut.SelectCurrentRegion:
                    SelectCurrentRegionOrAll();
                    break;
                case AvaloniaLocalShortcut.ToggleExtendSelection:
                    ToggleKeyboardSelectionMode(FreeKeyModifiers.None);
                    break;
                case AvaloniaLocalShortcut.ToggleAddSelection:
                    ToggleKeyboardSelectionMode(FreeKeyModifiers.Shift);
                    break;
                case AvaloniaLocalShortcut.InsertCells:
                    if (_session.HasPendingClipboardMarquee)
                        await InsertCopiedCellsAsync();
                    else
                        await ShowInsertCellsDialogAsync();
                    break;
                case AvaloniaLocalShortcut.DeleteCells:
                    await ShowDeleteCellsDialogAsync();
                    break;
            }

            return true;
        }

        if (IsTextEditingEventSource(args))
        {
            return false;
        }

        args.Handled = true;
        switch (shortcut)
        {
            case KeyboardCommandShortcut.CreateTable:
                await InsertTableFromSelectionAsync();
                break;
            case KeyboardCommandShortcut.InsertCurrentDate:
                InsertCurrentDateOrTime(insertTime: false);
                break;
            case KeyboardCommandShortcut.InsertCurrentTime:
                InsertCurrentDateOrTime(insertTime: true);
                break;
            case KeyboardCommandShortcut.ToggleOutlineSymbols:
                ToggleOutlineSymbolsShortcut();
                break;
            case KeyboardCommandShortcut.PasteName:
                await ShowPasteNamesDialogAsync();
                break;
            case KeyboardCommandShortcut.NameManager:
                await ShowNameManagerDialogAsync();
                break;
            case KeyboardCommandShortcut.CreateNamesFromSelection:
                await ShowCreateNamesFromSelectionDialogAsync();
                break;
            case KeyboardCommandShortcut.SpellCheck:
                await ShowSpellingDialogAsync();
                break;
            case KeyboardCommandShortcut.RestoreWorkbookWindow:
                RestoreWorkbookWindow();
                break;
            case KeyboardCommandShortcut.MoveWorkbookWindow:
                BeginNativeWindowCommand(NativeSystemMove);
                break;
            case KeyboardCommandShortcut.SizeWorkbookWindow:
                BeginNativeWindowCommand(NativeSystemSize);
                break;
            case KeyboardCommandShortcut.SwitchToNextWorkbookWindow:
                SwitchWorkbookWindow(forward: true);
                break;
            case KeyboardCommandShortcut.SwitchToPreviousWorkbookWindow:
                SwitchWorkbookWindow(forward: false);
                break;
            case KeyboardCommandShortcut.MinimizeWorkbookWindow:
                WindowState = WindowState.Minimized;
                break;
            case KeyboardCommandShortcut.MaximizeOrRestoreWorkbookWindow:
                WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
                break;
            case KeyboardCommandShortcut.RebuildDependenciesAndCalculate:
                CalculateFull();
                break;
            case KeyboardCommandShortcut.OpenErrorChecking:
                await CheckFormulaErrorsAsync();
                break;
            case KeyboardCommandShortcut.ToggleFormulaBarExpansion:
                ToggleFormulaBarExpansion();
                break;
            case KeyboardCommandShortcut.ToggleFilter:
                ToggleAutoFilter();
                break;
            case KeyboardCommandShortcut.ToggleTableTotalRow:
                ToggleActiveTableTotalRow();
                break;
            case KeyboardCommandShortcut.ReapplyFilter:
                ReapplyCurrentFilterSort();
                break;
            case KeyboardCommandShortcut.QuickAnalysis:
                await ShowQuickAnalysisDialogAsync();
                break;
            case KeyboardCommandShortcut.InsertEmbeddedChart:
                InsertChartFromSelection(ChartType.Column);
                break;
            case KeyboardCommandShortcut.ToggleRibbonVisibility:
                ToggleRibbonCollapsed();
                break;
            case KeyboardCommandShortcut.InsertChartSheet:
                InsertChartSheetFromSelection();
                break;
            case KeyboardCommandShortcut.GroupSelection:
                GroupSelectedRows();
                break;
            case KeyboardCommandShortcut.UngroupSelection:
                UngroupSelection();
                break;
            case KeyboardCommandShortcut.OpenFormatCellsFont:
                await ShowFormatCellsDialogAsync(FormatCellsEntryPoint.FontShortcut);
                break;
            case KeyboardCommandShortcut.NewNote:
                await ShowNewNoteDialogAsync();
                break;
            case KeyboardCommandShortcut.NewThreadedComment:
                await ShowNewThreadedCommentDialogAsync();
                break;
            case KeyboardCommandShortcut.ZoomIn:
                ApplyZoomPercent(_session.ZoomPercent + StatusBarZoomSliderPlanner.ZoomStepPercent, UiText.Get("InsertLoc_ZoomFailed"));
                break;
            case KeyboardCommandShortcut.ZoomOut:
                ApplyZoomPercent(_session.ZoomPercent - StatusBarZoomSliderPlanner.ZoomStepPercent, UiText.Get("InsertLoc_ZoomFailed"));
                break;
            case KeyboardCommandShortcut.CopyFormulaFromAbove:
                CopyFromAbove(CopyFromAboveMode.FormulaOrContent);
                break;
            case KeyboardCommandShortcut.CopyValueFromAbove:
                CopyFromAbove(CopyFromAboveMode.Value);
                break;
            case KeyboardCommandShortcut.ScrollActiveCellIntoView:
                ScrollActiveCellIntoView();
                break;
            case KeyboardCommandShortcut.CycleSelectionCorner:
                CycleSelectionCorner();
                break;
            case KeyboardCommandShortcut.NextSelectionArea:
                MoveToSelectionArea(forward: true);
                break;
            case KeyboardCommandShortcut.PreviousSelectionArea:
                MoveToSelectionArea(forward: false);
                break;
            case KeyboardCommandShortcut.SelectDirectPrecedents:
                SelectFormulaAuditCells(selectDependents: false, includeTransitive: false);
                break;
            case KeyboardCommandShortcut.SelectDirectDependents:
                SelectFormulaAuditCells(selectDependents: true, includeTransitive: false);
                break;
            case KeyboardCommandShortcut.SelectAllPrecedents:
                SelectFormulaAuditCells(selectDependents: false, includeTransitive: true);
                break;
            case KeyboardCommandShortcut.SelectAllDependents:
                SelectFormulaAuditCells(selectDependents: true, includeTransitive: true);
                break;
            case KeyboardCommandShortcut.ClearSelectionAndEdit:
                ClearSelectionAndEdit();
                break;
            case KeyboardCommandShortcut.CloseWorkbook:
                await CloseWorkbookAsync();
                break;
            case KeyboardCommandShortcut.OpenActiveDropdown:
                OpenActiveDropdown();
                break;
        }

        return true;
    }

    internal static int? GetMacAdjacentSheetDirection(bool isMacOS, Key key, KeyModifiers modifiers) =>
        isMacOS && modifiers == KeyModifiers.Alt
            ? key switch
            {
                Key.Left => -1,
                Key.Right => 1,
                _ => null
            }
            : null;

    internal static CellBorderPreset? GetMacBorderPreset(bool isMacOS, Key key, KeyModifiers modifiers) =>
        (isMacOS, key, modifiers) switch
        {
            (true, Key.Up, KeyModifiers.Meta | KeyModifiers.Alt) => CellBorderPreset.Top,
            (true, Key.Right, KeyModifiers.Meta | KeyModifiers.Alt) => CellBorderPreset.Right,
            (true, Key.Down, KeyModifiers.Meta | KeyModifiers.Alt) => CellBorderPreset.Bottom,
            (true, Key.Left, KeyModifiers.Meta | KeyModifiers.Alt) => CellBorderPreset.Left,
            (true, Key.D0, KeyModifiers.Meta | KeyModifiers.Alt) => CellBorderPreset.Outside,
            (true, Key.OemMinus, KeyModifiers.Meta | KeyModifiers.Alt) => CellBorderPreset.ClearOutside,
            _ => null
        };

    internal enum MacWorksheetCommand { AlignCenter, AlignLeft, Sort }

    internal static MacWorksheetCommand? GetMacWorksheetCommand(bool isMacOS, Key key, KeyModifiers modifiers) =>
        !isMacOS ? null : (key, modifiers) switch
        {
            (Key.E, KeyModifiers.Meta) => MacWorksheetCommand.AlignCenter,
            (Key.L, KeyModifiers.Meta) => MacWorksheetCommand.AlignLeft,
            (Key.R, KeyModifiers.Meta | KeyModifiers.Shift) => MacWorksheetCommand.Sort,
            _ => null
        };

    internal static bool IsMacSelectVisibleCellsOnlyShortcut(bool isMacOS, Key key, KeyModifiers modifiers) =>
        isMacOS && modifiers == (KeyModifiers.Meta | KeyModifiers.Shift) &&
        key is Key.D8 or Key.Multiply;

    internal static bool IsMacDefineNameShortcut(bool isMacOS, Key key, KeyModifiers modifiers) =>
        isMacOS && key == Key.F3 && modifiers == KeyModifiers.Meta;

    internal static FreeXBackstagePaneId? GetMacWorkbookPaneShortcut(bool isMacOS, Key key, KeyModifiers modifiers)
    {
        if (!isMacOS || modifiers != (KeyModifiers.Meta | KeyModifiers.Shift))
            return null;

        return key switch
        {
            Key.P => FreeXBackstagePaneId.New,
            Key.S => FreeXBackstagePaneId.SaveAs,
            _ => null
        };
    }

    private readonly record struct EffectiveWorkbookShortcut(Key Key, KeyModifiers Modifiers);

    private static EffectiveWorkbookShortcut GetEffectiveWorkbookShortcut(KeyEventArgs args) =>
        NormalizeWorkbookShortcut(args.Key, args.PhysicalKey, args.KeyModifiers);

    private static Key NormalizeWorkbookShortcutKey(Key key, PhysicalKey physicalKey) =>
        NormalizeWorkbookShortcut(key, physicalKey, KeyModifiers.None).Key;

    /// <summary>
    /// Excel for Mac documents Cmd-based chords for commands whose Windows chord uses Ctrl/Alt and
    /// which the shared catalog carries only in Windows form. Maps those Mac chords onto the
    /// Windows chord the shared catalog already routes (Cmd+Y Redo, Ctrl+Cmd+V Paste Special,
    /// Cmd+Shift+F Filter, Cmd+; current time, Cmd+Shift+K/J Group/Ungroup, Control+U Edit cell,
    /// Cmd+Shift+F3 Create names). Control+Shift+U (formula bar) and Control+Q (Quick Analysis) are the
    /// same physical chords on Mac Excel, so they need no alias; Cmd+Q stays Quit. The Windows chords
    /// stay live; chords with no clear Mac Excel equivalent are left alone.
    /// </summary>
    internal static bool TryMapMacExcelShortcutAlias(
        bool isMacOS,
        Key key,
        KeyModifiers modifiers,
        out Key mappedKey,
        out KeyModifiers mappedModifiers)
    {
        mappedKey = key;
        mappedModifiers = modifiers;
        if (!isMacOS)
            return false;

        (Key Key, KeyModifiers Modifiers)? mapped = (key, modifiers) switch
        {
            (Key.Y, KeyModifiers.Meta) => (Key.Y, KeyModifiers.Control),
            (Key.V, KeyModifiers.Control | KeyModifiers.Meta) => (Key.V, KeyModifiers.Meta | KeyModifiers.Alt),
            (Key.F, KeyModifiers.Meta | KeyModifiers.Shift) => (Key.L, KeyModifiers.Control | KeyModifiers.Shift),
            (Key.H, KeyModifiers.Meta | KeyModifiers.Shift) => (Key.H, KeyModifiers.Control),
            (Key.OemSemicolon, KeyModifiers.Meta) => (Key.OemSemicolon, KeyModifiers.Control | KeyModifiers.Shift),
            (Key.K, KeyModifiers.Meta | KeyModifiers.Shift) => (Key.Right, KeyModifiers.Alt | KeyModifiers.Shift),
            (Key.J, KeyModifiers.Meta | KeyModifiers.Shift) => (Key.Left, KeyModifiers.Alt | KeyModifiers.Shift),
            // Control+U = Edit cell (Cmd+U stays Underline through the native-menu chord).
            (Key.U, KeyModifiers.Control) => (Key.F2, KeyModifiers.None),
            // Cmd+Shift+F3 = Create names from selection.
            (Key.F3, KeyModifiers.Meta | KeyModifiers.Shift) => (Key.F3, KeyModifiers.Control | KeyModifiers.Shift),
            // Cmd+Shift+F2 opens a threaded comment in Excel for Mac.
            (Key.F2, KeyModifiers.Meta | KeyModifiers.Shift) => (Key.F2, KeyModifiers.Control | KeyModifiers.Shift),
            _ => null
        };
        if (mapped is not { } value)
            return false;

        mappedKey = value.Key;
        mappedModifiers = value.Modifiers;
        return true;
    }

    private static EffectiveWorkbookShortcut NormalizeWorkbookShortcut(
        Key key,
        PhysicalKey physicalKey,
        KeyModifiers modifiers)
    {
        if (TryMapMacExcelShortcutAlias(OperatingSystem.IsMacOS(), key, modifiers, out var aliasKey, out var aliasModifiers))
            return new EffectiveWorkbookShortcut(aliasKey, aliasModifiers);

        if (physicalKey == PhysicalKey.F12)
            return new EffectiveWorkbookShortcut(Key.F12, modifiers);

        // On Linux/X11, Shift+F12 can arrive as its shifted logical keysym F24 while Avalonia
        // leaves PhysicalKey unset. Only use that compatibility alias when Shift is present and
        // no physical key contradicts it; an explicit physical F24 is a genuine F24 key and must
        // never be allowed to invoke the workbook's Shift+F12 Save route.
        if (key == Key.F24 &&
            physicalKey == PhysicalKey.None &&
            modifiers.HasFlag(KeyModifiers.Shift))
        {
            return new EffectiveWorkbookShortcut(Key.F12, modifiers);
        }

        return new EffectiveWorkbookShortcut(key, modifiers);
    }

    private bool TryHandleFocusedEditorShortcut(KeyEventArgs args)
    {
        var macReferenceCycle = FormulaBarAvaloniaInputAdapter.IsMacReferenceCycleShortcut(
            args.Key, args.KeyModifiers, OperatingSystem.IsMacOS());
        if (!macReferenceCycle && args.Key is not (Key.Escape or Key.F4 or Key.F8 or Key.Enter) ||
            args.Key == Key.Enter && args.KeyModifiers != KeyModifiers.Alt)
        {
            return false;
        }

        if (_inlineCellEditor is { } editor && _inlineCellEditAddress is { } address &&
            (!macReferenceCycle || editor.IsKeyboardFocusWithin || HasActiveFormulaPointMode))
        {
            InlineCellEditor_KeyDown(address, editor, args);
            if (!args.Handled && args.Key == Key.F4 && args.KeyModifiers == KeyModifiers.None)
                args.Handled = true;
            return args.Handled;
        }

        if (!_formulaBox.IsFocused)
            return false;

        FormulaBox_KeyDown(_formulaBox, args);
        if (!args.Handled && args.Key == Key.F4 && args.KeyModifiers == KeyModifiers.None)
            args.Handled = true;
        return args.Handled;
    }

    private void ToggleKeyboardSelectionMode(FreeKeyModifiers modifiers)
    {
        if (!ExcelSelectionModePlanner.TryToggle(
                ExcelSelectionKey.F8,
                modifiers,
                _keyboardSelectionMode,
                out var next))
        {
            return;
        }

        _keyboardSelectionMode = next;
        if (next != ExcelSelectionMode.Normal)
            _endMode = false;
        RefreshShell(UiText.Get(ExcelSelectionModePlanner.StatusBarModeResourceKey(next)));
    }

    private void AddOrExtendDisjointSelection(CellAddress target, bool extendSelection)
    {
        var sheet = _session.ActiveSheet;
        var primaryRange = _session.SelectedRange;
        var merge = !extendSelection && sheet.MergedRegions.Count > 0
            ? sheet.GetMergeRegion(target)
            : null;
        var anchor = _session.ActiveCell;
        if (!extendSelection)
            anchor = merge?.Start ?? target;
        else if (_selectionExtensionAnchor is { } existingAnchor && primaryRange.Contains(existingAnchor))
            anchor = existingAnchor;

        var cursor = merge?.End ?? target;

        _selectionExtensionAnchor = anchor;
        _selectionExtensionCursor = cursor;
        var activeRange = MergedSelectionRangePlanner.ExpandToFullyContainMerges(sheet, new GridRange(anchor, cursor));
        var areas = GridSelectionNavigationPlanner.UpdateDisjointSelectionAreas(
            _session.SelectedRanges,
            primaryRange,
            activeRange,
            startNewArea: !extendSelection);
        _session.SelectRanges(activeRange, areas, anchor);
        _session.RevealCellInViewport(target);
    }

    private void InsertCurrentDateOrTime(bool insertTime)
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        var now = DateTime.Now;
        var result = _session.ExecuteRepeatableCommandPreservingSelection(() =>
        {
            // The active cell can differ from the normalized selection start.
            var target = _session.ActiveCell;
            var cell = insertTime
                ? Cell.FromValue(DateTimeEntryService.CurrentTime(now))
                : DateTimeEntryService.CreateCurrentDateShortcutCell(_session.Workbook, target, now);
            var sheetIds = _session.GetCurrentGroupedEditSheetIds();
            IWorkbookCommand edit = sheetIds.Count > 1
                ? new GroupedEditCellsCommand(sheetIds, target.Sheet, [(target, cell)])
                : new EditCellsCommand(target.Sheet, [(target, cell)]);
            return edit is EditCellsCommand &&
                WorkbookCellEditService.PlanEntryColumnWiden(_session.Workbook, target, [(target, cell)]) is { } widen
                ? new CompositeWorkbookCommand(edit.Label, [edit, widen])
                : edit;
        });
        RefreshShell(result.Success
            ? UiText.Get(insertTime ? "KeyboardLoc_InsertedCurrentTime" : "KeyboardLoc_InsertedCurrentDate")
            : result.ErrorMessage ?? UiText.Get("KeyboardLoc_InsertCurrentDateOrTimeFailed"));
    }

    private void ToggleOutlineSymbolsShortcut()
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        // r199: this view's own state, not the shared field a sibling window may have just changed.
        var next = !_session.IsShowingOutlineSymbols;
        var result = _session.SetShowOutlineSymbols(next);
        RefreshShell(result.Success
            ? UiText.Get(next ? "KeyboardLoc_ShowingOutlineSymbols" : "KeyboardLoc_HidingOutlineSymbols")
            : result.ErrorMessage ?? UiText.Get("KeyboardLoc_ChangeOutlineSymbolsFailed"));
    }

    private void CopyFromAbove(CopyFromAboveMode mode)
    {
        if (HasSelectedDrawingObject() || !TryCommitPendingFormulaEdit())
            return;

        var target = _session.ActiveCell;
        if (CopyFromAboveEditPlanner.CreateText(
                _session.ActiveSheet, target, mode, UseR1C1ReferenceStyle) is { } text)
            BeginFormulaEdit(target, text);
    }

    private void InsertChartSheetFromSelection()
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        var sheet = _session.ActiveSheet;
        var command = ChartCommandWorkflowPlanner.BuildChartSheetCommand(
            sheet,
            sheet.Id,
            _session.SelectedRange,
            ChartType.Column,
            "Chart");
        var result = _session.ExecuteReviewCommand(command);
        if (!result.Success)
        {
            RefreshShell(result.ErrorMessage ?? UiText.Get("ChartLoc_InsertChartFailed"));
            return;
        }

        if (command.CreatedSheetId is { } createdSheetId)
            _session.SelectSheet(createdSheetId);
        RefreshShell(UiText.Get("KeyboardLoc_InsertedChartSheet"));
    }

    private CellAddress GetSelectionCursor() =>
        _selectionExtensionAnchor == _session.ActiveCell &&
        _selectionExtensionCursor is { } cursor &&
        _session.SelectedRange.Contains(cursor)
            ? cursor
            : _session.ActiveCell;

    private void SelectFormulaAuditCells(bool selectDependents, bool includeTransitive)
    {
        var activeCell = GetSelectionCursor();
        var plan = FormulaAuditSelectionPlanner.Plan(
            _session.Workbook,
            activeCell,
            selectDependents,
            includeTransitive);
        if (plan is null)
        {
            // GetDirectPrecedents (and therefore the planner built on it) can only report cells
            // FreeX can point a CellAddress at, so a null plan here does NOT mean the formula has
            // no precedents -- it may have one this service cannot represent (a reference into
            // another workbook). Check that case before falling back to the generic "no direct/
            // traceable precedents" status, which would otherwise be false, the same misreport
            // Trace Precedents was fixed for
            // (R142-core-commands-formula-auditing-trace-precedents-external-workbook-misreport).
            if (!selectDependents && FormulaAuditingService.HasExternalPrecedentReference(_session.Workbook, activeCell))
            {
                RefreshShell("Selected cell references another workbook. FreeX cannot select precedents outside this workbook.");
                return;
            }

            var statusKey = (selectDependents, includeTransitive) switch
            {
                (true, true) => "KeyboardLoc_NoTraceableDependents",
                (true, false) => "KeyboardLoc_NoDirectDependents",
                (false, true) => "KeyboardLoc_NoTraceablePrecedents",
                _ => "KeyboardLoc_NoDirectPrecedents",
            };
            RefreshShell(UiText.Get(statusKey));
            return;
        }

        if (plan.TargetSheetId != _session.ActiveSheet.Id)
            _session.SelectSheet(plan.TargetSheetId);
        var ranges = SelectionRangeService.CompressAddresses(plan.Matches);
        ClearSelectionExtensionState();
        _session.SelectRanges(new GridRange(plan.Matches[0], plan.Matches[0]), ranges);
        RefreshShell(UiText.Get(selectDependents
            ? "KeyboardLoc_SelectedFormulaDependents"
            : "KeyboardLoc_SelectedFormulaPrecedents"));
    }

    private void ScrollActiveCellIntoView()
    {
        var previousOrigin = _session.ViewportOrigin;
        _session.RevealCellInViewport(_session.ActiveCell);
        if (_session.ViewportOrigin != previousOrigin)
        {
            RefreshShell(UiText.Get("MainLoc_Ready"));
            BroadcastIfViewportChanged(previousOrigin);
        }
    }

    private void CycleSelectionCorner()
    {
        var range = _session.SelectedRanges.Count == 1 ? _session.SelectedRanges[0] : _session.SelectedRange;
        var next = SelectionCornerNavigator.GetNextCorner(range, GetSelectionCursor());

        // Keep the full rectangle selected while moving only the active cell to the requested corner --
        // matching Excel and WPF's CycleSelectionCorner. The old form passed a 1x1 GridRange(next, next)
        // as the primary range, collapsing SelectedRange to a single cell even though the full rectangle
        // survived in SelectedRanges. Every consumer that reads the primary SelectedRange rather than
        // SelectedRanges then saw just one cell: Define Name, Insert Chart and Conditional Format would
        // target the corner cell, and multi-cell command gating (SelectedRange.RowCount/ColCount/
        // CellCount, e.g. Merge/Sort enablement) would misreport the selection as 1x1.
        _selectionExtensionAnchor = next;
        _selectionExtensionCursor = next;
        _session.SelectRanges(range, [range], next);
        RefreshShell(UiText.Get("MainLoc_Ready"));
    }

    private void MoveToSelectionArea(bool forward)
    {
        var move = SelectionAreaNavigator.GetAdjacent(
            _session.Workbook, _session.ActiveSheet, _session.SelectedRange,
            _session.SelectedRanges, _session.ActiveCell, forward);
        if (move is not { } destination)
            return;

        _selectionExtensionAnchor = destination.Target;
        _selectionExtensionCursor = destination.Target;
        _session.SelectRanges(destination.Area, _session.SelectedRanges, destination.Target);
        RefreshShell(UiText.Get("MainLoc_Ready"));
    }

    /// <summary>
    /// R75-commands-clear-delete-4-1: Backspace clears ONLY the active cell (via
    /// WorkbookSession.ClearActiveCellContents) then enters edit -- unlike the Delete-key/ribbon
    /// "Clear Contents" path (ClearSelectedRangeContents in MainWindow.cs), which clears the whole
    /// selection. Excel's Backspace is never a bulk-clear operation, and a multi-cell selection's
    /// shape must survive it.
    ///
    /// R124-model-drawing-backspace-avalonia-1: mirrors the WPF host's R123-model-drawing-backspace-1
    /// fix (MainWindow.KeyboardCommands.cs), which was never ported to this shell. When a picture/
    /// shape/text box/chart is genuinely selected (_selectedDrawingObjectKind/_selectedDrawingObjectId
    /// -- the same state TryDeleteSelectedDrawingObject checks for the Delete key), Backspace must be
    /// a total no-op: Excel never deletes the object (Delete-only), and never touches whatever cell
    /// happened to be active before the object was clicked. Without this guard, the calls below
    /// silently clear that unrelated cell and open it for edit -- and BeginInlineCellEdit's own
    /// ClearSelectedDrawingObject() call even deselects the object out from under the user.
    /// </summary>
    private void ClearSelectionAndEdit()
    {
        if (_selectedDrawingObjectKind is not null && _selectedDrawingObjectId is not null)
            return;

        if (!TryCommitPendingFormulaEdit())
            return;

        var clearResult = _session.ClearActiveCellContents();
        // R127C-avalonia-clipboard-marquee-backspace-1: WorkbookSession.ClearActiveCellContents
        // already retires the SESSION-level pending Copy/Cut on success (CancelPendingCutAfterMutatingEdit),
        // but this shell's own marching-ants overlay is separate UI-only state that BeginInlineCellEdit
        // does not touch -- clear it here too, matching the ordinary-edit gap closed for
        // ClearSelectedRangeContents (MainWindow.cs) and the WPF host's TryExecuteEditCells path.
        if (clearResult.Success)
            SetClipboardMarquee(null, isCut: false);
        BeginInlineCellEdit(_session.ActiveCell, string.Empty, 0);
    }

    private void RestoreWorkbookWindow()
    {
        if (WindowState != WindowState.Normal)
            WindowState = WindowState.Normal;
    }

    private void SwitchWorkbookWindow(bool forward)
    {
        WindowRegistry.SwitchToWindow(this, forward);
    }

    private const uint WindowSystemCommandMessage = 0x0112;
    private const nuint NativeSystemMove = 0xF010;
    private const nuint NativeSystemSize = 0xF000;

    private void BeginNativeWindowCommand(nuint command)
    {
        if (!OperatingSystem.IsWindows() || WindowState != WindowState.Normal)
            return;

        var handle = TryGetPlatformHandle()?.Handle ?? 0;
        if (handle != 0)
            PostMessage(handle, WindowSystemCommandMessage, command, 0);
    }

    private static readonly Lazy<PostMessageDelegate?> PostMessageNative = new(CreatePostMessageDelegate);

    [UnmanagedFunctionPointer(CallingConvention.Winapi, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private delegate bool PostMessageDelegate(nint windowHandle, uint message, nuint wParam, nint lParam);

    private static bool PostMessage(nint windowHandle, uint message, nuint wParam, nint lParam) =>
        PostMessageNative.Value?.Invoke(windowHandle, message, wParam, lParam) == true;

    private static PostMessageDelegate? CreatePostMessageDelegate()
    {
        if (!OperatingSystem.IsWindows() ||
            !NativeLibrary.TryLoad("user32.dll", out var libraryHandle) ||
            !NativeLibrary.TryGetExport(libraryHandle, "PostMessageW", out var functionPointer))
        {
            return null;
        }

        return Marshal.GetDelegateForFunctionPointer<PostMessageDelegate>(functionPointer);
    }
}
