using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Free.Shared.Ribbon;
using Free.Shared.Ribbon.Avalonia;
using FreeX.App.Presentation.Backstage;
using FreeX.App.Presentation.Shell;
using FreeX.App.Services;
using FreeX.App.Services.Ribbon;
using AvaloniaVerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private const int AvaloniaQuickAccessHistoryMaxCount = 16;

    private readonly StackPanel _avaloniaQuickAccessToolbar = new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 1,
        Margin = new Thickness(4, 2),
    };
    private readonly Dictionary<string, Button> _avaloniaQuickAccessButtons =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Button> _avaloniaQuickAccessKeyTipButtons =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Button, Border> _avaloniaQuickAccessKeyTipBadges = [];
    private AppOptions? _avaloniaQuickAccessOptions;
    private Panel? _avaloniaQuickAccessTitleBarHost;
    private Border? _avaloniaQuickAccessBelowRibbonHost;

    private Border CreateAvaloniaQuickAccessBelowRibbonHost()
    {
        var host = new Border
        {
            Height = 0,
            IsVisible = false,
            Background = ChromeSurface,
            BorderBrush = ToolbarBorder,
            BorderThickness = new Thickness(0, 0, 0, 1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        AutomationProperties.SetAutomationId(host, "BelowRibbonQuickAccessToolbarHost");
        AutomationProperties.SetName(host, UiText.Get("QuickAccessToolbar_BelowRibbonAutomationName"));
        return host;
    }

    private void PopulateQuickAccessToolbar(Panel titleBarHost, Border belowRibbonHost)
    {
        ArgumentNullException.ThrowIfNull(titleBarHost);
        ArgumentNullException.ThrowIfNull(belowRibbonHost);

        _avaloniaQuickAccessTitleBarHost = titleBarHost;
        _avaloniaQuickAccessBelowRibbonHost = belowRibbonHost;
        titleBarHost.Children.Clear();
        AutomationProperties.SetAutomationId(_avaloniaQuickAccessToolbar, "QuickAccessToolbar");
        AutomationProperties.SetName(_avaloniaQuickAccessToolbar, UiText.Get("Options_QuickAccessToolbar"));
        WindowDecorationProperties.SetElementRole(
            _avaloniaQuickAccessToolbar,
            WindowDecorationsElementRole.User);

        _avaloniaQuickAccessOptions = _optionsRuntimeSession.LiveOptions;
        RebuildAvaloniaQuickAccessToolbar();
    }

    private void ApplyAvaloniaQuickAccessToolbarPlacement()
    {
        if (_avaloniaQuickAccessTitleBarHost is null || _avaloniaQuickAccessBelowRibbonHost is null)
            return;

        _avaloniaQuickAccessTitleBarHost.Children.Remove(_avaloniaQuickAccessToolbar);
        if (ReferenceEquals(_avaloniaQuickAccessBelowRibbonHost.Child, _avaloniaQuickAccessToolbar))
            _avaloniaQuickAccessBelowRibbonHost.Child = null;

        var showToolbar = _avaloniaQuickAccessOptions?.ShowQuickAccessToolbar != false;
        var showBelowRibbon = _avaloniaQuickAccessOptions?.QuickAccessToolbarBelowRibbon == true;
        if (!showToolbar)
        {
            _avaloniaQuickAccessBelowRibbonHost.Height = 0;
            _avaloniaQuickAccessBelowRibbonHost.IsVisible = false;
            return;
        }

        if (showBelowRibbon)
        {
            _avaloniaQuickAccessBelowRibbonHost.Child = _avaloniaQuickAccessToolbar;
            _avaloniaQuickAccessBelowRibbonHost.Height = 30;
            _avaloniaQuickAccessBelowRibbonHost.IsVisible = true;
            return;
        }

        _avaloniaQuickAccessBelowRibbonHost.Height = 0;
        _avaloniaQuickAccessBelowRibbonHost.IsVisible = false;
        _avaloniaQuickAccessTitleBarHost.Children.Add(_avaloniaQuickAccessToolbar);
    }

    private void RebuildAvaloniaQuickAccessToolbar()
    {
        if (_avaloniaQuickAccessOptions is null)
            return;

        ApplyAvaloniaQuickAccessToolbarPlacement();
        _avaloniaQuickAccessToolbar.Children.Clear();
        _avaloniaQuickAccessButtons.Clear();
        _avaloniaQuickAccessKeyTipButtons.Clear();
        _avaloniaQuickAccessKeyTipBadges.Clear();
        var commands = QuickAccessToolbarCatalog.Normalize(_avaloniaQuickAccessOptions.QuickAccessToolbarCommands);
        _avaloniaQuickAccessOptions.QuickAccessToolbarCommands = commands.Select(command => command.Id).ToList();
        var showBelowRibbon = _avaloniaQuickAccessOptions.QuickAccessToolbarBelowRibbon;
        var showCommandLabels = showBelowRibbon && _avaloniaQuickAccessOptions.ShowQuickAccessToolbarCommandLabels;

        if (!_avaloniaQuickAccessOptions.ShowQuickAccessToolbar)
        {
            RefreshAvaloniaQuickAccessToolbarState();
            RefreshAvaloniaQuickAccessKeyTipBadges();
            return;
        }

        for (var index = 0; index < commands.Count; index++)
        {
            var command = commands[index];
            var keyTip = QuickAccessToolbarCatalog.FormatKeyTip(index + 1);
            var button = CreateAvaloniaQuickAccessButton(command, showBelowRibbon, showCommandLabels, keyTip);
            _avaloniaQuickAccessToolbar.Children.Add(button);
            _avaloniaQuickAccessButtons[command.Id] = button;
            _avaloniaQuickAccessKeyTipButtons[keyTip] = button;

            if (IsAvaloniaQuickAccessHistoryCommand(command.Id))
                _avaloniaQuickAccessToolbar.Children.Add(CreateAvaloniaQuickAccessHistoryButton(command, showBelowRibbon));
        }

        RefreshAvaloniaQuickAccessToolbarState();
        RefreshAvaloniaQuickAccessKeyTipBadges();
    }

    private Button CreateAvaloniaQuickAccessButton(
        QuickAccessToolbarCommandDefinition command,
        bool showBelowRibbon,
        bool showCommandLabel,
        string keyTip)
    {
        var foreground = showBelowRibbon ? PrimaryInk : TitleBarForeground;
        var keyTipBadge = CreateAvaloniaQuickAccessKeyTipBadge(keyTip);
        var iconSurface = new Grid
        {
            IsHitTestVisible = false,
            Children =
            {
                AvaloniaRibbonIcons.BuildMonochrome(command.IconKind, 16, command.Id, foreground),
                keyTipBadge,
            },
        };
        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = showCommandLabel ? 5 : 0,
            IsHitTestVisible = false,
            Children = { iconSurface },
        };
        if (showCommandLabel)
        {
            content.Children.Add(new TextBlock
            {
                Text = UiText.Get(command.TitleResourceKey),
                VerticalAlignment = AvaloniaVerticalAlignment.Center,
            });
        }
        var button = new Button
        {
            Width = showCommandLabel ? double.NaN : IsAvaloniaQuickAccessHistoryCommand(command.Id) ? 24 : 26,
            Height = showCommandLabel ? 30 : 24,
            MinWidth = showCommandLabel ? 48 : 0,
            Padding = showCommandLabel ? new Thickness(6, 3) : new Thickness(3),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = foreground,
            Content = content,
            Tag = command.Id,
        };
        _avaloniaQuickAccessKeyTipBadges[button] = keyTipBadge;
        ApplyAvaloniaQuickAccessFlatDisabledChrome(button);
        WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
        AutomationProperties.SetAutomationId(button, command.AutomationId);
        AutomationProperties.SetName(button, UiText.Get(command.TitleResourceKey));
        ApplyAvaloniaQuickAccessTooltip(
            button,
            UiText.Get(command.TitleResourceKey),
            UiText.Get(command.DescriptionResourceKey),
            keyTip);
        button.Click += (_, args) => ExecuteAvaloniaQuickAccessCommand(command, button, args);
        AttachAvaloniaQuickAccessCustomization(button, command.Id);
        return button;
    }

    // WPF CreateQuickAccessToolbarButton: RibbonTooltip title, description and QAT key tip.
    internal static void ApplyAvaloniaQuickAccessTooltip(Control button, string title, string? description, string? keyTip)
    {
        ToolTip.SetTip(button, AvaloniaRibbonRenderer.CreateRibbonTooltipContent(title, description, keyTip));
        ToolTip.SetShowDelay(button, 500);
    }

    private const double AvaloniaQuickAccessDisabledOpacity = 0.42;

    // Fluent paints a :disabled Button with an opaque grey plate (ButtonBackgroundDisabled). In the
    // title bar that shows as grey squares behind Undo/Redo; the WPF host keeps disabled QAT buttons
    // flat, so override the per-button theme resources the Fluent template resolves dynamically.
    private static void ApplyAvaloniaQuickAccessFlatDisabledChrome(Button button)
    {
        button.Resources["ButtonBackgroundDisabled"] = Brushes.Transparent;
        button.Resources["ButtonBorderBrushDisabled"] = Brushes.Transparent;
    }

    private static Border CreateAvaloniaQuickAccessKeyTipBadge(string keyTip) => new()
    {
        Tag = "QuickAccessKeyTipBadge",
        Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF4, 0xCE)),
        BorderBrush = new SolidColorBrush(Color.FromRgb(0x76, 0x70, 0x5C)),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(2),
        Padding = new Thickness(3, 0),
        MinWidth = 18,
        HorizontalAlignment = HorizontalAlignment.Right,
        VerticalAlignment = VerticalAlignment.Top,
        Margin = new Thickness(0, -7, -5, 0),
        IsVisible = false,
        IsHitTestVisible = false,
        Child = new TextBlock
        {
            Text = keyTip,
            FontFamily = Free.Shared.Shell.Avalonia.AvaloniaCompactDialogChrome.ResolveUiFontFamily("Segoe UI"),
            FontSize = 10,
            Foreground = Brushes.Black,
            HorizontalAlignment = HorizontalAlignment.Center,
        },
    };

    private Button CreateAvaloniaQuickAccessHistoryButton(
        QuickAccessToolbarCommandDefinition command,
        bool showBelowRibbon)
    {
        var foreground = showBelowRibbon ? PrimaryInk : TitleBarForeground;
        var button = new Button
        {
            Width = 14,
            Height = 24,
            Padding = new Thickness(1),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = foreground,
            Content = AvaloniaRibbonIcons.BuildMonochrome(
                RibbonCommandIconKind.ChevronDown,
                8,
                $"{command.Id}-history",
                foreground),
            Tag = $"{command.Id}.History",
        };
        ApplyAvaloniaQuickAccessFlatDisabledChrome(button);
        WindowDecorationProperties.SetElementRole(button, WindowDecorationsElementRole.User);
        AutomationProperties.SetAutomationId(button, $"{command.Id}QatHistoryButton");
        AutomationProperties.SetName(
            button,
            UiText.Format("QuickAccessToolbar_HistoryAutomationNameFormat", command.CommandName));
        var commandTitle = UiText.Get(command.TitleResourceKey);
        ApplyAvaloniaQuickAccessTooltip(
            button,
            UiText.Format("QuickAccessToolbar_HistoryAutomationNameFormat", commandTitle),
            UiText.Format("QuickAccessToolbar_HistoryDescriptionFormat", commandTitle.ToLowerInvariant()),
            keyTip: null);
        var menu = AvaloniaManagedContextMenu.Attach(
            button,
            () => AvaloniaQuickAccessToolbarContextMenu.BuildHistoryItems(
                CreateAvaloniaQuickAccessHistoryState(command.Id),
                item => ExecuteAvaloniaQuickAccessHistory(command.Id, item.ActionCount)));
        button.Click += (_, _) => menu.Open(button);
        return button;
    }

    private void AttachAvaloniaQuickAccessCustomization(Control anchor, string commandId) =>
        AvaloniaManagedContextMenu.Attach(
            anchor,
            () => AvaloniaQuickAccessToolbarContextMenu.BuildCustomizationItems(
                CreateAvaloniaQuickAccessCustomizationMenuState(commandId),
                UiText.Get,
                ApplyAvaloniaQuickAccessCustomization));

    private QuickAccessToolbarCustomizationMenuState CreateAvaloniaQuickAccessCustomizationMenuState(
        string commandId)
    {
        _avaloniaQuickAccessOptions = _optionsRuntimeSession.Reload();
        return new QuickAccessToolbarCustomizationMenuState(
            commandId,
            _avaloniaQuickAccessOptions.QuickAccessToolbarCommands);
    }

    private void AttachRibbonQuickAccessCustomization(Button button)
    {
        if (!TryResolveRibbonQuickAccessCommand(button, out var command))
            return;

        AttachAvaloniaQuickAccessCustomization(button, command.Id);
    }

    internal static bool TryResolveRibbonQuickAccessCommand(
        Button button,
        out QuickAccessToolbarCommandDefinition command)
    {
        ArgumentNullException.ThrowIfNull(button);

        // The shared renderer tags every command-bearing ribbon control with its stable command ID.
        // Use that metadata first so icon-only controls such as Bold, Italic, and Underline remain
        // customizable even though their visual content contains no text.
        if (button.Tag is string commandId && QuickAccessToolbarCatalog.TryGet(commandId, out command))
            return true;

        // Keep the text fallback for controls whose command identity is supplied only by their
        // localized label or by custom ribbon content.
        var label = EnumerateControlText(button.Content as Control).FirstOrDefault(text =>
            QuickAccessToolbarCatalog.TryGetByCommandName(text, out _));
        if (label is not null && QuickAccessToolbarCatalog.TryGetByCommandName(label, out command))
            return true;

        command = null!;
        return false;
    }

    private static IEnumerable<string> EnumerateControlText(Control? control)
    {
        switch (control)
        {
            case TextBlock text when !string.IsNullOrWhiteSpace(text.Text):
                yield return text.Text.Trim();
                break;
            case Panel panel:
                foreach (var child in panel.Children)
                foreach (var value in EnumerateControlText(child))
                    yield return value;
                break;
            case ContentControl { Content: Control content }:
                foreach (var value in EnumerateControlText(content))
                    yield return value;
                break;
            case Decorator { Child: { } child }:
                foreach (var value in EnumerateControlText(child))
                    yield return value;
                break;
        }
    }

    private void ApplyAvaloniaQuickAccessCustomization(QuickAccessToolbarMenuCommand command)
    {
        var action = command.Action switch
        {
            QuickAccessToolbarMenuAction.Add => QuickAccessToolbarCustomizationAction.Add,
            QuickAccessToolbarMenuAction.Remove => QuickAccessToolbarCustomizationAction.Remove,
            _ => (QuickAccessToolbarCustomizationAction?)null,
        };
        if (action is null)
            return;

        var saveResult = _optionsRuntimeSession.MutateFresh(options =>
            options.QuickAccessToolbarCommands =
                QuickAccessToolbarCustomizationPlanner.Apply(
                options.QuickAccessToolbarCommands,
                command.CommandId,
                action.Value).ToList());
        _avaloniaQuickAccessOptions = saveResult.Options;
        RebuildAvaloniaQuickAccessToolbar();

        // The Quick Access Toolbar is an Excel-instance-wide preference, not scoped to this
        // window's own document (it lives in the single process-wide FreeXOptionsRuntimeSession
        // shared by every sibling MainWindow -- see NewWindow in MainWindow.WindowManagement.cs) --
        // every other open window (any document) must reflect the change immediately too, exactly
        // like the WPF host's ApplyQuickAccessToolbarCustomization broadcast
        // (MainWindow.QuickAccessToolbar.cs).
        WindowRegistry.NotifyQuickAccessToolbarChanged(this);
    }

    /// <summary>
    /// AvaloniaWorkbookWindowRegistry.NotifyQuickAccessToolbarChanged: refreshes this window's
    /// shared-options chrome after another window changes an instance-wide display preference.
    /// That includes the Quick Access Toolbar and selection-edge Quick Analysis affordance.
    /// </summary>
    internal void ApplyQuickAccessToolbarChanged()
    {
        RebuildAvaloniaQuickAccessToolbar();
        RefreshQuickAnalysisSelectionVisibilityForSharedOptions();
    }

    private QuickAccessToolbarHistoryMenuState CreateAvaloniaQuickAccessHistoryState(string commandId)
    {
        var isRedo = string.Equals(commandId, QuickAccessToolbarCommandIds.Redo, StringComparison.OrdinalIgnoreCase);
        var entries = isRedo
            ? _session.GetRedoHistory(AvaloniaQuickAccessHistoryMaxCount)
            : _session.GetUndoHistory(AvaloniaQuickAccessHistoryMaxCount);
        return new QuickAccessToolbarHistoryMenuState(isRedo, entries.Select(entry => entry.Label).ToArray());
    }

    private void ExecuteAvaloniaQuickAccessHistory(string commandId, int actionCount)
    {
        for (var index = 0; index < actionCount; index++)
        {
            if (string.Equals(commandId, QuickAccessToolbarCommandIds.Undo, StringComparison.OrdinalIgnoreCase))
            {
                if (!_session.CanUndo)
                    break;
                UndoLastEdit();
            }
            else
            {
                if (!_session.CanRedo)
                    break;
                RedoLastEdit();
            }
        }
    }

    /// <summary>
    /// Entry point wired to every Quick Access Toolbar button. Guarded because the dispatch below is
    /// <c>async void</c> at the call site: an exception escaping it terminates the process. The
    /// commands it fans out to include Print, whose printer enumeration routinely fails on Linux
    /// (no CUPS/DBus), so a single toolbar click could kill the app.
    /// </summary>
    private void ExecuteAvaloniaQuickAccessCommand(
        QuickAccessToolbarCommandDefinition command,
        object sender,
        RoutedEventArgs args) =>
        RunGuarded(() => ExecuteAvaloniaQuickAccessCommandAsync(command, sender, args));

    private async Task ExecuteAvaloniaQuickAccessCommandAsync(
        QuickAccessToolbarCommandDefinition command,
        object sender,
        RoutedEventArgs args)
    {
        if (WorkbookApplicationCommandRouter.TryRouteQuickAccess(command.Id, out var route))
        {
            await WorkbookApplicationCommands.TryExecuteAsync(
                route,
                nativeSource: sender,
                nativeEventArgs: args);
            return;
        }

        if (_ribbonControl is null)
            return;

        foreach (var button in EnumerateRibbonControls(_ribbonControl).OfType<Button>())
        {
            if (!EnumerateControlText(button.Content as Control)
                    .Any(label => string.Equals(label, command.CommandName, StringComparison.OrdinalIgnoreCase)))
                continue;

            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
            return;
        }
    }

    private void RefreshAvaloniaQuickAccessToolbarState()
    {
        var state = new QuickAccessCommandState(
            _session.CanUndo,
            _session.CanRedo,
            HasActiveWorksheet: _session.Workbook.GetSheet(_session.ActiveSheet.Id) is not null,
            HasSelection: _session.SelectedRanges.Count > 0);
        foreach (var (commandId, button) in _avaloniaQuickAccessButtons)
        {
            button.IsEnabled = QuickAccessCommandStateResolver.CanExecute(commandId, state);
            // The glyph carries an explicit brush, so dim the whole button like the WPF title-bar
            // button style does instead of relying on Fluent's disabled foreground.
            button.Opacity = button.IsEnabled ? 1 : AvaloniaQuickAccessDisabledOpacity;
        }

        RefreshAvaloniaQuickAccessKeyTipBadges();
    }

    private void RefreshAvaloniaQuickAccessKeyTipBadges()
    {
        foreach (var (button, badge) in _avaloniaQuickAccessKeyTipBadges)
            badge.IsVisible = _ribbonKeyTipsVisible && button.IsEffectivelyEnabled;
    }

    private static bool IsAvaloniaQuickAccessHistoryCommand(string commandId) =>
        string.Equals(commandId, QuickAccessToolbarCommandIds.Undo, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(commandId, QuickAccessToolbarCommandIds.Redo, StringComparison.OrdinalIgnoreCase);

    private void ApplyBackstageRecentFileAction(
        Free.Shared.AppServices.RecentFileEntry entry,
        BackstageRecentFileMenuAction action) =>
        ApplyBackstageRecentFileAction(entry.Path, action);

    private void ApplyBackstageRecentFileAction(
        string path,
        BackstageRecentFileMenuAction action)
    {
        switch (action)
        {
            case BackstageRecentFileMenuAction.Pin:
                _recentFiles.Pin(path);
                break;
            case BackstageRecentFileMenuAction.Unpin:
                _recentFiles.Unpin(path);
                break;
            case BackstageRecentFileMenuAction.Remove:
                _recentFiles.Remove(path);
                break;
        }

        TryActivateBackstagePane(FreeXBackstagePaneId.Home);
    }
}
