using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class OptionsDialogPlannerTests
{
    [Fact]
    public void DataDefaults_ProjectAndMergeOnlyWhenChanged()
    {
        var defaults = new AppOptions();
        defaults.NewPivotTableReportLayout.Should().Be(PivotReportLayout.Compact);
        defaults.NewPivotTableAutofitColumnsOnUpdate.Should().BeTrue();

        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "1", "Tester",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: true,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var input, out _,
            newPivotTableReportLayout: PivotReportLayout.Outline,
            newPivotTableAutofitColumnsOnUpdate: false).Should().BeTrue();

        var edited = OptionsDialogPlanner.Project(defaults, input);
        edited.NewPivotTableReportLayout.Should().Be(PivotReportLayout.Outline);
        edited.NewPivotTableAutofitColumnsOnUpdate.Should().BeFalse();

        var fresh = new AppOptions { GenerateGetPivotData = false };
        var merged = OptionsDialogPlanner.MergeOntoFreshLoad(fresh, defaults, edited);
        merged.NewPivotTableReportLayout.Should().Be(PivotReportLayout.Outline);
        merged.NewPivotTableAutofitColumnsOnUpdate.Should().BeFalse();
        merged.GenerateGetPivotData.Should().BeFalse("an unrelated fresh option must survive the dialog merge");

        var untouched = OptionsDialogPlanner.Project(defaults, input with
        {
            NewPivotTableReportLayout = null,
            NewPivotTableAutofitColumnsOnUpdate = null,
        });
        untouched.NewPivotTableReportLayout.Should().Be(PivotReportLayout.Compact);
        untouched.NewPivotTableAutofitColumnsOnUpdate.Should().BeTrue();
    }

    [Fact]
    public void ParityFixtureUsesProductionViewDefaultsWithoutPersistingState()
    {
        var options = OptionsDialogParityFixture.Create();

        options.ShowFormulaBar.Should().BeTrue();
        options.FormulaBarExpanded.Should().BeFalse();
        options.ShowGridlines.Should().BeTrue();
        options.ShowHeadings.Should().BeTrue();
    }

    [Fact]
    public void AdvancedLayout_UsesSharedWpfCaptureMetrics()
    {
        OptionsDialogPlanner.CategoryColumnWidth.Should().Be(220);
        OptionsDialogPlanner.CategoryItemHeight.Should().Be(37.36);
        OptionsDialogPlanner.ContentPaddingHorizontal.Should().Be(28);
        OptionsDialogPlanner.ContentPaddingVertical.Should().Be(20);
        OptionsDialogPlanner.FooterHeight.Should().Be(46);
        OptionsDialogPlanner.FooterButtonWidth.Should().Be(80);
        OptionsDialogPlanner.GeneralContentWidth.Should().Be(468);
        OptionsDialogPlanner.GeneralLabelWidth.Should().Be(230);
        OptionsDialogPlanner.GeneralFontFieldWidth.Should().Be(200);
        OptionsDialogPlanner.GeneralSmallFieldWidth.Should().Be(80);
        OptionsDialogPlanner.GeneralFieldSpacing.Should().Be(0);
        OptionsDialogPlanner.GeneralCheckBoxHeight.Should().Be(18);
        OptionsDialogPlanner.ProofingContentWidth.Should().Be(468);
        OptionsDialogPlanner.ProofingWordsListHeight.Should().Be(108);
        OptionsDialogPlanner.ProofingAddWordLabelWidth.Should().Be(94);
        OptionsDialogPlanner.ProofingAddWordButtonWidth.Should().Be(78);
        OptionsDialogPlanner.ProofingRemoveWordButtonWidth.Should().Be(92);
        OptionsDialogPlanner.ProofingClearWordsButtonWidth.Should().Be(82);
        OptionsDialogPlanner.ProofingAutoCorrectButtonWidth.Should().Be(150);
        OptionsDialogPlanner.AdvancedDirectionLabelWidth.Should().Be(160);
        OptionsDialogPlanner.AdvancedDirectionControlWidth.Should().Be(140);
        OptionsDialogPlanner.AdvancedObjectsLabelWidth.Should().Be(230);
        OptionsDialogPlanner.AdvancedObjectsControlWidth.Should().Be(220);
    }

    [Fact]
    public void OptionsDialogFrameConstants_PinSharedWpfAndAvaloniaCaptureContract()
    {
        OptionsDialogPlanner.WindowWidth.Should().Be(760);
        OptionsDialogPlanner.WindowHeight.Should().Be(560);
        OptionsDialogPlanner.CaptureWidth.Should().Be(744);
        OptionsDialogPlanner.CaptureHeight.Should().Be(520.5);
        OptionsDialogPlanner.FormulasCaptureHeight.Should().Be(776.5);
    }

    [Theory]
    [InlineData("11", true, 11)]
    [InlineData(" 8 ", true, 8)]
    [InlineData("409", true, 409)]
    [InlineData("0", false, 0)]
    [InlineData("-3", false, 0)]
    [InlineData("410", false, 0)]
    [InlineData("abc", false, 0)]
    [InlineData("", false, 0)]
    [InlineData(null, false, 0)]
    public void TryParseDefaultFontSize_EnforcesBounds(string? input, bool expectedOk, int expectedValue)
    {
        var ok = OptionsDialogPlanner.TryParseDefaultFontSize(input, out var value);

        ok.Should().Be(expectedOk);
        if (expectedOk)
            value.Should().Be(expectedValue);
    }

    [Theory]
    [InlineData("1", true, 1)]
    [InlineData("255", true, 255)]
    [InlineData("0", false, 0)]
    [InlineData("256", false, 0)]
    [InlineData("x", false, 0)]
    public void TryParseDefaultSheetCount_EnforcesBounds(string? input, bool expectedOk, int expectedValue)
    {
        var ok = OptionsDialogPlanner.TryParseDefaultSheetCount(input, out var value);

        ok.Should().Be(expectedOk);
        if (expectedOk)
            value.Should().Be(expectedValue);
    }

    [Fact]
    public void TryBuildInput_ReportsInvalidFontSize()
    {
        var ok = OptionsDialogPlanner.TryBuildInput(
            "Arial", "0", "1", "Tester",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: true,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out _, out var error);

        ok.Should().BeFalse();
        error.Should().Be(OptionsDialogPlanner.OptionsInputError.InvalidFontSize);
    }

    [Fact]
    public void TryBuildInput_ReportsInvalidSheetCount()
    {
        var ok = OptionsDialogPlanner.TryBuildInput(
            "Arial", "12", "999", "Tester",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: true,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out _, out var error);

        ok.Should().BeFalse();
        error.Should().Be(OptionsDialogPlanner.OptionsInputError.InvalidSheetCount);
    }

    [Fact]
    public void TryBuildInput_NormalizesAndSucceeds()
    {
        var ok = OptionsDialogPlanner.TryBuildInput(
            "  Arial  ", "14", "3", "  Ada  ",
            autoCalculate: false, useR1C1ReferenceStyle: true, errorCheckingEnabled: false,
            proofingIgnoreUppercase: false, proofingIgnoreNumbers: true,
            showFormulaBar: false, showGridlines: false, showHeadings: true,
            defaultFormat: ".json", showScreenTips: false,
            moveSelectionAfterEnter: false, afterEnterDirection: AppOptionsEnterDirection.Up,
            out var input, out var error);

        ok.Should().BeTrue();
        error.Should().Be(OptionsDialogPlanner.OptionsInputError.None);
        input.DefaultFontName.Should().Be("Arial");
        input.DefaultFontSize.Should().Be(14);
        input.DefaultSheetCount.Should().Be(3);
        input.UserName.Should().Be("Ada");
        input.AutoCalculate.Should().BeFalse();
        input.UseR1C1ReferenceStyle.Should().BeTrue();
        input.ErrorCheckingEnabled.Should().BeFalse();
        input.ProofingIgnoreUppercase.Should().BeFalse();
        input.ProofingIgnoreNumbers.Should().BeTrue();
        input.ShowFormulaBar.Should().BeFalse();
        input.ShowGridlines.Should().BeFalse();
        input.ShowHeadings.Should().BeTrue();
        // Legacy .json maps to the native FreeX format.
        input.DefaultFormat.Should().Be(AppOptions.FreeXWorkbookDefaultFormat);
        input.ShowScreenTips.Should().BeFalse();
        input.MoveSelectionAfterEnter.Should().BeFalse();
        input.AfterEnterDirection.Should().Be(AppOptionsEnterDirection.Up);
    }

    [Fact]
    public void Project_KeepsWorksheetDisplayFlagsOutOfApplicationOptions()
    {
        var existing = new AppOptions { ShowGridlines = true, ShowHeadings = true };
        var ok = OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "1", "Tester",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: true,
            showFormulaBar: true, showGridlines: false, showHeadings: false,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var input, out var error);

        ok.Should().BeTrue();
        error.Should().Be(OptionsDialogPlanner.OptionsInputError.None);
        var projected = OptionsDialogPlanner.Project(existing, input);

        projected.ShowGridlines.Should().BeTrue();
        projected.ShowHeadings.Should().BeTrue();
    }

    [Fact]
    public void CompareWorksheetDisplayOptions_ReturnsOnlyControlsChangedByTheUser()
    {
        var change = OptionsDialogPlanner.CompareWorksheetDisplayOptions(
            new WorksheetDisplayOptions(ShowGridlines: false, ShowHeadings: false),
            new WorksheetDisplayOptions(ShowGridlines: true, ShowHeadings: false));

        change.HasChanges.Should().BeTrue();
        change.ShowGridlines.Should().BeTrue();
        change.ShowHeadings.Should().BeNull();

        var unchanged = OptionsDialogPlanner.CompareWorksheetDisplayOptions(
            new WorksheetDisplayOptions(ShowGridlines: false, ShowHeadings: false),
            new WorksheetDisplayOptions(ShowGridlines: false, ShowHeadings: false));
        unchanged.HasChanges.Should().BeFalse();
    }

    [Fact]
    public void TryBuildInput_ProjectsObjectsDisplayWhenAdvancedPickerChanges()
    {
        var ok = OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "2", "Tester",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var input, out var error,
            objectsDisplay: AppOptionsObjectDisplay.Nothing);

        ok.Should().BeTrue();
        error.Should().Be(OptionsDialogPlanner.OptionsInputError.None);
        input.ObjectsDisplay.Should().Be(AppOptionsObjectDisplay.Nothing);

        var projected = OptionsDialogPlanner.Project(new AppOptions(), input);
        projected.ObjectsDisplay.Should().Be(AppOptionsObjectDisplay.Nothing);
    }

    [Fact]
    public void Project_SupplementalInputOwnsAdvancedAndCustomizationFields()
    {
        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "2", "Tester",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: false, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var input, out _).Should().BeTrue();

        var projected = OptionsDialogPlanner.Project(
            new AppOptions(),
            input,
            new OptionsDialogPlanner.OptionsDialogSupplementalInput(
                EnableFillHandleAndCellDragAndDrop: false,
                EnableAutoCompleteForCellValues: true,
                QuickAccessToolbarBelowRibbon: true,
                QuickAccessToolbarCommands: ["Save", "Undo"],
                SpellCheckCustomDictionaryWords: ["FreeX"],
                FormulaBarExpanded: true,
                ShowQuickAccessToolbar: false,
                ShowQuickAccessToolbarCommandLabels: true));

        projected.EnableFillHandleAndCellDragAndDrop.Should().BeFalse();
        projected.EnableAutoCompleteForCellValues.Should().BeTrue();
        projected.QuickAccessToolbarBelowRibbon.Should().BeTrue();
        projected.ShowQuickAccessToolbar.Should().BeFalse();
        projected.ShowQuickAccessToolbarCommandLabels.Should().BeTrue();
        projected.QuickAccessToolbarCommands.Should().Equal("Save", "Undo");
        projected.SpellCheckCustomDictionaryWords.Should().Equal("FreeX");
        projected.FormulaBarExpanded.Should().BeFalse(
            "an expanded formula bar cannot remain active when the formula bar is hidden");
        var merged = OptionsDialogPlanner.MergeOntoFreshLoad(new AppOptions(), new AppOptions(), projected);
        merged.ShowQuickAccessToolbar.Should().BeFalse();
        merged.ShowQuickAccessToolbarCommandLabels.Should().BeTrue();
    }

    [Fact]
    public void Project_ProjectsOptionalCollapseRibbonEditAndCarriesItForLegacyCallers()
    {
        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "2", "Tester",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var input, out _, collapseRibbonAutomatically: true);

        OptionsDialogPlanner.Project(new AppOptions { CollapseRibbonAutomatically = false }, input)
            .CollapseRibbonAutomatically.Should().BeTrue();

        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "2", "Tester",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var legacyInput, out _);

        OptionsDialogPlanner.Project(new AppOptions { CollapseRibbonAutomatically = true }, legacyInput)
            .CollapseRibbonAutomatically.Should().BeTrue();
    }

    [Fact]
    public void Project_UsesExplicitAppLanguageWhenLanguagePageSuppliesOne()
    {
        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "2", "Tester",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var input, out _, appLanguage: "en-US").Should().BeTrue();

        OptionsDialogPlanner.Project(new AppOptions { AppLanguage = "*" }, input)
            .AppLanguage.Should().Be("en-US");
    }

    [Fact]
    public void Project_CarriesOverUnmanagedFields()
    {
        var existing = new AppOptions
        {
            AppLanguage = "fr-FR",
            CollapseRibbonAutomatically = true,
            FormulaBarExpanded = true,
            MoveSelectionAfterEnter = false,
            AfterEnterDirection = AppOptionsEnterDirection.Right,
            ObjectsDisplay = AppOptionsObjectDisplay.Placeholders,
            StatusBarShowMaximum = true,
            QuickAccessToolbarBelowRibbon = true,
            QuickAccessToolbarCommands = ["Save", "Undo"],
            CrashAnalyticsEnabled = true,
            CrashAnalyticsPrompted = true,
            PdfExportLanguage = "de-DE",
            SpellCheckCustomDictionaryWords = ["Foo", "Bar"],
        };

        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "2", "Grace",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            // Distinct from `existing` (false / Right) so the projection proves these are now
            // dialog-managed — the input wins, not the carried-over value.
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var input, out _);

        var projected = OptionsDialogPlanner.Project(existing, input);

        // Dialog-managed fields take the new values.
        projected.DefaultFontName.Should().Be("Calibri");
        projected.DefaultSheetCount.Should().Be(2);
        projected.UserName.Should().Be("Grace");
        projected.ProofingIgnoreNumbers.Should().BeFalse();
        projected.ErrorCheckingEnabled.Should().BeTrue();
        projected.MoveSelectionAfterEnter.Should().BeTrue();
        projected.AfterEnterDirection.Should().Be(AppOptionsEnterDirection.Down);

        // Unmanaged fields are carried over verbatim.
        projected.AppLanguage.Should().Be("fr-FR");
        projected.CollapseRibbonAutomatically.Should().BeTrue();
        projected.FormulaBarExpanded.Should().BeTrue();
        projected.ObjectsDisplay.Should().Be(AppOptionsObjectDisplay.Placeholders);
        projected.StatusBarShowMaximum.Should().BeTrue();
        projected.QuickAccessToolbarBelowRibbon.Should().BeTrue();
        projected.QuickAccessToolbarCommands.Should().Equal("Save", "Undo");
        projected.CrashAnalyticsEnabled.Should().BeTrue();
        projected.CrashAnalyticsPrompted.Should().BeTrue();
        projected.PdfExportLanguage.Should().Be("de-DE");
        projected.SpellCheckCustomDictionaryWords.Should().Equal("Bar", "Foo");

        // A cancelled editor works on copies and cannot mutate the persisted options object.
        existing.QuickAccessToolbarCommands.Should().Equal("Save", "Undo");
        existing.SpellCheckCustomDictionaryWords.Should().Equal("Foo", "Bar");
    }

    [Fact]
    public void ProofingFlagRepeatedWords_ProjectsAndMergesOnlyWhenChanged()
    {
        var openSnapshot = new AppOptions { ProofingFlagRepeatedWords = true };
        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "1", "Tester",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: true,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var input, out _, proofingFlagRepeatedWords: false).Should().BeTrue();

        var edited = OptionsDialogPlanner.Project(openSnapshot, input);
        edited.ProofingFlagRepeatedWords.Should().BeFalse();

        var userEditWins = OptionsDialogPlanner.MergeOntoFreshLoad(
            new AppOptions { ProofingFlagRepeatedWords = true },
            openSnapshot,
            edited);
        userEditWins.ProofingFlagRepeatedWords.Should().BeFalse();

        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "1", "Tester",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: true,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var legacyInput, out _).Should().BeTrue();

        var unedited = OptionsDialogPlanner.Project(openSnapshot, legacyInput);
        var anotherWindowEditWins = OptionsDialogPlanner.MergeOntoFreshLoad(
            new AppOptions { ProofingFlagRepeatedWords = false },
            openSnapshot,
            unedited);
        anotherWindowEditWins.ProofingFlagRepeatedWords.Should().BeFalse();
    }

    [Fact]
    public void Project_FormulaAutoCompleteIsDialogManagedAndLegacyInputsCarryItForward()
    {
        var existing = new AppOptions { EnableFormulaAutoComplete = true };

        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "1", "Grace",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var disabledInput, out _, formulaAutoComplete: false).Should().BeTrue();

        OptionsDialogPlanner.Project(existing, disabledInput).EnableFormulaAutoComplete.Should().BeFalse();

        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "1", "Grace",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var legacyInput, out _).Should().BeTrue();

        OptionsDialogPlanner.Project(
            new AppOptions { EnableFormulaAutoComplete = false }, legacyInput)
            .EnableFormulaAutoComplete.Should().BeFalse();
    }

    [Fact]
    public void Project_QuickAnalysisSelectionPreferenceIsPersistedAndDiffMerged()
    {
        var existing = new AppOptions();
        existing.ShowQuickAnalysisOptionsOnSelection.Should().BeTrue();

        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "1", "Grace",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var disabledInput, out _, showQuickAnalysisOptionsOnSelection: false).Should().BeTrue();

        var edited = OptionsDialogPlanner.Project(existing, disabledInput);
        edited.ShowQuickAnalysisOptionsOnSelection.Should().BeFalse();

        OptionsDialogPlanner.MergeOntoFreshLoad(
            new AppOptions(), existing, edited)
            .ShowQuickAnalysisOptionsOnSelection.Should().BeFalse();

        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "1", "Grace",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var legacyInput, out _).Should().BeTrue();

        OptionsDialogPlanner.Project(
            new AppOptions { ShowQuickAnalysisOptionsOnSelection = false }, legacyInput)
            .ShowQuickAnalysisOptionsOnSelection.Should().BeFalse();

        var changedElsewhere = new AppOptions { ShowQuickAnalysisOptionsOnSelection = false };
        OptionsDialogPlanner.MergeOntoFreshLoad(changedElsewhere, existing, OptionsDialogPlanner.Project(existing, legacyInput))
            .ShowQuickAnalysisOptionsOnSelection.Should().BeFalse();
    }

    [Fact]
    public void Project_WorksheetContextMiniToolbarPreferenceIsPersistedAndDiffMerged()
    {
        var existing = new AppOptions();
        existing.ShowWorksheetContextMiniToolbar.Should().BeTrue();

        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "1", "Grace",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var disabledInput, out _, showWorksheetContextMiniToolbar: false).Should().BeTrue();

        var edited = OptionsDialogPlanner.Project(existing, disabledInput);
        edited.ShowWorksheetContextMiniToolbar.Should().BeFalse();

        OptionsDialogPlanner.MergeOntoFreshLoad(new AppOptions(), existing, edited)
            .ShowWorksheetContextMiniToolbar.Should().BeFalse();

        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "1", "Grace",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var legacyInput, out _).Should().BeTrue();

        OptionsDialogPlanner.Project(
            new AppOptions { ShowWorksheetContextMiniToolbar = false }, legacyInput)
            .ShowWorksheetContextMiniToolbar.Should().BeFalse();
    }

    [Fact]
    public void Project_UpdatesTrustCenterConsentWithoutClearingPromptHistory()
    {
        var existing = new AppOptions
        {
            CrashAnalyticsEnabled = false,
            CrashAnalyticsPrompted = false,
        };

        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "2", "Grace",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var enabledInput, out _, crashAnalyticsEnabled: true).Should().BeTrue();

        var enabled = OptionsDialogPlanner.Project(existing, enabledInput);

        enabled.CrashAnalyticsEnabled.Should().BeTrue();
        enabled.CrashAnalyticsPrompted.Should().BeTrue();

        OptionsDialogPlanner.TryBuildInput(
            "Calibri", "12", "2", "Grace",
            autoCalculate: true, useR1C1ReferenceStyle: false, errorCheckingEnabled: true,
            proofingIgnoreUppercase: true, proofingIgnoreNumbers: false,
            showFormulaBar: true, showGridlines: true, showHeadings: true,
            defaultFormat: ".xlsx", showScreenTips: true,
            moveSelectionAfterEnter: true, afterEnterDirection: AppOptionsEnterDirection.Down,
            out var disabledInput, out _, crashAnalyticsEnabled: false).Should().BeTrue();

        var disabled = OptionsDialogPlanner.Project(enabled, disabledInput);

        disabled.CrashAnalyticsEnabled.Should().BeFalse();
        disabled.CrashAnalyticsPrompted.Should().BeTrue();
    }

    [Theory]
    [InlineData(".xlsx", 0)]
    [InlineData(".fxl", 1)]
    [InlineData(".json", 1)]
    [InlineData("", 0)]
    public void DefaultFormatToIndex_MapsFormats(string format, int expectedIndex) =>
        OptionsDialogPlanner.DefaultFormatToIndex(format).Should().Be(expectedIndex);

    [Theory]
    [InlineData(0, ".xlsx")]
    [InlineData(1, ".fxl")]
    public void IndexToDefaultFormat_RoundTrips(int index, string expectedFormat) =>
        OptionsDialogPlanner.IndexToDefaultFormat(index).Should().Be(expectedFormat);

    [Theory]
    [InlineData(AppOptionsEnterDirection.Down, 0)]
    [InlineData(AppOptionsEnterDirection.Right, 1)]
    [InlineData(AppOptionsEnterDirection.Up, 2)]
    [InlineData(AppOptionsEnterDirection.Left, 3)]
    public void AfterEnterDirectionIndex_RoundTrips(AppOptionsEnterDirection direction, int expectedIndex)
    {
        OptionsDialogPlanner.AfterEnterDirectionToIndex(direction).Should().Be(expectedIndex);
        OptionsDialogPlanner.IndexToAfterEnterDirection(expectedIndex).Should().Be(direction);
    }

    [Fact]
    public void IndexToAfterEnterDirection_FallsBackToDownForOutOfRangeIndex() =>
        OptionsDialogPlanner.IndexToAfterEnterDirection(-1).Should().Be(AppOptionsEnterDirection.Down);

    [Theory]
    [InlineData(AppOptionsObjectDisplay.All, 0)]
    [InlineData(AppOptionsObjectDisplay.Placeholders, 1)]
    [InlineData(AppOptionsObjectDisplay.Nothing, 2)]
    public void ObjectDisplayIndex_RoundTrips(AppOptionsObjectDisplay display, int expectedIndex)
    {
        OptionsDialogPlanner.ObjectDisplayToIndex(display).Should().Be(expectedIndex);
        OptionsDialogPlanner.IndexToObjectDisplay(expectedIndex).Should().Be(display);
    }

    [Fact]
    public void IndexToObjectDisplay_FallsBackToAllForOutOfRangeIndex() =>
        OptionsDialogPlanner.IndexToObjectDisplay(-1).Should().Be(AppOptionsObjectDisplay.All);

    [Fact]
    public void DefaultFontToIndex_FallsBackToOfficeDefaultForCustomFonts()
    {
        var customIndex = OptionsDialogPlanner.DefaultFontToIndex("Wingdings");
        OptionsDialogPlanner.FontNames[customIndex].Should().Be(AppOptions.DefaultFontNameFallback);
        OptionsDialogPlanner.FontNames.Should().Contain("Aptos Narrow");

        var arialIndex = OptionsDialogPlanner.DefaultFontToIndex("Arial");
        OptionsDialogPlanner.FontNames[arialIndex].Should().Be("Arial");
    }
}
