using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.IO;
using FreeX.App.Localization;
using FreeX.App.Presentation.Calculation;
using FreeX.App.Presentation.Shell;
using FreeX.App.Presentation.Options;
using FreeX.App.Presentation.PivotUI;
using FreeX.App.Services;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Host;

public enum OptionsDialogInitialSection
{
    General,
    FormulaErrorChecking
}

/// <summary>Native WPF Options surface backed by portable options and calculation planners.</summary>
public partial class OptionsDialog : Window
{
    private readonly AppOptions _opts;
    private readonly CalculationOptionsDialogState _calculationState;
    private readonly HashSet<string> _disabledFormulaErrorCodes;
    private readonly Dictionary<string, CheckBox> _errorRuleBoxes = new(StringComparer.OrdinalIgnoreCase);
    private readonly FreeXOptionsDialogSession _dialogSession;
    private readonly QuickAccessToolbarOptionsSession _quickAccessSession;
    private readonly CustomDictionaryEditorSession _customDictionaryEditor;
    private readonly OptionsDialogInitialSection _initialSection;
    private readonly WorksheetDisplayOptions _worksheetDisplayAtOpen;
    public AppOptions Result { get; private set; }
    public WorksheetDisplayOptionsChange WorksheetDisplayChangesResult { get; private set; }
    public IReadOnlySet<string> DisabledFormulaErrorCodesResult { get; private set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The portable calculation submission produced by the shared planner. Null when the user
    /// left the workbook calculation settings unchanged.
    /// </summary>
    public CalculationOptionsSubmission? CalculationSubmission { get; private set; }

    private sealed record QuickAccessCommandChoice(string Id, string DisplayName);

    private static readonly string[] Fonts =
        ["Aptos Narrow", "Calibri", "Arial", "Times New Roman", "Courier New", "Segoe UI", "Verdana", "Georgia"];

    private static readonly string[] Sizes =
        ["8", "9", "10", "11", "12", "14", "16", "18", "20", "24", "28", "36"];

    public OptionsDialog(
        AppOptions opts,
        IEnumerable<string>? disabledFormulaErrorCodes = null,
        OptionsDialogInitialSection initialSection = OptionsDialogInitialSection.General,
        CalculationOptionsDialogState? calcSettings = null,
        FreeXOptionsRuntimeSession? runtimeSession = null,
        WorksheetDisplayOptions? worksheetDisplayAtOpen = null)
    {
        _dialogSession = (runtimeSession ?? new FreeXOptionsRuntimeSession(opts)).BeginDialog(opts);
        _opts = _dialogSession.OpenSnapshot;
        _worksheetDisplayAtOpen = worksheetDisplayAtOpen ??
            new WorksheetDisplayOptions(_opts.ShowGridlines, _opts.ShowHeadings);
        WorksheetDisplayChangesResult = new WorksheetDisplayOptionsChange(null, null);
        _quickAccessSession = _dialogSession.QuickAccessToolbar;
        _customDictionaryEditor = _dialogSession.CustomDictionary;
        // Falls back to the persisted app default only for callers that don't have a live workbook
        // handy (parity-capture surfaces, source-pinning unit tests). The real host call site always
        // passes the live workbook's calculation settings so the Formulas panel reflects the workbook
        // actually open, matching Excel.
        _calculationState = calcSettings ?? CalculationOptionsDialogState.FromAppDefault(opts.AutoCalculate);
        _disabledFormulaErrorCodes = new HashSet<string>(disabledFormulaErrorCodes ?? [], StringComparer.OrdinalIgnoreCase);
        DisabledFormulaErrorCodesResult = new HashSet<string>(_disabledFormulaErrorCodes, StringComparer.OrdinalIgnoreCase);
        _initialSection = initialSection;
        Result = opts;
        InitializeComponent();
        PreviewKeyDown += (_, e) =>
        {
            if (TryHandleCategoryShortcut(e.Key, Keyboard.Modifiers))
                e.Handled = true;
        };
        QuickAccessBelowRibbonCheckBox.Checked += (_, _) => UpdateQuickAccessLabelsEnabledState();
        QuickAccessBelowRibbonCheckBox.Unchecked += (_, _) => UpdateQuickAccessLabelsEnabledState();
        Width = OptionsDialogPlanner.WindowWidth;
        Height = OptionsDialogPlanner.WindowHeight;
        ApplySharedOptionsLayoutMetrics();
        TabList.SelectedIndex = _initialSection == OptionsDialogInitialSection.FormulaErrorChecking ? 1 : 0;
        Loaded += (_, _) =>
        {
            Populate();
            FocusInitialKeyboardTarget();
        };
    }

    private void ApplySharedOptionsLayoutMetrics()
    {
        OptionsCategoryColumn.Width = new GridLength(OptionsDialogPlanner.CategoryColumnWidth);
        TabList.Margin = new Thickness(0, OptionsDialogPlanner.CategoryTopMargin, 0, 0);
        OptionsContentScrollViewer.Padding = new Thickness(
            OptionsDialogPlanner.ContentPaddingHorizontal,
            OptionsDialogPlanner.ContentPaddingVertical,
            OptionsDialogPlanner.ContentPaddingHorizontal,
            OptionsDialogPlanner.ContentPaddingVertical);
        OptionsFooterBorder.Padding = new Thickness(
            OptionsDialogPlanner.FooterPaddingHorizontal,
            OptionsDialogPlanner.FooterPaddingVertical,
            OptionsDialogPlanner.FooterPaddingHorizontal,
            OptionsDialogPlanner.FooterPaddingVertical);
        OptionsFooterBorder.MinHeight = OptionsDialogPlanner.FooterHeight;
        OptionsFooterBorder.MaxHeight = OptionsDialogPlanner.FooterHeight;
        OkBtn.Height = OptionsDialogPlanner.ButtonHeight;
        CancelBtn.Height = OptionsDialogPlanner.ButtonHeight;

        AdvancedDirectionGrid.Margin = new Thickness(
            OptionsDialogPlanner.AdvancedDirectionLeftMargin,
            0,
            0,
            OptionsDialogPlanner.AdvancedDirectionBottomMargin);
        AdvancedDirectionLabelColumn.Width = new GridLength(OptionsDialogPlanner.AdvancedDirectionLabelWidth);
        AdvancedDirectionControlColumn.Width = new GridLength(OptionsDialogPlanner.AdvancedDirectionControlWidth);
        AdvancedObjectsGrid.Margin = new Thickness(0, 0, 0, OptionsDialogPlanner.AdvancedObjectsBottomMargin);
        AdvancedObjectsLabelColumn.Width = new GridLength(OptionsDialogPlanner.AdvancedObjectsLabelWidth);
        AdvancedObjectsControlColumn.Width = new GridLength(OptionsDialogPlanner.AdvancedObjectsControlWidth);
        OptAfterEnterDirection.Height = OptionsDialogPlanner.ControlHeight;
        OptObjectsDisplay.Height = OptionsDialogPlanner.ControlHeight;
    }

    private void Populate()
    {
        // General
        OptDefaultFont.ItemsSource = Fonts;
        var defaultFontName = AppOptions.NormalizeDefaultFontName(_opts.DefaultFontName);
        OptDefaultFont.SelectedItem = Fonts.Contains(defaultFontName)
            ? defaultFontName : AppOptions.DefaultFontNameFallback;

        OptDefaultFontSize.ItemsSource = Sizes;
        OptDefaultFontSize.Text = AppOptions.NormalizeDefaultFontSize(_opts.DefaultFontSize).ToString();

        OptSheetCount.Text = _opts.DefaultSheetCount.ToString();
        OptUserName.Text   = _opts.UserName;
        OptCollapseRibbon.IsChecked = _opts.CollapseRibbonAutomatically;
        OptShowScreenTips.IsChecked = _opts.ShowScreenTips;
        OptShowQuickAnalysis.IsChecked = _opts.ShowQuickAnalysisOptionsOnSelection;
        OptShowWorksheetContextMiniToolbar.IsChecked = _opts.ShowWorksheetContextMiniToolbar;

        // Formulas — seeded from the live workbook's calculation settings, not the persisted
        // app-wide default, so the dialog reflects whatever the ribbon's Calculation Options
        // last set on this workbook (matching Excel).
        OptCalcAuto.IsChecked   =  _calculationState.AutoCalculate;
        OptCalcManual.IsChecked = !_calculationState.AutoCalculate;
        OptIterativeEnabled.IsChecked = _calculationState.IterativeCalculation;
        OptMaxIterations.Text = (_calculationState.MaxCalculationIterations ?? DefaultMaxCalculationIterations).ToString();
        OptMaxChange.Text = (_calculationState.MaxCalculationChange ?? DefaultMaxCalculationChange).ToString(System.Globalization.CultureInfo.InvariantCulture);
        UpdateIterativeCalculationFieldsState();
        OptMultiThreaded.IsChecked = _calculationState.ConcurrentCalculation;
        OptThreadsAll.Content = UiText.Format("Options_UseAllProcessors", ProcessorCount);
        OptThreadsAll.IsChecked = _calculationState.ConcurrentManualThreadCount is null;
        OptThreadsManual.IsChecked = _calculationState.ConcurrentManualThreadCount is not null;
        OptThreadCount.Text = (_calculationState.ConcurrentManualThreadCount ?? ProcessorCount)
            .ToString(System.Globalization.CultureInfo.InvariantCulture);
        UpdateConcurrentCalculationFieldsState();
        OptR1C1.IsChecked = _opts.UseR1C1ReferenceStyle;
        OptEnableErrorChecking.IsChecked = _opts.ErrorCheckingEnabled;
        OptFormulasAutocomplete.IsChecked = _opts.EnableFormulaAutoComplete;
        OptProofingIgnoreUppercase.IsChecked = _opts.ProofingIgnoreUppercase;
        OptProofingIgnoreNumbers.IsChecked = _opts.ProofingIgnoreNumbers;
        OptProofingFlagRepeatedWords.IsChecked = _opts.ProofingFlagRepeatedWords;
        OptNewPivotReportLayout.ItemsSource = PivotOptionsPlanner.ReportLayouts.Select(option => option.Label).ToArray();
        OptNewPivotReportLayout.SelectedIndex = PivotOptionsPlanner.FindReportLayoutIndex(_opts.NewPivotTableReportLayout);
        OptNewPivotAutofitColumnsOnUpdate.IsChecked = _opts.NewPivotTableAutofitColumnsOnUpdate;
        PopulateErrorCheckingRules();
        PopulateProofingCustomDictionaryWords();

        // Advanced
        OptMoveAfterEnter.IsChecked = _opts.MoveSelectionAfterEnter;
        OptAfterEnterDirection.ItemsSource = new[]
        {
            UiText.Get("Options_AfterEnterDirectionDown"),
            UiText.Get("Options_AfterEnterDirectionRight"),
            UiText.Get("Options_AfterEnterDirectionUp"),
            UiText.Get("Options_AfterEnterDirectionLeft")
        };
        OptAfterEnterDirection.SelectedIndex = OptionsDialogPlanner.AfterEnterDirectionToIndex(_opts.AfterEnterDirection);
        UpdateAfterEnterDirectionState();
        OptAdvancedFillHandle.IsChecked = _opts.EnableFillHandleAndCellDragAndDrop;
        OptAdvancedAutoComplete.IsChecked = _opts.EnableAutoCompleteForCellValues;
        OptAdvancedAutomaticFlashFill.IsChecked = _opts.AutomaticallyFlashFill;
        OptShowGridlines.IsChecked = _worksheetDisplayAtOpen.ShowGridlines;
        OptShowHeadings.IsChecked = _worksheetDisplayAtOpen.ShowHeadings;
        OptObjectsDisplay.ItemsSource = new[]
        {
            UiText.Get("Options_ObjectsDisplayAll"),
            UiText.Get("Options_ObjectsDisplayPlaceholders"),
            UiText.Get("Options_ObjectsDisplayNothing")
        };
        OptObjectsDisplay.SelectedIndex = OptionsDialogPlanner.ObjectDisplayToIndex(_opts.ObjectsDisplay);

        // Advanced workbook display options
        OptShowFormulaBar.IsChecked = _opts.ShowFormulaBar;
        OptFormulaBarExpanded.IsChecked = _opts.FormulaBarExpanded;
        UpdateFormulaBarExpandedState();

        // Save
        OptDefaultFormat.ItemsSource = new[]
        {
            UiText.Get("Options_DefaultFormatXlsx"),
            UiText.Get("Options_DefaultFormatJson")
        };
        OptDefaultFormat.SelectedIndex = OptionsDialogPlanner.DefaultFormatToIndex(_opts.DefaultFormat);
        OptCrashAnalytics.IsChecked = _opts.CrashAnalyticsEnabled;

        OptRecentFilesPath.Text = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "FreeX", "recent.json");

        // Language
        OptAppLanguage.ItemsSource = AppLanguageCatalog.GetAvailableLanguages();
        OptAppLanguage.SelectedValue = AppLanguageCatalog.NormalizeCultureName(_opts.AppLanguage);
        if (OptAppLanguage.SelectedIndex < 0 &&
            AppLanguageCatalog.NormalizeCultureName(_opts.AppLanguage) is string storedAppLanguage &&
            !string.IsNullOrEmpty(storedAppLanguage))
        {
            // The persisted language is a culture this build's catalog doesn't list (e.g. a
            // language pack from a fuller/older build, or a satellite missing from a trimmed
            // deployment). Add it to the list and keep it selected instead of silently collapsing
            // to "System Default" below -- that fallback would otherwise be written back as a
            // genuine user edit the moment OK is clicked (see
            // OptionsDialogPlanner.MergeOntoFreshLoad), discarding the user's real preference even
            // though they never opened this page.
            var unlistedDisplayName = storedAppLanguage;
            try
            {
                unlistedDisplayName = System.Globalization.CultureInfo.GetCultureInfo(storedAppLanguage).NativeName;
            }
            catch (System.Globalization.CultureNotFoundException)
            {
            }

            OptAppLanguage.ItemsSource = AppLanguageCatalog.GetAvailableLanguages()
                .Append(new Free.Shared.Localization.AppLanguageOption(storedAppLanguage, unlistedDisplayName))
                .ToList();
            OptAppLanguage.SelectedValue = storedAppLanguage;
        }
        if (OptAppLanguage.SelectedIndex < 0)
            OptAppLanguage.SelectedIndex = 0;

        PopulateQuickAccessToolbarOptions();
    }

    // Options uses a category list rather than a TabControl. Handle the dialog's
    // Ctrl+Tab shortcuts before a focused field consumes them for focus traversal.
    internal bool TryHandleCategoryShortcut(Key key, ModifierKeys modifiers)
    {
        if (key != Key.Tab ||
            (modifiers != ModifierKeys.Control && modifiers != (ModifierKeys.Control | ModifierKeys.Shift)) ||
            TabList.Items.Count == 0)
            return false;

        var count = TabList.Items.Count;
        var step = (modifiers & ModifierKeys.Shift) != 0 ? -1 : 1;
        var index = TabList.SelectedIndex;
        TabList.SelectedIndex = index < 0 ? (step > 0 ? 0 : count - 1) : (index + step + count) % count;
        TabList.ScrollIntoView(TabList.SelectedItem);
        TabList.Focus();
        return true;
    }

    private void TabList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TabList.SelectedIndex < 0) return;
        var selectedIndex = TabList.SelectedIndex;
        PanelGeneral.Visibility = selectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        PanelFormulas.Visibility = selectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        PanelData.Visibility = selectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
        PanelProofing.Visibility = selectedIndex == 3 ? Visibility.Visible : Visibility.Collapsed;
        PanelSave.Visibility = selectedIndex == 4 ? Visibility.Visible : Visibility.Collapsed;
        PanelLanguage.Visibility = selectedIndex == 5 ? Visibility.Visible : Visibility.Collapsed;
        PanelEaseOfAccess.Visibility = selectedIndex == 6 ? Visibility.Visible : Visibility.Collapsed;
        PanelAdvanced.Visibility = selectedIndex == 7 ? Visibility.Visible : Visibility.Collapsed;
        PanelCustomizeRibbon.Visibility = selectedIndex == 8 ? Visibility.Visible : Visibility.Collapsed;
        PanelQuickAccessToolbar.Visibility = selectedIndex == 9 ? Visibility.Visible : Visibility.Collapsed;
        PanelAddIns.Visibility = selectedIndex == 10 ? Visibility.Visible : Visibility.Collapsed;
        PanelTrustCenter.Visibility = selectedIndex == 11 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FocusInitialKeyboardTarget()
    {
        if (_initialSection == OptionsDialogInitialSection.FormulaErrorChecking)
        {
            TabList.SelectedIndex = 1;
            if (_errorRuleBoxes.Values.FirstOrDefault() is { } firstRule)
            {
                firstRule.Focus();
                Keyboard.Focus(firstRule);
                return;
            }
        }

        TabList.Focus();
        Keyboard.Focus(TabList);
    }

    private void MoveAfterEnter_Changed(object sender, RoutedEventArgs e) =>
        UpdateAfterEnterDirectionState();

    private void ShowFormulaBar_Changed(object sender, RoutedEventArgs e) =>
        UpdateFormulaBarExpandedState();

    private void UpdateAfterEnterDirectionState()
    {
        if (OptAfterEnterDirection is null)
            return;

        OptAfterEnterDirection.IsEnabled = OptMoveAfterEnter.IsChecked == true;
    }

    private void UpdateFormulaBarExpandedState()
    {
        if (OptFormulaBarExpanded is null)
            return;

        OptFormulaBarExpanded.IsEnabled = OptShowFormulaBar.IsChecked == true;
    }

    private void IterativeEnabled_Changed(object sender, RoutedEventArgs e) =>
        UpdateIterativeCalculationFieldsState();

    // Excel's "Use all processors on this computer: N".
    private static int ProcessorCount =>
        Math.Clamp(Environment.ProcessorCount, 1, CalculationOptionsInputParser.MaxCalculationThreads);

    private void MultiThreaded_Changed(object sender, RoutedEventArgs e) =>
        UpdateConcurrentCalculationFieldsState();

    private void UpdateConcurrentCalculationFieldsState()
    {
        if (OptThreadsAll is null || OptThreadsManual is null || OptThreadCount is null || OptThreadsCaption is null)
            return;

        var enabled = OptMultiThreaded.IsChecked == true;
        OptThreadsCaption.IsEnabled = enabled;
        OptThreadsAll.IsEnabled = enabled;
        OptThreadsManual.IsEnabled = enabled;
        OptThreadCount.IsEnabled = enabled && OptThreadsManual.IsChecked == true;
    }

    private void UpdateIterativeCalculationFieldsState()
    {
        if (OptMaxIterations is null || OptMaxChange is null)
            return;

        var enabled = OptIterativeEnabled.IsChecked == true;
        OptMaxIterations.IsEnabled = enabled;
        OptMaxChange.IsEnabled = enabled;
    }

    private void PopulateQuickAccessToolbarOptions()
    {
        QuickAccessVisibleCheckBox.IsChecked = _quickAccessSession.ShowQuickAccessToolbar;
        QuickAccessBelowRibbonCheckBox.IsChecked = _quickAccessSession.QuickAccessToolbarBelowRibbon;
        QuickAccessCommandLabelsCheckBox.IsChecked = _quickAccessSession.ShowCommandLabels;
        UpdateQuickAccessLabelsEnabledState();
        RefreshQuickAccessToolbarCommandLists();
    }

    private void UpdateQuickAccessLabelsEnabledState() =>
        QuickAccessCommandLabelsCheckBox.IsEnabled = QuickAccessBelowRibbonCheckBox.IsChecked == true;

    private void RefreshQuickAccessToolbarCommandLists(string? selectedAvailableId = null, string? selectedQatId = null)
    {
        var filterText = QuickAccessSearchBox.Text ?? string.Empty;
        QuickAccessAvailableCommandsList.ItemsSource = _quickAccessSession.FilterAvailable(
                filterText,
                command => [UiText.Get(command.TitleResourceKey), UiText.Get(command.DescriptionResourceKey)])
            .Select(CreateQuickAccessCommandChoice)
            .ToList();
        QuickAccessSelectedCommandsList.ItemsSource = _quickAccessSession.CommandIds
            .Select(id => QuickAccessToolbarCatalog.TryGet(id, out var command) ? command : null)
            .Where(command => command is not null)
            .Select(command => CreateQuickAccessCommandChoice(command!))
            .ToList();

        SelectQuickAccessCommand(QuickAccessAvailableCommandsList, selectedAvailableId);
        SelectQuickAccessCommand(QuickAccessSelectedCommandsList, selectedQatId);
        UpdateQuickAccessToolbarCustomizationButtons();
    }

    private static QuickAccessCommandChoice CreateQuickAccessCommandChoice(QuickAccessToolbarCommandDefinition command) =>
        new(command.Id, UiText.Get(command.TitleResourceKey));

    private static QuickAccessCommandChoice? FindQuickAccessCommandChoice(ListBox listBox, string commandId)
    {
        foreach (var item in listBox.Items)
        {
            if (item is QuickAccessCommandChoice choice && QuickAccessCommandIdsEqual(choice.Id, commandId))
                return choice;
        }

        return null;
    }

    private static bool QuickAccessCommandIdsEqual(string id, string otherId) =>
        string.Equals(id, otherId, StringComparison.OrdinalIgnoreCase);

    private static void SelectQuickAccessCommand(ListBox listBox, string? commandId)
    {
        if (string.IsNullOrWhiteSpace(commandId))
            return;

        listBox.SelectedItem = FindQuickAccessCommandChoice(listBox, commandId);
    }

    private void UpdateQuickAccessToolbarCustomizationButtons()
    {
        QuickAccessAddButton.IsEnabled = QuickAccessAvailableCommandsList.SelectedItem is QuickAccessCommandChoice;
        QuickAccessRemoveButton.IsEnabled =
            QuickAccessSelectedCommandsList.SelectedItem is QuickAccessCommandChoice &&
            _quickAccessSession.CommandIds.Count > 1;
        QuickAccessMoveUpButton.IsEnabled = QuickAccessSelectedCommandsList.SelectedIndex > 0;
        QuickAccessMoveDownButton.IsEnabled =
            QuickAccessSelectedCommandsList.SelectedIndex >= 0 &&
            QuickAccessSelectedCommandsList.SelectedIndex < _quickAccessSession.CommandIds.Count - 1;
    }

    private void QuickAccessCommandLists_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateQuickAccessToolbarCustomizationButtons();

    private void QuickAccessSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (QuickAccessAvailableCommandsList is null || QuickAccessSelectedCommandsList is null)
            return;

        var selectedAvailableId = (QuickAccessAvailableCommandsList.SelectedItem as QuickAccessCommandChoice)?.Id;
        var selectedQatId = (QuickAccessSelectedCommandsList.SelectedItem as QuickAccessCommandChoice)?.Id;
        RefreshQuickAccessToolbarCommandLists(selectedAvailableId, selectedQatId);
    }

    private void QuickAccessAddButton_Click(object sender, RoutedEventArgs e)
    {
        if (QuickAccessAvailableCommandsList.SelectedItem is not QuickAccessCommandChoice choice)
            return;

        _quickAccessSession.Apply(choice.Id, QuickAccessToolbarCustomizationAction.Add);
        RefreshQuickAccessToolbarCommandLists(selectedQatId: choice.Id);
    }

    private void QuickAccessRemoveButton_Click(object sender, RoutedEventArgs e)
    {
        if (QuickAccessSelectedCommandsList.SelectedItem is not QuickAccessCommandChoice choice ||
            _quickAccessSession.CommandIds.Count <= 1)
        {
            return;
        }

        var removedIndex = _quickAccessSession.IndexOf(choice.Id);
        if (removedIndex < 0)
            return;

        _quickAccessSession.Apply(choice.Id, QuickAccessToolbarCustomizationAction.Remove);
        var nextIndex = Math.Clamp(removedIndex, 0, _quickAccessSession.CommandIds.Count - 1);
        RefreshQuickAccessToolbarCommandLists(
            selectedAvailableId: choice.Id,
            selectedQatId: _quickAccessSession.CommandIds.ElementAtOrDefault(nextIndex));
    }

    private void QuickAccessAvailableCommandsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        QuickAccessAddButton_Click(sender, e);
        e.Handled = true;
    }

    private void QuickAccessSelectedCommandsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        QuickAccessRemoveButton_Click(sender, e);
        e.Handled = true;
    }

    private void QuickAccessAvailableCommandsList_KeyDown(object sender, KeyEventArgs e)
    {
        if (TryHandleQuickAccessAvailableCommandsListKey(e.Key))
            e.Handled = true;
    }

    private bool TryHandleQuickAccessAvailableCommandsListKey(Key key)
    {
        if (key is not (Key.Enter or Key.Return) ||
            QuickAccessAvailableCommandsList.SelectedItem is not QuickAccessCommandChoice)
        {
            return false;
        }

        QuickAccessAddButton_Click(
            QuickAccessAddButton,
            new RoutedEventArgs(ButtonBase.ClickEvent, QuickAccessAddButton));
        return true;
    }

    private void QuickAccessSelectedCommandsList_KeyDown(object sender, KeyEventArgs e)
    {
        if (TryHandleQuickAccessSelectedCommandsListKey(e.Key, Keyboard.Modifiers))
            e.Handled = true;
    }

    internal bool TryHandleQuickAccessSelectedCommandsListKey(Key key, ModifierKeys modifiers)
    {
        if ((modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            if (key == Key.Up && QuickAccessMoveUpButton.IsEnabled)
            {
                QuickAccessMoveUpButton_Click(
                    QuickAccessMoveUpButton,
                    new RoutedEventArgs(ButtonBase.ClickEvent, QuickAccessMoveUpButton));
                return true;
            }

            if (key == Key.Down && QuickAccessMoveDownButton.IsEnabled)
            {
                QuickAccessMoveDownButton_Click(
                    QuickAccessMoveDownButton,
                    new RoutedEventArgs(ButtonBase.ClickEvent, QuickAccessMoveDownButton));
                return true;
            }

            return false;
        }

        if (key is not (Key.Delete or Key.Back) || !QuickAccessRemoveButton.IsEnabled)
            return false;

        QuickAccessRemoveButton_Click(
            QuickAccessRemoveButton,
            new RoutedEventArgs(ButtonBase.ClickEvent, QuickAccessRemoveButton));
        return true;
    }

    private void QuickAccessMoveUpButton_Click(object sender, RoutedEventArgs e)
    {
        if (QuickAccessSelectedCommandsList.SelectedItem is not QuickAccessCommandChoice choice)
            return;

        var index = _quickAccessSession.IndexOf(choice.Id);
        if (index <= 0)
            return;

        _quickAccessSession.Move(choice.Id, -1);
        RefreshQuickAccessToolbarCommandLists(selectedQatId: choice.Id);
    }

    private void QuickAccessMoveDownButton_Click(object sender, RoutedEventArgs e)
    {
        if (QuickAccessSelectedCommandsList.SelectedItem is not QuickAccessCommandChoice choice)
            return;

        var index = _quickAccessSession.IndexOf(choice.Id);
        if (index < 0 || index >= _quickAccessSession.CommandIds.Count - 1)
            return;

        _quickAccessSession.Move(choice.Id, 1);
        RefreshQuickAccessToolbarCommandLists(selectedQatId: choice.Id);
    }

    private void OkBtn_Click(object sender, RoutedEventArgs e)
    {
        if (!OptionsDialogPlanner.TryBuildInput(
                OptDefaultFont.SelectedItem as string ?? _opts.DefaultFontName,
                OptDefaultFontSize.Text,
                OptSheetCount.Text,
                OptUserName.Text,
                OptCalcAuto.IsChecked == true,
                OptR1C1.IsChecked == true,
                OptEnableErrorChecking.IsChecked == true,
                OptProofingIgnoreUppercase.IsChecked == true,
                OptProofingIgnoreNumbers.IsChecked == true,
                OptShowFormulaBar.IsChecked == true,
                OptShowGridlines.IsChecked == true,
                OptShowHeadings.IsChecked == true,
                OptionsDialogPlanner.IndexToDefaultFormat(OptDefaultFormat.SelectedIndex),
                OptShowScreenTips.IsChecked == true,
                OptMoveAfterEnter.IsChecked == true,
                OptionsDialogPlanner.IndexToAfterEnterDirection(OptAfterEnterDirection.SelectedIndex),
                out var input,
                out var inputError,
                objectsDisplay: OptionsDialogPlanner.IndexToObjectDisplay(OptObjectsDisplay.SelectedIndex),
                collapseRibbonAutomatically: OptCollapseRibbon.IsChecked == true,
                appLanguage: AppLanguageCatalog.NormalizeCultureName(OptAppLanguage.SelectedValue as string),
                crashAnalyticsEnabled: OptCrashAnalytics.IsChecked == true,
                formulaAutoComplete: OptFormulasAutocomplete.IsChecked == true,
                proofingFlagRepeatedWords: OptProofingFlagRepeatedWords.IsChecked == true,
                showQuickAnalysisOptionsOnSelection: OptShowQuickAnalysis.IsChecked == true,
                showWorksheetContextMiniToolbar: OptShowWorksheetContextMiniToolbar.IsChecked == true,
                newPivotTableReportLayout: PivotOptionsPlanner.ReportLayouts[
                    Math.Clamp(OptNewPivotReportLayout.SelectedIndex, 0, PivotOptionsPlanner.ReportLayouts.Count - 1)].Value,
                newPivotTableAutofitColumnsOnUpdate: OptNewPivotAutofitColumnsOnUpdate.IsChecked == true))
        {
            var presentation = OptionsDialogPlanner.DescribeInputError(inputError);
            ShowInvalidInputWarning(
                presentation.Message.Resolve(UiText.Get, UiText.Format),
                presentation.FocusTarget == OptionsValidationFocusTarget.DefaultFontSize
                    ? OptDefaultFontSize
                    : OptSheetCount);
            return;
        }

        var iterativeEnabled = OptIterativeEnabled.IsChecked == true;
        if (!CalculationOptionsInputParser.TryParseBounds(
                iterativeEnabled,
                OptMaxIterations.Text,
                OptMaxChange.Text,
                _calculationState.MaxCalculationIterations ?? DefaultMaxCalculationIterations,
                _calculationState.MaxCalculationChange ?? DefaultMaxCalculationChange,
                out var maxIterations,
                out var maxChange,
                out var calculationInputError))
        {
            var presentation = OptionsValidationPresentationPlanner.DescribeCalculationInput(calculationInputError);
            ShowInvalidInputWarning(
                presentation.Message.Resolve(UiText.Get, UiText.Format),
                presentation.FocusTarget == OptionsValidationFocusTarget.MaxIterations
                    ? OptMaxIterations
                    : OptMaxChange);
            return;
        }

        var concurrentCalculation = OptMultiThreaded.IsChecked == true;
        int? manualThreadCount = null;
        if (OptThreadsManual.IsChecked == true)
        {
            if (CalculationOptionsInputParser.TryParseThreadCount(OptThreadCount.Text, out var parsedThreads))
            {
                manualThreadCount = parsedThreads;
            }
            else if (concurrentCalculation)
            {
                var presentation = OptionsValidationPresentationPlanner.DescribeCalculationInput(
                    CalculationOptionsInputError.InvalidThreadCount);
                ShowInvalidInputWarning(presentation.Message.Resolve(UiText.Get, UiText.Format), OptThreadCount);
                return;
            }
            else
            {
                manualThreadCount = _calculationState.ConcurrentManualThreadCount;
            }
        }

        var saveResult = _dialogSession.Commit(
            input,
            enableFillHandleAndCellDragAndDrop: OptAdvancedFillHandle.IsChecked == true,
            enableAutoCompleteForCellValues: OptAdvancedAutoComplete.IsChecked == true,
            quickAccessToolbarBelowRibbon: QuickAccessBelowRibbonCheckBox.IsChecked == true,
            formulaBarExpanded: OptShowFormulaBar.IsChecked == true && OptFormulaBarExpanded.IsChecked == true,
            automaticallyFlashFill: OptAdvancedAutomaticFlashFill.IsChecked == true,
            showQuickAccessToolbar: QuickAccessVisibleCheckBox.IsChecked == true,
            showQuickAccessToolbarCommandLabels: QuickAccessCommandLabelsCheckBox.IsChecked == true);
        if (!saveResult.IsPersisted)
        {
            DialogMessageHelper.ShowError(this, saveResult.PersistenceError, Title);
            return;
        }

        Result = saveResult.Options;
        WorksheetDisplayChangesResult = OptionsDialogPlanner.CompareWorksheetDisplayOptions(
            _worksheetDisplayAtOpen,
            new WorksheetDisplayOptions(
                OptShowGridlines.IsChecked == true,
                OptShowHeadings.IsChecked == true));
        DisabledFormulaErrorCodesResult = CollectDisabledFormulaErrorCodes();

        CalculationSubmission = CalculationOptionsSubmissionPlanner.Plan(
            _calculationState,
            OptCalcAuto.IsChecked == true,
            iterativeEnabled,
            maxIterations,
            maxChange,
            concurrentCalculation,
            manualThreadCount);

        DialogResult = true;
    }

    private void CancelBtn_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    // Excel's File > Options > Advanced > Edit Custom Lists, as a one-list-per-line editor.
    private void EditCustomLists_Click(object sender, RoutedEventArgs e)
    {
        var editor = new TextBox
        {
            AcceptsReturn = true,
            Height = 220,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Text = CustomListsTextPlanner.Format(_dialogSession.EditedCustomLists),
        };
        AutomationProperties.SetAutomationId(editor, "OptionsCustomListsEditor");
        AutomationProperties.SetName(editor, UiText.Get("Options_CustomListsEditorAutomationName"));

        var ok = new Button { Content = UiText.Get("Options_OK"), MinWidth = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetAutomationId(ok, "OptionsCustomListsOkButton");
        var cancel = new Button { Content = UiText.Get("Options_Cancel"), MinWidth = 80, IsCancel = true };
        AutomationProperties.SetAutomationId(cancel, "OptionsCustomListsCancelButton");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var body = new StackPanel { Margin = new Thickness(16) };
        body.Children.Add(new TextBlock { Text = UiText.Get("Options_CustomListsDescription"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        body.Children.Add(editor);
        body.Children.Add(buttons);

        var dialog = new Window
        {
            Title = UiText.Get("Options_CustomListsTitle"),
            Width = 460,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            ResizeMode = ResizeMode.NoResize,
            Owner = this,
            Content = body,
        };
        ok.Click += (_, _) =>
        {
            _dialogSession.EditedCustomLists = CustomListsTextPlanner.Parse(editor.Text)
                .Select(list => (IReadOnlyList<string>)list).ToList();
            dialog.DialogResult = true;
        };
        dialog.ShowDialog();
    }

    private const int DefaultMaxCalculationIterations = CalculationCommandPolicy.DefaultMaxCalculationIterations;
    private const double DefaultMaxCalculationChange = CalculationCommandPolicy.DefaultMaxCalculationChange;

    private bool ShowInvalidInputWarning(string message, Control target)
    {
        DialogFocus.ShowWarningAndFocus(this, message, Title, target);
        return true;
    }

    private void AutoCorrectOptionsButton_Click(object sender, RoutedEventArgs e) =>
        ShowDeferredOptionsMessage(WpfResourceKeyTextResolver.Resolve(DeferredCommandMessagePlanner.AutoCorrectOptions()));

    private void PopulateProofingCustomDictionaryWords()
    {
        _customDictionaryEditor.Reset(_opts.SpellCheckCustomDictionaryWords);
        RefreshProofingCustomDictionaryWordsList();
    }

    private void RefreshProofingCustomDictionaryWordsList()
    {
        var model = _customDictionaryEditor.Model;
        ProofingCustomDictionaryWordsList.ItemsSource = model.Words;
        ProofingCustomDictionaryWordsList.SelectedItem = model.SelectedWord;

        UpdateProofingCustomDictionaryButtons();
    }

    private void UpdateProofingCustomDictionaryButtons()
    {
        if (ProofingCustomDictionaryAddWordButton is null)
            return;

        var model = _customDictionaryEditor.Model;
        ProofingCustomDictionaryAddWordButton.IsEnabled = model.CanAdd;
        ProofingCustomDictionaryRemoveWordButton.IsEnabled = model.CanRemove;
        ProofingCustomDictionaryClearWordsButton.IsEnabled = model.CanClear;
    }

    private void ProofingCustomDictionaryWordBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _customDictionaryEditor.SetPendingWord(ProofingCustomDictionaryWordBox.Text);
        UpdateProofingCustomDictionaryButtons();
    }

    private void ProofingCustomDictionaryWordBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Return) || !ProofingCustomDictionaryAddWordButton.IsEnabled)
            return;

        ProofingCustomDictionaryAddWordButton_Click(
            ProofingCustomDictionaryAddWordButton,
            new RoutedEventArgs(ButtonBase.ClickEvent, ProofingCustomDictionaryAddWordButton));
        e.Handled = true;
    }

    private void ProofingCustomDictionaryWordsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _customDictionaryEditor.SelectWord(ProofingCustomDictionaryWordsList.SelectedItem as string);
        UpdateProofingCustomDictionaryButtons();
    }

    private void ProofingCustomDictionaryAddWordButton_Click(object sender, RoutedEventArgs e)
    {
        _customDictionaryEditor.SetPendingWord(ProofingCustomDictionaryWordBox.Text);
        _customDictionaryEditor.AddPendingWord();
        ProofingCustomDictionaryWordBox.Clear();
        RefreshProofingCustomDictionaryWordsList();
    }

    private void ProofingCustomDictionaryRemoveWordButton_Click(object sender, RoutedEventArgs e)
    {
        if (ProofingCustomDictionaryWordsList.SelectedItem is not string selectedWord)
            return;

        _customDictionaryEditor.SelectWord(selectedWord);
        _customDictionaryEditor.RemoveSelectedWord();
        RefreshProofingCustomDictionaryWordsList();
    }

    private void ProofingCustomDictionaryClearWordsButton_Click(object sender, RoutedEventArgs e)
    {
        _customDictionaryEditor.Clear();
        RefreshProofingCustomDictionaryWordsList();
        ProofingCustomDictionaryWordBox.Focus();
        Keyboard.Focus(ProofingCustomDictionaryWordBox);
    }

    private void RibbonImportExportButton_Click(object sender, RoutedEventArgs e) =>
        ShowDeferredOptionsMessage(WpfResourceKeyTextResolver.Resolve(DeferredCommandMessagePlanner.RibbonCustomizationImportExport()));

    private void QuickAccessResetButton_Click(object sender, RoutedEventArgs e)
    {
        _quickAccessSession.Reset();
        RefreshQuickAccessToolbarCommandLists(selectedQatId: _quickAccessSession.CommandIds[0]);
    }

    private void QuickAccessImportExportButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = QuickAccessImportExportButton,
            Placement = PlacementMode.Bottom
        };

        var importItem = new MenuItem { Header = QuickAccessToolbarCustomizationFile.ImportMenuHeader };
        AutomationProperties.SetAutomationId(importItem, FreeXAutomationIdCatalog.QuickAccessToolbarImportCustomizationMenuItem);
        importItem.Click += QuickAccessImportCustomizationMenuItem_Click;

        var exportItem = new MenuItem { Header = QuickAccessToolbarCustomizationFile.ExportMenuHeader };
        AutomationProperties.SetAutomationId(exportItem, FreeXAutomationIdCatalog.QuickAccessToolbarExportCustomizationMenuItem);
        exportItem.Click += QuickAccessExportCustomizationMenuItem_Click;

        menu.Items.Add(importItem);
        menu.Items.Add(exportItem);
        QuickAccessImportExportButton.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private void QuickAccessImportCustomizationMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var pickerResult = WpfFileDialogService.ShowOpenDialog(
            this,
            QuickAccessToolbarCustomizationFile.DialogFilter,
            QuickAccessToolbarCustomizationFile.DefaultExtension,
            checkFileExists: true,
            title: "Import Quick Access Toolbar customization");
        if (!pickerResult.Chosen)
            return;

        var result = _quickAccessSession.TryImport(pickerResult.FileName!);
        if (!result.Success || result.Customization is null)
        {
            DialogMessageHelper.ShowWarning(this, result.ErrorMessage, UiText.Get("Options_QuickAccessToolbar"));
            return;
        }

        QuickAccessBelowRibbonCheckBox.IsChecked = _quickAccessSession.QuickAccessToolbarBelowRibbon;
        QuickAccessVisibleCheckBox.IsChecked = _quickAccessSession.ShowQuickAccessToolbar;
        QuickAccessCommandLabelsCheckBox.IsChecked = _quickAccessSession.ShowCommandLabels;
        UpdateQuickAccessLabelsEnabledState();
        RefreshQuickAccessToolbarCommandLists(selectedQatId: _quickAccessSession.CommandIds[0]);
        DialogMessageHelper.ShowInfo(
            this,
            $"Imported Quick Access Toolbar customization from '{pickerResult.FileName!}'.",
            UiText.Get("Options_QuickAccessToolbar"));
    }

    private void QuickAccessExportCustomizationMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var pickerResult = WpfFileDialogService.ShowSaveDialog(
            this,
            QuickAccessToolbarCustomizationFile.DialogFilter,
            QuickAccessToolbarCustomizationFile.DefaultFileName,
            QuickAccessToolbarCustomizationFile.DefaultExtension,
            filterIndex: 1,
            title: "Export Quick Access Toolbar customization");
        if (!pickerResult.Chosen)
            return;

        _quickAccessSession.SetPlacement(QuickAccessBelowRibbonCheckBox.IsChecked == true);
        _quickAccessSession.SetVisible(QuickAccessVisibleCheckBox.IsChecked == true);
        _quickAccessSession.SetCommandLabels(QuickAccessCommandLabelsCheckBox.IsChecked == true);
        if (!_quickAccessSession.TryExport(pickerResult.FileName!, out var errorMessage))
        {
            DialogMessageHelper.ShowError(this, errorMessage, UiText.Get("Options_QuickAccessToolbar"));
            return;
        }

        DialogMessageHelper.ShowInfo(
            this,
            $"Exported Quick Access Toolbar customization to '{pickerResult.FileName!}'.",
            UiText.Get("Options_QuickAccessToolbar"));
    }

    private void AddInsGoButton_Click(object sender, RoutedEventArgs e) =>
        ShowDeferredOptionsMessage(WpfResourceKeyTextResolver.Resolve(DeferredCommandMessagePlanner.OfficeAddIns()));

    private void TrustCenterSettingsButton_Click(object sender, RoutedEventArgs e) =>
        ShowDeferredOptionsMessage(WpfResourceKeyTextResolver.Resolve(DeferredCommandMessagePlanner.TrustCenterSettings()));

    private void ShowDeferredOptionsMessage(DeferredCommandMessage message) =>
        DialogMessageHelper.ShowInfo(this, message.Body, message.Title);

    private void PopulateErrorCheckingRules()
    {
        OptErrorCheckingRules.Children.Clear();
        _errorRuleBoxes.Clear();

        foreach (var rule in FormulaErrorCheckingRuleCatalog.SupportedRules)
        {
            var checkBox = new CheckBox
            {
                Content = rule.Label,
                ToolTip = rule.Description,
                IsChecked = !_disabledFormulaErrorCodes.Contains(rule.ErrorCode),
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 6),
                Tag = rule.ErrorCode
            };
            _errorRuleBoxes[rule.ErrorCode] = checkBox;
            OptErrorCheckingRules.Children.Add(checkBox);
        }
    }

    private IReadOnlySet<string> CollectDisabledFormulaErrorCodes()
    {
        var disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in FormulaErrorCheckingRuleCatalog.SupportedRules)
        {
            if (_errorRuleBoxes.TryGetValue(rule.ErrorCode, out var box) &&
                box.IsChecked != true)
            {
                disabled.Add(rule.ErrorCode);
            }
        }

        return disabled;
    }
}
