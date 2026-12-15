using System.IO;
using System.Windows.Controls;
using System.Xml.Linq;
using FreeX.App.Host;
using FluentAssertions;

namespace FreeX.App.Host.Tests;

public sealed partial class OptionsDialogSourceTests
{
    [Fact]
    public void OptionsDialog_RoundTripsPersistedGeneralUiOptions()
    {
        using var temp = new TestTemporaryDirectory();
        var path = Path.Combine(temp.Path, "options.json");
        using var optionsPath = TestEnvironmentVariableScope.Set(AppOptionsStore.OptionsPathEnvironmentVariable, path);

        StaTestRunner.Run(() =>
        {
            var initial = new AppOptions
            {
                CollapseRibbonAutomatically = true,
                ShowScreenTips = false,
                ShowQuickAnalysisOptionsOnSelection = true,
                ShowWorksheetContextMiniToolbar = true,
                SpellCheckCustomDictionaryWords = ["  TeH  ", "adn", "teh"]
            };
            AppOptionsStore.SaveToPath(initial, path).Should().BeTrue();
            var dialog = new OptionsDialog(initial);
            dialog.Show();
            try
            {
                var collapseRibbon = GetControl<CheckBox>(dialog, "OptCollapseRibbon");
                var showScreenTips = GetControl<CheckBox>(dialog, "OptShowScreenTips");
                var showQuickAnalysis = GetControl<CheckBox>(dialog, "OptShowQuickAnalysis");
                var showWorksheetMiniToolbar = GetControl<CheckBox>(dialog, "OptShowWorksheetContextMiniToolbar");

                collapseRibbon.IsChecked.Should().BeTrue();
                showScreenTips.IsChecked.Should().BeFalse();
                showQuickAnalysis.IsChecked.Should().BeTrue();
                showWorksheetMiniToolbar.IsChecked.Should().BeTrue();

                collapseRibbon.IsChecked = false;
                showScreenTips.IsChecked = true;
                showQuickAnalysis.IsChecked = false;
                showWorksheetMiniToolbar.IsChecked = false;

                ClickOkAllowingNonModalDialogResult(dialog);

                dialog.Result.CollapseRibbonAutomatically.Should().BeFalse();
                dialog.Result.ShowScreenTips.Should().BeTrue();
                dialog.Result.ShowQuickAnalysisOptionsOnSelection.Should().BeFalse();
                dialog.Result.ShowWorksheetContextMiniToolbar.Should().BeFalse();
                dialog.Result.SpellCheckCustomDictionaryWords.Should().Equal("adn", "TeH");
            }
            finally
            {
                dialog.Close();
            }
        });

        var reloaded = AppOptionsStore.LoadFromPath(path);
        reloaded.CollapseRibbonAutomatically.Should().BeFalse();
        reloaded.ShowScreenTips.Should().BeTrue();
        reloaded.ShowQuickAnalysisOptionsOnSelection.Should().BeFalse();
        reloaded.ShowWorksheetContextMiniToolbar.Should().BeFalse();
        reloaded.SpellCheckCustomDictionaryWords.Should().Equal("adn", "TeH");
    }

    [Fact]
    public void OptionsDialog_UsesProofingEditorForCustomDictionaryWhenSavingOptions()
    {
        var source = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml.cs");

        source.Should().Contain("var saveResult = _dialogSession.Commit(");
        source.Should().Contain("_dialogSession = (runtimeSession ?? new FreeXOptionsRuntimeSession(opts)).BeginDialog(opts);");
        source.Should().Contain("_customDictionaryEditor = _dialogSession.CustomDictionary;");
        source.Should().NotContain("SpellCheckCustomDictionaryWords = AppOptions.NormalizeSpellCheckCustomDictionaryWords(_opts.SpellCheckCustomDictionaryWords)");
    }

    [Fact]
    public void OptionsDialog_ExposesPlainCategoryLabelsAndKeyboardAccessKeysForFieldsAndButtons()
    {
        var document = XamlLocalizationTestHelper.LoadLocalizedXaml("OptionsDialog.xaml");
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

        document.Descendants(presentation + "ListBoxItem")
            .Select(element => element.Attribute("Content")?.Value)
            .Should()
            .Contain([
                "General",
                "Formulas",
                "Proofing",
                "Save",
                "Language",
                "Ease of Access",
                "Advanced",
                "Customize Ribbon",
                "Quick Access Toolbar",
                "Add-ins",
                "Trust Center"
            ]);

        AssertLabelTargets(document, presentation, "Default _font:", "OptDefaultFont");
        AssertLabelTargets(document, presentation, "Font _size:", "OptDefaultFontSize");
        AssertLabelTargets(document, presentation, "Include this many _sheets:", "OptSheetCount");
        AssertLabelTargets(document, presentation, "User _name:", "OptUserName");
        AssertLabelTargets(document, presentation, "Save files in this _format:", "OptDefaultFormat");
        AssertLabelTargets(document, presentation, "Recent files _location:", "OptRecentFilesPath");
        AssertLabelTargets(document, presentation, "App _language:", "OptAppLanguage");

        document.Descendants(presentation + "CheckBox")
            .Select(element => element.Attribute("Content")?.Value)
            .Should()
            .Contain([
                "_Collapse the ribbon automatically",
                "Show feature descriptions in _ScreenTips",
                "Use _R1C1 reference style",
                "Enable _AutoComplete for cell values",
                "Show formula _bar",
                "Expand formula ba_r"
            ]);

        document.Descendants(presentation + "Button")
            .Select(element => element.Attribute("Content")?.Value)
            .Should()
            .Contain(["_OK", "_Cancel"]);

        static void AssertLabelTargets(XDocument document, XNamespace presentation, string content, string target)
        {
            var label = document
                .Descendants(presentation + "Label")
                .Single(element => element.Attribute("Content")?.Value == content);

            label.Attribute("Target")!.Value.Should().Be($"{{Binding ElementName={target}}}");
        }
    }

    [Fact]
    public void OptionsDialog_QuickAnalysisPreferenceIsInGeneralUserInterfaceOptions()
    {
        var xaml = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml");

        var generalPanel = xaml[xaml.IndexOf("x:Name=\"PanelGeneral\"", StringComparison.Ordinal)..];
        generalPanel = generalPanel[..generalPanel.IndexOf("x:Name=\"PanelFormulas\"", StringComparison.Ordinal)];
        generalPanel.Should().Contain("Options_UserInterfaceOptions");
        generalPanel.Should().Contain("x:Name=\"OptShowQuickAnalysis\"");
        generalPanel.Should().Contain("Content=\"{local:Loc Key=Options_ShowQuickAnalysisOptionsOnSelection}\"");
        var easePanel = xaml[xaml.IndexOf("x:Name=\"PanelEaseOfAccess\"", StringComparison.Ordinal)..];
        easePanel.Should().NotContain("Options_ShowQuickAnalysisOptionsOnSelection");
        var quickAnalysisOption = generalPanel[generalPanel.IndexOf("x:Name=\"OptShowQuickAnalysis\"", StringComparison.Ordinal)..];
        quickAnalysisOption = quickAnalysisOption[..quickAnalysisOption.IndexOf("/>", StringComparison.Ordinal)];
        quickAnalysisOption.Should().NotContain("IsEnabled=\"False\"");
        quickAnalysisOption.Should().Contain("AutomationProperties.AutomationId=\"OptionsShowQuickAnalysisOnSelectionCheckBox\"");
        var source = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml.cs");
        source.Should().Contain("OptShowQuickAnalysis.IsChecked = _opts.ShowQuickAnalysisOptionsOnSelection;");
        source.Should().Contain("showQuickAnalysisOptionsOnSelection: OptShowQuickAnalysis.IsChecked == true");
        source.Should().Contain("OptShowWorksheetContextMiniToolbar.IsChecked = _opts.ShowWorksheetContextMiniToolbar;");
        source.Should().Contain("showWorksheetContextMiniToolbar: OptShowWorksheetContextMiniToolbar.IsChecked == true");
    }

    [Fact]
    public void OptionsDialog_AddInsMatchesTheWpfSectionAndDeferredActionContract()
    {
        var xaml = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml");
        var source = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml.cs");

        xaml.Should().Contain("x:Name=\"PanelAddIns\"");
        xaml.Should().Contain("Options_ViewAndManageAddIns");
        xaml.Should().Contain("Options_ActiveApplicationAddIns");
        xaml.Should().Contain("x:Name=\"AddInsGoButton\"");
        xaml.Should().Contain("Width=\"70\" Height=\"26\"");
        xaml.Should().Contain("Click=\"AddInsGoButton_Click\"");
        source.Should().Contain("PanelAddIns.Visibility");
        source.Should().Contain("private void AddInsGoButton_Click");
        source.Should().Contain("DeferredCommandMessagePlanner.OfficeAddIns()");
    }

    [Fact]
    public void OptionsDialog_DefaultFormatUsesNativeFreexWorkbookExtension()
    {
        var source = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml.cs");

        UiText.Get("Options_DefaultFormatJson").Should().Be("FreeX Workbook (.fxl)");
        source.Should().Contain("OptionsDialogPlanner.IndexToDefaultFormat(OptDefaultFormat.SelectedIndex)");
        source.Should().NotContain("DefaultFormat == \".json\"");
        source.Should().NotContain("? \".json\"");
    }

    [Fact]
    public void OptionsDialogOpenedFromKeyboard_FocusesCategoryList()
    {
        var source = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml.cs");

        source.Should().Contain("Loaded += (_, _) =>");
        source.Should().Contain("FocusInitialKeyboardTarget();");
        source.Should().Contain("private void FocusInitialKeyboardTarget()");
        source.Should().Contain("TabList.Focus();");
        source.Should().Contain("Keyboard.Focus(TabList);");
    }

    [Fact]
    public void OptionsDialog_ExposesStableAutomationMetadataForCategoriesAndActions()
    {
        var xaml = XamlLocalizationTestHelper.ReadLocalizedXaml("OptionsDialog.xaml");

        xaml.Should().Contain("AutomationProperties.Name=\"Options categories\"");
        xaml.Should().Contain("AutomationProperties.AutomationId=\"OptionsCategoryList\"");
        xaml.Should().Contain("AutomationProperties.HelpText=\"Select a FreeX Options category.\"");
        xaml.Should().Contain("x:Name=\"OkBtn\"");
        xaml.Should().Contain("AutomationProperties.AutomationId=\"OptionsOkButton\"");
        xaml.Should().Contain("AutomationProperties.HelpText=\"Apply FreeX Options changes.\"");
        xaml.Should().Contain("x:Name=\"CancelBtn\"");
        xaml.Should().Contain("AutomationProperties.AutomationId=\"OptionsCancelButton\"");
        xaml.Should().Contain("AutomationProperties.HelpText=\"Close FreeX Options without applying changes.\"");
    }

    [Fact]
    public void OptionsDialog_ExposesPersistedAppLanguageSwitcher()
    {
        var xaml = XamlLocalizationTestHelper.ReadLocalizedXaml("OptionsDialog.xaml");
        var source = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml.cs");
        var backstageSource = DialogSourceTestSupport.ReadHostSources("MainWindow.Backstage.cs");
        var appSource = DialogSourceTestSupport.ReadHostSources("App.xaml.cs");

        xaml.Should().Contain("x:Name=\"PanelLanguage\"");
        xaml.Should().Contain("Choose display language");
        xaml.Should().Contain("x:Name=\"OptAppLanguage\"");
        xaml.Should().Contain("DisplayMemberPath=\"DisplayName\"");
        xaml.Should().Contain("SelectedValuePath=\"CultureName\"");
        xaml.Should().Contain("AutomationProperties.HelpText=\"Select the display language FreeX uses for menus, dialogs, and messages.\"");
        xaml.Should().Contain("Some open windows may keep their current language until you restart FreeX.");

        source.Should().Contain("OptAppLanguage.ItemsSource = AppLanguageCatalog.GetAvailableLanguages()");
        source.Should().Contain("OptAppLanguage.SelectedValue = AppLanguageCatalog.NormalizeCultureName(_opts.AppLanguage)");
        source.Should().Contain("appLanguage: AppLanguageCatalog.NormalizeCultureName(OptAppLanguage.SelectedValue as string)");
        source.Should().Contain("var saveResult = _dialogSession.Commit(");

        backstageSource.Should().Contain("AppLocalization.Bootstrap.ApplyAppLanguage(_options.AppLanguage)");
        backstageSource.Should().Contain("UiText.Get(\"Options_AppLanguageRestartMessage\")");
        appSource.Should().Contain("AppLocalization.Bootstrap.ApplyAppLanguage(options.AppLanguage);");
        appSource.Should().Contain("var optionsRuntimeSession = new FreeXOptionsRuntimeSession();");
        appSource.Should().Contain("ConfigureServices(serviceCollection, optionsRuntimeSession);");
        appSource.Should().Contain("var options = optionsRuntimeSession.LiveOptions;");
        appSource.Should().Contain("services.AddSingleton(optionsRuntimeSession);");
        appSource.Should().NotContain("var options = Services.GetRequiredService<AppOptions>();");
    }

    [Fact]
    public void DataOptions_ExposePersistedDefaultsForNewPivotTables()
    {
        var xaml = XamlLocalizationTestHelper.ReadLocalizedXaml("OptionsDialog.xaml");
        var source = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml.cs");
        var bypass = DialogSourceTestSupport.ReadHostSources("MainWindow.TableDesignCommands.cs");

        xaml.Should().Contain("<ListBoxItem Content=\"Data\"/>");
        xaml.Should().Contain("x:Name=\"PanelData\"");
        xaml.Should().Contain("OptionsNewPivotTableReportLayoutComboBox");
        xaml.Should().Contain("OptionsNewPivotTableAutofitColumnsOnUpdateCheckBox");
        source.Should().Contain("newPivotTableReportLayout:");
        source.Should().Contain("newPivotTableAutofitColumnsOnUpdate:");
        source.Should().Contain("OptNewPivotReportLayout.SelectedIndex");
        source.Should().Contain("OptNewPivotAutofitColumnsOnUpdate.IsChecked");
        bypass.Should().Contain("_options.NewPivotTableReportLayout");
        bypass.Should().Contain("_options.NewPivotTableAutofitColumnsOnUpdate");
    }

    [Fact]
    public void OptionsDialogInvalidGeneralInputs_ShowOwnedWarningsAndRefocusEditors()
    {
        var source = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml.cs");

        source.Should().Contain("OptionsDialogPlanner.TryBuildInput(");
        source.Should().Contain("OptionsDialogPlanner.DescribeInputError(");
        source.Should().Contain("presentation.FocusTarget == OptionsValidationFocusTarget.DefaultFontSize");
        source.Should().Contain("presentation.Message.Resolve(UiText.Get, UiText.Format)");
        source.Should().Contain("private bool ShowInvalidInputWarning(string message, Control target)");
        source.Should().Contain("DialogFocus.ShowWarningAndFocus(this, message, Title, target);");
        source.Should().NotContain("ParseDefaultFontSizeOrFallback");
        source.Should().NotContain("ParseDefaultSheetCountOrFallback");
    }

    [Fact]
    public void OptionsDialog_SurfacePersistenceFailuresInsteadOfClosingSilently()
    {
        var source = DialogSourceTestSupport.ReadHostSources("OptionsDialog.xaml.cs");

        source.Should().Contain("if (!saveResult.IsPersisted)");
        source.Should().Contain("DialogMessageHelper.ShowError(this, saveResult.PersistenceError, Title);");
        source.Should().Contain("return;");
        source.Should().Contain("DialogResult = true;");
    }
}
