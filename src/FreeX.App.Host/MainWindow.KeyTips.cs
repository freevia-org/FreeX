using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Free.Shared.Ribbon.KeyTips;
using Free.Shared.Ribbon.Wpf;
using FreeX.App.Presentation.Ribbon;

namespace FreeX.App.Host;

public partial class MainWindow
{
    private List<FrameworkElement>? _visibleKeyTipElementCache;
    private RibbonKeyTipScope _visibleKeyTipElementCacheScope = RibbonKeyTipScope.None;
    private List<MenuItem>? _activeMenuKeyTipItemCache;
    private ItemsControl? _activeMenuKeyTipItemCacheOwner;

    private static Key GetEffectiveKey(System.Windows.Input.KeyEventArgs e) =>
        e.SystemKey == Key.None ? e.Key : e.SystemKey;

    private static bool IsStandaloneAltKey(Key key) =>
        StandaloneAltKeyTipTracker.IsStandaloneAltKey(key);

    private static bool IsRibbonKeyTipContinuationModifierState(ModifierKeys modifiers) =>
        modifiers is ModifierKeys.None or ModifierKeys.Alt;

    private void EnterRibbonKeyTipMode(RibbonKeyTipScope scope)
    {
        _returnGridFocusAfterKeyTipUntil = 0;
        _ribbonKeyTipSession.Enter(scope);
        PrepareRibbonKeyTipScope(scope);
    }

    private void PrepareRibbonKeyTipScope(RibbonKeyTipScope scope)
    {
        _activeRibbonKeyTipMenu = null;
        _activeRibbonKeyTipItemsControl = null;
        InvalidateKeyTipCandidateCaches();
        ShowKeyTipOverlay(scope);
    }

    private void ExitRibbonKeyTipMode()
    {
        if (_activeRibbonKeyTipMenu is { } closingMenu)
        {
            closingMenu.IsOpen = false;
        }

        _ribbonKeyTipSession.Cancel();
        _activeRibbonKeyTipMenu = null;
        _activeRibbonKeyTipItemsControl = null;
        InvalidateKeyTipCandidateCaches();
        ClearKeyTipOverlay();
    }

    /// <summary>
    /// Excel returns to the sheet once a key tip has run a command: after Alt, H, U, S the next
    /// Enter moves down. Opening a ribbon menu or pressing Alt leaves keyboard focus on a ribbon
    /// button, so the next Enter pressed AutoSum again and reopened its menu. A key tip that
    /// deliberately focuses a box (font name, size, number format) keeps its focus.
    /// </summary>
    private void ReturnFocusToGridAfterKeyTipCommand()
    {
        // The closing menu hands focus back to its button only after the popup has gone, which
        // can be later than the next idle moment, so also catch that late focus move.
        _returnGridFocusAfterKeyTipUntil = Environment.TickCount64 + 1500;
        if (RibbonTabs is not null && !_keyTipFocusReturnHooked)
        {
            _keyTipFocusReturnHooked = true;
            RibbonTabs.PreviewGotKeyboardFocus += RibbonTabs_PreviewGotKeyboardFocusAfterKeyTip;
        }

        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () =>
        {
            if (_ribbonKeyTipSession.IsActive || OwnedWindows.Count > 0 || RibbonTabs is null)
                return;

            if (Keyboard.FocusedElement is not DependencyObject focused ||
                focused is TextBoxBase or ComboBox ||
                FindAncestor<ComboBox>(focused) is not null)
            {
                return;
            }

            if (focused is MenuItem || (focused is ButtonBase && RibbonTabs.IsAncestorOf(focused)))
            {
                if (!TryFocusRenamingSheetTabEditor())
                    SheetGrid.Focus();
            }
        });
    }

    private long _returnGridFocusAfterKeyTipUntil;
    private bool _keyTipFocusReturnHooked;

    private void RibbonTabs_PreviewGotKeyboardFocusAfterKeyTip(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Environment.TickCount64 > _returnGridFocusAfterKeyTipUntil ||
            _ribbonKeyTipSession.IsActive ||
            OwnedWindows.Count > 0 ||
            e.NewFocus is not ButtonBase ||
            (e.NewFocus is DependencyObject target && FindAncestor<ComboBox>(target) is not null))
        {
            return;
        }

        _returnGridFocusAfterKeyTipUntil = 0;
        e.Handled = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () =>
        {
            if (!TryFocusRenamingSheetTabEditor())
                SheetGrid.Focus();
        });
    }

    private static T? FindAncestor<T>(DependencyObject? element) where T : DependencyObject
    {
        while (element is not null)
        {
            if (element is T match)
                return match;
            element = element is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(element)
                : LogicalTreeHelper.GetParent(element);
        }

        return null;
    }

    private void HandleActiveRibbonKeyTip(Key key)
    {
        if (key == Key.Escape)
        {
            _ribbonKeyTipSession.HandleEscape();
            ExitRibbonKeyTipMode();
            return;
        }

        var token = ToWpfKeyTipToken(key);
        if (token is null)
        {
            _ribbonKeyTipSession.HandleToken(null);
            ExitRibbonKeyTipMode();
            return;
        }

        var step = _ribbonKeyTipSession.HandleToken(token);
        switch (step.Intent)
        {
            case FreeXRibbonKeyTipInputIntent.EnterLegacyEditPasteSpecial:
                PrepareRibbonKeyTipScope(RibbonKeyTipScope.Commands);
                return;
            case FreeXRibbonKeyTipInputIntent.EnterLegacyDataFilter:
                if (TryHandleTopLevelRibbonKeyTip("D"))
                    PrepareRibbonKeyTipScope(RibbonKeyTipScope.Commands);
                else
                    ExitRibbonKeyTipMode();
                return;
            case FreeXRibbonKeyTipInputIntent.WaitForContinuation:
                return;
            case FreeXRibbonKeyTipInputIntent.InvokeLegacyEditPasteSpecial:
                PasteSpecialBtn_Click(this, new RoutedEventArgs());
                ExitRibbonKeyTipMode();
                return;
            case FreeXRibbonKeyTipInputIntent.InvokeLegacyDataFilter:
                FilterButton_Click(this, new RoutedEventArgs());
                ExitRibbonKeyTipMode();
                return;
            case FreeXRibbonKeyTipInputIntent.Cancel:
                ExitRibbonKeyTipMode();
                return;
        }

        if (step.Scope == RibbonKeyTipScope.TopLevel)
        {
            if (HasVisibleTopLevelKeyTipLongerPrefix(step.Input))
                return;

            if (TryHandleTopLevelRibbonKeyTip(step.Input))
                EnterRibbonKeyTipMode(RibbonKeyTipScope.Commands);
            else if (TryInvokeTopLevelQatKeyTip(step.Input))
                ExitRibbonKeyTipMode();
            else
                ExitRibbonKeyTipMode();
            return;
        }

        if (step.Scope == RibbonKeyTipScope.Menu)
        {
            if (TryOpenActiveMenuItemSubmenuKeyTip(step.Input))
                return;
            if (TryInvokeActiveMenuItemKeyTip(step.Input))
            {
                ExitRibbonKeyTipMode();
                ReturnFocusToGridAfterKeyTipCommand();
            }
            else if (!HasActiveMenuItemKeyTipPrefix(step.Input))
                ExitRibbonKeyTipMode();
            return;
        }

        if (TryInvokeVisibleCommandKeyTip(step.Input))
        {
            ExitRibbonKeyTipMode();
            ReturnFocusToGridAfterKeyTipCommand();
            return;
        }

        if (_ribbonKeyTipSession.Scope != RibbonKeyTipScope.Menu)
        {
            switch (TryRouteCollapsedGroupCommandKeyTip(step.Input))
            {
                case CollapsedGroupKeyTipRoute.Invoked:
                    ExitRibbonKeyTipMode();
                    ReturnFocusToGridAfterKeyTipCommand();
                    return;
                case CollapsedGroupKeyTipRoute.OpenedMenu:
                    return;
            }
        }

        if (_ribbonKeyTipSession.Scope != RibbonKeyTipScope.Menu &&
            !HasVisibleCommandKeyTipPrefix(step.Input) &&
            !HasCollapsedGroupCommandKeyTipPrefix(step.Input))
        {
            ExitRibbonKeyTipMode();
        }
    }

    private enum CollapsedGroupKeyTipRoute { None, Invoked, OpenedMenu }

    // Excel keeps a command's key tip working while its group is collapsed: with Home's Number group
    // folded into one button, Alt, H, P still applies Percent Style. Resolve the typed key tip against
    // the direct commands of every collapsed group on the tab, open that group's menu and route the
    // key tip inside it exactly as if the user had opened the group first.
    private CollapsedGroupKeyTipRoute TryRouteCollapsedGroupCommandKeyTip(string keyTip)
    {
        var normalized = RibbonKeyTipText.Normalize(keyTip);
        if (normalized is null)
            return CollapsedGroupKeyTipRoute.None;

        foreach (var button in GetCollapsedGroupButtonsWithMenus())
        {
            var menu = button.ContextMenu!;
            if (!GetDirectMenuItems(menu).Any(item =>
                    item.IsEnabled &&
                    string.Equals(RibbonKeyTipText.Normalize(RibbonTooltip.GetKeyTip(item)), normalized, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            OpenRibbonContextMenu(button, menu, enterKeyTipMenuScope: true);
            if (TryOpenActiveMenuItemSubmenuKeyTip(normalized))
                return CollapsedGroupKeyTipRoute.OpenedMenu;

            return TryInvokeActiveMenuItemKeyTip(normalized)
                ? CollapsedGroupKeyTipRoute.Invoked
                : CollapsedGroupKeyTipRoute.OpenedMenu;
        }

        return CollapsedGroupKeyTipRoute.None;
    }

    private bool HasCollapsedGroupCommandKeyTipPrefix(string keyTipPrefix)
    {
        var normalized = RibbonKeyTipText.Normalize(keyTipPrefix);
        return normalized is not null &&
               GetCollapsedGroupButtonsWithMenus().Any(button => GetDirectMenuItems(button.ContextMenu!).Any(item =>
                   item.IsEnabled &&
                   RibbonKeyTipText.Normalize(RibbonTooltip.GetKeyTip(item)) is { } itemKeyTip &&
                   itemKeyTip.Length > normalized.Length &&
                   itemKeyTip.StartsWith(normalized, StringComparison.OrdinalIgnoreCase)));
    }

    private IEnumerable<ButtonBase> GetCollapsedGroupButtonsWithMenus() =>
        GetRoutableKeyTipElements(RibbonKeyTipScope.Commands)
            .OfType<ButtonBase>()
            .Where(button => button.IsEnabled &&
                             RibbonMetadata.IsCollapsedGroupButton(button) &&
                             button.ContextMenu is not null);

    private static IEnumerable<MenuItem> GetDirectMenuItems(ItemsControl itemsControl) =>
        itemsControl.Items.OfType<MenuItem>();

    private bool TryHandleDirectRibbonKeyTip(Key key)
    {
        var token = ToWpfKeyTipToken(key);
        if (token is null)
            return false;

        _ribbonKeyTipSession.Enter(RibbonKeyTipScope.TopLevel);
        var step = _ribbonKeyTipSession.HandleToken(token);
        if (step.Intent == FreeXRibbonKeyTipInputIntent.EnterLegacyEditPasteSpecial)
        {
            PrepareRibbonKeyTipScope(RibbonKeyTipScope.Commands);
            return true;
        }

        if (step.Intent == FreeXRibbonKeyTipInputIntent.EnterLegacyDataFilter)
        {
            if (TryHandleTopLevelRibbonKeyTip("D"))
            {
                PrepareRibbonKeyTipScope(RibbonKeyTipScope.Commands);
                return true;
            }

            _ribbonKeyTipSession.Cancel();
            return false;
        }

        // Alt+J held down starts a two-letter contextual tab key tip (JT, JC, JA ...), as in
        // Excel: stay in key tip mode and wait for the second letter instead of dropping the J.
        if (HasVisibleTopLevelKeyTipLongerPrefix(step.Input))
        {
            _returnGridFocusAfterKeyTipUntil = 0;
            PrepareRibbonKeyTipScope(RibbonKeyTipScope.TopLevel);
            return true;
        }

        if (TryHandleTopLevelRibbonKeyTip(step.Input))
        {
            EnterRibbonKeyTipMode(RibbonKeyTipScope.Commands);
            return true;
        }

        var invoked = TryInvokeTopLevelQatKeyTip(step.Input);
        _ribbonKeyTipSession.Cancel();
        return invoked;
    }

    internal static string? ToWpfKeyTipToken(Key key)
    {
        if (key >= Key.A && key <= Key.Z)
            return key.ToString();

        if (key >= Key.D0 && key <= Key.D9)
            return ((int)(key - Key.D0)).ToString(System.Globalization.CultureInfo.InvariantCulture);

        if (key >= Key.NumPad0 && key <= Key.NumPad9)
            return ((int)(key - Key.NumPad0)).ToString(System.Globalization.CultureInfo.InvariantCulture);

        return null;
    }

    private void ShowKeyTipOverlay(RibbonKeyTipScope scope)
    {
        if (KeyTipOverlay == null || RootGrid == null)
            return;

        UpdateRibbonLayoutIfNeeded(RootGrid);
        KeyTipOverlay.Children.Clear();
        InvalidateVisibleKeyTipElementCache();

        foreach (var element in GetVisibleKeyTipElements(scope))
        {
            var keyTip = RibbonTooltip.GetKeyTip(element);
            if (keyTip is null)
                continue;

            Point origin;
            try
            {
                origin = element.TransformToAncestor(RootGrid).Transform(new Point(0, 0));
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            var badge = CreateKeyTipBadge(keyTip.Trim().ToUpperInvariant());
            badge.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var badgeSize = badge.DesiredSize;
            var badgeKind = GetKeyTipBadgeKind(element);
            var point = RibbonKeyTipOverlayPlacement.PlaceBadge(
                new Rect(origin, new Size(element.ActualWidth, element.ActualHeight)),
                new Size(RootGrid.ActualWidth, RootGrid.ActualHeight),
                badgeSize,
                badgeKind);

            Canvas.SetLeft(badge, point.X);
            Canvas.SetTop(badge, point.Y);
            KeyTipOverlay.Children.Add(badge);
        }

        KeyTipOverlay.Visibility = KeyTipOverlay.Children.Count == 0
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    internal static RibbonKeyTipBadgeKind GetKeyTipBadgeKind(FrameworkElement element) =>
        element switch
        {
            TabItem => RibbonKeyTipBadgeKind.Tab,
            _ when RibbonMetadata.IsCollapsedGroupButton(element) => RibbonKeyTipBadgeKind.CollapsedGroup,
            ComboBox => RibbonKeyTipBadgeKind.ComboBox,
            _ when IsDropdownCommandKeyTipElement(element) => RibbonKeyTipBadgeKind.DropdownCommand,
            _ => RibbonKeyTipBadgeKind.Command
        };

    private static bool IsDropdownCommandKeyTipElement(FrameworkElement element) =>
        element is ButtonBase button &&
        (button.ContextMenu is not null || RibbonMetadata.IsDropdownMenuButton(button));

    private bool ShouldShowKeyTipElement(FrameworkElement element, RibbonKeyTipScope scope)
    {
        var isQuickAccessButton = IsQuickAccessToolbarButton(element);
        if (scope == RibbonKeyTipScope.TopLevel)
            return element is TabItem || isQuickAccessButton;

        return element is not TabItem &&
               !isQuickAccessButton &&
               !IsDescendantOf(element, StatusBarGrid);
    }

    private static bool IsEnabledKeyTipTarget(FrameworkElement element) =>
        element switch
        {
            ButtonBase button => button.IsEnabled,
            MenuItem menuItem => menuItem.IsEnabled,
            ComboBox comboBox => comboBox.IsEnabled,
            _ => element.IsEnabled
        };

    private void ClearKeyTipOverlay()
    {
        if (KeyTipOverlay == null)
            return;

        KeyTipOverlay.Children.Clear();
        KeyTipOverlay.Visibility = Visibility.Collapsed;
    }

    private static Border CreateKeyTipBadge(string keyTip) =>
        new()
        {
            Background = Brushes.White,
            BorderBrush = Brushes.Black,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(2),
            Padding = new Thickness(4, 1, 4, 1),
            Child = new TextBlock
            {
                Text = keyTip,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 10,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.Black
            }
        };

    private static IEnumerable<DependencyObject> EnumerateVisualDescendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;

            foreach (var descendant in EnumerateVisualDescendants(child))
                yield return descendant;
        }
    }

    private static IEnumerable<DependencyObject> EnumerateLogicalDescendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not DependencyObject dependencyObject)
                continue;

            yield return dependencyObject;

            foreach (var descendant in EnumerateLogicalDescendants(dependencyObject))
                yield return descendant;
        }
    }

    private bool TryInvokeVisibleCommandKeyTip(string keyTip)
    {
        var visibleKeyTipElements = GetRoutableKeyTipElements(RibbonKeyTipScope.Commands).ToList();
        var match = RibbonKeyTipRouting.ResolveKeyTipElement(visibleKeyTipElements, keyTip);
        if (match is null)
            return false;

        if (match is ButtonBase button)
        {
            if (!button.IsEnabled)
                return false;

            if (TryEnterMenuKeyTipScope(button))
                return false;

            if (button is ToggleButton toggleButton)
                toggleButton.IsChecked = toggleButton.IsChecked != true;

            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, button));
            if (_ribbonKeyTipSession.Scope == RibbonKeyTipScope.Menu &&
                ReferenceEquals(_activeRibbonKeyTipMenu?.PlacementTarget, button))
            {
                return false;
            }

            return true;
        }

        if (match is ComboBox comboBox)
        {
            if (!comboBox.IsEnabled)
                return false;

            comboBox.Focus();
            Keyboard.Focus(comboBox);
            if (_renderedNumberFormatCombos.Contains(comboBox))
            {
                // Excel's Alt H N focuses the Number Format box with its text selected; the list
                // opens on the first Down.
                BeginNumberFormatKeyboardSelection(comboBox);
                return true;
            }

            if (comboBox.IsEditable && RibbonMetadata.GetCommandName(comboBox) == "Scale Percent")
            {
                // Excel's Alt P X lands in the Scale spinner with its text selected.
                comboBox.IsDropDownOpen = false;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, new Action(() =>
                {
                    if (comboBox.Template?.FindName("PART_EditableTextBox", comboBox) is TextBox editor)
                    {
                        Keyboard.Focus(editor);
                        editor.SelectAll();
                    }
                }));
                return true;
            }

            if (comboBox is RibbonGalleryComboBox gallery)
                gallery.OpenGallery();
            else
                comboBox.IsDropDownOpen = true;
            return true;
        }

        return false;
    }

    private bool TryEnterMenuKeyTipScope(ButtonBase button)
    {
        if (button.ContextMenu is not { } menu)
            return false;

        if (!GetMenuItems(menu).Any(item => !string.IsNullOrWhiteSpace(RibbonTooltip.GetKeyTip(item))))
        {
            return false;
        }

        OpenRibbonContextMenu(button, menu, enterKeyTipMenuScope: true);
        return true;
    }

    private void OpenRibbonContextMenu(ButtonBase button, ContextMenu menu, bool enterKeyTipMenuScope = false)
    {
        button.ContextMenu = menu;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        var showKeyTips = enterKeyTipMenuScope || _ribbonKeyTipSession.IsActive;
        if (showKeyTips)
            RibbonMenuKeyTipScopePlanner.ApplyScopedInputGestureText(menu);
        else
            RibbonMenuKeyTipScopePlanner.ClearInputGestureText(menu);
        menu.IsOpen = true;

        if (showKeyTips)
            EnterRibbonMenuKeyTipScope(menu);
    }

    private readonly HashSet<ContextMenu> _keyTipInputHookedMenus = new();

    private void EnterRibbonMenuKeyTipScope(ContextMenu menu)
    {
        // An open ContextMenu owns keyboard focus, so its key presses never reach the window's
        // KeyDown handler that drives key tips: Alt, H, B opened the Borders menu but the menu
        // key tip (O, A, ...) did nothing and the menu stayed open. Route them from the menu.
        if (_keyTipInputHookedMenus.Add(menu))
            menu.PreviewKeyDown += RibbonKeyTipMenu_PreviewKeyDown;

        _activeRibbonKeyTipMenu = menu;
        _activeRibbonKeyTipItemsControl = menu;
        _ribbonKeyTipSession.EnterScope(RibbonKeyTipScope.Menu);
        RibbonMenuKeyTipScopePlanner.ApplyScopedInputGestureText(menu);
        InvalidateVisibleKeyTipElementCache();
        InvalidateActiveMenuKeyTipItems();
        ClearKeyTipOverlay();
    }

    private void RibbonKeyTipMenu_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!ReferenceEquals(sender, _activeRibbonKeyTipMenu) ||
            !_ribbonKeyTipSession.IsActive ||
            _ribbonKeyTipSession.Scope != RibbonKeyTipScope.Menu ||
            Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Shift))
        {
            return;
        }

        // Arrow keys, Enter and Escape keep their normal menu meaning; only key-tip characters
        // are taken over.
        var key = GetEffectiveKey(e);
        if (ToWpfKeyTipToken(key) is null)
            return;

        HandleActiveRibbonKeyTip(key);
        e.Handled = true;
    }

    private bool TryOpenActiveMenuItemSubmenuKeyTip(string keyTip)
    {
        if (_activeRibbonKeyTipItemsControl is null)
            return false;

        var scopePrefix = RibbonMenuKeyTipScopePlanner.GetScopePrefix(_activeRibbonKeyTipItemsControl);
        if (!RibbonTooltip.TryOpenSubmenuForKeyTip(_activeRibbonKeyTipItemsControl, keyTip, scopePrefix, out var submenu) ||
            submenu is null)
        {
            return false;
        }

        _activeRibbonKeyTipItemsControl = submenu;
        _ribbonKeyTipSession.ResetInput();
        RibbonMenuKeyTipScopePlanner.ApplyScopedInputGestureText(submenu);
        InvalidateActiveMenuKeyTipItems();
        HighlightFirstGalleryItem(submenu);
        return true;
    }

    // Excel opens its Data Bars, Color Scales and Icon Sets galleries with the first swatch selected, so
    // Enter right after Alt H L D applies the blue data bar.
    private void HighlightFirstGalleryItem(ItemsControl submenu)
    {
        if (submenu is not MenuItem owner ||
            (RibbonMetadata.GetCommandName(owner) is not ("Data Bars" or "Color Scales" or "Icon Sets") &&
             owner.Header?.ToString() is not ("Data Bars" or "Color Scales" or "Icon Sets")))
        {
            return;
        }

        // The submenu's popup realizes its items after layout, so focus once the dispatcher is idle.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            if (!owner.IsSubmenuOpen)
                return;
            if (owner.Items.OfType<MenuItem>().FirstOrDefault(item => item.IsEnabled) is { } first)
            {
                first.Focus();
                Keyboard.Focus(first);
            }
        }));
    }

    private bool TryInvokeActiveMenuItemKeyTip(string keyTip)
    {
        if (_activeRibbonKeyTipItemsControl is null)
            return false;

        var scopePrefix = RibbonMenuKeyTipScopePlanner.GetScopePrefix(_activeRibbonKeyTipItemsControl);
        // Key tips are scoped to the open menu level, as in Excel: in the Borders menu O is Bottom
        // Border even though the Line Style submenu has a Dotted item keyed O. Only fall back to
        // submenu items when no item of the open level answers to the key.
        var directItems = GetDirectMenuItems(_activeRibbonKeyTipItemsControl)
            .Where(item => item.IsEnabled)
            .ToList();
        var match = RibbonKeyTipRouting.ResolveMenuItem(directItems, keyTip, scopePrefix, includeSubmenus: false);
        if (match is null &&
            !RibbonKeyTipRouting.HasMenuItemKeyTipPrefix(directItems, keyTip, scopePrefix, includeSubmenus: false))
        {
            match = RibbonKeyTipRouting.ResolveMenuItem(
                GetEnabledActiveMenuItems(_activeRibbonKeyTipItemsControl),
                keyTip,
                scopePrefix);
        }
        if (match is null)
            return false;

        if (!match.IsEnabled)
            return false;

        match.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, match));
        return true;
    }

    private bool HasActiveMenuItemKeyTipPrefix(string keyTipPrefix) =>
        _activeRibbonKeyTipItemsControl is not null &&
        RibbonKeyTipRouting.HasMenuItemKeyTipPrefix(
            GetEnabledActiveMenuItems(_activeRibbonKeyTipItemsControl),
            keyTipPrefix,
            RibbonMenuKeyTipScopePlanner.GetScopePrefix(_activeRibbonKeyTipItemsControl));

    private IReadOnlyList<MenuItem> GetEnabledActiveMenuItems(ItemsControl itemsControl)
    {
        if (ReferenceEquals(_activeMenuKeyTipItemCacheOwner, itemsControl) &&
            _activeMenuKeyTipItemCache is not null)
        {
            return _activeMenuKeyTipItemCache;
        }

        _activeMenuKeyTipItemCacheOwner = itemsControl;
        _activeMenuKeyTipItemCache = GetEnabledMenuItems(itemsControl).ToList();
        return _activeMenuKeyTipItemCache;
    }

    private static IEnumerable<MenuItem> GetEnabledMenuItems(ItemsControl itemsControl) =>
        GetMenuItems(itemsControl).Where(item => item.IsEnabled);

    private static IEnumerable<MenuItem> GetMenuItems(ItemsControl itemsControl)
    {
        foreach (var item in itemsControl.Items)
        {
            if (item is MenuItem menuItem)
            {
                yield return menuItem;

                foreach (var child in GetMenuItems(menuItem))
                    yield return child;
            }
        }
    }

    private bool TryInvokeTopLevelQatKeyTip(string keyTip)
    {
        var match = RibbonKeyTipRouting.ResolveKeyTipElement(
            GetVisibleKeyTipElements(RibbonKeyTipScope.TopLevel)
            .OfType<ButtonBase>()
            .Cast<FrameworkElement>(),
            keyTip) as ButtonBase;

        if (match is null)
            return false;

        if (!match.IsEnabled)
            return false;

        match.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, match));
        return true;
    }

    private bool HasVisibleCommandKeyTipPrefix(string keyTipPrefix) =>
        RibbonKeyTipRouting.HasKeyTipPrefix(GetRoutableKeyTipElements(RibbonKeyTipScope.Commands), keyTipPrefix);

    private bool HasVisibleTopLevelKeyTipLongerPrefix(string keyTipPrefix) =>
        FreeXRibbonKeyTipRoutePlanner.HasLongerTopLevelKeyTipPrefix(
            keyTipPrefix,
            GetVisibleKeyTipElements(RibbonKeyTipScope.TopLevel)
                .Select(RibbonTooltip.GetKeyTip));

    private IEnumerable<FrameworkElement> GetRoutableKeyTipElements(RibbonKeyTipScope scope)
        => GetVisibleKeyTipElements(scope);

    private IEnumerable<FrameworkElement> GetVisibleKeyTipElements(RibbonKeyTipScope scope)
    {
        if (CanReuseVisibleKeyTipElementCache(scope))
            return _visibleKeyTipElementCache!;

        var elements = MaterializeVisibleKeyTipElements(scope);
        if (ShouldCacheVisibleKeyTipElements(scope))
        {
            _visibleKeyTipElementCacheScope = scope;
            _visibleKeyTipElementCache = elements;
        }

        return elements;
    }

    private bool CanReuseVisibleKeyTipElementCache(RibbonKeyTipScope scope) =>
        _visibleKeyTipElementCache is not null &&
        _visibleKeyTipElementCacheScope == scope &&
        ShouldCacheVisibleKeyTipElements(scope);

    private bool ShouldCacheVisibleKeyTipElements(RibbonKeyTipScope scope) =>
        scope != RibbonKeyTipScope.None &&
        _ribbonKeyTipSession.IsActive &&
        _ribbonKeyTipSession.Scope == scope;

    private List<FrameworkElement> MaterializeVisibleKeyTipElements(RibbonKeyTipScope scope)
    {
        var elements = new List<FrameworkElement>();
        var seen = new HashSet<FrameworkElement>();
        foreach (var element in EnumerateKeyTipCandidateElements(scope))
        {
            if (!seen.Add(element) ||
                !IsVisibleKeyTipElement(element, scope))
                continue;

            elements.Add(element);
        }

        return elements;
    }

    private IEnumerable<FrameworkElement> EnumerateKeyTipCandidateElements(RibbonKeyTipScope scope)
    {
        if (scope == RibbonKeyTipScope.TopLevel)
        {
            if (RibbonTabs is not null)
            {
                foreach (var tabItem in RibbonTabs.Items.OfType<TabItem>())
                    yield return tabItem;
            }

            foreach (var quickAccessButton in EnumerateQuickAccessToolbarButtons())
                yield return quickAccessButton;

            yield break;
        }

        if (scope == RibbonKeyTipScope.Commands &&
            IsStartScreenVisible() &&
            StartScreenOverlay is not null)
        {
            foreach (var element in EnumerateKeyTipCandidateDescendants(StartScreenOverlay))
                yield return element;

            yield break;
        }

        if (scope == RibbonKeyTipScope.Commands &&
            RibbonTabs?.SelectedItem is TabItem selectedTab)
        {
            var selectedRoot = selectedTab.Content as DependencyObject ?? selectedTab;
            foreach (var element in EnumerateKeyTipCandidateDescendants(selectedRoot))
                yield return element;

            yield break;
        }

        if (RootGrid is not null)
        {
            foreach (var element in EnumerateKeyTipCandidateDescendants(RootGrid))
                yield return element;
        }
    }

    private static IEnumerable<FrameworkElement> EnumerateKeyTipCandidateDescendants(DependencyObject root) =>
        EnumerateVisualDescendants(root)
            .Concat(EnumerateLogicalDescendants(root))
            .OfType<FrameworkElement>();

    private bool IsVisibleKeyTipElement(FrameworkElement element, RibbonKeyTipScope scope) =>
        !ReferenceEquals(element, KeyTipOverlay) &&
        element.IsVisible &&
        element.ActualWidth > 0 &&
        element.ActualHeight > 0 &&
        (scope != RibbonKeyTipScope.Commands || !IsStartScreenVisible() || IsInsideStartScreenOverlay(element)) &&
        (scope != RibbonKeyTipScope.Commands || !IsInsideUnselectedTabItem(element)) &&
        ShouldShowKeyTipElement(element, scope) &&
        IsEnabledKeyTipTarget(element) &&
        !string.IsNullOrWhiteSpace(RibbonTooltip.GetKeyTip(element));

    private void InvalidateKeyTipCandidateCaches()
    {
        InvalidateVisibleKeyTipElementCache();
        InvalidateActiveMenuKeyTipItems();
    }

    private void InvalidateVisibleKeyTipElementCache()
    {
        _visibleKeyTipElementCache = null;
        _visibleKeyTipElementCacheScope = RibbonKeyTipScope.None;
    }

    private void InvalidateActiveMenuKeyTipItems()
    {
        _activeMenuKeyTipItemCache = null;
        _activeMenuKeyTipItemCacheOwner = null;
    }

    private bool IsStartScreenVisible() =>
        StartScreenOverlay?.Visibility == Visibility.Visible;

    private bool IsInsideStartScreenOverlay(DependencyObject element)
    {
        for (DependencyObject? current = element; current is not null; current = GetTreeParent(current))
        {
            if (ReferenceEquals(current, StartScreenOverlay))
                return true;
        }

        return false;
    }

    private static bool IsInsideUnselectedTabItem(DependencyObject element)
    {
        for (DependencyObject? current = element; current is not null; current = GetTreeParent(current))
        {
            if (current is TabItem tabItem)
                return !tabItem.IsSelected;
        }

        return false;
    }

    private static DependencyObject? GetTreeParent(DependencyObject element)
    {
        try
        {
            if (element is Visual)
                return VisualTreeHelper.GetParent(element);
        }
        catch (InvalidOperationException)
        {
        }

        return LogicalTreeHelper.GetParent(element);
    }

}
