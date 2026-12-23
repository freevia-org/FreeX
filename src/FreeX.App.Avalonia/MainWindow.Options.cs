using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

using Free.Shared.Shell.Avalonia;
using FreeX.App.Localization;
using FreeX.App.Presentation.Calculation;
using Free.Shared.Localization;
using FreeX.App.Presentation.Options;
using FreeX.App.Presentation.PivotUI;
using FreeX.App.Presentation.Shell;
using FreeX.App.Services;
using FreeX.App.Services.Ribbon;
using FreeX.Core.Commands;
using FreeX.Core.Model;

using AvaloniaHorizontalAlignment = Avalonia.Layout.HorizontalAlignment;
using AvaloniaVerticalAlignment = Avalonia.Layout.VerticalAlignment;

namespace FreeX.App.Avalonia;

/// <summary>
/// File ▸ Options — the Avalonia/macOS shell's Options (Settings) dialog. The Windows host already has
/// a multi-tab <c>OptionsDialog</c> editing the shared <see cref="AppOptions"/> model; this is the
/// portable shell's counterpart. It edits the same <see cref="AppOptions"/> through the shared
/// <see cref="FreeXOptionsRuntimeSession"/>, so settings persist across launches and are shared with the host.
///
/// <para>
/// The dialog is a left category list (General / Formulas / Proofing / Save) plus a right panel,
/// matching the host's tabbed layout in a compact form. All parsing, validation and projection onto
/// <see cref="AppOptions"/> live in the portable <see cref="OptionsDialogPlanner"/>; this view only
/// collects input and renders the planner's verdicts. Relevant view settings (gridlines, headings,
/// formula-bar visibility, calculation mode) are applied live to the current session on OK/Apply; the
/// rest persist for the next launch. User-facing strings route through <see cref="UiText"/>.
/// </para>
/// </summary>
public sealed partial class MainWindow
{
    private readonly FreeXOptionsRuntimeSession _optionsRuntimeSession;

    private static AvaloniaCompactDialogChromeStyle OptionsDialogChromeStyle => new(FormulaBarFontFamily)
    {
        // WPF keeps a disabled Options TextBox (the iterative-calculation limits, the Move-after-Enter
        // direction) on the white surface and only greys its text, so the disabled face stays white.
        DisabledTextBoxBackgroundBrush = global::Avalonia.Media.Brushes.White,
    };

    // ── File ▸ Options entry point ──────────────────────────────────────────────
    private void ShowOptions() => RunGuarded(ShowOptionsDialogAsync);

    private async Task ShowOptionsDialogAsync()
    {
        if (_isOpening || _isSaving || !TryCommitPendingFormulaEdit())
            return;

        // Gridline/headings preferences belong to the active worksheet view. Keep the dialog's
        // open-time values so an unrelated Options save cannot replay stale controls over a newer
        // view change made while this dialog was open.
        var worksheetDisplayAtOpen = new WorksheetDisplayOptions(
            _session.IsShowingGridlines,
            _session.IsShowingHeadings);

        const double optionsDialogWidth = OptionsDialogPlanner.CaptureWidth;
        const double optionsDialogHeight = OptionsDialogPlanner.CaptureHeight;
        const double optionsFormulasDialogWidth = OptionsDialogPlanner.CaptureWidth;
        const double optionsFormulasDialogHeight = OptionsDialogPlanner.FormulasCaptureHeight;

        // Edit a snapshot loaded from the shared store during normal use. The capture route swaps
        // in a deterministic shared fixture so paired screenshots do not inherit user-local state.
        var current = App.ExternalOptionsFixtureFactory?.Invoke()
            ?? _optionsRuntimeSession.Reload();
        var optionsDialogSession = _optionsRuntimeSession.BeginDialog(current);
        current = optionsDialogSession.OpenSnapshot;
        var quickAccessSession = optionsDialogSession.QuickAccessToolbar;
        var customDictionaryEditor = optionsDialogSession.CustomDictionary;
        var warningText = new TextBlock
        {
            Foreground = Brush(180, 30, 30),
            TextWrapping = TextWrapping.Wrap,
            IsVisible = false,
        };
        AutomationProperties.SetAutomationId(warningText, "OptionsWarningText");

        void ShowOptionsWarning(string message)
        {
            warningText.Text = message;
            warningText.IsVisible = true;
        }

        var dialog = new Window
        {
            Title = UiText.Get("Options_Title"),
            Width = optionsDialogWidth,
            Height = optionsDialogHeight,
            MinWidth = optionsDialogWidth,
            MinHeight = optionsDialogHeight,
            SizeToContent = SizeToContent.Manual,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            CanResize = false,
        };
        AutomationProperties.SetAutomationId(dialog, "OptionsDialog");
        // Use the shared Windows-style dialog chrome so inherited labels and the page background
        // do not fall back to a wider Linux desktop font.
        AvaloniaCompactDialogChrome.ApplyWindow(dialog, OptionsDialogChromeStyle);

        // ── General ─────────────────────────────────────────────────────────────
        var fontBox = new ComboBox { MinWidth = OptionsDialogPlanner.GeneralFontFieldWidth, ItemsSource = OptionsDialogPlanner.FontNames };
        fontBox.SelectedIndex = OptionsDialogPlanner.DefaultFontToIndex(current.DefaultFontName);
        ApplyOptionsComboBoxChrome(fontBox);
        AutomationProperties.SetAutomationId(fontBox, "OptionsDefaultFontComboBox");

        var fontSizeBox = new ComboBox { MinWidth = OptionsDialogPlanner.GeneralSmallFieldWidth, IsEditable = true, ItemsSource = OptionsDialogPlanner.FontSizes };
        fontSizeBox.SelectedItem = current.DefaultFontSize.ToString();
        ApplyOptionsComboBoxChrome(fontSizeBox);
        // The editable Avalonia template reserves the arrow gutter in addition to the shared
        // combo padding. Keep the WPF 80 px field while leaving the two-digit value fully visible.
        fontSizeBox.Text = current.DefaultFontSize.ToString();
        fontSizeBox.Padding = new Thickness(2, 0, 0, 0);
        fontSizeBox.HorizontalContentAlignment = AvaloniaHorizontalAlignment.Left;
        AutomationProperties.SetAutomationId(fontSizeBox, "OptionsDefaultFontSizeComboBox");

        var sheetCountBox = new TextBox { MinWidth = OptionsDialogPlanner.GeneralSmallFieldWidth, Text = current.DefaultSheetCount.ToString() };
        ApplyOptionsTextBoxChrome(sheetCountBox);
        AutomationProperties.SetAutomationId(sheetCountBox, "OptionsDefaultSheetCountBox");

        var userNameBox = new TextBox { Text = current.UserName };
        ApplyOptionsTextBoxChrome(userNameBox);
        AutomationProperties.SetAutomationId(userNameBox, "OptionsUserNameBox");

        var screenTipsBox = new CheckBox { Content = OptionsText("Options_ShowFeatureDescriptionsInScreenTips"), IsChecked = current.ShowScreenTips };
        ApplyOptionsCheckBoxChrome(screenTipsBox);
        screenTipsBox.Height = OptionsDialogPlanner.GeneralCheckBoxHeight;
        screenTipsBox.MinHeight = OptionsDialogPlanner.GeneralCheckBoxHeight;
        screenTipsBox.MaxHeight = OptionsDialogPlanner.GeneralCheckBoxHeight;
        screenTipsBox.Margin = new Thickness(0, 0, 0, 4);
        AutomationProperties.SetAutomationId(screenTipsBox, "OptionsShowScreenTipsCheckBox");
        var quickAnalysisSelectionOptionsBox = new CheckBox
        {
            Content = OptionsText("Options_ShowQuickAnalysisOptionsOnSelection"),
            IsChecked = current.ShowQuickAnalysisOptionsOnSelection,
        };
        ApplyOptionsCheckBoxChrome(quickAnalysisSelectionOptionsBox);
        quickAnalysisSelectionOptionsBox.Height = OptionsDialogPlanner.GeneralCheckBoxHeight;
        quickAnalysisSelectionOptionsBox.MinHeight = OptionsDialogPlanner.GeneralCheckBoxHeight;
        quickAnalysisSelectionOptionsBox.MaxHeight = OptionsDialogPlanner.GeneralCheckBoxHeight;
        quickAnalysisSelectionOptionsBox.Margin = new Thickness(0, 0, 0, 6);
        AutomationProperties.SetAutomationId(quickAnalysisSelectionOptionsBox, "OptionsShowQuickAnalysisOnSelectionCheckBox");
        var worksheetContextMiniToolbarBox = new CheckBox
        {
            Content = OptionsText("Options_ShowWorksheetContextMiniToolbar"),
            IsChecked = current.ShowWorksheetContextMiniToolbar,
        };
        ApplyOptionsCheckBoxChrome(worksheetContextMiniToolbarBox);
        worksheetContextMiniToolbarBox.Height = OptionsDialogPlanner.GeneralCheckBoxHeight;
        worksheetContextMiniToolbarBox.MinHeight = OptionsDialogPlanner.GeneralCheckBoxHeight;
        worksheetContextMiniToolbarBox.MaxHeight = OptionsDialogPlanner.GeneralCheckBoxHeight;
        worksheetContextMiniToolbarBox.Margin = new Thickness(0, 0, 0, 6);
        AutomationProperties.SetAutomationId(worksheetContextMiniToolbarBox, "OptionsShowWorksheetContextMiniToolbarCheckBox");
        var collapseRibbonBox = new CheckBox
        {
            Content = OptionsText("Options_CollapseTheRibbonAutomatically"),
            IsChecked = current.CollapseRibbonAutomatically,
        };
        ApplyOptionsCheckBoxChrome(collapseRibbonBox);
        collapseRibbonBox.Height = OptionsDialogPlanner.GeneralCheckBoxHeight;
        collapseRibbonBox.MinHeight = OptionsDialogPlanner.GeneralCheckBoxHeight;
        collapseRibbonBox.MaxHeight = OptionsDialogPlanner.GeneralCheckBoxHeight;
        collapseRibbonBox.Margin = new Thickness(0, 0, 0, 6);
        AutomationProperties.SetAutomationId(collapseRibbonBox, "OptionsCollapseRibbonAutomaticallyCheckBox");

        var generalPanel = OptionsCategoryPanel(
            OptionsDescription(OptionsText("Options_GeneralOptionsForWorkingWithFreeX"), bottomMargin: OptionsDialogPlanner.GeneralDescriptionBottomMargin),
            OptionsSectionHeader(OptionsText("Options_UserInterfaceOptions"), topMargin: 0, bottomMargin: OptionsDialogPlanner.GeneralSectionBottomMargin),
            collapseRibbonBox,
            screenTipsBox,
            quickAnalysisSelectionOptionsBox,
            worksheetContextMiniToolbarBox,
            OptionsSectionHeader(OptionsText("Options_WhenCreatingNewWorkbooks"), topMargin: OptionsDialogPlanner.GeneralSectionTopMargin, bottomMargin: OptionsDialogPlanner.GeneralSectionBottomMargin),
            OptionsLabeled(OptionsText("Options_DefaultFont"), fontBox, labelWidth: OptionsDialogPlanner.GeneralLabelWidth, fieldWidth: OptionsDialogPlanner.GeneralFontFieldWidth, spacing: OptionsDialogPlanner.GeneralFieldSpacing, margin: new Thickness(0, 0, 0, OptionsDialogPlanner.GeneralFieldBottomMargin)),
            OptionsLabeled(OptionsText("Options_FontSize"), fontSizeBox, labelWidth: OptionsDialogPlanner.GeneralLabelWidth, fieldWidth: OptionsDialogPlanner.GeneralSmallFieldWidth, spacing: OptionsDialogPlanner.GeneralFieldSpacing, margin: new Thickness(0, 0, 0, OptionsDialogPlanner.GeneralFieldBottomMargin)),
            OptionsLabeled(OptionsText("Options_IncludeThisManySheets"), sheetCountBox, labelWidth: OptionsDialogPlanner.GeneralLabelWidth, fieldWidth: OptionsDialogPlanner.GeneralSmallFieldWidth, spacing: OptionsDialogPlanner.GeneralFieldSpacing, margin: new Thickness(0, 0, 0, OptionsDialogPlanner.GeneralFieldBottomMargin)),
            OptionsSectionHeader(OptionsText("Options_PersonalizeYourCopyOfFreeX"), topMargin: OptionsDialogPlanner.GeneralSectionTopMargin, bottomMargin: OptionsDialogPlanner.GeneralSectionBottomMargin),
            OptionsLabeled(OptionsText("Options_UserName"), userNameBox, labelWidth: OptionsDialogPlanner.GeneralLabelWidth, stretchField: true, spacing: OptionsDialogPlanner.GeneralFieldSpacing, margin: new Thickness(0, 0, 0, OptionsDialogPlanner.GeneralUserNameBottomMargin)));
        generalPanel.MinWidth = OptionsDialogPlanner.GeneralContentWidth;
        generalPanel.Spacing = 0;

        // ── Formulas ────────────────────────────────────────────────────────────
        // Calc mode and iterative-calculation settings are workbook-level state (Workbook.
        // CalculationMode / IterativeCalculation / MaxCalculationIterations / MaxCalculationChange),
        // not a persisted app-wide default — seed them from the live session's workbook so the
        // dialog reflects whatever the ribbon's Calculation Options last set on this workbook
        // (matching Excel), not the stale on-disk AppOptions.AutoCalculate.
        var workbook = _session.Workbook;
        var calculationState = CalculationOptionsDialogState.FromWorkbook(workbook);
        var workbookAutoCalculate = calculationState.AutoCalculate;
        var calcAutoButton = new RadioButton { Content = UiText.Get("Options_CalcAutomatic"), GroupName = "OptionsCalcMode", IsChecked = workbookAutoCalculate };
        ApplyOptionsRadioButtonChrome(calcAutoButton);
        AutomationProperties.SetAutomationId(calcAutoButton, "OptionsCalcAutomaticButton");
        var calcManualButton = new RadioButton { Content = UiText.Get("Options_CalcManual"), GroupName = "OptionsCalcMode", IsChecked = !workbookAutoCalculate };
        ApplyOptionsRadioButtonChrome(calcManualButton);
        AutomationProperties.SetAutomationId(calcManualButton, "OptionsCalcManualButton");

        var iterativeBox = new CheckBox { Content = OptionsText("Options_EnableIterativeCalculation"), IsChecked = workbook.IterativeCalculation };
        ApplyOptionsCheckBoxChrome(iterativeBox);
        AutomationProperties.SetAutomationId(iterativeBox, "OptionsIterativeCalculationCheckBox");

        var maxIterationsBox = new TextBox
        {
            MinWidth = 80,
            Text = (workbook.MaxCalculationIterations ?? DefaultMaxCalculationIterations).ToString(),
            IsEnabled = workbook.IterativeCalculation,
        };
        ApplyOptionsTextBoxChrome(maxIterationsBox);
        AutomationProperties.SetAutomationId(maxIterationsBox, "OptionsMaxIterationsBox");

        var maxChangeBox = new TextBox
        {
            MinWidth = 90,
            Text = (workbook.MaxCalculationChange ?? DefaultMaxCalculationChange).ToString(System.Globalization.CultureInfo.InvariantCulture),
            IsEnabled = workbook.IterativeCalculation,
        };
        ApplyOptionsTextBoxChrome(maxChangeBox);
        AutomationProperties.SetAutomationId(maxChangeBox, "OptionsMaxChangeBox");

        iterativeBox.IsCheckedChanged += (_, _) =>
        {
            var enabled = iterativeBox.IsChecked == true;
            maxIterationsBox.IsEnabled = enabled;
            maxChangeBox.IsEnabled = enabled;
        };

        // Excel's File > Options > Advanced > Formulas: "Enable multi-threaded calculation" and
        // "Number of calculation threads" (all processors, or a manual count). Workbook-level
        // like the settings above (calcPr/@concurrentCalc, @concurrentManualCount).
        var processorCount = Math.Clamp(Environment.ProcessorCount, 1, CalculationOptionsInputParser.MaxCalculationThreads);
        var multiThreadedBox = new CheckBox { Content = OptionsText("Options_EnableMultiThreadedCalculation"), IsChecked = workbook.ConcurrentCalculation };
        ApplyOptionsCheckBoxChrome(multiThreadedBox);
        AutomationProperties.SetAutomationId(multiThreadedBox, "OptionsMultiThreadedCalculationCheckBox");
        var threadsCaption = new TextBlock
        {
            Text = OptionsText("Options_NumberOfCalculationThreads"),
            FontSize = 12,
            Margin = new Thickness(18, 0, 0, 6),
        };
        var threadsAllButton = new RadioButton
        {
            Content = UiText.Format("Options_UseAllProcessors", processorCount),
            GroupName = "OptionsCalcThreads",
            IsChecked = workbook.ConcurrentManualThreadCount is null,
        };
        ApplyOptionsRadioButtonChrome(threadsAllButton);
        AutomationProperties.SetAutomationId(threadsAllButton, "OptionsCalculationThreadsAllButton");
        var threadsManualButton = new RadioButton
        {
            Content = OptionsText("Options_ManualCalculationThreads"),
            GroupName = "OptionsCalcThreads",
            IsChecked = workbook.ConcurrentManualThreadCount is not null,
            VerticalAlignment = AvaloniaVerticalAlignment.Center,
        };
        ApplyOptionsRadioButtonChrome(threadsManualButton);
        AutomationProperties.SetAutomationId(threadsManualButton, "OptionsCalculationThreadsManualButton");
        var threadCountBox = new TextBox
        {
            Width = 60,
            Margin = new Thickness(6, 0, 0, 0),
            Text = (workbook.ConcurrentManualThreadCount ?? processorCount).ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        ApplyOptionsTextBoxChrome(threadCountBox);
        AutomationProperties.SetAutomationId(threadCountBox, "OptionsCalculationThreadCountBox");
        var threadsManualRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(36, 0, 0, 0),
            Children = { threadsManualButton, threadCountBox },
        };
        void UpdateConcurrentCalculationFields()
        {
            var enabled = multiThreadedBox.IsChecked == true;
            threadsCaption.IsEnabled = enabled;
            threadsAllButton.IsEnabled = enabled;
            threadsManualButton.IsEnabled = enabled;
            threadCountBox.IsEnabled = enabled && threadsManualButton.IsChecked == true;
        }

        multiThreadedBox.IsCheckedChanged += (_, _) => UpdateConcurrentCalculationFields();
        threadsManualButton.IsCheckedChanged += (_, _) => UpdateConcurrentCalculationFields();
        UpdateConcurrentCalculationFields();

        var r1c1Box = new CheckBox { Content = StripDisplayMnemonic(UiText.Get("Options_UseR1C1ReferenceStyle")), IsChecked = current.UseR1C1ReferenceStyle };
        ApplyOptionsCheckBoxChrome(r1c1Box);
        AutomationProperties.SetAutomationId(r1c1Box, "OptionsR1C1ReferenceStyleCheckBox");
        var formulaAutoCompleteBox = new CheckBox
        {
            Content = StripDisplayMnemonic(UiText.Get("Options_FormulaAutoComplete")),
            IsChecked = current.EnableFormulaAutoComplete,
        };
        ApplyOptionsCheckBoxChrome(formulaAutoCompleteBox);
        AutomationProperties.SetAutomationId(formulaAutoCompleteBox, "OptionsFormulaAutoCompleteCheckBox");

        // Excel's Formulas > Error Checking > "Enable background error checking": off hides every
        // green triangle and smart tag while leaving the individual rules (and Formulas > Error
        // Checking) untouched.
        var enableErrorCheckingBox = new CheckBox
        {
            Content = StripDisplayMnemonic(UiText.Get("Options_EnableErrorChecking")),
            IsChecked = current.ErrorCheckingEnabled,
        };
        ApplyOptionsCheckBoxChrome(enableErrorCheckingBox);
        AutomationProperties.SetAutomationId(enableErrorCheckingBox, "OptionsEnableErrorCheckingCheckBox");

        var errorRuleBoxes = new Dictionary<string, CheckBox>(StringComparer.OrdinalIgnoreCase);
        var errorRulesPanel = new StackPanel { Spacing = 0 };
        foreach (var rule in FormulaErrorCheckingRuleCatalog.SupportedRules)
        {
            var ruleBox = OptionsToggleRow(
                OptionsCheckBox(
                    rule.Label,
                    isChecked: !workbook.DisabledFormulaErrorCodes.Contains(rule.ErrorCode)),
                new Thickness(0, 0, 0, 6));
            ToolTip.SetTip(ruleBox, rule.Description);
            AutomationProperties.SetAutomationId(
                ruleBox,
                "OptionsFormulaErrorRule" + rule.ErrorCode.Replace("#", "", StringComparison.OrdinalIgnoreCase).Replace("/", "", StringComparison.OrdinalIgnoreCase).Replace("!", "", StringComparison.OrdinalIgnoreCase).Replace("?", "", StringComparison.OrdinalIgnoreCase));
            errorRuleBoxes[rule.ErrorCode] = ruleBox;
            errorRulesPanel.Children.Add(ruleBox);
        }

        // The WPF iteration row is a five-column grid indented 18 px: caption, an 80 px box, a
        // 16 px gap, caption, a 90 px box, with 6 px between each caption and its box.
        var iterationLimitsRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,80,16,Auto,90"),
            Margin = new Thickness(18, 0, 0, 0),
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
        };
        var maxIterationsLabel = new TextBlock
        {
            Text = OptionsText("Options_MaximumIterations"),
            VerticalAlignment = AvaloniaVerticalAlignment.Center,
            FontSize = 12,
            Margin = new Thickness(0, 0, 6, 0),
        };
        var maxChangeLabel = new TextBlock
        {
            Text = OptionsText("Options_MaximumChange"),
            VerticalAlignment = AvaloniaVerticalAlignment.Center,
            FontSize = 12,
            Margin = new Thickness(0, 0, 6, 0),
        };
        Grid.SetColumn(maxIterationsLabel, 0);
        Grid.SetColumn(maxIterationsBox, 1);
        Grid.SetColumn(maxChangeLabel, 3);
        Grid.SetColumn(maxChangeBox, 4);
        iterationLimitsRow.Children.Add(maxIterationsLabel);
        iterationLimitsRow.Children.Add(maxIterationsBox);
        iterationLimitsRow.Children.Add(maxChangeLabel);
        iterationLimitsRow.Children.Add(maxChangeBox);

        var formulasPanel = OptionsCategoryPanel(
            OptionsSectionHeader(OptionsText("Options_CalculationOptions"), topMargin: 0),
            new TextBlock
            {
                Text = OptionsText("Options_WorkbookCalculation"),
                FontWeight = FontWeight.SemiBold,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 8),
            },
            OptionsToggleRow(calcAutoButton, new Thickness(0, 0, 0, 6)),
            OptionsToggleRow(calcManualButton, new Thickness(0, 0, 0, 4)),
            OptionsHint(OptionsText("Options_InManualModePressF9ToRecalculateTheWorkbook"), new Thickness(18, 4, 0, 0)),
            OptionsToggleRow(iterativeBox, new Thickness(0, 12, 0, 6)),
            iterationLimitsRow,
            OptionsToggleRow(multiThreadedBox, new Thickness(0, 12, 0, 6)),
            threadsCaption,
            OptionsToggleRow(threadsAllButton, new Thickness(36, 0, 0, 6)),
            threadsManualRow,
            OptionsSectionHeader(OptionsText("Options_WorkingWithFormulas"), topMargin: 18),
            OptionsToggleRow(r1c1Box, new Thickness(0, 0, 0, 6)),
            OptionsToggleRow(formulaAutoCompleteBox, new Thickness(0, 0, 0, 4)),
            OptionsSectionHeader(OptionsText("Options_ErrorCheckingHeader"), topMargin: 18),
            OptionsToggleRow(enableErrorCheckingBox, new Thickness(0, 0, 0, 4)),
            OptionsSectionHeader(OptionsText("Options_ErrorCheckingRules"), topMargin: 18),
            OptionsDescription(OptionsText("Options_EnableBackgroundErrorChecksFor"), bottomMargin: 8),
            errorRulesPanel);
        // Every row above carries its own WPF margin, so the generic category gap must not add to it.
        formulasPanel.Spacing = 0;
        // The WPF page's 12 px text lines and toggle rows each stand a pixel taller than the
        // Avalonia ones, so its rows ran 1 px further apart per row (14 px by the first error
        // rule). Measured against the WPF capture, each row gets the pixels it is short of WPF:
        // the page header, its subheading and the background-checks caption, which sits 3 px
        // lower under its heading in WPF, gain the most.
        // The four multi-threaded calculation rows (after the iteration row) take a 1 px lead like
        // the iterative checkbox row; they were added after the WPF capture was measured.
        // The Error Checking header and its "Enable background error checking" row (indexes 14-15)
        // follow the other section header/toggle row leads.
        double[] formulasWpfRowLead = [2, 2, 1, 0, 1, 1, 0, 1, 1, 1, 0, 1, 1, 0, 1, 1, 1, 3, 1];
        for (var index = 0; index < formulasPanel.Children.Count && index < formulasWpfRowLead.Length; index++)
        {
            var row = formulasPanel.Children[index];
            var margin = row.Margin;
            row.Margin = new Thickness(margin.Left, margin.Top + formulasWpfRowLead[index], margin.Right, margin.Bottom);
        }

        // Data defaults apply only to PivotTables created after this application preference is saved.
        var newPivotReportLayoutBox = new ComboBox
        {
            MinWidth = OptionsDialogPlanner.GeneralSmallFieldWidth,
            ItemsSource = PivotOptionsPlanner.ReportLayouts.Select(option => option.Label).ToArray(),
            SelectedIndex = PivotOptionsPlanner.FindReportLayoutIndex(current.NewPivotTableReportLayout),
        };
        ApplyOptionsComboBoxChrome(newPivotReportLayoutBox);
        AutomationProperties.SetAutomationId(newPivotReportLayoutBox, "OptionsNewPivotTableReportLayoutComboBox");
        var newPivotAutofitColumnsBox = new CheckBox
        {
            Content = OptionsText("PivotTableOptions_AutofitColumnWidthsOnUpdate"),
            IsChecked = current.NewPivotTableAutofitColumnsOnUpdate,
        };
        ApplyOptionsCheckBoxChrome(newPivotAutofitColumnsBox);
        AutomationProperties.SetAutomationId(newPivotAutofitColumnsBox, "OptionsNewPivotTableAutofitColumnsOnUpdateCheckBox");
        var dataPanel = OptionsCategoryPanel(
            OptionsSectionHeader(OptionsText("Options_DataOptionsForCreatingPivotTables"), topMargin: 0),
            OptionsLabeled(
                OptionsText("Options_DefaultReportLayoutForNewPivotTables"),
                newPivotReportLayoutBox,
                labelWidth: OptionsDialogPlanner.GeneralLabelWidth,
                fieldWidth: OptionsDialogPlanner.GeneralSmallFieldWidth,
                spacing: OptionsDialogPlanner.GeneralFieldSpacing,
                margin: new Thickness(0, 0, 0, 8)),
            OptionsToggleRow(newPivotAutofitColumnsBox, new Thickness(0, 0, 0, 6)));
        dataPanel.MinWidth = OptionsDialogPlanner.GeneralContentWidth;
        dataPanel.Spacing = 0;

        // ── Proofing ────────────────────────────────────────────────────────────
        var proofingWordsList = new ListBox
        {
            Width = OptionsDialogPlanner.ProofingContentWidth,
            Height = OptionsDialogPlanner.ProofingWordsListHeight,
            ItemsSource = customDictionaryEditor.Model.Words,
        };
        ApplyOptionsListBoxChrome(proofingWordsList);
        AutomationProperties.SetName(proofingWordsList, OptionsText("Options_CustomDictionaryWordsAutomationName"));
        AutomationProperties.SetAutomationId(proofingWordsList, "ProofingCustomDictionaryWordsList");
        AutomationProperties.SetHelpText(proofingWordsList, OptionsText("Options_CustomDictionaryWordsHelpText"));

        var proofingWordBox = new TextBox { Height = 24 };
        ApplyOptionsTextBoxChrome(proofingWordBox);
        AutomationProperties.SetName(proofingWordBox, OptionsText("Options_CustomDictionaryWordAutomationName"));
        AutomationProperties.SetAutomationId(proofingWordBox, "ProofingCustomDictionaryWordBox");
        AutomationProperties.SetHelpText(proofingWordBox, OptionsText("Options_CustomDictionaryWordHelpText"));

        var proofingAddButton = new Button { Content = OptionsText("Options_CustomDictionaryAddWordButton"), Width = OptionsDialogPlanner.ProofingAddWordButtonWidth, Height = OptionsDialogPlanner.ButtonHeight, IsEnabled = false };
        ApplyOptionsButtonChrome(proofingAddButton, OptionsDialogPlanner.ProofingAddWordButtonWidth);
        AutomationProperties.SetName(proofingAddButton, OptionsText("Options_CustomDictionaryAddWordButtonAutomationName"));
        AutomationProperties.SetAutomationId(proofingAddButton, "ProofingCustomDictionaryAddWordButton");
        AutomationProperties.SetHelpText(proofingAddButton, OptionsText("Options_CustomDictionaryAddWordHelpText"));

        var proofingRemoveButton = new Button { Content = OptionsText("Options_CustomDictionaryRemoveWordButton"), Width = OptionsDialogPlanner.ProofingRemoveWordButtonWidth, Height = OptionsDialogPlanner.ButtonHeight, IsEnabled = false };
        ApplyOptionsButtonChrome(proofingRemoveButton, OptionsDialogPlanner.ProofingRemoveWordButtonWidth);
        AutomationProperties.SetName(proofingRemoveButton, OptionsText("Options_CustomDictionaryRemoveWordButtonAutomationName"));
        AutomationProperties.SetAutomationId(proofingRemoveButton, "ProofingCustomDictionaryRemoveWordButton");
        AutomationProperties.SetHelpText(proofingRemoveButton, OptionsText("Options_CustomDictionaryRemoveWordHelpText"));

        var proofingClearButton = new Button { Content = OptionsText("Options_CustomDictionaryClearAllButton"), Width = OptionsDialogPlanner.ProofingClearWordsButtonWidth, Height = OptionsDialogPlanner.ButtonHeight, IsEnabled = customDictionaryEditor.Model.CanClear };
        ApplyOptionsButtonChrome(proofingClearButton, OptionsDialogPlanner.ProofingClearWordsButtonWidth);
        AutomationProperties.SetName(proofingClearButton, OptionsText("Options_CustomDictionaryClearAllButtonAutomationName"));
        AutomationProperties.SetAutomationId(proofingClearButton, "ProofingCustomDictionaryClearWordsButton");
        AutomationProperties.SetHelpText(proofingClearButton, OptionsText("Options_CustomDictionaryClearAllHelpText"));

        void RefreshProofingWords()
        {
            var model = customDictionaryEditor.Model;
            proofingWordsList.ItemsSource = model.Words;
            proofingWordsList.SelectedItem = model.SelectedWord;
            proofingRemoveButton.IsEnabled = model.CanRemove;
            proofingClearButton.IsEnabled = model.CanClear;
        }

        void UpdateProofingButtons()
        {
            var model = customDictionaryEditor.Model;
            proofingAddButton.IsEnabled = model.CanAdd;
            proofingRemoveButton.IsEnabled = model.CanRemove;
            proofingClearButton.IsEnabled = model.CanClear;
        }

        proofingWordBox.TextChanged += (_, _) =>
        {
            customDictionaryEditor.SetPendingWord(proofingWordBox.Text);
            UpdateProofingButtons();
        };
        proofingWordsList.SelectionChanged += (_, _) =>
        {
            customDictionaryEditor.SelectWord(proofingWordsList.SelectedItem as string);
            UpdateProofingButtons();
        };
        proofingWordBox.KeyDown += (_, args) =>
        {
            if (args.Key is not (Key.Enter or Key.Return) || !proofingAddButton.IsEnabled)
                return;

            proofingAddButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            args.Handled = true;
        };
        proofingAddButton.Click += (_, _) =>
        {
            customDictionaryEditor.SetPendingWord(proofingWordBox.Text);
            customDictionaryEditor.AddPendingWord();
            proofingWordBox.Clear();
            RefreshProofingWords();
        };
        proofingRemoveButton.Click += (_, _) =>
        {
            if (proofingWordsList.SelectedItem is not string selected)
                return;

            customDictionaryEditor.SelectWord(selected);
            customDictionaryEditor.RemoveSelectedWord();
            RefreshProofingWords();
        };
        proofingClearButton.Click += (_, _) =>
        {
            customDictionaryEditor.Clear();
            RefreshProofingWords();
            proofingWordBox.Focus();
        };

        var proofingAddRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"{OptionsDialogPlanner.ProofingAddWordLabelWidth},*,86"),
            Margin = new Thickness(0, 8, 0, 7),
        };
        var proofingAddLabel = new TextBlock
        {
            Text = OptionsText("Options_CustomDictionaryAddWord"),
            FontSize = 12,
            VerticalAlignment = AvaloniaVerticalAlignment.Center,
        };
        Grid.SetColumn(proofingAddLabel, 0);
        Grid.SetColumn(proofingWordBox, 1);
        Grid.SetColumn(proofingAddButton, 2);
        proofingAddButton.Margin = new Thickness(8, 0, 0, 0);
        proofingAddRow.Children.Add(proofingAddLabel);
        proofingAddRow.Children.Add(proofingWordBox);
        proofingAddRow.Children.Add(proofingAddButton);

        var proofingActionRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Margin = new Thickness(0, 0, 0, 15),
            Children = { proofingRemoveButton, proofingClearButton },
        };
        var proofingWordsSection = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = OptionsText("Options_CustomDictionaryWords"), FontSize = 12 },
                proofingWordsList,
            },
        };
        var autoCorrectButton = OptionsButton(OptionsText("Options_AutoCorrectOptions2"), OptionsDialogPlanner.ProofingAutoCorrectButtonWidth);
        var autoCorrectMessage = DeferredCommandMessageResolver.Resolve(
            DeferredCommandMessagePlanner.AutoCorrectOptions(),
            AvaloniaPlannerTextResources.Text);
        autoCorrectButton.Click += (_, _) => ShowOptionsWarning(autoCorrectMessage.Body);
        var ignoreNumbersBox = OptionsCheckBox(
            OptionsText("Options_IgnoreNumbers"),
            isChecked: current.ProofingIgnoreNumbers);
        AutomationProperties.SetAutomationId(ignoreNumbersBox, "OptionsIgnoreNumbersCheckBox");
        var flagRepeatedWordsBox = OptionsCheckBox(
            OptionsText("Options_FlagRepeatedWords"),
            isChecked: current.ProofingFlagRepeatedWords);
        AutomationProperties.SetAutomationId(flagRepeatedWordsBox, "OptionsFlagRepeatedWordsCheckBox");

        // Four 15 px WPF check boxes 6 px apart; the last one's 12 px bottom margin is folded into
        // the next section header's top margin below.
        var proofingChecks = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                OptionsToggleRow(
                    OptionsCheckBox(OptionsText("Options_CheckSpellingAsYouType"), isChecked: true, isEnabled: false),
                    new Thickness(0)),
                OptionsToggleRow(
                    OptionsCheckBox(OptionsText("Options_IgnoreWordsInUPPERCASE"), isChecked: current.ProofingIgnoreUppercase),
                    new Thickness(0)),
                OptionsToggleRow(
                    ignoreNumbersBox,
                    new Thickness(0)),
                OptionsToggleRow(
                    flagRepeatedWordsBox,
                    new Thickness(0)),
            },
        };
        var proofingPanel = OptionsCategoryPanel(
            OptionsSectionHeader(OptionsText("Options_AutoCorrectOptions"), topMargin: 0),
            proofingChecks,
            OptionsSectionHeader(OptionsText("Options_CustomDictionary"), topMargin: 30, bottomMargin: 12),
            OptionsHint(OptionsText("Options_CustomDictionaryDescription"), new Thickness(0, 0, 0, 8)),
            proofingWordsSection,
            proofingAddRow,
            proofingActionRow,
            autoCorrectButton);
        // The WPF page uses control margins rather than a uniform StackPanel gap. Keeping this
        // page at zero spacing preserves the measured list/add/remove/footer rhythm exactly.
        proofingPanel.Spacing = 0;

        // ── Advanced workbook display options ───────────────────────────────────
        var showFormulaBarBox = new CheckBox { Content = StripDisplayMnemonic(UiText.Get("Options_ShowFormulaBar")), IsChecked = current.ShowFormulaBar };
        ApplyOptionsCheckBoxChrome(showFormulaBarBox);
        AutomationProperties.SetAutomationId(showFormulaBarBox, "OptionsShowFormulaBarCheckBox");
        var formulaBarExpandedBox = OptionsCheckBox(
            OptionsText("Options_ExpandFormulaBar"),
            isChecked: current.FormulaBarExpanded,
            isEnabled: showFormulaBarBox.IsChecked == true);
        AutomationProperties.SetAutomationId(formulaBarExpandedBox, "OptionsFormulaBarExpandedCheckBox");
        showFormulaBarBox.IsCheckedChanged += (_, _) =>
            formulaBarExpandedBox.IsEnabled = showFormulaBarBox.IsChecked == true;
        var showGridlinesBox = new CheckBox { Content = StripDisplayMnemonic(UiText.Get("Options_ShowGridlines")), IsChecked = worksheetDisplayAtOpen.ShowGridlines };
        ApplyOptionsCheckBoxChrome(showGridlinesBox);
        AutomationProperties.SetAutomationId(showGridlinesBox, "OptionsShowGridlinesCheckBox");
        var showHeadingsBox = new CheckBox { Content = UiText.Get("Options_ShowHeadings"), IsChecked = worksheetDisplayAtOpen.ShowHeadings };
        ApplyOptionsCheckBoxChrome(showHeadingsBox);
        AutomationProperties.SetAutomationId(showHeadingsBox, "OptionsShowHeadingsCheckBox");

        // ── Save ────────────────────────────────────────────────────────────────
        var defaultFormatBox = new ComboBox
        {
            MinWidth = 220,
            ItemsSource = new[] { UiText.Get("Options_DefaultFormatXlsx"), UiText.Get("Options_DefaultFormatNative") },
            SelectedIndex = OptionsDialogPlanner.DefaultFormatToIndex(current.DefaultFormat),
        };
        ApplyOptionsComboBoxChrome(defaultFormatBox);
        AutomationProperties.SetAutomationId(defaultFormatBox, "OptionsDefaultFormatComboBox");

        // The WPF recent-files path box is read-only, 11 px and dark grey.
        var recentFilesPathBox = OptionsReadOnlyTextBox(
            System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "FreeX",
                "recent.json"),
            minWidth: 0);
        recentFilesPathBox.FontSize = 11;
        recentFilesPathBox.Foreground = Brush(102, 102, 102);
        // WPF lays the box out in the star column right of the 230px label, so it ends at the page
        // edge and scrolls a long path inside itself. The Avalonia box measured to the full path and
        // widened that column past the page, which clipped its right border; cap it at the column.
        recentFilesPathBox.MaxWidth = OptionsDialogPlanner.GeneralContentWidth - OptionsDialogPlanner.GeneralLabelWidth;

        var savePanel = OptionsCategoryPanel(
            OptionsSectionHeader(
                OptionsText("Options_SaveWorkbooks"),
                topMargin: 0,
                bottomMargin: OptionsDialogPlanner.GeneralSectionBottomMargin),
            OptionsLabeled(
                OptionsText("Options_SaveFilesInThisFormat"),
                defaultFormatBox,
                labelWidth: OptionsDialogPlanner.GeneralLabelWidth,
                fieldWidth: OptionsDialogPlanner.GeneralFontFieldWidth,
                spacing: OptionsDialogPlanner.GeneralFieldSpacing,
                margin: new Thickness(0, 0, 0, OptionsDialogPlanner.GeneralFieldBottomMargin)),
            OptionsSectionHeader(
                OptionsText("Options_FileLocations"),
                topMargin: OptionsDialogPlanner.GeneralSectionTopMargin,
                bottomMargin: OptionsDialogPlanner.GeneralSectionBottomMargin),
            OptionsLabeled(OptionsText("Options_RecentFilesLocation"), recentFilesPathBox,
                labelWidth: OptionsDialogPlanner.GeneralLabelWidth,
                stretchField: true,
                margin: new Thickness(0, 0, 0, OptionsDialogPlanner.GeneralFieldBottomMargin)));

        savePanel.Spacing = 0;

        var languageOptions = AppLanguageCatalog.GetAvailableLanguages().ToList();
        var normalizedLanguage = AppLanguageCatalog.NormalizeCultureName(current.AppLanguage);
        var languageBox = new ComboBox
        {
            ItemsSource = languageOptions.Select(option => option.DisplayName).ToList(),
            SelectedIndex = Math.Max(
                0,
                languageOptions.FindIndex(option =>
                    string.Equals(option.CultureName, normalizedLanguage, StringComparison.OrdinalIgnoreCase))),
            // WPF gives the combo a 240 px column after the 230 px label; that sum is wider than the
            // narrow content page, so here 240 is a ceiling and the combo shrinks to the space left
            // (its drop-down arrow used to run past the page edge).
            MaxWidth = OptionsDialogPlanner.LanguageFieldWidth,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
        };
        ApplyOptionsComboBoxChrome(languageBox);
        AutomationProperties.SetAutomationId(languageBox, "OptionsAppLanguageComboBox");
        AutomationProperties.SetName(languageBox, OptionsText("Options_AppLanguage"));
        AutomationProperties.SetHelpText(languageBox, OptionsText("Options_AppLanguageHelpText"));

        var languagePanel = OptionsCategoryPanel(
            OptionsSectionHeader(
                OptionsText("Options_ChooseDisplayLanguage"),
                topMargin: OptionsDialogPlanner.LanguageSectionTopMargin,
                bottomMargin: OptionsDialogPlanner.LanguageSectionBottomMargin),
            OptionsLabeled(
                OptionsText("Options_AppLanguage"),
                languageBox,
                labelWidth: OptionsDialogPlanner.GeneralLabelWidth,
                stretchField: true,
                spacing: OptionsDialogPlanner.GeneralFieldSpacing,
                margin: new Thickness(0, 0, 0, OptionsDialogPlanner.LanguageFieldBottomMargin)),
            OptionsHint(
                OptionsText("Options_AppLanguageRestartNotice"),
                new Thickness(0, OptionsDialogPlanner.LanguageDescriptionTopMargin, 0, 0)));
        languagePanel.Spacing = 0;

        var easePanel = OptionsCategoryPanel(
            OptionsSectionHeader(
                OptionsText("Options_EaseOfAccessOptions"),
                topMargin: OptionsDialogPlanner.EaseSectionHeaderTopMargin,
                bottomMargin: OptionsDialogPlanner.EaseSectionHeaderBottomMargin,
                ruleTopMargin: OptionsDialogPlanner.EaseSectionRuleTopMargin,
                ruleBottomMargin: OptionsDialogPlanner.EaseSectionRuleBottomMargin),
            WithMargin(
                OptionsCheckBox(OptionsText("Options_ProvideFeedbackWithSound"), isEnabled: false, height: OptionsDialogPlanner.EaseCheckBoxHeight, preserveDisabledContrast: true),
                new Thickness(0, 0, 0, OptionsDialogPlanner.EaseCheckBoxBottomMargin)),
            WithMargin(
                OptionsCheckBox(OptionsText("Options_OptimizeDisplayForAccessibility"), isEnabled: false, height: OptionsDialogPlanner.EaseCheckBoxHeight, preserveDisabledContrast: true),
                new Thickness(0, 0, 0, OptionsDialogPlanner.EaseCheckBoxBottomMargin)));
        // WPF's Ease page uses explicit checkbox margins, not the generic category gap.
        easePanel.Spacing = 0;

        // ── Advanced (editing options) ────────────────────────────────────────────
        // The "After pressing Enter, move selection" toggle + its direction picker edit the persisted
        // AppOptions.MoveSelectionAfterEnter / AfterEnterDirection, which the shell forwards into
        // ExcelEditKeyPlanner.GetIntent so Enter moves in the chosen direction (or not at all). Mirrors
        // the WPF host's OptionsDialog (OptMoveAfterEnter / OptAfterEnterDirection).
        var moveAfterEnterBox = OptionsCheckBox(
            OptionsText("Options_AfterPressingEnterMoveSelection"),
            isChecked: current.MoveSelectionAfterEnter);
        AutomationProperties.SetAutomationId(moveAfterEnterBox, "OptionsMoveSelectionAfterEnterCheckBox");

        var afterEnterDirectionBox = OptionsComboBox(
            new[]
            {
                OptionsText("Options_AfterEnterDirectionDown"),
                OptionsText("Options_AfterEnterDirectionRight"),
                OptionsText("Options_AfterEnterDirectionUp"),
                OptionsText("Options_AfterEnterDirectionLeft"),
            },
            selectedIndex: OptionsDialogPlanner.AfterEnterDirectionToIndex(current.AfterEnterDirection),
            isEnabled: current.MoveSelectionAfterEnter,
            minWidth: 140);
        AutomationProperties.SetAutomationId(afterEnterDirectionBox, "OptionsAfterEnterDirectionComboBox");

        // Match the WPF host's UpdateAfterEnterDirectionState: the direction only applies when the
        // move-after-Enter toggle is on, so gray the picker out whenever the checkbox is cleared.
        moveAfterEnterBox.IsCheckedChanged += (_, _) =>
            afterEnterDirectionBox.IsEnabled = moveAfterEnterBox.IsChecked == true;

        var advancedFillHandleBox = OptionsCheckBox(
            OptionsText("Options_EnableFillHandleAndCellDragAndDrop"),
            isChecked: current.EnableFillHandleAndCellDragAndDrop);
        AutomationProperties.SetAutomationId(advancedFillHandleBox, "OptionsEnableFillHandleAndCellDragAndDropCheckBox");
        var advancedAutoCompleteBox = OptionsCheckBox(
            OptionsText("Options_EnableAutoCompleteForCellValues"),
            isChecked: current.EnableAutoCompleteForCellValues);
        var advancedAutomaticFlashFillBox = OptionsCheckBox(
            OptionsText("Options_AutomaticallyFlashFill"),
            isChecked: current.AutomaticallyFlashFill);
        AutomationProperties.SetAutomationId(advancedAutomaticFlashFillBox, "OptionsAutomaticallyFlashFillCheckBox");
        var editCustomListsButton = OptionsButton(OptionsText("Options_EditCustomListsButton"), width: 150);
        AutomationProperties.SetAutomationId(editCustomListsButton, "OptionsEditCustomListsButton");
        editCustomListsButton.Click += (_, _) => RunGuarded(() => ShowCustomListsEditorAsync(dialog, optionsDialogSession));
        var objectsDisplayBox = OptionsComboBox(
            new[]
            {
                OptionsText("Options_ObjectsDisplayAll"),
                OptionsText("Options_ObjectsDisplayPlaceholders"),
                OptionsText("Options_ObjectsDisplayNothing"),
            },
            selectedIndex: OptionsDialogPlanner.ObjectDisplayToIndex(current.ObjectsDisplay),
            isEnabled: true,
            minWidth: OptionsDialogPlanner.AdvancedObjectsControlWidth);
        AutomationProperties.SetAutomationId(objectsDisplayBox, "OptionsObjectsDisplayComboBox");

        var advancedDirectionRow = OptionsLabeled(
            OptionsText("Options_Direction"),
            afterEnterDirectionBox,
            labelWidth: OptionsDialogPlanner.AdvancedDirectionLabelWidth,
            fieldWidth: OptionsDialogPlanner.AdvancedDirectionControlWidth,
            spacing: 0,
            margin: new Thickness(
                OptionsDialogPlanner.AdvancedDirectionLeftMargin,
                0,
                0,
                OptionsDialogPlanner.AdvancedDirectionBottomMargin));
        var advancedObjectsRow = OptionsLabeled(
            OptionsText("Options_ForObjectsShow"),
            objectsDisplayBox,
            labelWidth: OptionsDialogPlanner.AdvancedObjectsLabelWidth,
            fieldWidth: OptionsDialogPlanner.AdvancedObjectsControlWidth,
            spacing: 0,
            margin: new Thickness(0, 0, 0, OptionsDialogPlanner.AdvancedObjectsBottomMargin));

        var advancedPanel = OptionsCategoryPanel(
            OptionsSectionHeader(OptionsText("Options_EditingOptions"), topMargin: 0),
            OptionsToggleRow(moveAfterEnterBox, new Thickness(0, 0, 0, OptionsDialogPlanner.AdvancedMoveAfterEnterBottomMargin)),
            advancedDirectionRow,
            OptionsToggleRow(advancedFillHandleBox, new Thickness(0, 0, 0, OptionsDialogPlanner.AdvancedDisabledFillHandleBottomMargin)),
            OptionsToggleRow(advancedAutoCompleteBox, new Thickness(0, 0, 0, OptionsDialogPlanner.AdvancedAutoCompleteBottomMargin)),
            OptionsToggleRow(advancedAutomaticFlashFillBox, new Thickness(0, 0, 0, OptionsDialogPlanner.AdvancedAutoCompleteBottomMargin)),
            OptionsToggleRow(editCustomListsButton, new Thickness(0, 0, 0, 6)),
            OptionsSectionHeader(OptionsText("Options_DisplayOptionsForThisWorkbook"), topMargin: OptionsDialogPlanner.AdvancedDisplaySectionTopMargin),
            OptionsToggleRow(showFormulaBarBox, new Thickness(0, 0, 0, 6)),
            OptionsToggleRow(formulaBarExpandedBox, new Thickness(18, 0, 0, 4)),
            OptionsToggleRow(showGridlinesBox, new Thickness(0, 0, 0, OptionsDialogPlanner.AdvancedGridlinesBottomMargin)),
            OptionsToggleRow(showHeadingsBox, new Thickness(0, 0, 0, OptionsDialogPlanner.AdvancedHeadingsBottomMargin)),
            advancedObjectsRow);
        advancedPanel.Spacing = 0;

        var customizeRibbonImportExportButton = OptionsButton(OptionsText("Options_ImportExport"), width: 130);
        AutomationProperties.SetAutomationId(customizeRibbonImportExportButton, "RibbonImportExportButton");
        customizeRibbonImportExportButton.Click += (_, _) => RunGuarded(() =>
            AvaloniaUserMessageDialog.ShowWarningAsync(
                dialog,
                UiText.Get("DeferredCommand_RibbonCustomization_Body"),
                UiText.Get("DeferredCommand_RibbonCustomization_Title")));

        // WPF draws this line in the default text ink, 8 px above the button.
        var customizeRibbonDescription = OptionsDescription(
            OptionsText("Options_ChooseCommandsFromPopularCommands"),
            bottomMargin: 8);
        customizeRibbonDescription.Foreground = Brushes.Black;
        var customizeRibbonPanel = OptionsCategoryPanel(
            OptionsSectionHeader(OptionsText("Options_CustomizeTheRibbon"), topMargin: 0),
            customizeRibbonDescription,
            customizeRibbonImportExportButton);
        customizeRibbonPanel.Spacing = 0;

        var quickAccessBelowRibbonBox = new CheckBox
        {
            Content = OptionsText("Options_ShowQuickAccessToolbarBelowTheRibbon"),
            IsChecked = current.QuickAccessToolbarBelowRibbon,
        };
        ApplyOptionsCheckBoxChrome(quickAccessBelowRibbonBox);
        AutomationProperties.SetAutomationId(quickAccessBelowRibbonBox, "QuickAccessToolbarBelowRibbonCheckBox");
        AutomationProperties.SetHelpText(quickAccessBelowRibbonBox, OptionsText("Options_QuickAccessBelowRibbonHelpText"));

        var quickAccessVisibleBox = new CheckBox
        {
            Content = OptionsText("Options_ShowQuickAccessToolbar"),
            IsChecked = current.ShowQuickAccessToolbar,
        };
        ApplyOptionsCheckBoxChrome(quickAccessVisibleBox);
        AutomationProperties.SetAutomationId(quickAccessVisibleBox, "QuickAccessToolbarVisibleCheckBox");
        AutomationProperties.SetHelpText(quickAccessVisibleBox, OptionsText("Options_ShowQuickAccessToolbarHelpText"));

        var quickAccessCommandLabelsBox = new CheckBox
        {
            Content = OptionsText("Options_ShowQuickAccessToolbarCommandLabels"),
            IsChecked = current.ShowQuickAccessToolbarCommandLabels,
            IsEnabled = quickAccessBelowRibbonBox.IsChecked == true,
        };
        ApplyOptionsCheckBoxChrome(quickAccessCommandLabelsBox);
        AutomationProperties.SetAutomationId(quickAccessCommandLabelsBox, "QuickAccessToolbarCommandLabelsCheckBox");
        AutomationProperties.SetHelpText(quickAccessCommandLabelsBox, OptionsText("Options_ShowQuickAccessToolbarCommandLabelsHelpText"));
        quickAccessBelowRibbonBox.IsCheckedChanged += (_, _) =>
            quickAccessCommandLabelsBox.IsEnabled = quickAccessBelowRibbonBox.IsChecked == true;

        var quickAccessSearchBox = new TextBox { Height = 24 };
        ApplyOptionsTextBoxChrome(quickAccessSearchBox);
        AutomationProperties.SetName(quickAccessSearchBox, OptionsText("AutoFilter_Search3"));
        AutomationProperties.SetAutomationId(quickAccessSearchBox, "QuickAccessToolbarCommandSearchBox");
        AutomationProperties.SetHelpText(quickAccessSearchBox, OptionsText("Options_QuickAccessSearchHelpText"));

        var quickAccessAvailableList = new ListBox { Height = 180 };
        ApplyOptionsListBoxChrome(quickAccessAvailableList);
        AutomationProperties.SetName(quickAccessAvailableList, OptionsText("Options_AvailableCommandsAutomationName"));
        AutomationProperties.SetAutomationId(quickAccessAvailableList, "QuickAccessToolbarAvailableCommandsList");
        AutomationProperties.SetHelpText(quickAccessAvailableList, OptionsText("Options_QuickAccessAvailableCommandsHelpText"));

        var quickAccessSelectedList = new ListBox { Height = 180 };
        ApplyOptionsListBoxChrome(quickAccessSelectedList);
        AutomationProperties.SetName(quickAccessSelectedList, OptionsText("Options_QuickAccessToolbarCommandsAutomationName"));
        AutomationProperties.SetAutomationId(quickAccessSelectedList, "QuickAccessToolbarSelectedCommandsList");
        AutomationProperties.SetHelpText(quickAccessSelectedList, OptionsText("Options_QuickAccessSelectedCommandsHelpText"));

        Button MakeQuickAccessButton(string text, string automationId, double width = 92)
        {
            // WPF pins these at 92 px; here the width is a floor (MinWidth via the chrome) so a
            // wider glyph run ("Move Down", "<< Remove", "Reset...") grows the button, never clips.
            var button = new Button { Content = text, Height = 26 };
            ApplyOptionsButtonChrome(button, width);
            AutomationProperties.SetAutomationId(button, automationId);
            var helpKey = automationId switch
            {
                "QuickAccessToolbarAddCommandButton" => "Options_QuickAccessAddCommandHelpText",
                "QuickAccessToolbarRemoveCommandButton" => "Options_QuickAccessRemoveCommandHelpText",
                "QuickAccessToolbarMoveUpButton" => "Options_QuickAccessMoveUpHelpText",
                "QuickAccessToolbarMoveDownButton" => "Options_QuickAccessMoveDownHelpText",
                "QuickAccessToolbarResetButton" => "Options_QuickAccessResetHelpText",
                FreeXAutomationIdCatalog.QuickAccessToolbarImportExportButton => "Options_QuickAccessImportExportHelpText",
                _ => null,
            };
            if (helpKey is not null)
                AutomationProperties.SetHelpText(button, OptionsText(helpKey));
            return button;
        }

        var quickAccessAddButton = MakeQuickAccessButton(OptionsText("Options_Add"), "QuickAccessToolbarAddCommandButton");
        var quickAccessRemoveButton = MakeQuickAccessButton(OptionsText("Options_Remove"), "QuickAccessToolbarRemoveCommandButton");
        var quickAccessMoveUpButton = MakeQuickAccessButton(OptionsText("Options_MoveUp"), "QuickAccessToolbarMoveUpButton");
        var quickAccessMoveDownButton = MakeQuickAccessButton(OptionsText("Options_MoveDown"), "QuickAccessToolbarMoveDownButton");
        var quickAccessResetButton = MakeQuickAccessButton(OptionsText("Options_Reset"), "QuickAccessToolbarResetButton");
        var quickAccessImportExportButton = MakeQuickAccessButton(
            OptionsText("Options_ImportExport"),
            FreeXAutomationIdCatalog.QuickAccessToolbarImportExportButton,
            130);
        quickAccessImportExportButton.HorizontalAlignment = AvaloniaHorizontalAlignment.Left;

        void UpdateQuickAccessButtons()
        {
            quickAccessAddButton.IsEnabled = quickAccessAvailableList.SelectedItem is OptionsQuickAccessCommandChoice;
            quickAccessRemoveButton.IsEnabled = quickAccessSelectedList.SelectedItem is OptionsQuickAccessCommandChoice && quickAccessSession.CommandIds.Count > 1;
            quickAccessMoveUpButton.IsEnabled = quickAccessSelectedList.SelectedIndex > 0;
            quickAccessMoveDownButton.IsEnabled = quickAccessSelectedList.SelectedIndex >= 0 && quickAccessSelectedList.SelectedIndex < quickAccessSession.CommandIds.Count - 1;
        }

        void RefreshQuickAccessLists(string? selectedAvailableId = null, string? selectedCommandId = null)
        {
            var filter = quickAccessSearchBox.Text?.Trim() ?? string.Empty;
            var available = quickAccessSession.FilterAvailable(
                    filter,
                    command => [UiText.Get(command.TitleResourceKey), UiText.Get(command.DescriptionResourceKey)])
                .Select(command => new OptionsQuickAccessCommandChoice(command.Id, UiText.Get(command.TitleResourceKey)))
                .ToList();
            var selected = quickAccessSession.CommandIds
                .Select(id => QuickAccessToolbarCatalog.TryGet(id, out var command) ? command : null)
                .Where(command => command is not null)
                .Select(command => new OptionsQuickAccessCommandChoice(command!.Id, UiText.Get(command.TitleResourceKey)))
                .ToList();
            quickAccessAvailableList.ItemsSource = available;
            quickAccessSelectedList.ItemsSource = selected;
            if (!string.IsNullOrWhiteSpace(selectedAvailableId))
                quickAccessAvailableList.SelectedItem = available.FirstOrDefault(item => string.Equals(item.Id, selectedAvailableId, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(selectedCommandId))
                quickAccessSelectedList.SelectedItem = selected.FirstOrDefault(item => string.Equals(item.Id, selectedCommandId, StringComparison.OrdinalIgnoreCase));
            UpdateQuickAccessButtons();
        }

        void AddQuickAccessCommand()
        {
            if (quickAccessAvailableList.SelectedItem is not OptionsQuickAccessCommandChoice choice)
                return;
            quickAccessSession.Apply(choice.Id, QuickAccessToolbarCustomizationAction.Add);
            RefreshQuickAccessLists(selectedCommandId: choice.Id);
        }

        void RemoveQuickAccessCommand()
        {
            if (quickAccessSelectedList.SelectedItem is not OptionsQuickAccessCommandChoice choice || quickAccessSession.CommandIds.Count <= 1)
                return;
            var index = quickAccessSession.IndexOf(choice.Id);
            if (index < 0)
                return;
            quickAccessSession.Apply(choice.Id, QuickAccessToolbarCustomizationAction.Remove);
            var nextIndex = Math.Clamp(index, 0, quickAccessSession.CommandIds.Count - 1);
            RefreshQuickAccessLists(selectedCommandId: quickAccessSession.CommandIds[nextIndex]);
        }

        void MoveQuickAccessCommand(int delta)
        {
            if (quickAccessSelectedList.SelectedItem is not OptionsQuickAccessCommandChoice choice)
                return;
            var index = quickAccessSession.IndexOf(choice.Id);
            if (index < 0)
                return;
            quickAccessSession.Move(choice.Id, delta);
            RefreshQuickAccessLists(selectedCommandId: choice.Id);
        }

        quickAccessSearchBox.TextChanged += (_, _) =>
        {
            var selectedAvailableId = (quickAccessAvailableList.SelectedItem as OptionsQuickAccessCommandChoice)?.Id;
            var selectedCommandId = (quickAccessSelectedList.SelectedItem as OptionsQuickAccessCommandChoice)?.Id;
            RefreshQuickAccessLists(selectedAvailableId, selectedCommandId);
        };
        quickAccessAvailableList.SelectionChanged += (_, _) => UpdateQuickAccessButtons();
        quickAccessSelectedList.SelectionChanged += (_, _) => UpdateQuickAccessButtons();
        quickAccessAvailableList.DoubleTapped += (_, _) => AddQuickAccessCommand();
        quickAccessSelectedList.DoubleTapped += (_, _) => RemoveQuickAccessCommand();
        quickAccessAvailableList.KeyDown += (_, args) =>
        {
            if (args.Key is Key.Enter or Key.Return)
            {
                AddQuickAccessCommand();
                args.Handled = true;
            }
        };
        quickAccessSelectedList.KeyDown += (_, args) =>
        {
            if (HasReorderModifier(args.KeyModifiers, OperatingSystem.IsMacOS()) && args.Key == Key.Up)
            {
                MoveQuickAccessCommand(-1);
                args.Handled = true;
            }
            else if (HasReorderModifier(args.KeyModifiers, OperatingSystem.IsMacOS()) && args.Key == Key.Down)
            {
                MoveQuickAccessCommand(1);
                args.Handled = true;
            }
            else if (args.Key is Key.Delete or Key.Back)
            {
                RemoveQuickAccessCommand();
                args.Handled = true;
            }
        };
        quickAccessAddButton.Click += (_, _) => AddQuickAccessCommand();
        quickAccessRemoveButton.Click += (_, _) => RemoveQuickAccessCommand();
        quickAccessMoveUpButton.Click += (_, _) => MoveQuickAccessCommand(-1);
        quickAccessMoveDownButton.Click += (_, _) => MoveQuickAccessCommand(1);
        quickAccessResetButton.Click += (_, _) =>
        {
            quickAccessSession.Reset();
            RefreshQuickAccessLists(selectedCommandId: quickAccessSession.CommandIds[0]);
        };

        async Task ImportQuickAccessCustomizationAsync()
        {
            try
            {
                var picker = await AvaloniaFilePickerService.PickSingleOpenFileWithLocalPathAsync(
                    StorageProvider,
                    AvaloniaFilePickerOpenRequest.FromFileTypes(
                        OptionsText("Options_QuickAccessToolbar"),
                        [new FilePickerFileType(OptionsText("Options_QuickAccessToolbarFileType"))
                        {
                            Patterns = QuickAccessToolbarCustomizationFile.FilePickerPatterns,
                        }]));
                if (picker is null)
                    return;
                using (picker)
                {
                    if (string.IsNullOrWhiteSpace(picker.LocalPath))
                    {
                        ShowOptionsWarning(OptionsText("Options_QuickAccessImportRequiresLocalPath"));
                        return;
                    }
                    var result = await AvaloniaQuickAccessCustomizationFiles.ImportAsync(
                        _workbookFileAccessService, StorageProvider, picker.StorageFile, picker.LocalPath, quickAccessSession);
                    if (!result.Success || result.Customization is null)
                    {
                        ShowOptionsWarning(result.ErrorMessage ?? OptionsText("Options_QuickAccessImportFailed"));
                        return;
                    }
                    quickAccessBelowRibbonBox.IsChecked = quickAccessSession.QuickAccessToolbarBelowRibbon;
                    quickAccessVisibleBox.IsChecked = quickAccessSession.ShowQuickAccessToolbar;
                    quickAccessCommandLabelsBox.IsChecked = quickAccessSession.ShowCommandLabels;
                    quickAccessCommandLabelsBox.IsEnabled = quickAccessBelowRibbonBox.IsChecked == true;
                    RefreshQuickAccessLists(selectedCommandId: quickAccessSession.CommandIds[0]);
                }
            }
            catch (Exception ex)
            {
                ShowOptionsWarning(ex.Message);
            }
        }

        async Task ExportQuickAccessCustomizationAsync()
        {
            try
            {
                var picker = await AvaloniaFilePickerService.PickSaveFileWithLocalPathAsync(
                    StorageProvider,
                    AvaloniaFilePickerSaveRequest.FromFileTypes(
                        OptionsText("Options_QuickAccessToolbar"),
                        [new FilePickerFileType(OptionsText("Options_QuickAccessToolbarFileType"))
                        {
                            Patterns = QuickAccessToolbarCustomizationFile.FilePickerPatterns,
                        }],
                        QuickAccessToolbarCustomizationFile.DefaultFileName,
                        "freex-qat.json",
                        showOverwritePrompt: true,
                        suggestFirstFileType: true));
                if (picker is null)
                    return;
                using (picker)
                {
                    quickAccessSession.SetPlacement(quickAccessBelowRibbonBox.IsChecked == true);
                    quickAccessSession.SetVisible(quickAccessVisibleBox.IsChecked == true);
                    quickAccessSession.SetCommandLabels(quickAccessCommandLabelsBox.IsChecked == true);
                    if (string.IsNullOrWhiteSpace(picker.LocalPath))
                    {
                        ShowOptionsWarning(OptionsText("Options_QuickAccessExportRequiresLocalPath"));
                        return;
                    }
                    await AvaloniaQuickAccessCustomizationFiles.ExportAsync(
                        _workbookFileAccessService, StorageProvider, picker.StorageFile, picker.LocalPath, quickAccessSession);
                }
            }
            catch (Exception ex)
            {
                ShowOptionsWarning(ex.Message);
            }
        }

        var importItem = new MenuItem { Header = QuickAccessToolbarCustomizationFile.ImportMenuHeader.TrimStart('_') };
        AutomationProperties.SetAutomationId(importItem, FreeXAutomationIdCatalog.QuickAccessToolbarImportCustomizationMenuItem);
        importItem.Click += (_, _) => RunGuarded(ImportQuickAccessCustomizationAsync);
        var exportItem = new MenuItem { Header = QuickAccessToolbarCustomizationFile.ExportMenuHeader.TrimStart('_') };
        AutomationProperties.SetAutomationId(exportItem, FreeXAutomationIdCatalog.QuickAccessToolbarExportCustomizationMenuItem);
        exportItem.Click += (_, _) => RunGuarded(ExportQuickAccessCustomizationAsync);
        var quickAccessImportExportMenu = new ContextMenu { Items = { importItem, exportItem } };
        AvaloniaContextMenuChrome.Apply(quickAccessImportExportMenu);
        quickAccessImportExportButton.Click += (_, _) => quickAccessImportExportMenu.Open(quickAccessImportExportButton);

        var quickAccessGrid = new Grid
        {
            // WPF OptionsDialog.xaml: *,Auto,*,Auto with the button stacks carrying the 10px gaps,
            // which resolves to the 128 / 112 / 127 / 102 split of the page. Left to stretch, the
            // star columns took the widths of their content (the right list grew to 154 px and
            // pushed Move Up / Move Down / Reset past the page edge), so the grid is pinned to the
            // page viewport width, which keeps both star columns equal as in WPF.
            Width = OptionsDialogPlanner.GeneralContentWidth,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Left,
            ColumnDefinitions = new ColumnDefinitions("*,Auto,*,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto,180"),
        };
        var availableLabel = new TextBlock { Text = OptionsText("Options_AvailableCommands"), FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
        Grid.SetColumn(availableLabel, 0);
        Grid.SetRow(availableLabel, 0);
        var searchRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 0, 0, 8) };
        var searchLabel = new TextBlock { Text = OptionsText("AutoFilter_Search2"), FontSize = 12, VerticalAlignment = AvaloniaVerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        Grid.SetColumn(searchLabel, 0);
        Grid.SetColumn(quickAccessSearchBox, 1);
        searchRow.Children.Add(searchLabel);
        searchRow.Children.Add(quickAccessSearchBox);
        Grid.SetColumn(searchRow, 0);
        Grid.SetRow(searchRow, 1);
        Grid.SetColumn(quickAccessAvailableList, 0);
        Grid.SetRow(quickAccessAvailableList, 2);
        var addRemovePanel = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(10, 0),
            VerticalAlignment = AvaloniaVerticalAlignment.Top,
            Children = { quickAccessAddButton, quickAccessRemoveButton },
        };
        Grid.SetColumn(addRemovePanel, 1);
        Grid.SetRow(addRemovePanel, 2);
        var selectedLabel = new TextBlock { Text = OptionsText("Options_QuickAccessToolbarCommands"), FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
        Grid.SetColumn(selectedLabel, 2);
        Grid.SetRow(selectedLabel, 0);
        Grid.SetColumn(quickAccessSelectedList, 2);
        Grid.SetRow(quickAccessSelectedList, 2);
        var reorderPanel = new StackPanel
        {
            Spacing = 6,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = AvaloniaVerticalAlignment.Top,
            Children = { quickAccessMoveUpButton, quickAccessMoveDownButton, quickAccessResetButton },
        };
        Grid.SetColumn(reorderPanel, 3);
        Grid.SetRow(reorderPanel, 2);
        quickAccessGrid.Children.Add(availableLabel);
        quickAccessGrid.Children.Add(searchRow);
        quickAccessGrid.Children.Add(quickAccessAvailableList);
        quickAccessGrid.Children.Add(addRemovePanel);
        quickAccessGrid.Children.Add(selectedLabel);
        quickAccessGrid.Children.Add(quickAccessSelectedList);
        quickAccessGrid.Children.Add(reorderPanel);
        RefreshQuickAccessLists();

        var quickAccessPanel = OptionsCategoryPanel(
            OptionsSectionHeader(OptionsText("Options_CustomizeTheQuickAccessToolbar"), topMargin: 0),
            OptionsToggleRow(quickAccessVisibleBox, new Thickness(0, 0, 0, 10)),
            OptionsToggleRow(quickAccessBelowRibbonBox, new Thickness(0, 0, 0, 10)),
            OptionsToggleRow(quickAccessCommandLabelsBox, new Thickness(0, 0, 0, 10)),
            quickAccessGrid,
            WithMargin(quickAccessImportExportButton, new Thickness(0, 12, 0, 0)));
        // WPF spaces this page with control margins only: 10 px under the check box and 12 px
        // above the import and export button.
        quickAccessPanel.Spacing = 0;

        var addInsGoButton = OptionsButton(
            OptionsText("Options_Go"),
            width: OptionsDialogPlanner.AddInsGoButtonWidth);
        AutomationProperties.SetAutomationId(addInsGoButton, "AddInsGoButton");
        addInsGoButton.Click += (_, _) => RunGuarded(() =>
            AvaloniaUserMessageDialog.ShowWarningAsync(
                dialog,
                UiText.Get("DeferredCommand_OfficeAddIns_Body"),
                UiText.Get("DeferredCommand_OfficeAddIns_Title")));

        var addInsDescription = OptionsDescription(
            OptionsText("Options_ActiveApplicationAddIns"),
            bottomMargin: OptionsDialogPlanner.AddInsDescriptionBottomMargin);
        addInsDescription.Foreground = Brushes.Black;
        var addInsPanel = OptionsCategoryPanel(
            OptionsSectionHeader(
                OptionsText("Options_ViewAndManageAddIns"),
                topMargin: OptionsDialogPlanner.AddInsSectionHeaderTopMargin,
                bottomMargin: OptionsDialogPlanner.AddInsSectionHeaderBottomMargin,
                ruleTopMargin: OptionsDialogPlanner.AddInsSectionRuleTopMargin,
                ruleBottomMargin: OptionsDialogPlanner.AddInsSectionRuleBottomMargin),
            addInsDescription,
            addInsGoButton);
        addInsPanel.Spacing = 0;

        var crashAnalyticsBox = new CheckBox
        {
            Content = OptionsText("Options_SendOptInCrashReports"),
            IsChecked = current.CrashAnalyticsEnabled,
        };
        ApplyOptionsCheckBoxChrome(crashAnalyticsBox);
        AutomationProperties.SetAutomationId(crashAnalyticsBox, "OptionsCrashAnalyticsCheckBox");
        AutomationProperties.SetHelpText(
            crashAnalyticsBox,
            OptionsText("Options_CrashReportsIncludeAppVersionRuntimeOperatingSystemSessi"));

        var trustCenterSettingsButton = OptionsButton(OptionsText("Options_TrustCenterSettings"), width: 170);
        trustCenterSettingsButton.Click += (_, _) => RunGuarded(() =>
            AvaloniaUserMessageDialog.ShowWarningAsync(
                dialog,
                UiText.Get("DeferredCommand_TrustCenter_Body"),
                UiText.Get("DeferredCommand_TrustCenter_Title")));

        var trustCenterPanel = OptionsCategoryPanel(
            OptionsSectionHeader(OptionsText("Options_TrustCenter2"), topMargin: 0),
            OptionsDescription(OptionsText("Options_SecurityAndPrivacySettingsForFreeX"), bottomMargin: 12),
            OptionsToggleRow(crashAnalyticsBox, new Thickness(0, 0, 0, 6)),
            OptionsHint(
                OptionsText("Options_CrashReportsAreSentOnlyWhenThisOptionIsEnabledAndTheTest"),
                new Thickness(18, 0, 0, 12)),
            // The WPF diagnostics caption is a plain 12 px semibold line with no rule under it.
            new TextBlock
            {
                Text = OptionsText("Options_LocalTesterDiagnostics"),
                FontWeight = FontWeight.SemiBold,
                FontSize = 12,
                Margin = new Thickness(0, 8, 0, 5),
            },
            // WPF shows this prose in a plain TextBlock, so an underscore in it (the environment
            // variable name) is literal text, not an access-key marker: do not strip it.
            OptionsHint(
                UiText.Get("Options_FreeXWritesLocalUsageEventsAndCrashFilesToLOCALAPPDATAFr"),
                new Thickness(0, 0, 0, 12)),
            trustCenterSettingsButton);
        trustCenterPanel.Width = OptionsDialogPlanner.GeneralContentWidth;
        trustCenterPanel.Spacing = 0;

        // ── Category list + content host ──────────────────────────────────────────
        var panels = new[]
        {
            generalPanel,
            formulasPanel,
            dataPanel,
            proofingPanel,
            savePanel,
            languagePanel,
            easePanel,
            advancedPanel,
            customizeRibbonPanel,
            quickAccessPanel,
            addInsPanel,
            trustCenterPanel,
        };
        var contentHost = new ContentControl { Content = generalPanel };
        AutomationProperties.SetAutomationId(contentHost, "OptionsContentHost");

        var categoryNames = new[]
        {
            UiText.Get("Options_CategoryGeneral"),
            UiText.Get("Options_CategoryFormulas"),
            OptionsText("Options_CategoryData"),
            UiText.Get("Options_CategoryProofing"),
            UiText.Get("Options_CategorySave"),
            OptionsText("Options_CategoryLanguage"),
            OptionsText("Options_CategoryEaseOfAccess"),
            OptionsText("Options_CategoryAdvanced"),
            OptionsText("Options_CategoryCustomizeRibbon"),
            OptionsText("Options_CategoryQuickAccessToolbar"),
            OptionsText("Options_CategoryAddIns"),
            OptionsText("Options_CategoryTrustCenter"),
        };
        var categoryRows = new Border[categoryNames.Length];
        var selectedCategoryIndex = 0;
        var categoryList = new StackPanel
        {
            Background = Brush(245, 245, 245),
            Margin = new Thickness(0, OptionsDialogPlanner.CategoryTopMargin, 0, 0),
            HorizontalAlignment = AvaloniaHorizontalAlignment.Stretch,
        };
        AutomationProperties.SetAutomationId(categoryList, "OptionsCategoryList");
        AutomationProperties.SetName(categoryList, UiText.Get("Options_OptionsCategories"));
        AutomationProperties.SetHelpText(categoryList, UiText.Get("Options_SelectAFreeXOptionsCategory"));

        for (var i = 0; i < categoryNames.Length; i++)
        {
            var index = i;
            // Avalonia rounds each row independently. Match WPF's 37.36 px logical row at
            // 96 DPI by carrying the first five rows at 38 px and the remaining rows at 37 px.
            var categoryItemHeight = index < 5
                ? Math.Ceiling(OptionsDialogPlanner.CategoryItemHeight)
                : Math.Floor(OptionsDialogPlanner.CategoryItemHeight);
            var row = new Border
            {
                Padding = new Thickness(
                    OptionsDialogPlanner.CategoryItemHorizontalPadding,
                    OptionsDialogPlanner.CategoryItemVerticalPadding),
                BorderThickness = new Thickness(1),
                BorderBrush = Brushes.Transparent,
                Background = Brushes.Transparent,
                Margin = new Thickness(1, 0, 1, 0),
                Height = categoryItemHeight,
                MinHeight = categoryItemHeight,
                MaxHeight = categoryItemHeight,
                Child = new TextBlock
                {
                    Text = categoryNames[i],
                    FontSize = 13,
                    Foreground = Brushes.Black,
                    FontFamily = OptionsDialogChromeStyle.FontFamily,
                    VerticalAlignment = AvaloniaVerticalAlignment.Center,
                },
                Focusable = true,
                IsTabStop = i == 0,
            };
            row.PointerPressed += (_, args) =>
            {
                row.Focus();
                SelectCategory(index);
                args.Handled = true;
            };
            row.KeyDown += (_, args) =>
            {
                var nextIndex = args.Key switch
                {
                    Key.Up or Key.Left => index - 1,
                    Key.Down or Key.Right => index + 1,
                    Key.Home => 0,
                    Key.End => categoryRows.Length - 1,
                    Key.Enter or Key.Space => index,
                    _ => -1,
                };
                if (nextIndex < 0 || nextIndex >= categoryNames.Length)
                    return;

                SelectCategory(nextIndex);
                categoryRows[nextIndex].Focus();
                args.Handled = true;
            };
            row.PointerEntered += (_, _) =>
            {
                if (selectedCategoryIndex != index)
                    row.Background = Brush(220, 220, 220);
            };
            row.PointerExited += (_, _) =>
            {
                if (selectedCategoryIndex != index)
                    row.Background = Brushes.Transparent;
            };
            categoryRows[i] = row;
            categoryList.Children.Add(row);
        }
        SelectCategory(0);
        dialog.Opened += (_, _) => categoryRows[0].Focus();
        // Expose the category selector so the parity capture can switch left-list categories (which are
        // Border rows in this StackPanel, not a TabControl) to render one PNG per category.
        categoryList.Tag = (Action<int>)SelectCategory;

        void SelectCategory(int index)
        {
            if (index < 0 || index >= panels.Length)
                return;

            selectedCategoryIndex = index;
            ApplyOptionsDialogFrameForCategory(index);
            contentHost.Content = panels[index];
            for (var i = 0; i < categoryRows.Length; i++)
            {
                var selected = i == selectedCategoryIndex;
                categoryRows[i].Background = selected ? Brushes.White : Brushes.Transparent;
                categoryRows[i].BorderBrush = selected ? Brush(160, 160, 160) : Brushes.Transparent;
            }
        }

        void ApplyOptionsDialogFrameForCategory(int index)
        {
            if (index == 1)
            {
                dialog.Width = optionsFormulasDialogWidth;
                dialog.Height = optionsFormulasDialogHeight;
                dialog.MinWidth = optionsFormulasDialogWidth;
                dialog.MinHeight = optionsFormulasDialogHeight;
                return;
            }

            dialog.Width = optionsDialogWidth;
            dialog.Height = optionsDialogHeight;
            dialog.MinWidth = optionsDialogWidth;
            dialog.MinHeight = optionsDialogHeight;
        }

        // ── Warning + buttons ─────────────────────────────────────────────────────
        var okButton = new Button { Content = UiText.Get("Common_Ok"), IsDefault = true, Width = OptionsDialogPlanner.FooterButtonWidth };
        ApplyOptionsButtonChrome(okButton, OptionsDialogPlanner.FooterButtonWidth, isDefault: true);
        AutomationProperties.SetAutomationId(okButton, "OptionsOkButton");
        var cancelButton = new Button { Content = UiText.Get("Common_Cancel"), IsCancel = true, Width = OptionsDialogPlanner.FooterButtonWidth };
        ApplyOptionsButtonChrome(cancelButton, OptionsDialogPlanner.FooterButtonWidth);
        AutomationProperties.SetAutomationId(cancelButton, "OptionsCancelButton");

        // WPF OptionsDialog reports invalid input and persistence failures in message boxes titled with the
        // dialog title; invalid input also moves focus to the offending field.
        async Task WarnAndFocusAsync(string message, Control target)
        {
            await AvaloniaUserMessageDialog.ShowWarningAsync(dialog, message, dialog.Title ?? string.Empty);
            target.Focus();
            (target as TextBox)?.SelectAll();
        }

        async Task<bool> ApplyFormulaErrorCheckingOptions()
        {
            var requestedDisabledErrorCodes = errorRuleBoxes
                .Where(entry => entry.Value.IsChecked != true)
                .Select(entry => entry.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var outcome = CalculationWorkflow.ChangeFormulaErrorRules(
                requestedDisabledErrorCodes);
            if (!outcome.Success)
            {
                await AvaloniaUserMessageDialog.ShowErrorAsync(
                    dialog, outcome.ErrorMessage ?? UiText.Get("Options_SaveFailed"), dialog.Title ?? string.Empty);
                return false;
            }

            return true;
        }

        async Task<bool> TryCommit()
        {
            warningText.IsVisible = false;

            if (!OptionsDialogPlanner.TryBuildInput(
                    fontBox.SelectedItem as string,
                    fontSizeBox.SelectedItem as string ?? fontSizeBox.Text,
                    sheetCountBox.Text,
                    userNameBox.Text,
                    calcAutoButton.IsChecked == true,
                    r1c1Box.IsChecked == true,
                    enableErrorCheckingBox.IsChecked == true,
                    current.ProofingIgnoreUppercase,
                    ignoreNumbersBox.IsChecked == true,
                    showFormulaBarBox.IsChecked == true,
                    showGridlinesBox.IsChecked == true,
                    showHeadingsBox.IsChecked == true,
                    OptionsDialogPlanner.IndexToDefaultFormat(defaultFormatBox.SelectedIndex),
                    screenTipsBox.IsChecked == true,
                    moveAfterEnterBox.IsChecked == true,
                     OptionsDialogPlanner.IndexToAfterEnterDirection(afterEnterDirectionBox.SelectedIndex),
                     out var input,
                     out var inputError,
                     objectsDisplay: OptionsDialogPlanner.IndexToObjectDisplay(objectsDisplayBox.SelectedIndex),
                    collapseRibbonAutomatically: collapseRibbonBox.IsChecked == true,
                    appLanguage: languageOptions.Count > 0 && languageBox.SelectedIndex >= 0 && languageBox.SelectedIndex < languageOptions.Count
                        ? AppLanguageCatalog.NormalizeCultureName(languageOptions[languageBox.SelectedIndex].CultureName)
                        : current.AppLanguage,
                    crashAnalyticsEnabled: crashAnalyticsBox.IsChecked == true,
                    formulaAutoComplete: formulaAutoCompleteBox.IsChecked == true,
                    proofingFlagRepeatedWords: flagRepeatedWordsBox.IsChecked == true,
                    showQuickAnalysisOptionsOnSelection: quickAnalysisSelectionOptionsBox.IsChecked == true,
                    showWorksheetContextMiniToolbar: worksheetContextMiniToolbarBox.IsChecked == true,
                    newPivotTableReportLayout: PivotOptionsPlanner.ReportLayouts[
                        Math.Clamp(newPivotReportLayoutBox.SelectedIndex, 0, PivotOptionsPlanner.ReportLayouts.Count - 1)].Value,
                    newPivotTableAutofitColumnsOnUpdate: newPivotAutofitColumnsBox.IsChecked == true))
            {
                var inputPresentation = OptionsDialogPlanner.DescribeInputError(inputError);
                await WarnAndFocusAsync(
                    inputPresentation.Message.Resolve(UiText.Get, UiText.Format),
                    inputPresentation.FocusTarget == OptionsValidationFocusTarget.DefaultFontSize
                        ? fontSizeBox
                        : sheetCountBox);
                return false;
            }

            var iterativeEnabled = iterativeBox.IsChecked == true;
            if (!CalculationOptionsInputParser.TryParseBounds(
                    iterativeEnabled,
                    maxIterationsBox.Text,
                    maxChangeBox.Text,
                    workbook.MaxCalculationIterations ?? DefaultMaxCalculationIterations,
                    workbook.MaxCalculationChange ?? DefaultMaxCalculationChange,
                    out var maxIterations,
                    out var maxChange,
                    out var calculationInputError))
            {
                var calculationPresentation = OptionsValidationPresentationPlanner
                    .DescribeCalculationInput(calculationInputError);
                await WarnAndFocusAsync(
                    calculationPresentation.Message.Resolve(UiText.Get, UiText.Format),
                    calculationPresentation.FocusTarget == OptionsValidationFocusTarget.MaxIterations
                        ? maxIterationsBox
                        : maxChangeBox);
                return false;
            }

            var concurrentCalculation = multiThreadedBox.IsChecked == true;
            int? manualThreadCount = null;
            if (threadsManualButton.IsChecked == true)
            {
                if (CalculationOptionsInputParser.TryParseThreadCount(threadCountBox.Text, out var parsedThreads))
                {
                    manualThreadCount = parsedThreads;
                }
                else if (concurrentCalculation)
                {
                    var threadsPresentation = OptionsValidationPresentationPlanner
                        .DescribeCalculationInput(CalculationOptionsInputError.InvalidThreadCount);
                    await WarnAndFocusAsync(
                        threadsPresentation.Message.Resolve(UiText.Get, UiText.Format),
                        threadCountBox);
                    return false;
                }
                else
                {
                    manualThreadCount = workbook.ConcurrentManualThreadCount;
                }
            }

            var calculationSubmission = CalculationOptionsSubmissionPlanner.Plan(
                calculationState,
                input.AutoCalculate,
                iterativeEnabled,
                maxIterations,
                maxChange,
                concurrentCalculation,
                manualThreadCount);

            var saveResult = optionsDialogSession.Commit(
                input,
                enableFillHandleAndCellDragAndDrop: advancedFillHandleBox.IsChecked == true,
                enableAutoCompleteForCellValues: advancedAutoCompleteBox.IsChecked == true,
                quickAccessToolbarBelowRibbon: quickAccessBelowRibbonBox.IsChecked == true,
                formulaBarExpanded: formulaBarExpandedBox.IsChecked == true,
                automaticallyFlashFill: advancedAutomaticFlashFillBox.IsChecked == true,
                showQuickAccessToolbar: quickAccessVisibleBox.IsChecked == true,
                showQuickAccessToolbarCommandLabels: quickAccessCommandLabelsBox.IsChecked == true);
            if (!saveResult.IsPersisted)
            {
                await AvaloniaUserMessageDialog.ShowErrorAsync(
                    dialog, saveResult.PersistenceError ?? UiText.Get("Options_SaveFailed"), dialog.Title ?? string.Empty);
                return false;
            }

            current = saveResult.Options;
            if (!current.EnableFormulaAutoComplete)
                HideFormulaFunctionAutocomplete();
            _avaloniaQuickAccessOptions = current;
            RebuildAvaloniaQuickAccessToolbar();
            RefreshQuickAnalysisSelectionVisibilityForSharedOptions();

            // Same shared-AppOptions defect as the QAT context menu's
            // ApplyAvaloniaQuickAccessCustomization (MainWindow.CatalogContextMenus.cs): the Options
            // dialog's Quick Access Toolbar page edits the same process-wide
            // FreeXOptionsRuntimeSession every sibling window shares, so committing it here must
            // rebuild every OTHER open window's QAT chrome too, not just this window's.
            WindowRegistry.NotifyQuickAccessToolbarChanged(this);
            if (!await ApplyFormulaErrorCheckingOptions())
                return false;

            ApplyFormulaBarOptions(current);
            var worksheetDisplayChanges = OptionsDialogPlanner.CompareWorksheetDisplayOptions(
                worksheetDisplayAtOpen,
                new WorksheetDisplayOptions(input.ShowGridlines, input.ShowHeadings));
            ApplyLiveOptions(worksheetDisplayChanges);
            ApplyCalculationOptionsSubmission(calculationSubmission);
            return true;
        }

        okButton.Click += (_, _) => RunGuarded(async () =>
        {
            if (await TryCommit())
                dialog.Close();
        });
        cancelButton.Click += (_, _) => dialog.Close();

        var footerActions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = AvaloniaHorizontalAlignment.Right,
            Children = { warningText, okButton, cancelButton },
        };
        warningText.VerticalAlignment = AvaloniaVerticalAlignment.Center;
        warningText.HorizontalAlignment = AvaloniaHorizontalAlignment.Left;
        var buttonRow = new Border
        {
            Background = Brush(245, 245, 245),
            BorderBrush = Brush(200, 200, 200),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(
                OptionsDialogPlanner.FooterPaddingHorizontal,
                OptionsDialogPlanner.FooterPaddingVertical),
            Height = OptionsDialogPlanner.FooterHeight,
            MinHeight = OptionsDialogPlanner.FooterHeight,
            MaxHeight = OptionsDialogPlanner.FooterHeight,
            Child = footerActions,
        };
        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"{OptionsDialogPlanner.CategoryColumnWidth},*"),
        };
        var categoryFrame = new Border
        {
            Background = Brush(245, 245, 245),
            BorderBrush = Brush(200, 200, 200),
            BorderThickness = new Thickness(0, 0, 1, 0),
            Child = categoryList,
        };
        Grid.SetColumn(categoryFrame, 0);
        // OptionsDialog.xaml pads the page by 28,20 inside its ScrollViewer. The padding is a margin on
        // the scrolled content here: Avalonia leaves a ScrollViewer's Padding out of the scroll extent,
        // so a page that overflowed only into the bottom padding (Formulas) was clipped there with no
        // scrollbar. As content margin it counts toward the extent and the page scrolls as in WPF.
        contentHost.Margin = new Thickness(
            OptionsDialogPlanner.ContentPaddingHorizontal,
            OptionsDialogPlanner.ContentPaddingVertical,
            OptionsDialogPlanner.ContentPaddingHorizontal,
            OptionsDialogPlanner.ContentPaddingVertical);
        var scrollHost = new ScrollViewer
        {
            Content = contentHost,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            // WPF's ScrollViewer leaves horizontal scrolling Disabled, so a page is laid out at the
            // viewport width. Hidden measured pages at an unbounded width, which let the stretching
            // recent-files path box and the Quick Access Toolbar columns run past the right padding,
            // where the viewport clipped their right borders.
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalContentAlignment = AvaloniaHorizontalAlignment.Stretch,
            VerticalContentAlignment = AvaloniaVerticalAlignment.Top,
        };
        Grid.SetColumn(scrollHost, 1);
        body.Children.Add(categoryFrame);
        body.Children.Add(scrollHost);

        dialog.Content = new Grid
        {
            Background = Brushes.White,
            RowDefinitions = new RowDefinitions("*,Auto"),
            Children = { body, buttonRow },
        };
        Grid.SetRow(body, 0);
        Grid.SetRow(buttonRow, 1);

        await dialog.ShowDialog(this);
    }

    /// <summary>
    /// Applies sheet gridline and heading options to the live workbook.
    /// </summary>
    private void ApplyLiveOptions(WorksheetDisplayOptionsChange changes)
    {
        if (changes.ShowGridlines is bool showGridlines && _session.IsShowingGridlines != showGridlines)
            _session.SetShowGridlines(showGridlines);

        if (changes.ShowHeadings is bool showHeadings && _session.IsShowingHeadings != showHeadings)
        {
            _session.SetShowHeadings(showHeadings);
            RefreshViewportSizeForZoom();
        }

        if (changes.HasChanges)
            RefreshShell(UiText.Get("Options_Saved"));
    }

    private const int DefaultMaxCalculationIterations = CalculationCommandPolicy.DefaultMaxCalculationIterations;
    private const double DefaultMaxCalculationChange = CalculationCommandPolicy.DefaultMaxCalculationChange;

    /// <summary>
    /// Applies the shared calculation-options submission and renders its native feedback.
    /// </summary>
    private void ApplyCalculationOptionsSubmission(CalculationOptionsSubmission? submission)
    {
        var outcome = CalculationOptionsSubmissionCoordinator.Apply(CalculationWorkflow, submission);
        if (outcome.ModeOutcome is { } modeOutcome)
            ApplyCalculationWorkflowOutcome(modeOutcome);
        if (outcome.IterativeOutcome is { Success: false } iterativeOutcome)
            RefreshShell(iterativeOutcome.ErrorMessage ?? UiText.Get(
                iterativeOutcome.FailureResourceKey ?? CalculationCommandPolicy.FailureResourceKey));
        if (outcome.ConcurrentOutcome is { Success: false } concurrentOutcome)
            RefreshShell(concurrentOutcome.ErrorMessage ?? UiText.Get(
                concurrentOutcome.FailureResourceKey ?? CalculationCommandPolicy.FailureResourceKey));
    }

    private static void ApplyOptionsButtonChrome(Button button, double minWidth, bool isDefault = false)
        => AvaloniaCompactDialogChrome.ApplyButton(button, OptionsDialogChromeStyle, minWidth, isDefault);

    private static void ApplyOptionsTextBoxChrome(TextBox textBox)
        => AvaloniaCompactDialogChrome.ApplyTextBox(textBox, OptionsDialogChromeStyle);

    private static void ApplyOptionsComboBoxChrome(ComboBox comboBox)
        => AvaloniaCompactDialogChrome.ApplyComboBox(comboBox, OptionsDialogChromeStyle);

    private static void ApplyOptionsListBoxChrome(ListBox listBox)
    {
        AvaloniaCompactDialogChrome.ApplyListBox(listBox, OptionsDialogChromeStyle);
        // ApplyListBox supplies the shared item template; keep the list text on the same
        // Windows-style font as the surrounding Options labels as well.
        listBox.FontFamily = OptionsDialogChromeStyle.FontFamily;
    }

    private static void ApplyOptionsCheckBoxChrome(CheckBox checkBox)
    {
        StripContentMnemonic(checkBox);
        checkBox.MinHeight = 20;
        checkBox.MaxHeight = 20;
        AvaloniaCompactDialogChrome.ApplyCheckBox(checkBox, OptionsDialogChromeStyle);
    }

    private static void ApplyOptionsRadioButtonChrome(RadioButton radioButton)
    {
        StripContentMnemonic(radioButton);
        radioButton.MinHeight = 20;
        AvaloniaCompactDialogChrome.ApplyRadioButton(radioButton, OptionsDialogChromeStyle);
    }

    private static CheckBox OptionsCheckBox(
        string text,
        bool isChecked = false,
        bool isEnabled = true,
        double? height = null,
        bool preserveDisabledContrast = false)
    {
        var cb = new CheckBox { Content = text, IsChecked = isChecked, IsEnabled = isEnabled };
        ApplyOptionsCheckBoxChrome(cb);
        if (preserveDisabledContrast)
            cb.Classes.Add("free-options-ease-checkbox");
        if (height is { } fixedHeight)
        {
            cb.Height = fixedHeight;
            cb.MinHeight = fixedHeight;
            cb.MaxHeight = fixedHeight;
        }
        return cb;
    }

    private static ComboBox OptionsComboBox(string[] items, int selectedIndex = 0, bool isEnabled = true, double minWidth = 140)
    {
        var cb = new ComboBox { ItemsSource = items, SelectedIndex = selectedIndex, IsEnabled = isEnabled, MinWidth = minWidth };
        ApplyOptionsComboBoxChrome(cb);
        return cb;
    }

    private static Button OptionsButton(string text, double width, bool isEnabled = true)
    {
        var btn = new Button { Content = text, IsEnabled = isEnabled, HorizontalAlignment = AvaloniaHorizontalAlignment.Left };
        ApplyOptionsButtonChrome(btn, width);
        return btn;
    }

    private static TextBox OptionsReadOnlyTextBox(string text, double minWidth = 200)
    {
        var tb = new TextBox { Text = text, IsReadOnly = true, MinWidth = minWidth };
        ApplyOptionsTextBoxChrome(tb);
        return tb;
    }

    private static StackPanel OptionsCategoryPanel(params Control[] children)
    {
        var panel = new StackPanel { Spacing = 8 };
        foreach (var child in children)
            panel.Children.Add(child);
        return panel;
    }

    private static string OptionsText(string resourceKey) =>
        StripDisplayMnemonic(UiText.Get(resourceKey));

    private sealed record OptionsQuickAccessCommandChoice(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    // A WPF check box or radio button at the 12 px dialog font is 15 px tall (13 px glyph plus its
    // 1 px template margin). Rows that carry the WPF margins verbatim need that height too,
    // otherwise every row drifts by the difference to the 20 px shared default.
    private const double OptionsToggleHeight = OptionsDialogPlanner.EaseCheckBoxHeight;

    private static T OptionsToggleRow<T>(T toggle, Thickness margin)
        where T : Control
    {
        toggle.Height = OptionsToggleHeight;
        toggle.MinHeight = OptionsToggleHeight;
        toggle.MaxHeight = OptionsToggleHeight;
        toggle.Margin = margin;
        return toggle;
    }

    // The small grey explanatory note the WPF pages put under an option: 11 px, mid grey, wrapping.
    private static TextBlock OptionsHint(string text, Thickness margin) =>
        new()
        {
            Text = text,
            FontSize = 11,
            Foreground = Brush(119, 119, 119),
            Margin = margin,
            TextWrapping = TextWrapping.Wrap,
        };

    // Defaults follow the WPF section header: caption, 5 px, hairline rule, 12 px.
    private static Control OptionsSectionHeader(
        string text,
        double topMargin = 10,
        double bottomMargin = 12,
        double ruleTopMargin = 5,
        double ruleBottomMargin = 0) =>
        new StackPanel
        {
            Margin = new Thickness(0, topMargin, 0, bottomMargin),
            Children =
            {
                new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, FontSize = 13 },
                new Border { Height = 1, Background = Brush(212, 212, 212), Margin = new Thickness(0, ruleTopMargin, 0, ruleBottomMargin) },
            },
        };

    private static TextBlock OptionsDescription(string text, double leftMargin = 0, double topMargin = 0, double bottomMargin = 4) =>
        new()
        {
            Text = text,
            FontSize = 12,
            Foreground = Brush(85, 85, 85),
            Margin = new Thickness(leftMargin, topMargin, 0, bottomMargin),
            TextWrapping = TextWrapping.Wrap,
        };

    private static Control OptionsLabeled(
        string label,
        Control field,
        double labelWidth = 230,
        double? fieldWidth = null,
        bool stretchField = false,
        double spacing = 8,
        Thickness? margin = null)
    {
        if (fieldWidth.HasValue)
            field.Width = fieldWidth.Value;
        if (stretchField)
            field.HorizontalAlignment = AvaloniaHorizontalAlignment.Stretch;

        if (stretchField)
        {
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions($"{labelWidth},*"),
                Margin = margin ?? new Thickness(0),
            };
            var labelControl = new TextBlock
            {
                Text = label,
                VerticalAlignment = AvaloniaVerticalAlignment.Center,
                FontSize = 12,
                FontFamily = FormulaBarFontFamily,
            };
            Grid.SetColumn(labelControl, 0);
            Grid.SetColumn(field, 1);
            grid.Children.Add(labelControl);
            grid.Children.Add(field);
            return grid;
        }

        return new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = spacing,
            Margin = margin ?? new Thickness(0),
            Children =
            {
                new TextBlock { Text = label, VerticalAlignment = AvaloniaVerticalAlignment.Center, Width = labelWidth, FontSize = 12, FontFamily = FormulaBarFontFamily },
                field,
            },
        };
    }

    private static T WithMargin<T>(T control, Thickness margin)
        where T : Control
    {
        control.Margin = margin;
        return control;
    }

}
