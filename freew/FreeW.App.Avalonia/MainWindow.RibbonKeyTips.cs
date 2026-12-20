using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Free.Shared.Ribbon;
using Free.Shared.Ribbon.Avalonia;
using Free.Shared.Ribbon.KeyTips;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private RibbonDefinition? _ribbonKeyTipDefinition;
    private RibbonTab? _keyTipTab;
    private IReadOnlyList<RibbonMenuItem>? _keyTipMenu;
    private string _keyTipSequence = string.Empty;
    private string _keyTipPath = string.Empty;
    private MenuFlyout? _keyTipGroupFlyout;
    private IReadOnlyList<MenuItem>? _keyTipRenderedItems;

    private bool TryHandleRibbonKeyTips(KeyEventArgs args)
    {
        var transition = AvaloniaRibbonKeyTipInputPlanner.ResolveModeTransition(
            args.Key, args.KeyModifiers, _ribbonKeyTipsVisible);
        if (transition.ModeVisible is { } visible)
            SetRibbonKeyTipsVisible(visible);
        if (!transition.ShouldRouteToken)
        {
            if (transition.Handled)
                args.Handled = true;
            return transition.Handled;
        }

        if (_ribbonControl is null || transition.Token is not { } token)
            return false;

        if (args.KeyModifiers != KeyModifiers.None)
        {
            SetRibbonKeyTipsVisible(false);
            return false;
        }

        _keyTipSequence += token;
        if (_keyTipTab is null)
        {
            if (AvaloniaRibbonRenderer.TryActivateTopLevelKeyTip(_ribbonControl, _keyTipSequence))
            {
                if (string.Equals(_keyTipSequence, "F", StringComparison.OrdinalIgnoreCase))
                {
                    SetRibbonKeyTipsVisible(false);
                    args.Handled = true;
                    return true;
                }
                var id = ((_ribbonControl as TabControl)?.SelectedItem as TabItem)?.Tag as string;
                _keyTipTab = id is null ? null : _ribbonKeyTipDefinition?.FindTab(id);
                _keyTipPath = _keyTipSequence;
                _keyTipSequence = string.Empty;
                if (_keyTipTab is null)
                    SetRibbonKeyTipsVisible(false); // File opens Backstage.
                else
                    AvaloniaRibbonRenderer.SetKeyTipScope(_ribbonControl, showTabs: false, showCommands: true);
                args.Handled = true;
                return true;
            }

            var prefix = _ribbonKeyTipDefinition?.Tabs.Any(tab =>
                RibbonKeyTipText.Normalize(tab.KeyTip)?.StartsWith(_keyTipSequence, StringComparison.OrdinalIgnoreCase) == true) == true;
            if (!prefix)
                _keyTipSequence = string.Empty;
            args.Handled = prefix;
            return prefix;
        }

        var controls = _keyTipTab.Groups.SelectMany(group => group.Launcher is { } launcher
            ? group.Controls.Append(new RibbonButton(launcher.CommandId, launcher.TooltipTitle) { KeyTip = launcher.KeyTip })
            : group.Controls).ToArray();
        if (_keyTipMenu is null)
        {
            var groupMatch = TryOpenCollapsedKeyTipGroup();
            if (groupMatch != RibbonKeyTipResolutionKind.NoMatch)
            {
                args.Handled = true;
                return true;
            }

            var match = RibbonKeyTipResolutionPlanner.Resolve(controls, _keyTipSequence, control => control.KeyTip,
                control => IsKeyTipCommandEnabled(control.CommandId),
                control => control is RibbonDropdown or RibbonSplitButton or RibbonComboBox);
            if (match.Kind == RibbonKeyTipResolutionKind.Prefix)
            {
                args.Handled = true;
                return true;
            }
            if (match.Kind == RibbonKeyTipResolutionKind.Exact)
            {
                var control = controls[match.ExactIndex];
                var path = _keyTipPath + _keyTipSequence;
                if (AvaloniaRibbonRenderer.TryActivateKeyTip(_ribbonControl, path))
                {
                    _keyTipMenu = control switch
                    {
                        RibbonDropdown dropdown when dropdown.Menu.Items.Count > 0 => dropdown.Menu.Items,
                        RibbonSplitButton split when split.Menu.Items.Count > 0 => split.Menu.Items,
                        _ => null
                    };
                    if (_keyTipMenu is null)
                        SetRibbonKeyTipsVisible(false);
                    else
                    {
                        _keyTipPath = path;
                        _keyTipSequence = string.Empty;
                        AvaloniaRibbonRenderer.SetKeyTipScope(_ribbonControl, showTabs: false, showCommands: false);
                    }
                    args.Handled = true;
                    return true;
                }
            }
        }
        else
        {
            var match = RibbonKeyTipResolutionPlanner.Resolve(_keyTipMenu, _keyTipSequence, item => item.KeyTip,
                item => item.IsEnabled && item.Kind == RibbonMenuItemKind.Command, item => item.Children.Count > 0);
            if (match.Kind == RibbonKeyTipResolutionKind.Prefix)
            {
                args.Handled = true;
                return true;
            }
            if (match.Kind == RibbonKeyTipResolutionKind.Exact)
            {
                var item = _keyTipMenu[match.ExactIndex];
                if (_keyTipRenderedItems is not null)
                {
                    var renderedIndex = _keyTipMenu.Take(match.ExactIndex)
                        .Count(candidate => candidate.Kind != RibbonMenuItemKind.Separator);
                    if (renderedIndex < _keyTipRenderedItems.Count && _keyTipRenderedItems[renderedIndex].IsEnabled)
                    {
                        var rendered = _keyTipRenderedItems[renderedIndex];
                        if (item.Children.Count > 0)
                        {
                            rendered.IsSubMenuOpen = true;
                            AvaloniaRibbonRenderer.SetMenuKeyTipsVisible(rendered, true);
                            _keyTipRenderedItems = rendered.Items.OfType<MenuItem>().ToArray();
                            _keyTipMenu = item.Children;
                            _keyTipSequence = string.Empty;
                        }
                        else
                        {
                            rendered.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, rendered));
                            SetRibbonKeyTipsVisible(false);
                        }
                        args.Handled = true;
                        return true;
                    }
                }
                else
                {
                    var path = _keyTipPath + _keyTipSequence;
                    if (AvaloniaRibbonRenderer.TryActivateKeyTip(_ribbonControl, path))
                    {
                        if (item.Children.Count == 0)
                            SetRibbonKeyTipsVisible(false);
                        else
                        {
                            _keyTipMenu = item.Children;
                            _keyTipPath = path;
                            _keyTipSequence = string.Empty;
                        }
                        args.Handled = true;
                        return true;
                    }
                }
            }
        }

        _keyTipSequence = string.Empty;
        args.Handled = true;
        return true;
    }

    private RibbonKeyTipResolutionKind TryOpenCollapsedKeyTipGroup()
    {
        if (_ribbonControl is null || _keyTipTab is null)
            return RibbonKeyTipResolutionKind.NoMatch;

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<(RibbonGroup Group, string Tip, Button Button)>();
        foreach (var group in _keyTipTab.Groups)
        {
            var tip = RibbonCollapsedGroupPresentationPlanner.ResolveGroupKeyTip(group, used);
            var button = _ribbonControl.GetVisualDescendants().OfType<Button>().FirstOrDefault(candidate =>
                candidate.IsVisible && candidate.Bounds.Width > 0 &&
                string.Equals(candidate.Tag as string, $"collapsed:{group.Id}", StringComparison.Ordinal));
            if (button?.Flyout is MenuFlyout)
                candidates.Add((group, tip, button));
        }

        var match = RibbonKeyTipResolutionPlanner.Resolve(candidates, _keyTipSequence, candidate => candidate.Tip);
        if (match.Kind != RibbonKeyTipResolutionKind.Exact)
            return match.Kind;

        var (matchedGroup, _, matchedButton) = candidates[match.ExactIndex];
        if (matchedButton.Flyout is not MenuFlyout flyout)
            return RibbonKeyTipResolutionKind.NoMatch;

        var items = new List<RibbonMenuItem>();
        foreach (var control in RibbonCollapsedGroupPresentationPlanner.GetOverflowControls(matchedGroup))
        {
            if (control is RibbonSplitButton split)
            {
                items.Add(new RibbonMenuItem(split.Label, split.CommandId, split.KeyTip));
                items.AddRange(split.Menu.Items.Where(item => item.Kind == RibbonMenuItemKind.Separator ||
                    (item.CommandId != split.CommandId && !string.Equals(item.Header, split.Label, StringComparison.OrdinalIgnoreCase))));
            }
            else
            {
                var children = control is RibbonDropdown dropdown ? dropdown.Menu.Items : null;
                items.Add(new RibbonMenuItem(control.Label, control.CommandId, control.KeyTip, Children: children));
            }
        }

        flyout.ShowAt(matchedButton);
        AvaloniaRibbonRenderer.SetMenuKeyTipsVisible(flyout, true);
        _keyTipGroupFlyout = flyout;
        _keyTipRenderedItems = flyout.Items.OfType<MenuItem>().ToArray();
        _keyTipMenu = items;
        _keyTipSequence = string.Empty;
        AvaloniaRibbonRenderer.SetKeyTipScope(_ribbonControl, showTabs: false, showCommands: false);
        return RibbonKeyTipResolutionKind.Exact;
    }

    private bool IsKeyTipCommandEnabled(RibbonCommandId id) =>
        _ribbonRegistry?.TryGet(id, out var command) == true && command is not null &&
        (command is not IRibbonStatefulCommand stateful || stateful.GetState().IsEnabled);

    private void SetRibbonKeyTipsVisible(bool visible)
    {
        if (_keyTipGroupFlyout is { } flyout)
        {
            AvaloniaRibbonRenderer.SetMenuKeyTipsVisible(flyout, false);
            flyout.Hide();
        }
        _keyTipGroupFlyout = null;
        _keyTipRenderedItems = null;
        _ribbonKeyTipsVisible = visible;
        _keyTipTab = null;
        _keyTipMenu = null;
        _keyTipSequence = string.Empty;
        _keyTipPath = string.Empty;
        if (_ribbonControl is not null)
        {
            if (visible)
                AvaloniaRibbonRenderer.SetKeyTipScope(_ribbonControl, showTabs: true, showCommands: false);
            else
                AvaloniaRibbonRenderer.SetTopLevelKeyTipsVisible(_ribbonControl, false);
        }
    }
}
