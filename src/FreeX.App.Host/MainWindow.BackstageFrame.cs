using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Free.Shared.Ribbon;
using Free.Shared.Ribbon.Wpf;
using Free.Shared.Shell;
using Free.Shared.Shell.Wpf;
using FreeX.App.Presentation.Backstage;
using FreeX.App.Presentation.PageLayout;

namespace FreeX.App.Host;

/// <summary>
/// FreeX's backstage (the full-window File screen) rebuilt on top of the shared, app-neutral
/// <see cref="BackstageFrame"/> — the de-brittling pilot for the unification program (P1). The hand-rolled
/// <c>StartScreenSidebar</c> rail is gone; this wrapper builds the frame, supplies the 12 rail entries with
/// their full FreeX metadata (key-tips, automation ids/names/help, rich tooltips, command-icon names) and
/// routes each entry back into FreeX's existing handlers.
///
/// The content panes (<c>SsHomeView</c>/<c>SsOpenView</c>/<c>SsInfoView</c>/<c>SsPrintView</c>) are kept exactly as they
/// were in XAML, parked in a hidden holder inside <c>StartScreenOverlay</c>; each pane entry's
/// <see cref="BackstageEntry.ContentFactory"/> first runs that pane's live-refresh logic (the same calls the
/// old <c>Show*View</c> methods made) and then reparents the pane element into the frame's content host.
/// </summary>
public partial class MainWindow
{
    private static readonly FreeXBackstageFramePlan BackstageFramePlan = FreeXBackstageFramePlanner.Build();

    private BackstageFrame? _backstageFrame;
    private string _backstageOpenRecentFilter = string.Empty;
    private FreeXBackstageOpenTabId _backstageOpenTab = FreeXBackstageOpenTabId.Workbooks;

    private void InitializeBackstageFrame()
    {
        var frame = BackstageFrameComposer.Build(new BackstageFrameComposerSpec(
            // Excel's File screen uses a quiet neutral rail. Keep FreeX's workbook accent inside the
            // content panes, while this frame uses dense, readable chrome that does not compete with them.
            new BackstageAccent(
                Sidebar: Color.FromRgb(0xF3, 0xF4, 0xF6),
                Hover: Color.FromRgb(0xE5, 0xE9, 0xED),
                Selected: Color.FromRgb(0xD8, 0xE5, 0xE9),
                Separator: Color.FromRgb(0xD7, 0xDC, 0xE2),
                Foreground: Color.FromRgb(0x24, 0x2A, 0x31)),
            BuildBackstageEntries())
        {
            // FreeX's panes (SsHomeView/SsInfoView/SsPrintView) carry their own internal padding, so drop
            // the frame's default content inset to land them exactly where the hand-rolled rail did.
            ContentPadding = new Thickness(0),
            BackButton = new BackstageBackButtonSpec(
                AutomationId: "BackstageBackButton",
                AutomationName: UiText.Get("MainWindow_TooltipTitle_Back"),
                AutomationHelpText: UiText.Get("MainWindow_ToolTip_BackToWorkbook"),
                ToolTip: UiText.Get("MainWindow_ToolTip_BackToWorkbook"),
                TooltipTitle: UiText.Get("MainWindow_TooltipTitle_Back"),
                KeyTip: "B"),
            Chrome = BackstageRibbonChrome.Create(),
            DecorateNavButtons = DecorateBackstageNavButton,
            Closed = OnBackstageFrameClosed
        });

        StartScreenFrameHost.Content = frame;
        _backstageFrame = frame;
    }

    private void DecorateBackstageNavButton(BackstageEntry? entry, Button button)
    {
        // The shared frame stamps RibbonTooltip metadata on each nav button. Reapply localized values here
        // so FreeX's Alt overlay and hover card keep the same key tips and copy as the hand-rolled rail.
        var keyTip = entry?.KeyTip ?? "B"; // null entry == back arrow
        var title = entry?.TooltipTitle ?? UiText.Get("MainWindow_TooltipTitle_Back");
        RibbonTooltip.SetKeyTip(button, keyTip);
        RibbonTooltip.SetTitle(button, title);
        if (entry?.TooltipDescription is { } description)
            RibbonTooltip.SetDescription(button, description);
    }

    private void OnBackstageFrameClosed()
    {
        // The frame closes itself (Esc / back arrow / an action entry). Funnel that through HideStartScreen
        // so the overlay collapses and worksheet focus is restored, exactly as the old rail did.
        StartScreenOverlay.Visibility = Visibility.Collapsed;
        SheetGrid.Focus();
    }

    private IEnumerable<BackstageEntry> BuildBackstageEntries()
    {
        // Pane entries swap the content host to an existing FreeX pane; command entries resolve to existing
        // WPF handlers. The presentation frame plan owns ordering, selection targets, refresh policy, and
        // command workflow classification.
        return BackstageFramePlan.Entries.Select(MapBackstageFrameEntry);
    }

    private BackstageEntry MapBackstageFrameEntry(FreeXBackstageFrameEntryPlan entry)
    {
        var navigation = entry.Navigation;
        if (navigation.Kind == FreeXBackstageNavigationEntryKind.Divider)
            return WpfBackstageEntryProjection.FromPlan(
                SisterBackstageEntryPlan<UIElement>.Divider(navigation.DockBottom));

        var label = FreeXBackstageTextValue.ResolveKey(navigation.LabelKey, UiText.Get);
        var automationName = FreeXBackstageTextValue.ResolveOptionalKey(navigation.AutomationNameKey, UiText.Get);
        var automationHelpText = FreeXBackstageTextValue.ResolveOptionalKey(navigation.AutomationHelpTextKey, UiText.Get);
        var tooltipTitle = FreeXBackstageTextValue.ResolveOptionalKey(navigation.TooltipTitleKey, UiText.Get);
        var tooltipDescription = FreeXBackstageTextValue.ResolveOptionalKey(navigation.TooltipDescriptionKey, UiText.Get);

        var mapped = navigation.Kind switch
        {
            FreeXBackstageNavigationEntryKind.Pane => SisterBackstageEntryPlan<UIElement>.Pane(
                label,
                navigation.Icon!.Value,
                () => BuildBackstagePane(RequirePaneFlow(entry)),
                navigation.DockBottom,
                navigation.IconCommandName),

            FreeXBackstageNavigationEntryKind.Command => SisterBackstageEntryPlan<UIElement>.Command(
                label,
                navigation.Icon!.Value,
                ResolveBackstageCommand(RequireCommandWorkflow(entry)),
                navigation.DockBottom,
                navigation.IconCommandName),

            _ => throw new InvalidOperationException($"Unsupported Backstage entry kind '{navigation.Kind}'.")
        };

        return WpfBackstageEntryProjection.FromPlan(mapped with
        {
            StableId = entry.StableId,
            KeyTip = navigation.KeyTip,
            AutomationId = navigation.AutomationId,
            AutomationName = automationName,
            AutomationHelpText = automationHelpText,
            TooltipTitle = tooltipTitle,
            TooltipDescription = tooltipDescription,
        });
    }

    private static FreeXBackstagePaneFlowPlan RequirePaneFlow(FreeXBackstageFrameEntryPlan entry) =>
        entry.PaneFlow
        ?? throw new InvalidOperationException($"Backstage pane entry '{entry.Navigation.LabelKey}' is missing a flow plan.");

    private static FreeXBackstageCommandWorkflowPlan RequireCommandWorkflow(FreeXBackstageFrameEntryPlan entry) =>
        entry.CommandWorkflow
        ?? throw new InvalidOperationException($"Backstage command entry '{entry.Navigation.LabelKey}' is missing a workflow plan.");

    private Action ResolveBackstageCommand(FreeXBackstageCommandWorkflowPlan plan) =>
        async () => await FreeXBackstageCommandWorkflowExecutor.ExecuteAsync(
            plan,
            CreateBackstageCommandHandlers());

    private FreeXBackstageCommandHandlers CreateBackstageCommandHandlers() =>
        new(
            NewWorkbookAsync: RequestNewWorkbookAsync,
            OpenWorkbookAsync: () => RunBackstageCommand(() => OpenButton_Click(this, new RoutedEventArgs())),
            ShareWorkbookAsync: ShareWorkbookAsync,
            SaveWorkbookAsync: () => RunBackstageCommand(() => SaveButton_Click(this, new RoutedEventArgs())),
            SaveWorkbookAsAsync: () => RunBackstageCommand(() => SaveAsButton_Click(this, new RoutedEventArgs())),
            ExportWorkbookAsync: () => RunBackstageCommand(() => ExportPdfButton_Click(this, new RoutedEventArgs())),
            CloseWorkbookAsync: () => RunBackstageCommand(Close),
            AccountAsync: () => RunBackstageCommand(() => SsAccountBtn_Click(this, new RoutedEventArgs())),
            OptionsAsync: () => RunBackstageCommand(() => SsOptionsBtn_Click(this, new RoutedEventArgs())))
        {
            FeedbackAsync = () => RunBackstageCommand(() => FeedbackBtn_Click(this, new RoutedEventArgs())),
        };

    private static Task RunBackstageCommand(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    // ── Pane content factories ──────────────────────────────────────────────────
    // Each runs the same live-refresh the old Show*View methods did, then hands the existing pane element to
    // the frame (after detaching it from its current parent — a WPF element has exactly one logical parent).

    private UIElement BuildBackstagePane(FreeXBackstagePaneFlowPlan plan)
    {
        ApplyBackstagePaneFlow(plan);
        var element = ReparentForBackstage(ResolveBackstagePaneElement(plan.Pane));
        ApplyBackstagePaneFocus(plan);
        return element;
    }

    private void ApplyBackstagePaneFlow(FreeXBackstagePaneFlowPlan plan)
    {
        if (plan.RefreshGreeting)
            UpdateSsGreeting();

        if (plan.ResetRecentTab)
            SwitchToRecentTab();

        if (plan.RefreshRecentFiles)
            UpdateSsRecentList();

        if (plan.RefreshInfo)
            UpdateInfoView();

        if (!plan.RefreshPrintOptions && !plan.RefreshPrintPreview)
            return;

        var activeSheet = _workbook.GetSheet(_currentSheetId);
        if (plan.ResetPrintPreviewSettings)
            _backstagePrintPreviewSettings = new PrintPreviewSettings();
        if (plan.RefreshPrintOptions)
            ConfigureBackstagePrintOptions(activeSheet);
        if (plan.RefreshPrintPreview)
            RefreshBackstagePrintPreview();
    }

    private FrameworkElement ResolveBackstagePaneElement(FreeXBackstagePaneId pane) =>
        pane switch
        {
            FreeXBackstagePaneId.Home => SsHomeView,
            FreeXBackstagePaneId.New => BuildBackstageNewPane(),
            FreeXBackstagePaneId.Open => BuildBackstageOpenPane(),
            FreeXBackstagePaneId.SaveAs => BuildBackstageSaveAsPane(),
            FreeXBackstagePaneId.Info => SsInfoView,
            FreeXBackstagePaneId.Print => SsPrintView,
            _ => throw new InvalidOperationException($"Unsupported Backstage pane '{pane}'.")
        };

    private FrameworkElement BuildBackstageNewPane()
    {
        var content = new StackPanel { Margin = new Thickness(40, 30, 40, 24) };
        content.Children.Add(new TextBlock
        {
            Text = UiText.Get("Common_New"),
            FontSize = 28,
            FontWeight = FontWeights.Light,
            Foreground = new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x1F)),
            Margin = new Thickness(0, 0, 0, 18),
        });

        var blankCard = new Button
        {
            Padding = new Thickness(4),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = UiText.Get("MainWindow_TooltipTitle_BlankWorkbook"),
            Content = new StackPanel
            {
                Width = 152,
                Children =
                {
                    BuildBackstageBlankWorkbookThumbnail(),
                    new TextBlock
                    {
                        Text = UiText.Get("MainWindow_Text_BlankWorkbook"),
                        FontSize = 12,
                        Foreground = new SolidColorBrush(Color.FromRgb(0x24, 0x2A, 0x31)),
                        TextAlignment = TextAlignment.Center,
                        Margin = new Thickness(0, 7, 0, 2),
                    },
                },
            },
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(blankCard, "BackstageBlankWorkbookButton");
        System.Windows.Automation.AutomationProperties.SetName(
            blankCard,
            UiText.Get("MainWindow_Text_BlankWorkbook"));
        blankCard.Click += (_, _) => RunGuardedUiCommand("New Workbook", RequestNewWorkbookAsync);
        content.Children.Add(blankCard);

        var unavailable = new Button
        {
            Content = UiText.Get("MainWindow_AutomationName_MoreTemplatesUnavailable"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(4, 16, 4, 0),
            Padding = new Thickness(12, 8, 12, 8),
            ToolTip = UiText.Get("MainWindow_TooltipTitle_MoreTemplatesExcluded"),
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(unavailable, "MoreTemplatesExcludedButton");
        System.Windows.Automation.AutomationProperties.SetName(
            unavailable,
            UiText.Get("MainWindow_AutomationName_MoreTemplatesUnavailable"));
        System.Windows.Automation.AutomationProperties.SetHelpText(
            unavailable,
            UiText.Get("MainWindow_AutomationHelpText_OnlineTemplateDiscoveryDependsOnAnExternalMicrosoftTemplateServiceAndIsE_D9AF02A3"));
        unavailable.Click += SsMoreTemplatesBtn_Click;
        content.Children.Add(unavailable);
        return content;
    }

    private static Border BuildBackstageBlankWorkbookThumbnail()
    {
        var canvas = new Canvas { Width = 144, Height = 108, Background = Brushes.White };
        var header = new SolidColorBrush(Color.FromRgb(0xF0, 0xF0, 0xF0));
        var line = new SolidColorBrush(Color.FromRgb(0xED, 0xED, 0xED));
        canvas.Children.Add(new Border { Width = 22, Height = 108, Background = header });
        canvas.Children.Add(new Border { Width = 144, Height = 17, Background = header });
        foreach (var y in new[] { 35d, 53d, 71d, 89d })
        {
            var row = new Border { Width = 144, Height = 1, Background = line };
            Canvas.SetTop(row, y);
            canvas.Children.Add(row);
        }
        foreach (var x in new[] { 54d, 84d, 114d })
        {
            var column = new Border { Width = 1, Height = 91, Background = line };
            Canvas.SetLeft(column, x);
            Canvas.SetTop(column, 17);
            canvas.Children.Add(column);
        }
        var selected = new Border
        {
            Width = 32,
            Height = 18,
            Background = new SolidColorBrush(Color.FromRgb(0xE6, 0xF6, 0xFA)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x18, 0xA0, 0xB8)),
            BorderThickness = new Thickness(1.5),
        };
        Canvas.SetLeft(selected, 22);
        Canvas.SetTop(selected, 17);
        canvas.Children.Add(selected);
        return new Border
        {
            Width = 144,
            Height = 108,
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8)),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = canvas,
        };
    }

    private FrameworkElement BuildBackstageSaveAsPane()
    {
        var pickerPlan = WorkbookFilePickerPlanner.BuildSaveDialogPlan(
            _fileAdapters,
            _workbook.Name,
            _options.DefaultFormat);
        var plan = FreeXBackstageSaveAsPanePlanner.Build(
            _currentFilePath,
            ReloadRecentFilesStore().Snapshot(),
            pickerPlan.SuggestedFileName,
            _fileWorkflow.SaveFormats,
            pickerPlan.DefaultExtensionWithoutDot);
        var content = new StackPanel { Margin = new Thickness(40, 30, 40, 24) };
        content.Children.Add(new TextBlock
        {
            Text = UiText.Get(plan.TitleKey),
            FontSize = 28,
            FontWeight = FontWeights.Light,
            Foreground = new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x1F)),
            Margin = new Thickness(0, 0, 0, 18),
        });

        var browse = new Button
        {
            Content = UiText.Get(plan.BrowseLabelKey),
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(18, 9, 18, 9),
            Margin = new Thickness(0, 0, 0, 22),
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(
            browse,
            FreeXBackstageSaveAsPanePlanner.BrowseAutomationId);
        browse.Click += (_, _) => RunGuardedUiCommand("Save Workbook As", SaveAsFromBackstageAsync);
        content.Children.Add(browse);

        var fileNameLabel = new TextBlock
        {
            Text = UiText.Get("HeaderFooter_FileName"),
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)),
            Margin = new Thickness(0, 0, 0, 4),
        };
        content.Children.Add(fileNameLabel);
        var fileNameBox = new TextBox
        {
            Text = plan.SuggestedFileName,
            Width = 360,
            Height = 30,
            Padding = new Thickness(8, 4, 8, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(fileNameBox, "BackstageSaveAsFileNameBox");
        System.Windows.Automation.AutomationProperties.SetName(fileNameBox, UiText.Get("HeaderFooter_FileName"));
        content.Children.Add(fileNameBox);

        var fileTypeLabel = new TextBlock
        {
            Text = UiText.Get("MainWindow_Text_FileType"),
            FontSize = 13,
            Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)),
            Margin = new Thickness(0, 12, 0, 4),
        };
        content.Children.Add(fileTypeLabel);
        var fileTypeBox = new ComboBox
        {
            ItemsSource = plan.FileTypes,
            DisplayMemberPath = nameof(FreeXBackstageSaveAsFileTypeOption.DisplayName),
            SelectedIndex = plan.DefaultFileTypeIndex,
            Width = 360,
            Height = 30,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(fileTypeBox, "BackstageSaveAsFileTypeComboBox");
        System.Windows.Automation.AutomationProperties.SetName(fileTypeBox, UiText.Get("MainWindow_Text_FileType"));
        content.Children.Add(fileTypeBox);

        var section = new TextBlock
        {
            Text = UiText.Get(plan.RecentLocationsLabelKey),
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x1F)),
            Margin = new Thickness(0, 0, 0, 8),
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(
            section,
            FreeXBackstageSaveAsPanePlanner.RecentLocationsAutomationId);
        content.Children.Add(section);

        var recentFolders = plan.RecentFolders.Where(Directory.Exists).ToArray();
        var selectedDirectory = Path.GetDirectoryName(_currentFilePath ?? "");
        if (selectedDirectory is null || !Directory.Exists(selectedDirectory))
            selectedDirectory = recentFolders.FirstOrDefault();
        var recentFolderButtons = new List<Button>();
        Button inlineSave = null!;
        void SelectFolder(string folder)
        {
            selectedDirectory = folder;
            foreach (var folderButton in recentFolderButtons)
                folderButton.Background = string.Equals((string?)folderButton.Tag, folder, StringComparison.OrdinalIgnoreCase)
                    ? new SolidColorBrush(Color.FromRgb(0xD8, 0xE5, 0xE9))
                    : Brushes.Transparent;
        }
        if (recentFolders.Length == 0)
        {
            content.Children.Add(new TextBlock
            {
                Text = UiText.Get("Backstage_Home_NoRecentWorkbooks"),
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
            });
        }
        else
        {
            var index = 0;
            foreach (var folder in recentFolders)
            {
                var folderButton = new Button
                {
                    Content = folder,
                    Tag = folder,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    BorderThickness = new Thickness(0),
                    Background = Brushes.Transparent,
                    Padding = new Thickness(8, 10, 8, 10),
                };
                System.Windows.Automation.AutomationProperties.SetAutomationId(
                    folderButton,
                    FreeXBackstageSaveAsPanePlanner.RecentFolderAutomationId(index++));
                folderButton.Background = string.Equals(selectedDirectory, folder, StringComparison.OrdinalIgnoreCase)
                    ? new SolidColorBrush(Color.FromRgb(0xD8, 0xE5, 0xE9))
                    : Brushes.Transparent;
                folderButton.Click += (_, _) =>
                {
                    SelectFolder(folder);
                    RefreshInlineSaveEnabled();
                };
                recentFolderButtons.Add(folderButton);
                content.Children.Add(folderButton);
            }
        }

        inlineSave = new Button
        {
            Content = UiText.Get("MainWindow_Text_Save"),
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(18, 9, 18, 9),
            Margin = new Thickness(0, 20, 0, 0),
            IsEnabled = selectedDirectory is not null && plan.FileTypes.Count > 0,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(inlineSave, "BackstageSaveAsSaveButton");
        void RefreshInlineSaveEnabled()
        {
            var name = fileNameBox.Text?.Trim() ?? "";
            inlineSave.IsEnabled = selectedDirectory is not null && fileTypeBox.SelectedItem is not null &&
                name.Length > 0 && string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal) &&
                name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }
        fileNameBox.TextChanged += (_, _) => RefreshInlineSaveEnabled();
        fileTypeBox.SelectionChanged += (_, _) => RefreshInlineSaveEnabled();
        inlineSave.Click += (_, _) => RunGuardedUiCommand("Save Workbook As", async () =>
        {
            if (fileTypeBox.SelectedItem is not FreeXBackstageSaveAsFileTypeOption format || selectedDirectory is null)
                return;

            var saved = await SaveBackstageInlineAsAsync(selectedDirectory, fileNameBox.Text ?? "", format);
            if (saved)
                HideStartScreen();
        });
        content.Children.Add(inlineSave);

        return content;
    }

    private FrameworkElement BuildBackstageOpenPane()
    {
        var plan = FreeXBackstageOpenPanePlanner.Build();
        var content = new Grid { Margin = new Thickness(40, 30, 40, 24) };
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.Children.Add(new TextBlock
        {
            Text = UiText.Get(plan.TitleKey),
            FontSize = 28,
            FontWeight = FontWeights.Light,
            Foreground = new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x1F)),
            Margin = new Thickness(0, 0, 0, 18),
        });

        var browse = new Button
        {
            Content = UiText.Get(plan.Locations.Single(location => location.Id == FreeXBackstageOpenLocationId.Browse).LabelKey),
            HorizontalAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(18, 9, 18, 9),
            Margin = new Thickness(0, 0, 0, 22),
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(browse, "BackstageOpenBrowseButton");
        browse.Click += (_, _) => RunGuardedUiCommand("Browse for Workbook", OpenFromBackstageAsync);
        Grid.SetRow(browse, 1);
        content.Children.Add(browse);

        var recent = plan.Locations.Single(location => location.Id == FreeXBackstageOpenLocationId.Recent);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var tab in plan.Tabs)
        {
            var tabButton = new Button
            {
                Content = UiText.Get(tab.LabelKey),
                Padding = new Thickness(0, 6, 14, 6),
                Margin = new Thickness(0, 0, 12, 0),
                BorderThickness = new Thickness(0, 0, 0, 2),
                BorderBrush = _backstageOpenTab == tab.Id
                    ? new SolidColorBrush(Color.FromRgb(0x21, 0x78, 0xA8))
                    : Brushes.Transparent,
                Background = Brushes.Transparent,
                Foreground = _backstageOpenTab == tab.Id
                    ? new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x1F))
                    : new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66)),
                FontWeight = _backstageOpenTab == tab.Id ? FontWeights.SemiBold : FontWeights.Normal,
            };
            System.Windows.Automation.AutomationProperties.SetAutomationId(tabButton, tab.AutomationId);
            tabButton.Click += (_, _) =>
            {
                if (_backstageOpenTab == tab.Id)
                    return;

                _backstageOpenTab = tab.Id;
                _backstageFrame?.TryActivateEntry(
                    FreeXBackstageFramePlanner.GetPaneStableId(FreeXBackstagePaneId.Open));
            };
            tabs.Children.Add(tabButton);
        }
        var searchBox = new TextBox
        {
            Text = _backstageOpenRecentFilter,
            Width = 198,
            Height = 26,
            Padding = new Thickness(8, 3, 8, 3),
            FontSize = 12,
            Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF5, 0xF5)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8)),
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(searchBox, "BackstageOpenSearchBox");
        System.Windows.Automation.AutomationProperties.SetName(
            searchBox,
            UiText.Get(_backstageOpenTab == FreeXBackstageOpenTabId.Folders
                ? plan.FolderSearchAutomationNameKey
                : plan.SearchAutomationNameKey));

        var recentHeaderRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        recentHeaderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        recentHeaderRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        System.Windows.Automation.AutomationProperties.SetAutomationId(tabs, recent.AutomationId);
        recentHeaderRow.Children.Add(tabs);
        Grid.SetColumn(searchBox, 1);
        recentHeaderRow.Children.Add(searchBox);
        Grid.SetRow(recentHeaderRow, 2);
        content.Children.Add(recentHeaderRow);

        var files = new StackPanel();
        void PopulateFiles()
        {
            var recentEntries = ReloadRecentFilesStore().Snapshot();
            files.Children.Clear();
            if (_backstageOpenTab == FreeXBackstageOpenTabId.Folders)
            {
                var folders = FreeXBackstageOpenPanePlanner.BuildRecentFolders(
                    recentEntries,
                    _backstageOpenRecentFilter,
                    _recentFilePathExistenceCache.Exists);
                var folderEmptyStateKey = FreeXBackstageOpenPanePlanner.ResolveEmptyStateKey(
                    _backstageOpenTab,
                    !string.IsNullOrWhiteSpace(_backstageOpenRecentFilter),
                    folders.Count);
                if (folderEmptyStateKey is not null)
                {
                    files.Children.Add(new TextBlock
                    {
                        Text = UiText.Get(folderEmptyStateKey),
                        Margin = new Thickness(8, 14, 8, 0),
                        Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
                        TextWrapping = TextWrapping.Wrap,
                    });
                    return;
                }

                foreach (var folder in folders)
                {
                    var folderButton = new Button
                    {
                        Content = folder.Path,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        BorderThickness = new Thickness(0),
                        Background = Brushes.Transparent,
                        Padding = new Thickness(8, 10, 8, 10),
                        MinHeight = 42,
                    };
                    System.Windows.Automation.AutomationProperties.SetAutomationId(
                        folderButton,
                        folder.AutomationId);
                    System.Windows.Automation.AutomationProperties.SetName(folderButton, folder.Path);
                    folderButton.Click += (_, _) => RunGuardedUiCommand(
                        "Browse Recent Folder",
                        () => OpenFromBackstageAsync(folder.Path));
                    files.Children.Add(folderButton);
                }

                return;
            }

            var recentFiles = BackstageRecentFileListPlanner.Build(
                recentEntries,
                _backstageOpenRecentFilter,
                _recentFilePathExistenceCache.Exists).RecentItems;
            var emptyStateKey = FreeXBackstageOpenPanePlanner.ResolveEmptyStateKey(
                _backstageOpenTab,
                !string.IsNullOrWhiteSpace(_backstageOpenRecentFilter),
                recentFiles.Count);
            if (emptyStateKey is not null)
            {
                var emptyState = new TextBlock
                {
                    Text = UiText.Get(emptyStateKey),
                    Margin = new Thickness(8, 14, 8, 0),
                    Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
                    TextWrapping = TextWrapping.Wrap,
                };
                System.Windows.Automation.AutomationProperties.SetAutomationId(emptyState, "BackstageOpenEmptyState");
                files.Children.Add(emptyState);
                return;
            }

            foreach (var file in recentFiles)
            {
                var button = new Button
                {
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    BorderThickness = new Thickness(0),
                    Background = Brushes.Transparent,
                    Padding = new Thickness(8, 10, 8, 10),
                    MinHeight = 54,
                    Content = new DockPanel
                    {
                        LastChildFill = true,
                        Children =
                        {
                            new TextBlock
                            {
                                Text = file.LastOpenedText,
                                Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66)),
                                VerticalAlignment = VerticalAlignment.Center,
                                Width = 150,
                            },
                            new StackPanel
                            {
                                Children =
                                {
                                    new TextBlock { Text = file.FileName, FontSize = 13 },
                                    new TextBlock
                                    {
                                        Text = file.DisplayDirectory,
                                        FontSize = 11,
                                        Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
                                        TextTrimming = TextTrimming.CharacterEllipsis,
                                    },
                                },
                            },
                        },
                    },
                };
                System.Windows.Automation.AutomationProperties.SetAutomationId(button, "BackstageOpenRecentFileButton");
                System.Windows.Automation.AutomationProperties.SetName(button, file.OpenAutomationName);
                button.Click += (_, _) => RunGuardedUiCommand("Open Recent Workbook", () => OpenFileAsync(file.Path));
                files.Children.Add(button);
            }
        }

        searchBox.TextChanged += (_, _) =>
        {
            var filter = searchBox.Text ?? string.Empty;
            if (string.Equals(filter, _backstageOpenRecentFilter, StringComparison.Ordinal))
                return;

            _backstageOpenRecentFilter = filter;
            PopulateFiles();
        };
        PopulateFiles();

        var recentScroll = new ScrollViewer { Content = files, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        System.Windows.Automation.AutomationProperties.SetAutomationId(recentScroll, recent.AutomationId);
        Grid.SetRow(recentScroll, 3);
        content.Children.Add(recentScroll);
        return content;
    }

    private void ApplyBackstagePaneFocus(FreeXBackstagePaneFlowPlan plan)
    {
        if (plan.FocusTarget != FreeXBackstagePaneFocusTarget.PrintNowButton)
            return;

        // The print pane lands focus on Print Now (Ctrl+P / the screenshot tour rely on this).
        Dispatcher.BeginInvoke(() =>
        {
            SsBackstagePrintNowButton.Focus();
            System.Windows.Input.Keyboard.Focus(SsBackstagePrintNowButton);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    // Make a pane visible (the holder kept them collapsed) and detach it from whatever parent currently
    // owns it, so the frame's ContentControl can adopt it without a "already has a logical parent" error.
    private static UIElement ReparentForBackstage(FrameworkElement pane)
    {
        Detach(pane);
        pane.Visibility = Visibility.Visible;
        return pane;
    }

    // Remove a FrameworkElement from its current logical/visual parent, handling the parent shapes the
    // backstage panes can sit under (Panel / ContentControl / ContentPresenter / Decorator / ItemsControl).
    private static void Detach(FrameworkElement element)
    {
        switch (element.Parent)
        {
            case Panel panel:
                panel.Children.Remove(element);
                break;
            case ContentControl contentControl when ReferenceEquals(contentControl.Content, element):
                contentControl.Content = null;
                break;
            case ContentPresenter presenter when ReferenceEquals(presenter.Content, element):
                presenter.Content = null;
                break;
            case Decorator decorator when ReferenceEquals(decorator.Child, element):
                decorator.Child = null;
                break;
            case ItemsControl itemsControl:
                itemsControl.Items.Remove(element);
                break;
        }
    }
}
