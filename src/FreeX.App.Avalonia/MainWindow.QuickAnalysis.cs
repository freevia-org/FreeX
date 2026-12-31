using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Threading;

using Free.Shared.Shell.Avalonia;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.QuickAnalysis;
using FreeX.App.Services;
using FreeX.Core.Model;

using AvaloniaVerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace FreeX.App.Avalonia;

public sealed partial class MainWindow
{
    private Popup? _quickAnalysisPopup;
    private readonly QuickAnalysisShellSession _quickAnalysisSession = new();

    // Grid rows and columns are laid out sequentially with minimum display sizes.
    // Preview and popup coordinates must use that same projection, including split panes.
    private static ViewportModel CreateQuickAnalysisDisplayViewport(ViewportModel viewport, double zoomFactor)
    {
        var projected = viewport with
        {
            RowMetrics = CombineSplitRowMetrics(viewport),
            ColMetrics = CombineSplitColumnMetrics(viewport)
        };
        return FreeX.App.Presentation.PageLayout.PageBreakPreviewInstructionBuilder.ProjectToDisplaySpace(
            projected, zoomFactor, MinimumDisplayedColumnWidth, MinimumDisplayedRowHeight);
    }

    /// <summary>
    /// Opens the Quick Analysis popup for the current multi-cell selection. The UI-free
    /// <see cref="QuickAnalysisShellRequestPlanner"/> plans selection support, grouped display items,
    /// shell actions, and hover metadata. Each item is rendered as a native button and dispatched through
    /// the existing dialog and command paths shared with the rest of the Avalonia shell.
    /// </summary>
    private Task ShowQuickAnalysisDialogAsync()
    {
        if (!TryCommitPendingFormulaEdit())
            return Task.CompletedTask;

        if (_quickAnalysisPopup is { } existingPopup)
            existingPopup.IsOpen = false;
        var openPlan = _quickAnalysisSession.PlanOpen(
            _session.ActiveSheet,
            _session.SelectedRange,
            QuickAnalysisShellCapabilities.DialogBacked,
            _session.Workbook);
        if (!openPlan.CanOpen || openPlan.Selection is not { } range)
        {
            ShowQuickAnalysisOpenIssue(openPlan);
            return Task.CompletedTask;
        }

        var shellPlan = openPlan.ShellPlan;
        var popup = new Popup
        {
            PlacementTarget = _sheetGridHost,
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.TopLeft,
            PlacementGravity = PopupGravity.BottomRight,
            IsLightDismissEnabled = true,
        };
        _quickAnalysisPopup = popup;
        // Popup content is hosted in a separate native root. Give it the window's logical parent
        // so it inherits the Avalonia theme and the same resource tree as other shell popups.
        ((ISetLogicalParent)popup).SetParent(this);

        var viewport = _session.Viewport;
        var zoomFactor = GetActiveZoomFactor();
        var anchor = QuickAnalysisMenuPlacementPlanner.BuildAnchor(
            range,
            CreateQuickAnalysisDisplayViewport(viewport, zoomFactor),
            _session.IsShowingHeadings ? GetRowHeaderWidth(viewport, zoomFactor) : 0,
            _session.IsShowingHeadings ? GetColumnHeaderHeight(viewport, zoomFactor) : 0);
        const double preferredMenuWidth = 390;
        const double preferredMenuHeight = 420;
        var availableWidth = _sheetGridHost.Bounds.Width > 0 ? _sheetGridHost.Bounds.Width : preferredMenuWidth;
        var availableHeight = _sheetGridHost.Bounds.Height > 0 ? _sheetGridHost.Bounds.Height : preferredMenuHeight;
        var menuWidth = Math.Min(preferredMenuWidth, availableWidth);
        var menuHeight = Math.Min(preferredMenuHeight, availableHeight);
        var tabsMaxHeight = Math.Max(0, menuHeight - 92);
        var popupLeft = availableWidth > 0
            ? Math.Clamp(anchor.X, 0, Math.Max(0, availableWidth - menuWidth))
            : anchor.X;
        var popupTop = availableHeight > 0
            ? Math.Clamp(anchor.Y, 0, Math.Max(0, availableHeight - menuHeight))
            : anchor.Y;
        popup.PlacementRect = new Rect(popupLeft, popupTop, 1, 1);

        var previewInteraction = new QuickAnalysisPreviewInteraction(ShowQuickAnalysisPreview, ClearQuickAnalysisPreview);
        var tabs = new TabControl
        {
            MinHeight = Math.Min(230, tabsMaxHeight),
            MaxHeight = tabsMaxHeight,
        };
        AutomationProperties.SetAutomationId(tabs, "QuickAnalysisTabs");
        tabs.SelectionChanged += (_, _) => previewInteraction.Reset();
        Button? firstEnabledOption = null;
        TabItem? firstEnabledTab = null;
        foreach (var group in shellPlan.Groups)
        {
            var buttonRow = new WrapPanel { Orientation = Orientation.Horizontal };
            var tab = new TabItem
            {
                Header = UiText.Get(group.TitleResourceKey),
                Content = new ScrollViewer
                {
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    Content = buttonRow,
                },
            };
            foreach (var item in group.Items)
            {
                var button = CreateQuickAnalysisItemButton(popup, tab, item, previewInteraction);
                if (item.IsEnabled && firstEnabledOption is null)
                {
                    firstEnabledOption = button;
                    firstEnabledTab = tab;
                }
                buttonRow.Children.Add(button);
            }
            // Let keyboard users enter the selected category after switching tabs.
            tab.KeyDown += (_, args) =>
            {
                if (args.Handled || args.KeyModifiers != KeyModifiers.None || args.Key != Key.Down ||
                    !tab.IsFocused || !tab.IsSelected)
                    return;
                var first = buttonRow.Children.OfType<Button>().FirstOrDefault(button => button.IsEnabled);
                if (first?.Focus(NavigationMethod.Directional) == true)
                    args.Handled = true;
            };
            tabs.Items.Add(tab);
        }

        var closeButton = new Button { Content = UiText.Get("TableLoc_Close") };
        ApplyDialogButtonChrome(closeButton, 84);
        AutomationProperties.SetAutomationId(closeButton, "QuickAnalysisCloseButton");
        closeButton.Click += (_, _) => popup.IsOpen = false;

        var buttonBar = AvaloniaCompactDialogChrome.CreateActionRow([closeButton], new Thickness(0, 10, 0, 0));
        DockPanel.SetDock(buttonBar, Dock.Bottom);

        var content = new Border
        {
            Width = menuWidth,
            MaxHeight = menuHeight,
            Padding = new Thickness(10),
            Background = Brushes.White,
            BorderBrush = new ImmutableSolidColorBrush(Color.FromRgb(0xC6, 0xC6, 0xC6)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Child = new DockPanel
            {
                Children =
                {
                    buttonBar,
                    new StackPanel
                    {
                        Spacing = 6,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = UiText.Format("TableLoc_QaSuggestionsFor", FormatRangeReference(range)),
                                Foreground = HeaderForeground,
                                TextWrapping = TextWrapping.Wrap,
                            },
                            tabs,
                        },
                    },
                },
            },
        };
        AutomationProperties.SetAutomationId(content, "QuickAnalysisPopup");
        content.AddHandler(InputElement.KeyDownEvent, (_, args) =>
        {
            if (args.Key != Key.Escape)
                return;
            args.Handled = true;
            popup.IsOpen = false;
            _sheetGridHost.Focus();
        }, RoutingStrategies.Tunnel);
        if (firstEnabledTab is not null)
            tabs.SelectedItem = firstEnabledTab;
        popup.Child = content;
        var hasUserInput = false;
        content.AddHandler(InputElement.KeyDownEvent, (_, _) => hasUserInput = true, RoutingStrategies.Tunnel);
        content.AddHandler(InputElement.PointerPressedEvent, (_, _) => hasUserInput = true, RoutingStrategies.Tunnel);
        void FocusFirstEnabledOption()
        {
            if (!popup.IsOpen || hasUserInput || tabs.SelectedItem != firstEnabledTab ||
                firstEnabledOption is not { IsVisible: true, IsEffectivelyEnabled: true } option)
                return;

            option.Focus(NavigationMethod.Tab);
        }

        popup.Opened += (_, _) =>
        {
            // The native popup host can take activation after Popup.Opened on macOS, overriding an
            // immediate focus request. Retry at input priority and after the popup's first layout
            // so the first action receives actual keyboard focus.
            FocusFirstEnabledOption();
            Dispatcher.UIThread.Post(FocusFirstEnabledOption, DispatcherPriority.Input);
            Dispatcher.UIThread.Post(FocusFirstEnabledOption, DispatcherPriority.Background);
        };
        popup.Closed += (_, _) =>
        {
            previewInteraction.Reset(true);
            ((ISetLogicalParent)popup).SetParent(null);
            if (ReferenceEquals(_quickAnalysisPopup, popup))
                _quickAnalysisPopup = null;
        };

        popup.IsOpen = true;
        return Task.CompletedTask;
    }

    private Button CreateQuickAnalysisItemButton(
        Popup popup, TabItem tab, QuickAnalysisShellItemPlan item, QuickAnalysisPreviewInteraction previewInteraction)
    {
        var button = new Button
        {
            Content = CreateQuickAnalysisItemButtonContent(item),
            Width = 112,
            Height = 72,
            Margin = new Thickness(0, 0, 8, 8),
            Padding = new Thickness(8, 5),
            IsEnabled = item.IsEnabled,
        };
        AutomationProperties.SetName(button, item.Label);
        AutomationProperties.SetAutomationId(button, item.AutomationId);
        ToolTip.SetTip(button, item.ToolTip);
        button.PointerEntered += (_, _) => previewInteraction.PointerEntered(button, item);
        button.PointerExited += (_, _) => previewInteraction.PointerExited(button);
        button.KeyDown += (_, args) => MoveQuickAnalysisFocusWithArrow(button, tab, args);
        button.GotFocus += (_, _) => previewInteraction.FocusGained(button, item);
        button.LostFocus += (_, _) => previewInteraction.FocusLost(button);
        button.Click += (_, _) => RunGuarded(async () =>
        {
            popup.IsOpen = false;
            try
            {
                await ApplyQuickAnalysisItemAsync(item);
            }
            catch (Exception exception)
            {
                ShowEditIssue(exception.Message);
            }
        });
        return button;
    }

    // Pointer hover temporarily takes precedence. When it ends, the keyboard-focused
    // action remains the preview target until focus moves or the popup closes.
    private sealed class QuickAnalysisPreviewInteraction(
        Action<QuickAnalysisShellItemPlan> show, Action<bool> clear)
    {
        private (Button Button, QuickAnalysisShellItemPlan Item)? _hovered;
        private (Button Button, QuickAnalysisShellItemPlan Item)? _focused;

        public void PointerEntered(Button button, QuickAnalysisShellItemPlan item)
        {
            _hovered = (button, item);
            Update();
        }

        public void PointerExited(Button button)
        {
            if (_hovered?.Button != button)
                return;
            _hovered = null;
            Update();
        }

        public void FocusGained(Button button, QuickAnalysisShellItemPlan item)
        {
            _focused = (button, item);
            Update();
        }

        public void FocusLost(Button button)
        {
            if (_focused?.Button != button)
                return;
            _focused = null;
            Update();
        }

        public void Reset(bool resetStatus = false)
        {
            _hovered = null;
            _focused = null;
            clear(resetStatus);
        }

        private void Update()
        {
            if ((_hovered ?? _focused) is { } active)
                show(active.Item);
            else
                clear(true);
        }
    }

    private static void MoveQuickAnalysisFocusWithArrow(Button button, TabItem tab, KeyEventArgs args)
    {
        if (args.KeyModifiers != KeyModifiers.None ||
            args.Key is not (Key.Left or Key.Right or Key.Up or Key.Down) ||
            button.Parent is not WrapPanel row)
            return;

        var candidates = row.Children.OfType<Button>()
            .Where(candidate => candidate.IsEnabled && !ReferenceEquals(candidate, button))
            .ToArray();
        var origin = button.Bounds;
        var originCenterX = origin.X + (origin.Width / 2);
        var originCenterY = origin.Y + (origin.Height / 2);
        const double sameRowTolerance = 2;
        Button? target = args.Key switch
        {
            Key.Right => candidates
                .Where(candidate => Math.Abs(CenterY(candidate) - originCenterY) <= sameRowTolerance && CenterX(candidate) > originCenterX)
                .OrderBy(candidate => CenterX(candidate) - originCenterX)
                .FirstOrDefault(),
            Key.Left => candidates
                .Where(candidate => Math.Abs(CenterY(candidate) - originCenterY) <= sameRowTolerance && CenterX(candidate) < originCenterX)
                .OrderBy(candidate => originCenterX - CenterX(candidate))
                .FirstOrDefault(),
            Key.Down => candidates
                .Where(candidate => CenterY(candidate) > originCenterY)
                .OrderBy(candidate => CenterY(candidate) - originCenterY)
                .ThenBy(candidate => Math.Abs(CenterX(candidate) - originCenterX))
                .FirstOrDefault(),
            Key.Up => candidates
                .Where(candidate => CenterY(candidate) < originCenterY)
                .OrderBy(candidate => originCenterY - CenterY(candidate))
                .ThenBy(candidate => Math.Abs(CenterX(candidate) - originCenterX))
                .FirstOrDefault(),
            _ => null,
        };

        if (target is null && (origin.Width <= 0 || origin.Height <= 0))
        {
            // A popup can receive keyboard input before its tiles have been arranged.
            // In that case use the wrap width for all four directions.
            var allButtons = row.Children.OfType<Button>().ToArray();
            var currentIndex = Array.IndexOf(allButtons, button);
            var availableWidth = row.Bounds.Width;
            for (Control? ancestor = row.Parent as Control; availableWidth <= 0 && ancestor is not null; ancestor = ancestor.Parent as Control)
                availableWidth = ancestor.Bounds.Width;

            var tileWidth = button.Width + button.Margin.Left + button.Margin.Right;
            var columns = availableWidth > 0 && tileWidth > 0
                ? Math.Max(1, (int)Math.Floor(availableWidth / tileWidth))
                : 3;
            var index = FindQuickAnalysisUnarrangedNeighbor(
                allButtons.Select(candidate => candidate.IsEnabled).ToArray(), currentIndex, columns, args.Key);
            if (index is { } next)
                target = allButtons[next];
        }

        if (target?.Focus() == true || target is null && args.Key == Key.Up && tab.Focus(NavigationMethod.Directional))
            args.Handled = true;

        static double CenterX(Button candidate) => candidate.Bounds.X + (candidate.Bounds.Width / 2);
        static double CenterY(Button candidate) => candidate.Bounds.Y + (candidate.Bounds.Height / 2);
    }

    private static int? FindQuickAnalysisUnarrangedNeighbor(
        IReadOnlyList<bool> enabled, int currentIndex, int columns, Key key)
    {
        if (currentIndex < 0 || currentIndex >= enabled.Count || columns <= 0)
            return null;

        var rowStart = currentIndex / columns * columns;
        var rowEnd = Math.Min(rowStart + columns, enabled.Count);
        if (key is Key.Left or Key.Right)
        {
            var step = key == Key.Right ? 1 : -1;
            for (var index = currentIndex + step; index >= rowStart && index < rowEnd; index += step)
                if (enabled[index])
                    return index;
            return null;
        }

        if (key is not (Key.Up or Key.Down))
            return null;

        var nextRow = rowStart + (key == Key.Down ? columns : -columns);
        if (nextRow < 0 || nextRow >= enabled.Count)
            return null;

        return Enumerable.Range(nextRow, Math.Min(columns, enabled.Count - nextRow))
            .Where(index => enabled[index])
            .OrderBy(index => Math.Abs(index - nextRow - currentIndex % columns))
            .Select(index => (int?)index)
            .FirstOrDefault();
    }

    private static Control CreateQuickAnalysisItemButtonContent(QuickAnalysisShellItemPlan item) =>
        new StackPanel
        {
            Orientation = Orientation.Vertical,
            VerticalAlignment = AvaloniaVerticalAlignment.Center,
            Children =
            {
                QuickAnalysisPreviewIconFactory.Create(item.PreviewIcon),
                new TextBlock
                {
                    Text = item.Label,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
                    VerticalAlignment = AvaloniaVerticalAlignment.Center,
                    Margin = new Thickness(0, 3, 0, 0),
                },
            },
        };

    private void ShowQuickAnalysisOpenIssue(QuickAnalysisShellOpenPlan openPlan)
    {
        ShowEditIssue(QuickAnalysisShellOpenPlanner.FormatIssueText(
            openPlan,
            QuickAnalysisShellOpenIssueTextTarget.Dialog,
            UiText.Get,
            (resourceKey, rangeReference) => UiText.Format(resourceKey, rangeReference),
            FormatRangeReference));
    }

    /// <summary>
    /// Executes a chosen Quick Analysis item by routing it to the matching existing shell command
    /// path. Conditional-format dialogs and clear reuse the existing editor/command paths, Totals reuse the
    /// shared edit planner, Sparklines reuse the sparkline insert command, Charts reuse the add-chart command,
    /// Tables reuse the create-table command, and PivotTables reuse the existing create dialog.
    /// </summary>
    private async Task ApplyQuickAnalysisItemAsync(QuickAnalysisShellItemPlan item)
    {
        if (!TryCommitPendingFormulaEdit())
            return;

        await _quickAnalysisSession.ExecuteSelectionAsync(
            item,
            CreateQuickAnalysisOperationHandlers());
    }

    private QuickAnalysisOperationHandlers CreateQuickAnalysisOperationHandlers() =>
        new(
            OpenConditionalFormatDialogAsync: ShowQuickAnalysisConditionalFormatDialogAsync,
            ApplyConditionalFormatAsync: preset =>
                ExecuteQuickAnalysisAction(() => ApplyConditionalFormatPreset(preset)),
            ClearConditionalFormattingAsync: () =>
                ExecuteQuickAnalysisAction(ClearConditionalFormatsFromSelection),
            InsertChartAsync: chartType =>
                ExecuteQuickAnalysisAction(() => InsertChartFromSelection(chartType)),
            OpenChartPickerAsync: OpenQuickAnalysisChartPickerAsync,
            ExecuteTotalAsync: ExecuteQuickAnalysisTotalAsync,
            CreateTableAsync: InsertTableFromSelectionAsync,
            CreatePivotTableAsync: ShowInsertPivotTableDialogAsync,
            InsertSparklineAsync: ExecuteQuickAnalysisSparklinesAsync,
            ShowDeferredAsync: note =>
                ExecuteQuickAnalysisAction(() => RefreshShell(note)));

    private static Task ExecuteQuickAnalysisAction(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    // WPF routes the Quick Analysis chart picker through the Insert Chart dialog handler.
    private Task OpenQuickAnalysisChartPickerAsync() => ShowInsertChartDialog();

    private async Task ShowQuickAnalysisConditionalFormatDialogAsync(
        QuickAnalysisConditionalFormatDialogPlan dialogPlan)
    {
        ConditionalFormat? initialRule = null;
        if (QuickAnalysisConditionalFormatPresetPlanner.TryResolve(dialogPlan.Command, out var preset))
            initialRule = ConditionalFormatPresetFactory.BuildRule(preset, _session.SelectedRange);
        var built = await ShowConditionalFormatRuleDialogCoreAsync(
            dialogPlan.Title, existingRule: null, title: null, initialRule: initialRule);
        if (built is null)
            return;

        RunConditionalFormatCommand(ConditionalFormatCommandPlanner.PlanApplyRule(
            _session.GetCurrentGroupedEditSheetIds(),
            ResolveConditionalFormatSelectionRanges(built.AppliesTo),
            built));
    }

    private Task ExecuteQuickAnalysisTotalAsync(QuickAnalysisHostOperation operation)
    {
        var result = _session.ExecuteQuickAnalysisTotal(operation);
        if (!result.Success)
        {
            ShowEditIssue(result.ErrorMessage ?? result.CommandTitle);
            return Task.CompletedTask;
        }

        if (!result.IsNoOp)
            RefreshShell(result.CommandTitle);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Inserts one sparkline per data row beside the selection through the shared session command path,
    /// reusing the Core <see cref="AddSparklineCommand"/> the sparkline renderer already paints.
    /// </summary>
    private Task ExecuteQuickAnalysisSparklinesAsync(QuickAnalysisHostOperation operation)
    {
        var result = _session.ExecuteQuickAnalysisSparklines(operation);
        if (result.Failure == QuickAnalysisWorkbookOperationFailure.InvalidSparklineSelection)
        {
            ShowEditIssue(UiText.Get("TableLoc_QaSparklinesNeedTwoColumns"));
            return Task.CompletedTask;
        }

        if (!result.Success)
        {
            ShowEditIssue(result.ErrorMessage ?? UiText.Get("TableLoc_QaInsertSparklineFailed"));
            return Task.CompletedTask;
        }

        RefreshShell(UiText.Format(
            "TableLoc_QaInsertedSparklines",
            result.AppliedItemCount,
            FormatRangeReference(result.SourceRange)));
        return Task.CompletedTask;
    }
}
