using Free.Shared.Shell;
using System.IO;

using Avalonia.Input;
using FluentAssertions;
using FreeX.App.Presentation.Shell;

namespace FreeX.App.Avalonia.Tests;

public sealed class AvaloniaMainWindowChromeSourceTests
{
    [Fact]
    public void WorkbookStatisticsDialog_UsesSharedWindowsPresentationMetrics()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var start = source.IndexOf("private async Task ShowWorkbookStatisticsDialogAsync()", StringComparison.Ordinal);
        var end = source.IndexOf("private async Task ShowWorkbookPerformanceDialogAsync()", start, StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0);
        end.Should().BeGreaterThan(start);
        var dialog = source[start..end];

        dialog.Should().Contain("WorkbookStatisticsDialogVisualMetrics.AvaloniaFontFamilyFallback");
        dialog.Should().Contain("WorkbookStatisticsDialogVisualMetrics.SummaryLineHeight");
        dialog.Should().Contain("WorkbookStatisticsDialogVisualMetrics.ContentMargin");
        dialog.Should().Contain("WorkbookStatisticsDialogVisualMetrics.AvaloniaSummaryHorizontalInsetAdjustment");
        dialog.Should().Contain("WorkbookStatisticsDialogVisualMetrics.AvaloniaSummaryVerticalInsetAdjustment");
        dialog.Should().Contain("AvaloniaCompactDialogChrome.ApplyTextBox(");
        dialog.Should().Contain("fixedHeight: false");
        dialog.Should().Contain("WorkbookStatisticsDialogVisualMetrics.CopyButtonMinWidth");
        dialog.Should().Contain("Foreground = Brushes.Black");
        dialog.Should().Contain("ForegroundBrush = Brushes.Black");
        dialog.Should().Contain("AvaloniaCompactDialogChrome.ApplyWindow(dialog, workbookStatisticsChrome);");
        dialog.Should().Contain("TextOptions.SetTextRenderingMode(dialog, TextRenderingMode.Antialias);");
        dialog.Should().Contain("TextOptions.SetTextRenderingMode(statisticsBlock, TextRenderingMode.Antialias)");
        dialog.Should().Contain("foreach (var presenter in statisticsBlock.GetVisualDescendants().OfType<TextPresenter>())");
    }

    public static IEnumerable<object[]> SharedWindowsWorkbookShortcutRoutes =>
        WorkbookKeyboardShortcutCatalog.Rules.Select(rule => new object[] { rule });

    public static IEnumerable<object[]> SharedNativeWorkbookShortcutRoutes =>
        WorkbookKeyboardShortcutCatalog.Rules
            .Where(rule => rule.NativeMenuChord is not null)
            .Select(rule => new object[] { rule });

    [Fact]
    public void WorkbookShortcuts_RouteThroughSharedCatalog()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var routingSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Avalonia",
            "MainWindow.ApplicationCommandRouting.cs"));

        source.Should().Contain("TryHandleWorkbookShortcutRouteAsync(e)");
        source.Should().Contain("var effectiveShortcut = GetEffectiveWorkbookShortcut(e);");
        source.Should().Contain("TryGetWorkbookShortcutRoute(commandArgs.Key, commandArgs.KeyModifiers, out var route)");
        source.Should().Contain("TryGetWorkbookShortcutRoute(shortcutKey, ToWorkbookShortcutModifiers(modifiers), out route)");
        source.Should().Contain("WorkbookKeyboardShortcutCatalog.TryGetWindowsRoute(key, modifiers, out route)");
        source.Should().Contain("WorkbookKeyboardShortcutCatalog.TryGetNativeMenuRoute(key, modifiers, out route)");
        source.Should().Contain("WorkbookApplicationCommandRouter.TryRouteShortcut(route, out var applicationRoute)");
        source.Should().NotContain("case WorkbookShortcutRoute.");
        routingSource.Should().Contain("Find = Handled<WorkbookApplicationCommandInvocation>");
        routingSource.Should().Contain("PrintWorkbookAsync:");
        routingSource.Should().Contain("OpenPrintBackstageAsync:");
        routingSource.Should().Contain("ShowBackstagePrintPane();");
        routingSource.Should().Contain("ToggleBold = Handled<WorkbookApplicationCommandInvocation");
        routingSource.Should().Contain("ActivateAdjacentSheet = Result<int>");
        routingSource.Should().Contain("SelectAdjacentSheetGroup = Result<int>");
        source.Should().Contain("WorkbookKeyboardShortcutCatalog.TryParseKeyName(key.ToString(), out shortcutKey)");
        source.Should().NotContain("Key.NumPad1 => nameof(WorkbookShortcutKey.D1)");
        source.Should().NotContain("Key.Add => nameof(WorkbookShortcutKey.OemPlus)");
        source.Should().NotContain("Key.D7 => WorkbookShortcutKey.D7");
        routingSource.Should().Contain("ApplyOutlineBorder = Handled(");
        routingSource.Should().Contain("ClearOutlineBorder = Handled(");
        routingSource.Should().Contain("CellBorderPreset.Outside");
        routingSource.Should().Contain("CellBorderPreset.NoBorder");
        source.Should().NotContain("else if (e.Key == Key.F && HasOnlyCommandModifier");
        source.Should().NotContain("else if (e.Key == Key.P && HasOnlyCommandModifier");
        source.Should().NotContain("else if (e.Key == Key.B && HasOnlyCommandModifier");
        source.Should().NotContain("else if (e.Key == Key.D && HasOnlyControlModifier");
        source.Should().NotContain("e.Key == Key.D7 && HasCommandAndShiftModifiers");
        source.Should().NotContain("e.Key == Key.PageUp && HasCommandAndShiftModifiers");
        source.Should().NotContain("e.Key == Key.PageDown && HasOnlyCommandModifier");
    }

    [Theory]
    [MemberData(nameof(SharedWindowsWorkbookShortcutRoutes))]
    public void SharedWorkbookShortcutMatrix_RoutesEveryWindowsChordThroughAvalonia(WorkbookShortcutRouteRule rule)
    {
        MainWindow.TryResolveWorkbookShortcutRouteForTest(
                ToAvaloniaKey(rule.WindowsChord.Key),
                ToAvaloniaModifiers(rule.WindowsChord.Modifiers),
                out var route)
            .Should().BeTrue($"Avalonia should route {rule.WindowsChord} through the shared workbook shortcut matrix");

        route.Should().Be(rule.Route);
    }

    [Theory]
    [MemberData(nameof(SharedNativeWorkbookShortcutRoutes))]
    public void SharedWorkbookShortcutMatrix_RoutesEveryNativeMenuChordThroughAvalonia(WorkbookShortcutRouteRule rule)
    {
        var chord = rule.NativeMenuChord!.Value;

        MainWindow.TryResolveWorkbookShortcutRouteForTest(
                ToAvaloniaKey(chord.Key),
                ToAvaloniaModifiers(chord.Modifiers),
                out var route)
            .Should().BeTrue($"Avalonia should route {chord} through the shared workbook shortcut matrix");

        route.Should().Be(rule.Route);
    }

    [Fact]
    public void QuickAnalysisShell_UsesSharedGroupTitleMetadata()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.QuickAnalysis.cs"));
        var plannerSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "QuickAnalysis",
            "QuickAnalysisShellPlanner.cs"));
        var requestPlannerSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "QuickAnalysis",
            "QuickAnalysisShellRequestPlanner.cs"));
        var openPlannerSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "QuickAnalysis",
            "QuickAnalysisShellOpenPlanner.cs"));

        source.Should().Contain("_quickAnalysisSession.PlanOpen(");
        source.Should().NotContain("QuickAnalysisShellRequestPlanner.Build(");
        source.Should().NotContain("QuickAnalysisShellOpenPlanner.Plan(request)");
        source.Should().NotContain("request.Status is QuickAnalysisShellRequestStatus");
        source.Should().NotContain("if (!request.CanOpen)");
        source.Should().Contain("QuickAnalysisShellOpenPlanner.FormatIssueText(");
        source.Should().Contain("QuickAnalysisShellOpenIssueTextTarget.Dialog");
        source.Should().NotContain("var issue = openPlan.Issue");
        source.Should().NotContain("openPlan.Decision == QuickAnalysisShellOpenDecision");
        source.Should().Contain("Header = UiText.Get(group.TitleResourceKey)");
        source.Should().Contain("new TabControl");
        source.Should().Contain("foreach (var group in shellPlan.Groups)");
        source.Should().NotContain("foreach (var group in displayModel.Groups)");
        source.Should().Contain("AutomationProperties.SetAutomationId(button, item.AutomationId)");
        requestPlannerSource.Should().Contain("QuickAnalysisShellPlanner.BuildMenuPlan(displayModel, capabilities, range)");
        openPlannerSource.Should().Contain("new QuickAnalysisShellOpenIssuePlan(");
        openPlannerSource.Should().Contain("\"TableLoc_QaNoSuggestions\"");
        plannerSource.Should().Contain("GroupTitleResourceKey(group.Group)");
        plannerSource.Should().Contain("QuickAnalysisShellActionPlanner.Plan(item, capabilities)");
        source.Should().NotContain("QuickAnalysisGroupTitle(");
        source.Should().NotContain("QuickAnalysisGroup.Formatting => UiText.Get");
    }

    [Fact]
    public void QuickAnalysisShell_UsesSharedActionPlanning()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.QuickAnalysis.cs"));
        var actionPlannerSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "QuickAnalysis",
            "QuickAnalysisShellActionPlanner.cs"));
        var operationPlannerSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "QuickAnalysis",
            "QuickAnalysisHostOperationPlanner.cs"));
        var operationExecutorSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "QuickAnalysis",
            "QuickAnalysisOperationExecutor.cs"));

        source.Should().Contain("_quickAnalysisSession.ExecuteSelectionAsync(");
        source.Should().Contain("CreateQuickAnalysisOperationHandlers()");
        source.Should().NotContain("QuickAnalysisHostOperationPlanner.Plan(item)");
        source.Should().NotContain("QuickAnalysisShellActionPlanner.Plan(item, QuickAnalysisShellCapabilities.DirectApplyLimited)");
        source.Should().NotContain("TryMapQuickAnalysisConditionalFormatPreset(");
        source.Should().NotContain("switch (operation.Kind)");
        source.Should().NotContain("QuickAnalysisHostOperationKind.");
        source.Should().NotContain("QuickAnalysisHostOperationPlanner.TryBuildTotalFormulaEdits(");
        source.Should().NotContain("QuickAnalysisHostOperationPlanner.TryBuildSparklineCommands(");
        source.Should().NotContain("IsQuickAnalysisAutoSumFunction(");
        source.Should().NotContain("QuickAnalysisCommandKind.PivotTable");
        actionPlannerSource.Should().Contain("This total is not yet available on {capabilities.DeferredPlatformName}.");
        actionPlannerSource.Should().Contain("Converting to a PivotTable is not yet available on {capabilities.DeferredPlatformName}.");
        operationPlannerSource.Should().Contain("QuickAnalysisHostOperationKind.ApplyConditionalFormat");
        operationExecutorSource.Should().Contain("QuickAnalysisHostOperationKind.ApplyConditionalFormat");
        operationExecutorSource.Should().Contain("QuickAnalysisHostOperationKind.Deferred");
    }

    [Fact]
    public void ChartContextualTabs_UseSharedQuickFormattingAndProductionStyleDialog()
    {
        var chartTabsSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartTabs.cs"));
        var chartDialogSources = string.Join(
            Environment.NewLine,
            File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartFormatDialogs.cs")),
            File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartRemainingDialogs.cs")),
            File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartTypeFormatDialogs.cs")));
        var chartQuickSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartFormatTextTabs.cs"));
        var chartQuickPlannerSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "Charts",
            "Editing",
            "ChartQuickCommandPlanner.cs"));
        var chartWorkflowSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "Charts",
            "Editing",
            "ChartCommandWorkflowPlanner.cs"));

        var contextualTabsSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ContextualTabs.cs"));
        contextualTabsSource.Should().Contain("[\"Data Label Position\"] = () => RunGuarded(ShowChartDataLabelsDialog)");
        chartTabsSource.Should().Contain("ChartAxisWorkflowCommandCatalog.Gridlines(useXAxis: true)");
        chartTabsSource.Should().Contain("ChartAxisPlanner.PlanQuickCommand(chart, command.UseXAxis, quickCommand)");
        chartTabsSource.Should().Contain("ChartWorkflowTargetPlanner.FindSelectedChart(_session.ActiveSheet, _selectedDrawingObjectId)");
        chartTabsSource.Should().Contain("RunGuarded(ShowChartStyleDialogAsync)");
        contextualTabsSource.Should().Contain("ExecuteChartQuickCommand(ChartQuickCommandCatalog.PlotAreaBorder)");
        chartQuickSource.Should().Contain("ChartCommandWorkflowPlanner.PlanQuickCommand(");
        chartQuickSource.Should().Contain("ChartCommandWorkflowPlanner.PlanSecondaryAxisForSeries(");
        chartQuickSource.Should().Contain("point.PointIndex");
        chartQuickSource.Should().NotContain("ChartQuickCommandPlanner.CanApply(");
        chartQuickSource.Should().NotContain("ChartQuickCommandPlanner.Plan(");
        chartWorkflowSource.Should().Contain("ChartQuickCommandPlanner.CanApply(chart, command.Command, seriesIndex)");
        chartWorkflowSource.Should().Contain("ChartQuickCommandPlanner.Plan(chart, command.Command, seriesIndex, pointIndex)");
        chartQuickPlannerSource.Should().Contain("ChartQuickFormatCycler.ReadSeriesFormat(chart, seriesIndex)");
        chartQuickPlannerSource.Should().Contain("ChartQuickFormatCycler.MergeSeriesFormat(chart, updated)");
        // The chart dialogs seed their picker from the typed color text (WPF ChartDialogHelpers).
        chartDialogSources.Should().Contain("ParseChartColorText(box.Text)");

        var combined = string.Join(
            Environment.NewLine,
            chartTabsSource,
            chartQuickSource,
            chartQuickPlannerSource,
            chartDialogSources);
        combined.Should().NotContain("ChartCycleBlue");
        combined.Should().NotContain("ResolveFirstSeriesFillColor");
        combined.Should().NotContain("candidate.Id == id && candidate.IsVisible && !candidate.IsPivotChart");
        combined.Should().NotContain("chart.PlotAreaBorderThickness >= 3 ? 0.75");
        combined.Should().NotContain("current >= 45 ? 1 : current + 4");
        combined.Should().NotContain("ChartQuickFormatCycler.NextChartStyleId(chart.ChartStyleId)");
        combined.Should().NotContain("private static ChartDataLabelPosition NextDataLabelPosition");
        combined.Should().NotContain("private static (bool ShowMajor, bool ShowMinor) NextGridlineState");
    }

    [Fact]
    public void SelectChartDataDialog_UsesSharedSelectDataSourcePlanner()
    {
        var chartTabsSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartTabs.cs"));

        chartTabsSource.Should().Contain("SelectDataSourcePlanner.BuildCellPreview(");
        chartTabsSource.Should().Contain("ViewportService.CreateChartDataCellReader(");
        chartTabsSource.Should().Contain("(row, col) => readCell(row, col).DisplayText");
        chartTabsSource.Should().Contain("SelectDataSourcePlanner.FormatSeriesListItem");
        chartTabsSource.Should().Contain("SelectDataSourcePlanner.FormatSeriesListItem(added.Name, added.Values)");
        chartTabsSource.Should().Contain("SelectDataSourcePlanner.CreateResult(");
        chartTabsSource.Should().Contain("ChartTypePickerPlanner.GetAllChartsPanel()");
        chartTabsSource.Should().Contain("SelectDataSourcePlanner.GetChartDataRangeField()");
        chartTabsSource.Should().Contain("SelectDataSourcePlanner.GetSeriesPanel()");
        chartTabsSource.Should().Contain("SelectDataSourcePlanner.GetAxisLabelsPanel()");
        chartTabsSource.Should().NotContain("TryParseCellRef");
        chartTabsSource.Should().NotContain("TryParseRangeReference");
    }

    [Fact]
    public void SelectChartDataDialog_UsesScopedWpfChromeAndInnerWidthMetrics()
    {
        var chartTabsSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartTabs.cs"));

        chartTabsSource.Should().Contain("private static AvaloniaCompactDialogChromeStyle SelectDataSourceDialogChromeStyle");
        chartTabsSource.Should().Contain("ControlHeight = 22");
        chartTabsSource.Should().Contain("TextBoxHeight = 22");
        chartTabsSource.Should().Contain("ButtonHeight = 22");
        chartTabsSource.Should().Contain("ListBoxItemMinHeight = 20");
        chartTabsSource.Should().Contain("AvaloniaCompactDialogChrome.ApplyWindow(dialog, SelectDataSourceDialogChromeStyle);");
        chartTabsSource.Should().Contain("Height = 72,");
        chartTabsSource.Should().Contain("CreateChartButton(UiText.Get(addSeriesAction.LabelResourceKey), 92)");
        chartTabsSource.Should().Contain("CreateChartButton(UiText.Get(editSeriesAction.LabelResourceKey), 92)");
        chartTabsSource.Should().Contain("CreateChartButton(UiText.Get(removeSeriesAction.LabelResourceKey), 92)");
        chartTabsSource.Should().Contain("CreateChartButton(UiText.Get(editAxisLabelsAction.LabelResourceKey), 92)");
        chartTabsSource.Should().NotContain("Width = 500,");
        chartTabsSource.Should().Contain("StripDisplayMnemonic(UiText.Get(rangeField.LabelResourceKey))");
        chartTabsSource.Should().Contain("StripDisplayMnemonic(UiText.Get(switchField.LabelResourceKey))");
        chartTabsSource.Should().Contain("StripDisplayMnemonic(UiText.Get(firstColumnField.LabelResourceKey))");
    }

    [Fact]
    public void ChartWorkflowDialogs_UseSharedResidualDescriptors()
    {
        var chartTabsSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartTabs.cs"));
        var remainingDialogsSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartRemainingDialogs.cs"));
        var pivotOptionsSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.PivotChartOptions.cs"));

        chartTabsSource.Should().Contain("ChartTypePickerPlanner.GetAllChartsPanel()");
        chartTabsSource.Should().Contain("BuildChartTypePreviewPanel(panel.Preview)");
        remainingDialogsSource.Should().Contain("ChartMovePlanner.GetTargetChoices()");
        remainingDialogsSource.Should().Contain("ChartMovePlanner.GetTargetNameField()");
        pivotOptionsSource.Should().Contain("PivotChartOptionsPlanner.Read(chart!)");
        pivotOptionsSource.Should().Contain("PivotChartOptionsPlanner.CreateResult(");
        pivotOptionsSource.Should().Contain("PivotChartOptionsPlanner.GetResolvedBlankDisplayChoices(UiText.Get)");
        pivotOptionsSource.Should().NotContain("PivotChartBlankDisplayOption");
        pivotOptionsSource.Should().Contain("PivotChartOptionsDialogFieldId.ShowHiddenData");
        pivotOptionsSource.Should().Contain("PivotChartOptionsDialogFieldId.BlankDisplayMode");
    }

    [Fact]
    public void Dialogs_ConsumeCanonicalFormatAndShapeEffectPlans()
    {
        var mainSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var drawingSource = File.ReadAllText(RepoFile(
            "src", "FreeX.App.Avalonia", "MainWindow.DrawingFormatDialogs.cs"));

        mainSource.Should().Contain("Task<FormatCellsCompactDialogPlan?> ShowFormatCellsInputDialogAsync(");
        mainSource.Should().NotContain("internal sealed record FormatCellsDialogResult(");
        drawingSource.Should().Contain("ShapeEffectsPlanner.CreateResolvedPlan(");
        drawingSource.Should().Contain("ShapeEffectsPlanner.ResolvedShapeEffectOption");
        drawingSource.Should().NotContain("record ShapeEffectsChoice");
    }

    [Fact]
    public void WorksheetChrome_UsesCompactGridMetricsAndExcelSheetTabOrder()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));

        source.Should().Contain("private const double HeaderColumnWidth = 30;");
        source.Should().Contain("private const double HeaderRowHeight = 18;");
        source.Should().Contain("private const double MinimumDisplayedColumnWidth = 2;");
        source.Should().Contain("private const double MinimumDisplayedRowHeight = 2;");

        source.Should().Contain("Child = _sheetTabLeftNavButton,");
        source.Should().Contain("tabCluster.Children.Add(_sheetTabsScroller);");
        source.Should().Contain("tabCluster.Children.Add(_sheetTabRightNavButton);");
        source.Should().Contain("panel.Children.Add(_newSheetButton);");
        source.Should().Contain("ConfigureSheetTabNavigationButton(_sheetTabLeftNavButton, \"<\", \"Scroll Tabs Left\", -1)");
        source.Should().Contain("ConfigureSheetTabNavigationButton(_sheetTabRightNavButton, \">\", \"Scroll Tabs Right\", 1)");
        source.Should().Contain("_horizontalWorksheetScrollBar.Width = SheetHorizontalScrollbarDefaultWidth;");
        source.Should().Contain("_horizontalWorksheetScrollBar.MaxWidth = SheetHorizontalScrollbarMaximumWidth;");
        source.Should().Contain("var contentWidth = _session.SheetTabs.Sum(tab => EstimateSheetTabWidth(tab.Name)) + _newSheetButton.Width;");
        source.Should().Contain("button.FontSize = 15;");
        source.Should().Contain("Margin = new Thickness(0, optionsExpandedAtOpen ? 2 : -2, 0, 0),");
        source.Should().Contain("var horizontalRuleLeft = 0d;");
        source.Should().Contain("var horizontalRuleRight = totalWidth;");
        source.Should().Contain("var contourRight = Math.Clamp(scrollerRight, contourLeft, Math.Max(contourLeft, scrollBarLeft));");
        source.Should().Contain("var activeTabFullyVisible = activeLeft >= contourLeft - SheetTabContourClipTolerance");
        source.Should().Contain("if (!activeTabFullyVisible)");
        source.Should().Contain("AddSheetTabContourLine(horizontalRuleLeft, horizontalRuleRight, topY);");
        source.Should().Contain("AddSheetTabContourLine(horizontalRuleLeft, leftJoin, topY);");
        source.Should().Contain("AddSheetTabContourLine(rightJoin, horizontalRuleRight, topY);");
        source.Should().NotContain("Math.Clamp(activeLeft, contourLeft");
        source.Should().NotContain("Math.Clamp(activeRight, activeLeft + 16");
        source.Should().NotContain("AddSheetTabTopRuleSegment");
        source.Should().Contain("UpdateSheetTabsContourLayer();");
        source.Should().Contain("private void UpdateSheetTabNavigationVisibility()");
        source.Should().Contain("private void UpdateSheetTabsContourLayer()");
        // The active contour follows the laid-out tab button (WPF TransformToAncestor), not
        // estimated widths, and the tab draws no second grey outline of its own.
        source.Should().Contain("activeControl.TranslatePoint(new Point(0, 0), _sheetTabsContourLayer)");
        source.Should().Contain("panel.LayoutUpdated += OnSheetTabStripLayoutUpdated;");
        source.Should().NotContain("BorderThickness = tab.IsActive ? new Thickness(1, 1, 1, 0)");
        source.Should().NotContain("AddGridChild(chrome, _horizontalWorksheetScrollBar, 1, 0);");
    }

    [Fact]
    public void MainWindow_UsesSharedAvaloniaShellFrameAndStatusChrome()
    {
        var project = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "FreeX.App.Avalonia.csproj"));
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var normalizedSource = source.Replace("\r\n", "\n", StringComparison.Ordinal);

        var buildContentBlock = ExtractSourceBlock(
            normalizedSource,
            "private Control BuildContent()",
            "private Control BuildWorkbookWorkArea()");
        var statusBarBlock = ExtractSourceBlock(
            normalizedSource,
            "private Control BuildStatusBar()",
            "private static double ResolveTokenDouble(");

        project.Should().Contain("../../shared/Free.Shared.Shell.Avalonia/Free.Shared.Shell.Avalonia.csproj");
        source.Should().Contain("using Free.Shared.Shell.Avalonia;");

        buildContentBlock.Should().Contain("SisterAppClientFrameBuilder.Build(new SisterAppClientFrameSpec(");
        buildContentBlock.Should().Contain("Ribbon: ribbon,");
        buildContentBlock.Should().Contain("WorkArea: BuildWorkbookWorkArea(),");
        buildContentBlock.Should().Contain("StatusBar: statusBar,");
        buildContentBlock.Should().Contain("BottomPanelsAboveStatus: [sheetTabs],");
        buildContentBlock.Should().Contain("TopPanelsBelowRibbon: [belowRibbonQatHost, formulaBar]");
        buildContentBlock.Should().Contain("var root = new AvaloniaGrid();");
        buildContentBlock.Should().Contain("root.Children.Add(frame.Root);");
        buildContentBlock.Should().Contain("root.Children.Add(BuildBackstageOverlay());");
        buildContentBlock.Should().Contain("SisterAppWindowFrameBuilder.Build(new SisterAppWindowFrameSpec(");
        buildContentBlock.Should().Contain("Window: this,");
        buildContentBlock.Should().Contain("Body: root,");
        buildContentBlock.Should().Contain("PopulateQuickAccessToolbar(windowFrame.QatHost, belowRibbonQatHost);");
        buildContentBlock.Should().Contain("return windowFrame.Root;");
        AssertBefore(buildContentBlock, "Ribbon: ribbon,", "WorkArea: BuildWorkbookWorkArea(),");
        AssertBefore(buildContentBlock, "WorkArea: BuildWorkbookWorkArea(),", "StatusBar: statusBar,");
        AssertBefore(buildContentBlock, "StatusBar: statusBar,", "BottomPanelsAboveStatus: [sheetTabs],");
        AssertBefore(buildContentBlock, "BottomPanelsAboveStatus: [sheetTabs],", "TopPanelsBelowRibbon: [belowRibbonQatHost, formulaBar]");
        buildContentBlock.Should().NotContain("var root = new DockPanel();");

        statusBarBlock.Should().Contain("SisterAppStatusBarChrome.Build(new SisterAppStatusBarSpec(");
        statusBarBlock.Should().Contain("LeftContent: leftPanel,");
        statusBarBlock.Should().Contain("RightItems: [rightPanel],");
        statusBarBlock.Should().Contain("CenterContent: statsViewport,");
        statusBarBlock.Should().Contain("Padding: new Thickness(8, 3)");
        statusBarBlock.Should().NotContain("var grid = new AvaloniaGrid");
        statusBarBlock.Should().NotContain("AddGridChild(grid, leftPanel");
        statusBarBlock.Should().NotContain("Child = grid");
    }

    [Fact]
    public void QuickAccessToolbar_UsesTheSharedTitleBarHostAndReloadsOptionsBeforeMutation()
    {
        var mainSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var contextMenuSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Avalonia",
            "MainWindow.CatalogContextMenus.cs"));
        var sharedFrameSource = File.ReadAllText(RepoFile(
            "shared",
            "Free.Shared.Shell.Avalonia",
            "SisterAppWindowFrameBuilder.cs"));

        mainSource.Should().Contain("TopPanelsBelowRibbon: [belowRibbonQatHost, formulaBar]");
        mainSource.Should().NotContain("TopPanelsBelowRibbon: [BuildQuickAccessToolbar(), formulaBar]");
        contextMenuSource.Should().Contain("private void PopulateQuickAccessToolbar(Panel titleBarHost, Border belowRibbonHost)");
        contextMenuSource.Should().Contain("Height = 0,");
        contextMenuSource.Should().Contain("_avaloniaQuickAccessBelowRibbonHost.Height = 30;");
        contextMenuSource.Should().Contain("_avaloniaQuickAccessOptions?.QuickAccessToolbarBelowRibbon == true");
        contextMenuSource.Should().Contain("ApplyAvaloniaQuickAccessToolbarPlacement();");
        contextMenuSource.Should().NotContain("private Control BuildQuickAccessToolbar()");
        contextMenuSource.Should().Contain("WindowDecorationsElementRole.User");
        AssertBefore(
            contextMenuSource,
            "var saveResult = _optionsRuntimeSession.MutateFresh(options =>",
            "options.QuickAccessToolbarCommands =");

        sharedFrameSource.Should().Contain("spec.Window.ExtendClientAreaToDecorationsHint = true;");
        sharedFrameSource.Should().Contain("spec.Window.ExtendClientAreaTitleBarHeightHint = spec.TitleBarHeight;");
        sharedFrameSource.Should().Contain("WindowDecorationsElementRole.TitleBar");
        sharedFrameSource.Should().Contain("WindowDecorationsElementRole.User");
        sharedFrameSource.Should().NotContain("SystemDecorations =");
    }

    [Fact]
    public void FormulaBarToggle_HidesTheWholeFormulaBarRow()
    {
        var mainSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var toggleSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ViewToggles.cs"));

        mainSource.Should().Contain("private readonly Border _formulaBarHost = new();");
        mainSource.Should().Contain("private static readonly FontFamily FormulaBarFontFamily");
        mainSource.Should().Contain("_cellAddressText.FontFamily = FormulaBarFontFamily;");
        mainSource.Should().Contain("_cellAddressText.TextAlignment = TextAlignment.Left;");
        mainSource.Should().Contain("_formulaBox.FontFamily = FormulaBarFontFamily;");
        mainSource.Should().Contain("_formulaBox.FontSize = 15;");
        AssertBefore(mainSource, "formulaOverlayHost.Children.Add(_formulaBox);", "Child = _formulaReferenceTextOverlay,");
        mainSource.Should().Contain("FormulaBarChromePlanner.FormulaBox.AutomationNameResourceKey");
        mainSource.Should().Contain("CreateFormulaBarPathButton(");
        mainSource.Should().Contain("FormulaBarChromePlanner.CancelEditButton");
        mainSource.Should().Contain("FormulaBarChromePlanner.EnterEditButton");
        mainSource.Should().Contain("FormulaBarChromePlanner.InsertFunctionButton");
        mainSource.Should().Contain("FormulaBarChromePlanner.BuildExpansion(_formulaBarExpanded)");
        mainSource.Should().Contain("_formulaBox.Height = plan.EditorHeight;");
        mainSource.Should().Contain("_formulaBarHost.Height = plan.HostHeight;");
        mainSource.Should().Contain("ApplyFormulaBarExpandAutomation(plan.Button)");
        mainSource.Should().Contain("AutomationProperties.SetAutomationId(_formulaBarHost, \"FormulaBarRow\");");
        toggleSource.Should().Contain("_formulaBarHost.IsVisible = visible;");
    }

    [Fact]
    public void FormulaEditing_PointModeAndEnterRestoreWorksheetKeyboardRouting()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var sessionSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "FormulaBar",
            "FormulaRangeEditingSession.cs"));

        source.Should().Contain("TryInsertFormulaPointReference(address)");
        source.Should().Contain("private bool TryInsertFormulaPointReference(CellAddress address)");
        source.Should().Contain("_session.FormulaEditAddress is null");
        source.Should().Contain("_formulaRangeEditingSession.IsPointModeActive(");
        source.Should().Contain("FormulaRangeEditorSnapshot.Capture(");
        source.Should().Contain("_formulaRangeEditingSession.TryApplyPointRangeSelectionEdit(");
        sessionSource.Should().Contain("FormulaRangeEntryPlanner.TryApplyRangeSelection(");
        source.Should().Contain("new GridRange(address, address)");
        source.Should().Contain("ApplyFormulaRangeEditorEdit(editor, edit)");
        source.Should().NotContain("GetPivotDataFormulaPlanner.CreatePointModeFunctionCall(");
        source.Should().NotContain("new FormulaRangeEditorSnapshot(");
        source.Should().NotContain("_formulaRangeEditingSession.ApplySelectionEdit(plan);");
        source.Should().Contain("_sheetGridHost.Content = BuildSheetGrid();");
        source.Should().Contain("RefreshFormulaReferenceHighlights();");

        source.Should().Contain("_formulaRangeEditingSession.PlanEditKey(");
        sessionSource.Should().Contain("ExcelEditKeyPlanner.GetIntent(");
        source.Should().Contain("FormulaBarAvaloniaInputAdapter.ToFormulaEditorKey(e.Key)");
        source.Should().Contain("FormulaBarAvaloniaInputAdapter.ToFormulaEditorModifiers(e.KeyModifiers)");
        source.Should().Contain("intent.Action == ExcelEditKeyAction.CommitAndMove");
        // M-round12 (R12-avalonia-parity-deep) made Enter/Tab commit-and-move merge-aware: the
        // formula box now resolves the landing cell through ExcelWorksheetNavigationPlanner's
        // shared AdjustTargetPastMerge helper (mirrors the inline cell editor and the WPF host)
        // instead of moving straight to the raw intent.Target.
        source.Should().Contain("var adjustedTarget = ExcelWorksheetNavigationPlanner.AdjustTargetPastMerge(");
        // The landing cell then goes through GridSelectionNavigationPlanner.PlanEditCommitMove
        // (cycle within the selection, else the merge-adjusted target), shared with the WPF host.
        source.Should().Contain("GridSelectionNavigationPlanner.PlanEditCommitMove(");
        source.Should().Contain("var rowDelta = GetCellIndexDelta(current.Row, target.Row);");
        source.Should().Contain("var colDelta = GetCellIndexDelta(current.Col, target.Col);");
        source.Should().Contain("_session.MoveActiveCell(rowDelta, colDelta);");
        source.Should().Contain("FocusShellRegion(ShellFocusTarget.Worksheet);");
        source.Should().Contain("private bool IsFormulaRangeEntryActiveForPointMode()");
    }

    [Fact]
    public void F6ShellFocusCycle_UsesSharedPresentationPlanner()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var pivotSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.Pivot.cs"));

        source.Should().Contain("ShellFocusCyclePlanner.TryFocusNextAvailable(");
        source.Should().NotContain("Enum.GetValues<ShellFocusTarget>()");
        source.Should().Contain("private bool IsShellFocusTargetAvailable(ShellFocusTarget target)");
        source.Should().Contain("private ShellFocusTarget GetCurrentShellFocusTarget()");
        source.Should().Contain("private bool FocusShellRegion(ShellFocusTarget target)");
        source.Should().Contain("ShellFocusTarget.Ribbon => FocusFirstEnabledToolbarControl()");
        source.Should().Contain("target != ShellFocusTarget.TaskPane ||");
        source.Should().Contain("_pivotFieldPaneHost.IsVisible");
        source.Should().Contain("if (IsPivotFieldPaneFocused())");
        source.Should().Contain("ShellFocusTarget.TaskPane => FocusVisibleTaskPane()");
        source.Should().Contain("private bool FocusVisibleTaskPane()");
        source.Should().Contain("_pivotFieldPaneSearchBox is { } searchBox && FocusControl(searchBox)");
        pivotSource.Should().Contain("AutomationProperties.SetAutomationId(_pivotFieldPaneHost, \"PivotFieldListPane\")");
        pivotSource.Should().Contain("AutomationProperties.SetAutomationId(searchBox, \"PivotFieldListSearchBox\")");

        source.Should().NotContain("private enum ShellFocusRegion");
        source.Should().NotContain("private static readonly ShellFocusRegion[] ShellFocusCycle");
        source.Should().NotContain("GetNextShellFocusRegion");
        source.Should().NotContain("Array.IndexOf(ShellFocusCycle");
    }

    [Fact]
    public void ParityCapture_UsesSameResolutionAndDoesNotMislabelBackstageDialogs()
    {
        var captureSource = File.ReadAllText(RepoFile("tools", "FreeX.ParityCapture.Avalonia", "Capture", "MainWindow.ParityCapture.cs"));
        var captureContextSource = File.ReadAllText(RepoFile("tools", "FreeX.ParityCapture.Avalonia", "Capture", "RibbonContextSource.ParityCapture.cs"));
        var rendererContextSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "RibbonContextSource.cs"));
        var hostCaptureSource = File.ReadAllText(RepoFile("tools", "FreeX.ParityCapture.Wpf", "Capture", "ParityCapture.cs"));
        var runnerSource = File.ReadAllText(RepoFile("tools", "FreeX.ParityCompare", "CaptureRunner.cs"));

        runnerSource.Should().Contain("-screen 0 1120x720x24");
        runnerSource.Should().NotContain("-screen 0 1600x1000x24");
        captureSource.Should().Contain("private const int ParityCaptureTitleBarHeight = 30;");
        captureSource.Should().Contain("RenderWindowWithCapturedTitleBarToPng(this, ParityCaptureWindowWidth, ParityCaptureWindowHeight");
        captureSource.Should().Contain("RenderWindowClientContentToBitmap(window, pixelWidth, pixelHeight)");
        captureSource.Should().Contain("Capture that frame directly so reports do not prepend a second synthetic title bar.");
        captureSource.Should().Contain("window.Height = height;");
        captureSource.Should().Contain("window.Content as Visual ?? window");
        captureSource.Should().NotContain("AddGridChild(composite, CreateParityCapturedTitleBar(");
        captureSource.Should().Contain("CreateParityCapturedAppIcon()");
        captureSource.Should().Contain("TryCreateParityCapturedAppIconFromResource()");
        captureSource.Should().Contain("TryDecodeParityCapturedIcoPngFrame(iconPath, desiredSize: 48)");
        captureSource.Should().Contain("Width = 20,");
        captureSource.Should().Contain("Height = 20,");
        captureSource.Should().Contain("CreateParityCapturedQatButton(RibbonCommandIconKind.Save, width: 26, iconSize: 16, isEnabled: true)");
        captureSource.Should().Contain("CreateParityCapturedQatButton(RibbonCommandIconKind.ChevronDown, width: 12, iconSize: 9, isEnabled: false)");
        captureSource.Should().Contain("CreateParityCapturedTitleBarButton(RibbonCommandIconKind.WindowMinimize)");
        hostCaptureSource.Should().Contain("EnsureFormulaBarVisibleForParityCapture(window);");
        hostCaptureSource.Should().Contain("window?.SuppressNextClosePrompt();");
        hostCaptureSource.Should().Contain("window.FindName(\"FormulaBarBorder\")");
        captureSource.Should().Contain("FreeXBackstageCapturePlanner.Build(FreeXBackstageCaptureHost.Avalonia)");
        captureSource.Should().Contain("CaptureBackstageSurface(outputDirectory, capture)");
        captureSource.Should().Contain("CreateParityCapturedBackstageSurface(capture.SurfaceId)");
        captureSource.Should().Contain("FreeXBackstageNavigationPlanner.Build()");
        captureSource.Should().NotContain("FreeXBackstageInfoSurface.ParityCapture");
        // The parity-captured Account pane mirrors the WPF host page ("Local account information"
        // with the local app/OS identity rows) rather than the 4-row product-info catalog, so the
        // Linux capture no longer mislabels Account as "Product information".
        captureSource.Should().Contain("LocalAccountInfoPlanner.CreateBackstageAccountPaneRequest(");
        captureSource.Should().Contain("FreeXBackstagePaneProjectionPlanner.BuildAccountDialog(");
        captureSource.Should().Contain("BuildParityCapturedBackstageAccountRows(detailRows.Rows)");
        captureSource.Should().Contain("Backstage_Account_LocalInfoHeading");
        captureSource.Should().NotContain("Backstage_Account_CurrentWorkbookNotSaved");
        hostCaptureSource.Should().Contain("LocalAccountInfoPlanner.CreateBackstageAccountPaneRequest(");
        hostCaptureSource.Should().Contain("FreeXBackstagePaneProjectionPlanner.BuildAccountDialog(");
        hostCaptureSource.Should().Contain("ResolveBackstageAccountValue(detail.Value)");
        hostCaptureSource.Should().NotContain("(\"FreeX user name\", \"quinn\")");
        captureSource.Should().Contain("CreateParityCapturedBackstageContentScroll(content)");
        captureSource.Should().Contain("CreateParityCapturedBackstageScrollbar()");
        captureSource.Should().Contain("CreateParityCapturedStatusBarFooter()");
        captureSource.Should().Contain("_ribbonContextSource.SetParityCaptureContext(null);");
        captureSource.Should().Contain("_ribbonContextSource.SetParityCaptureContext(activationKey);");
        captureContextSource.Should().Contain("internal void SetParityCaptureContext(string? activationKey)");
        captureContextSource.Should().Contain("private string? _parityCaptureActivationKey;");
        rendererContextSource.Should().NotContain("ParityCapture");
        rendererContextSource.Should().NotContain("_parityCaptureActivationKey");
        rendererContextSource.Should().Contain("partial void ConfigureOptionalContextMutation(ref bool suppress);");
        rendererContextSource.Should().Contain("partial void ApplyOptionalContextOverride(ref RibbonContextState state);");
        captureSource.Should().Contain("LayoutWindow();");
        captureSource.Should().NotContain("ShowBackstageInfoDialogAsync()");
        captureSource.Should().NotContain("ShowBackstageExportDialogAsync()");
        captureSource.Should().NotContain("ShowBackstageAccountDialogAsync()");
    }

    [Fact]
    public void ParityCapture_PivotControlPickerUsesSharedDialogSizeContract()
    {
        var captureSource = File.ReadAllText(RepoFile("tools", "FreeX.ParityCapture.Avalonia", "Capture", "MainWindow.ParityCapture.cs"));

        captureSource.Should().Contain("using FreeX.App.Presentation.SlicerTimeline;");
        captureSource.Should().Contain("Width = PivotSlicerTimelineDialogContract.Width");
        captureSource.Should().Contain("Height = PivotSlicerTimelineDialogContract.Height");
        captureSource.Should().Contain("SizeToContent = SizeToContent.Manual");
    }

    [Fact]
    public void NativeFileMenu_InstallsForMacOsDockAndMirrorsBackstageCommandGroups()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var appSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "App.cs"));
        var catalogSource = File.ReadAllText(RepoFile("src", "FreeX.App.Presentation", "Shell", "NativeMenuCatalog.cs"));
        var normalizedSource = source.Replace("\r\n", "\n", StringComparison.Ordinal);
        var normalizedCatalogSource = catalogSource.Replace("\r\n", "\n", StringComparison.Ordinal);

        appSource.Should().Contain("private const string ApplicationTitle = \"FreeX\";");
        appSource.Should().Contain("Name = ApplicationTitle;");
        source.Should().Contain("private void InstallNativeMenu(NativeMenu menu)");
        source.Should().Contain("NativeDock.SetMenu(app, menu);");
        source.Should().Contain("NativeDock.GetMenu(app) is not null");
        source.Should().Contain("NativeMenu.SetMenu(this, menu);");
        source.Should().Contain("InstallNativeMenu(_nativeMenu);");
        source.Should().Contain("private NativeMenu CreateNativeFileMenu()");
        source.Should().Contain("foreach (var entry in NativeMenuCatalog.FileMenuEntries)");
        source.Should().Contain("menu.Items.Add(GetNativeFileMenuItem(entry.Item!.Id));");

        var fileMenuCatalogBlock = ExtractSourceBlock(
            normalizedCatalogSource,
            "public static IReadOnlyList<NativeFileMenuEntryPlan> FileMenuEntries",
            "    ];");
        fileMenuCatalogBlock.Should().Contain("FileItem(NativeFileMenuItemId.OpenRecent)");
        fileMenuCatalogBlock.Should().Contain("FileItem(NativeFileMenuItemId.ShareWorkbook)");
        fileMenuCatalogBlock.Should().Contain("FileItem(NativeFileMenuItemId.BackstageInfo)");
        fileMenuCatalogBlock.Should().Contain("FileItem(NativeFileMenuItemId.Print)");
        fileMenuCatalogBlock.Should().Contain("FileItem(NativeFileMenuItemId.PrintPreview)");
        fileMenuCatalogBlock.Should().Contain("FileItem(NativeFileMenuItemId.BackstageExport)");
        fileMenuCatalogBlock.Should().Contain("FileItem(NativeFileMenuItemId.ExportPdf)");
        fileMenuCatalogBlock.Should().Contain("FileItem(NativeFileMenuItemId.PageSetup)");
        fileMenuCatalogBlock.Should().Contain("FileItem(NativeFileMenuItemId.BackstageAccount)");
        fileMenuCatalogBlock.Should().Contain("FileItem(NativeFileMenuItemId.Options)");
        source.Should().Contain("NativeFileMenuItemId.PageSetup => _filePageSetupMenuItem");

        AssertBefore(fileMenuCatalogBlock, "NativeFileMenuItemId.OpenRecent", "NativeFileMenuItemId.ShareWorkbook");
        AssertBefore(fileMenuCatalogBlock, "NativeFileMenuItemId.ShareWorkbook", "NativeFileMenuItemId.BackstageInfo");
        AssertBefore(fileMenuCatalogBlock, "NativeFileMenuItemId.BackstageInfo", "NativeFileMenuItemId.Save");
        AssertBefore(fileMenuCatalogBlock, "NativeFileMenuItemId.SaveAs", "NativeFileMenuItemId.Print");
        AssertBefore(fileMenuCatalogBlock, "NativeFileMenuItemId.PrintPreview", "NativeFileMenuItemId.BackstageExport");
        AssertBefore(fileMenuCatalogBlock, "NativeFileMenuItemId.BackstageExport", "NativeFileMenuItemId.ExportPdf");
        AssertBefore(fileMenuCatalogBlock, "NativeFileMenuItemId.ExportPdf", "NativeFileMenuItemId.WorkbookStatistics");
        AssertBefore(fileMenuCatalogBlock, "NativeFileMenuItemId.WorkbookStatistics", "NativeFileMenuItemId.PageSetup");
        AssertBefore(fileMenuCatalogBlock, "NativeFileMenuItemId.PageSetup", "NativeFileMenuItemId.CloseWorkbook");
        AssertBefore(fileMenuCatalogBlock, "NativeFileMenuItemId.CloseWorkbook", "NativeFileMenuItemId.BackstageAccount");
        AssertBefore(fileMenuCatalogBlock, "NativeFileMenuItemId.BackstageAccount", "NativeFileMenuItemId.Options");
    }

    [Fact]
    public void NativeMenuBar_UsesRibbonAndBackstageTopLevelOrder()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var catalogSource = File.ReadAllText(RepoFile("src", "FreeX.App.Presentation", "Shell", "NativeMenuCatalog.cs"));
        var smokeSource = File.ReadAllText(RepoFile("tools", "FreeX.Validation.Avalonia", "MacOsLaunchSmoke.cs"));
        var normalizedSource = source.Replace("\r\n", "\n", StringComparison.Ordinal);
        var normalizedCatalogSource = catalogSource.Replace("\r\n", "\n", StringComparison.Ordinal);

        var nativeMenuBlock = ExtractSourceBlock(
            normalizedSource,
            "_nativeMenu = new NativeMenu();",
            "_nativeMenu.NeedsUpdate += (_, _) => UpdateSaveButton();");

        nativeMenuBlock.Should().Contain("AddNativeTopLevelMenus(_nativeMenu");
        nativeMenuBlock.Should().Contain("[NativeMenuTopLevelId.File] = fileMenu");
        nativeMenuBlock.Should().Contain("[NativeMenuTopLevelId.Home] = homeMenu");
        nativeMenuBlock.Should().Contain("[NativeMenuTopLevelId.Insert] = insertMenu");
        nativeMenuBlock.Should().Contain("[NativeMenuTopLevelId.PageLayout] = pageLayoutMenu");
        nativeMenuBlock.Should().Contain("[NativeMenuTopLevelId.Formulas] = formulasMenu");
        nativeMenuBlock.Should().Contain("[NativeMenuTopLevelId.Data] = dataMenu");
        nativeMenuBlock.Should().Contain("[NativeMenuTopLevelId.Review] = reviewMenu");
        nativeMenuBlock.Should().Contain("[NativeMenuTopLevelId.View] = viewMenu");
        nativeMenuBlock.Should().Contain("[NativeMenuTopLevelId.Sheet] = sheetMenu");
        nativeMenuBlock.Should().Contain("[NativeMenuTopLevelId.Window] = windowMenu");
        nativeMenuBlock.Should().Contain("[NativeMenuTopLevelId.Help] = helpMenu");

        var topLevelCatalogBlock = ExtractSourceBlock(
            normalizedCatalogSource,
            "public static IReadOnlyList<NativeMenuTopLevelPlan> TopLevelMenus",
            "    ];");
        topLevelCatalogBlock.Should().Contain("new(NativeMenuTopLevelId.File, \"File\")");
        topLevelCatalogBlock.Should().Contain("new(NativeMenuTopLevelId.Home, \"Home\")");
        topLevelCatalogBlock.Should().Contain("new(NativeMenuTopLevelId.Insert, \"Insert\")");
        topLevelCatalogBlock.Should().Contain("new(NativeMenuTopLevelId.PageLayout, \"Page Layout\")");
        topLevelCatalogBlock.Should().Contain("new(NativeMenuTopLevelId.Formulas, \"Formulas\")");
        topLevelCatalogBlock.Should().Contain("new(NativeMenuTopLevelId.Data, \"Data\")");
        topLevelCatalogBlock.Should().Contain("new(NativeMenuTopLevelId.Review, \"Review\")");
        topLevelCatalogBlock.Should().Contain("new(NativeMenuTopLevelId.View, \"View\")");
        topLevelCatalogBlock.Should().Contain("new(NativeMenuTopLevelId.Sheet, \"Sheet\")");
        topLevelCatalogBlock.Should().Contain("new(NativeMenuTopLevelId.Window, \"Window\")");
        topLevelCatalogBlock.Should().Contain("new(NativeMenuTopLevelId.Help, \"Help\")");
        nativeMenuBlock.Should().NotContain("Header = \"Edit\"");
        nativeMenuBlock.Should().NotContain("Header = \"Format\"");

        AssertBefore(topLevelCatalogBlock, "NativeMenuTopLevelId.File", "NativeMenuTopLevelId.Home");
        AssertBefore(topLevelCatalogBlock, "NativeMenuTopLevelId.Home", "NativeMenuTopLevelId.Insert");
        AssertBefore(topLevelCatalogBlock, "NativeMenuTopLevelId.Insert", "NativeMenuTopLevelId.PageLayout");
        AssertBefore(topLevelCatalogBlock, "NativeMenuTopLevelId.PageLayout", "NativeMenuTopLevelId.Formulas");
        AssertBefore(topLevelCatalogBlock, "NativeMenuTopLevelId.Formulas", "NativeMenuTopLevelId.Data");
        AssertBefore(topLevelCatalogBlock, "NativeMenuTopLevelId.Data", "NativeMenuTopLevelId.Review");
        AssertBefore(topLevelCatalogBlock, "NativeMenuTopLevelId.Review", "NativeMenuTopLevelId.View");
        AssertBefore(topLevelCatalogBlock, "NativeMenuTopLevelId.View", "NativeMenuTopLevelId.Sheet");
        AssertBefore(topLevelCatalogBlock, "NativeMenuTopLevelId.Sheet", "NativeMenuTopLevelId.Window");
        AssertBefore(topLevelCatalogBlock, "NativeMenuTopLevelId.Window", "NativeMenuTopLevelId.Help");

        source.Should().Contain("var homeMenu = CreateNativeMenu(NativeMenuTopLevelId.Home);");
        source.Should().Contain("var insertMenu = CreateNativeMenu(NativeMenuTopLevelId.Insert);");
        source.Should().Contain("var pageLayoutMenu = CreateNativeMenu(NativeMenuTopLevelId.PageLayout);");
        source.Should().Contain("var formulasMenu = CreateNativeMenu(NativeMenuTopLevelId.Formulas);");
        source.Should().Contain("var dataMenu = CreateNativeMenu(NativeMenuTopLevelId.Data);");
        source.Should().Contain("var reviewMenu = CreateNativeMenu(NativeMenuTopLevelId.Review);");
        source.Should().Contain("var viewMenu = CreateNativeMenu(NativeMenuTopLevelId.View);");
        source.Should().Contain("var sheetMenu = CreateNativeMenu(NativeMenuTopLevelId.Sheet);");
        source.Should().Contain("var windowMenu = CreateNativeMenu(NativeMenuTopLevelId.Window);");
        source.Should().Contain("var helpMenu = CreateNativeMenu(NativeMenuTopLevelId.Help);");

        var homeMenuCatalogBlock = ExtractSourceBlock(
            normalizedCatalogSource,
            "public static IReadOnlyList<NativeMenuEntryPlan> HomeMenuEntries",
            "    ];");
        homeMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.FormatPainter)");
        homeMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.ConditionalFormatting)");
        homeMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.FillCells)");
        homeMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.Clear)");
        homeMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.Find)");

        var pageLayoutMenuCatalogBlock = ExtractSourceBlock(
            normalizedCatalogSource,
            "public static IReadOnlyList<NativeMenuEntryPlan> PageLayoutMenuEntries",
            "    ];");
        pageLayoutMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.Themes)");
        pageLayoutMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.PageMargins)");
        pageLayoutMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.PrintArea)");
        pageLayoutMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.PageBreaks)");
        pageLayoutMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.SheetBackground)");
        pageLayoutMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.PageSetup)");
        AssertBefore(pageLayoutMenuCatalogBlock, "NativeMenuItemId.Themes", "NativeMenuItemId.PageMargins");
        AssertBefore(pageLayoutMenuCatalogBlock, "NativeMenuItemId.PageMargins", "NativeMenuItemId.PageSetup");
        AssertBefore(pageLayoutMenuCatalogBlock, "NativeMenuItemId.PageSetup", "NativeMenuItemId.PrintGridlines");

        var formulasMenuCatalogBlock = ExtractSourceBlock(
            normalizedCatalogSource,
            "public static IReadOnlyList<NativeMenuEntryPlan> FormulasMenuEntries",
            "    ];");
        formulasMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.AutoSum)");
        formulasMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.InsertFunction)");
        formulasMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.NameManager)");
        formulasMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.DefineName)");
        formulasMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.CreateNamesFromSelection)");
        formulasMenuCatalogBlock.Should().Contain("Item(NativeMenuItemId.ShowFormulas)");
        AssertBefore(formulasMenuCatalogBlock, "NativeMenuItemId.AutoSum", "NativeMenuItemId.InsertFunction");
        AssertBefore(formulasMenuCatalogBlock, "NativeMenuItemId.InsertFunction", "NativeMenuItemId.NameManager");
        AssertBefore(formulasMenuCatalogBlock, "NativeMenuItemId.CreateNamesFromSelection", "NativeMenuItemId.ShowFormulas");
        source.Should().NotContain("var pageLayoutMenu = new NativeMenu();");
        source.Should().NotContain("pageLayoutMenu.Items.Add(");
        source.Should().NotContain("formulasMenu.Items.Add(");

        smokeSource.Should().Contain("NativeTopLevelMenuOrder");
        smokeSource.Should().Contain("NativeDockTopLevelMenuOrder");
        smokeSource.Should().Contain("File|Home|Insert|Page Layout|Formulas|Data|Review|View|Sheet|Window|Help");
        smokeSource.Should().Contain("native_top_level_menu_order={snapshot.NativeTopLevelMenuOrder}");
        smokeSource.Should().Contain("native_dock_top_level_menu_order={snapshot.NativeDockTopLevelMenuOrder}");
        smokeSource.Should().Contain("native_dock_file_menu_item_count={snapshot.NativeDockFileMenuItemCount}");
    }

    [Fact]
    public void NativeMenuBar_DoesNotAttachTheSameMenuItemToMultipleParents()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var duplicates = System.Text.RegularExpressions.Regex
            .Matches(source, @"\.Items\.Add\((_\w+MenuItem)\)")
            .Select(match => match.Groups[1].Value)
            .GroupBy(name => name, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => $"{group.Key}:{group.Count()}")
            .ToArray();

        duplicates.Should().BeEmpty("Avalonia NativeMenuItem instances can only have one NativeMenu parent");
        source.Should().Contain("ConfigurePageSetupNativeMenuItem(_filePageSetupMenuItem);");
        source.Should().Contain(
            "_pageSetupMenuItem.Click += (_, _) => RunGuarded(() => ExecuteOwnedNativeFileMenuItemAsync(NativeFileMenuItemId.PageSetup));");
        source.Should().Contain("private void ConfigurePageSetupNativeMenuItem(NativeMenuItem item)");
        source.Should().Contain("item.Click += (_, _) => RunGuarded(() => ShowPageSetupDialogAsync());");
    }

    [Fact]
    public void InsertObjects_DelegatesDrawingInsertionToSharedPlanner()
    {
        var insertObjectsSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.InsertObjects.cs"));
        var mainSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var ribbonSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "Ribbon", "AvaloniaRibbonHost.cs"));

        insertObjectsSource.Should().Contain("foreach (var group in DrawingInsertionPlanner.ShapeGroups)");
        insertObjectsSource.Should().Contain("DrawingInsertionPlanner.BuildShapeCommand(");
        insertObjectsSource.Should().Contain("DrawingInsertionPlanner.BuildInlineEditTextBoxCommand(");
        insertObjectsSource.Should().Contain("BeginTextBoxInlineEdit(commands[0].TextBoxId);");
        insertObjectsSource.Should().Contain("new CompositeWorkbookCommand(DrawingObjectActionPlanner.InsertShapeCommandTitle, commands)");
        insertObjectsSource.Should().Contain("new CompositeWorkbookCommand(DrawingObjectActionPlanner.InsertTextBoxCommandTitle, commands)");
        insertObjectsSource.Should().Contain("DrawingObjectActionPlanner.InsertShapeSuccess(");
        insertObjectsSource.Should().Contain("DrawingObjectActionPlanner.InsertTextBoxSuccess(");
        mainSource.Should().Contain("InsertShape = InsertShapeAtActiveCell");
        ribbonSource.Should().Contain("DrawingInsertionPlanner.DefaultShape");
        File.Exists(RepoFile("src", "FreeX.App.Avalonia", "InsertShapeCommandFactory.cs")).Should().BeFalse();
        File.Exists(RepoFile("src", "FreeX.App.Avalonia", "InsertTextBoxCommandFactory.cs")).Should().BeFalse();
    }

    [Fact]
    public void DrawingObjectCommands_DelegateToSharedPlanner()
    {
        var contextualTabsSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.PictureShapeTabs.cs"));
        var formatDialogSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.DrawingFormatDialogs.cs"));

        contextualTabsSource.Should().Contain("DrawingObjectCommandPlanner.BuildZOrderCommand(");
        contextualTabsSource.Should().Contain("DrawingObjectFormatCommandPolicy.BuildRotationCommand(");
        contextualTabsSource.Should().Contain("DrawingObjectFormatCommandPolicy.BuildResizeCommand(");
        contextualTabsSource.Should().Contain("DrawingObjectFormatCommandPolicy.BuildAltTextCommand(");
        contextualTabsSource.Should().Contain("DrawingObjectCommandPlanner.BuildFillColorCommand(");
        contextualTabsSource.Should().Contain("DrawingObjectCommandPlanner.BuildOutlineColorCommand(");
        contextualTabsSource.Should().Contain("DrawingObjectActionPlanner.ZOrderSuccess(");
        contextualTabsSource.Should().Contain("DrawingObjectActionPlanner.ShapeFillSuccess(");
        contextualTabsSource.Should().Contain("DrawingObjectActionPlanner.ShapeOutlineSuccess(");
        contextualTabsSource.Should().Contain("DrawingObjectActionPlanner.ShapeEffectSuccess(");
        contextualTabsSource.Should().Contain("DrawingObjectActionPlanner.RotationSuccess(");
        contextualTabsSource.Should().Contain("DrawingObjectActionPlanner.ResizeSuccess(");
        contextualTabsSource.Should().Contain("DrawingObjectActionPlanner.AltTextSuccess(");
        contextualTabsSource.Should().Contain("DrawingObjectFormatCommandPolicy.ResolveSelectedFormatTarget(");
        contextualTabsSource.Should().Contain("DrawingObjectFormatCommandPolicy.SupportsFillAndOutline(");
        contextualTabsSource.Should().Contain("DrawingObjectFormatCommandPolicy.ResolveFillColor(");
        contextualTabsSource.Should().Contain("DrawingObjectFormatCommandPolicy.ResolveOutlineColor(");
        contextualTabsSource.Should().Contain("FormatPicturePlanner.TryCreateRotationResult(");
        contextualTabsSource.Should().Contain("ObjectSizeDialogPlanner.TryCreateSize(");
        contextualTabsSource.Should().Contain("new ObjectSizeDialogSubmission(");
        contextualTabsSource.Should().Contain("DrawingTargetResolver.ResolveSelectedPicture(");
        contextualTabsSource.Should().Contain("DrawingTargetResolver.ResolveSelectedDrawingShape(");
        contextualTabsSource.Should().Contain("DrawingObjectContextualCommandAction.ShapeGradient => () => RunGuarded(OpenShapeGradientDialogAsync),");
        formatDialogSource.Should().Contain("DrawingObjectFormatCommandPolicy.BuildFormatCommands(");
        formatDialogSource.Should().Contain("ShapeGradientPlanner.Capture(shape)");
        formatDialogSource.Should().Contain("ShapeGradientPlanner.CreateDirectionOptions()");
        formatDialogSource.Should().Contain("ShapeGradientPlanner.PreviewVector(");
        formatDialogSource.Should().Contain("ShapeGradientPlanner.CreateResult(");
        formatDialogSource.Should().Contain("DrawingObjectActionPlanner.ShapeGradientSuccess(");

        contextualTabsSource.Should().NotContain("_session.ActiveSheet.Pictures.FirstOrDefault(");
        contextualTabsSource.Should().NotContain("_session.ActiveSheet.DrawingShapes.FirstOrDefault(");
        contextualTabsSource.Should().NotContain("switch (_selectedDrawingObjectKind)");
        contextualTabsSource.Should().NotContain("ResolveZOrderSuccessStatus(");
        contextualTabsSource.Should().NotContain("new MoveSelectionPaneObjectCommand(");
        contextualTabsSource.Should().NotContain("new BringDrawingShapeForwardCommand(");
        contextualTabsSource.Should().NotContain("new SendDrawingShapeBackwardCommand(");
        contextualTabsSource.Should().NotContain("new SetDrawingObjectRotationCommand(");
        contextualTabsSource.Should().NotContain("DrawingObjectCommandPlanner.BuildRotateCommand(");
        contextualTabsSource.Should().NotContain("DrawingObjectCommandPlanner.BuildResizeCommand(");
        contextualTabsSource.Should().NotContain("DrawingObjectCommandPlanner.BuildAltTextCommand(");
        contextualTabsSource.Should().NotContain("new SetDrawingShapeColorsCommand(");
        contextualTabsSource.Should().NotContain("new ResizePictureCommand(");
        contextualTabsSource.Should().NotContain("new ResizeDrawingShapeCommand(");
        contextualTabsSource.Should().NotContain("new SetPictureAltTextCommand(");
        contextualTabsSource.Should().NotContain("new SetDrawingShapeAltTextCommand(");
        contextualTabsSource.Should().NotContain("SetSelectedShapeGradientAsync(");
        contextualTabsSource.Should().NotContain("new SetDrawingShapeGradientCommand(");
        contextualTabsSource.Should().NotContain("InsertLoc_GradientStartColor");
        contextualTabsSource.Should().NotContain("InsertLoc_GradientEndColor");
        formatDialogSource.Should().NotContain("new SetDrawingObjectRotationCommand(");
        formatDialogSource.Should().NotContain("new ResizePictureCommand(");
        formatDialogSource.Should().NotContain("new ResizeDrawingShapeCommand(");
        formatDialogSource.Should().NotContain("new SetPictureLockAspectRatioCommand(");
        formatDialogSource.Should().NotContain("new SetPictureAltTextCommand(");
        formatDialogSource.Should().NotContain("new SetDrawingShapeAltTextCommand(");
        formatDialogSource.Should().NotContain("DrawingObjectCommandPlanner.BuildResizeCommand(");
        formatDialogSource.Should().NotContain("DrawingObjectCommandPlanner.BuildRotateCommand(");
        formatDialogSource.Should().NotContain("DrawingObjectCommandPlanner.BuildAltTextCommand(");
    }

    [Fact]
    public void DrawingObjectOverlay_DelegatesDisplayBoundsToSharedViewportPlanner()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var normalizedSource = source.Replace("\r\n", "\n", StringComparison.Ordinal);
        var sharedPlanner = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "DrawingUI",
            "DrawingObjectViewportPlanner.cs"));
        var displayBoundsBlock = ExtractSourceBlock(
            normalizedSource,
            "private static bool TryGetDisplayedDrawingObjectBounds(",
            "private static bool TryGetDisplayedCellBounds(");

        source.Should().Contain("using FreeX.App.Presentation.DrawingUI;");
        displayBoundsBlock.Should().Contain("DrawingObjectViewportPlanner.TryCreateDisplayedObjectRect(");
        displayBoundsBlock.Should().Contain("var rowHeaderWidth = showHeadings ? GetRowHeaderWidth(viewport, zoomFactor) : 0;");
        displayBoundsBlock.Should().Contain("var columnHeaderHeight = showHeadings ? GetColumnHeaderHeight(viewport, zoomFactor) : 0;");
        displayBoundsBlock.Should().NotContain("TryGetDisplayedColumnLeft(viewport.ColMetrics, drawingObject.AnchorCol");
        displayBoundsBlock.Should().NotContain("TryGetDisplayedRowTop(viewport.RowMetrics, drawingObject.AnchorRow");
        sharedPlanner.Should().Contain("rowHeaderWidth + (drawingObject.Left * zoomFactor)");
        sharedPlanner.Should().Contain("columnHeaderHeight + (drawingObject.Top * zoomFactor)");
        source.Should().Contain("DrawingObjectViewportPlanner.ShouldDisplayObjectRect(");
        source.Should().Contain("new LayoutRect(left, top, width, height)");
    }

    [Fact]
    public void TableDesign_DelegatesCommandCompositionToSharedPlanner()
    {
        var tableTabSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.TableDesignTab.cs"));
        var tableNameSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.TableName.cs"));
        var tableResizeSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.TableResize.cs"));
        var tableStyleSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.TableStyleGallery.cs"));

        tableTabSource.Should().Contain("TableDesignCommandPlanner.TryGetActiveStructuredTable(");
        tableTabSource.Should().Contain("TableDesignCommandPlanner.BuildConvertToRangePlan(");
        tableTabSource.Should().Contain("plan.TableDisplayName");
        tableTabSource.Should().Contain("TableDesignCommandPlanner.BuildStyleOptionsCommand(");
        tableTabSource.Should().Contain("TableDesignCommandPlanner.GetDisplayName(table)");
        tableNameSource.Should().Contain("TableDesignCommandPlanner.BuildRenameCommand(");
        tableResizeSource.Should().Contain("TableDesignCommandPlanner.BuildResizeCommand(");
        tableStyleSource.Should().Contain("TableDesignCommandPlanner.BuildApplyStyleCommand(");
        tableStyleSource.Should().Contain("TableStyleGalleryPlanner.GetSurface(_session.Workbook.Theme)");
        tableStyleSource.Should().Contain("ItemsSource = surface.Items.Select(item => item.Label).ToList()");
        tableStyleSource.Should().Contain("TableStyleGalleryPlanner.FindSurfaceItemIndex(surface, table.StyleName)");
        tableStyleSource.Should().Contain("TableStyleGalleryPlanner.GetSurfaceItem(surface, selectedIndex)");
        tableTabSource.Should().NotContain("new ReapplyStructuredTableStyleCommand(");
        tableTabSource.Should().NotContain("new SetStructuredTableTotalsRowCommand(");
        tableResizeSource.Should().NotContain("private IWorkbookCommand BuildResizeCommand(");
    }

    [Fact]
    public void PageSetup_DelegatesChoiceMappingToSharedModel()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.PageLayout.cs"));
        var sessionSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "PageLayout",
            "PageLayoutCommandSession.cs"));

        source.Should().Contain("PageSetupDialogPlanner.PortraitRadioAutomationId");
        source.Should().Contain("PageSetupDialogPlanner.PaperSizeChoices");
        source.Should().Contain("PageSetupDialogPlanner.OverThenDownRadioAutomationId");
        source.Should().Contain("PageSetupDialogPlanner.PrintErrorValueChoices");
        source.Should().Contain("PageSetupDialogPlanner.PrintCommentChoices");
        source.Should().Contain("PageSetupDialogPlanner.ResolveChoiceLabels(");
        source.Should().Contain("PageSetupDialogPlanner.PlanSurface(sheet)");
        source.Should().Contain("PageSetupDialogSurfacePlan surface");
        source.Should().Contain("surface.ChoiceIndexes.Orientation");
        source.Should().Contain("PageSetupDialogPlanner.BuildFields(initial, new PageSetupDialogSurfaceInput");
        source.Should().Contain("PageSetupDialogModel.HeaderPresetChoices");
        source.Should().Contain("PageSetupDialogModel.FooterPresetChoices");
        source.Should().Contain("PageSetupDialogPlanner.ApplyHeaderPreset(");
        source.Should().Contain("PageSetupDialogPlanner.ApplyFooterPreset(");
        source.Should().Contain("PageSetupSubmissionPlanner.TryBuild(");
        source.Should().Contain("PageSetupDialogPlanner.PlanOpen(source)");
        source.Should().Contain("FocusOpenPlan(openPlan)");
        source.Should().Contain("PageSetupDialogPlanner.PlanInitialFocus(");
        source.Should().Contain("CreatePageLayoutCommandSession().TryPlanPageSetup(");
        sessionSource.Should().Contain("PageSetupSubmissionPlanner.TryBuild(sourceSheet, fields, requestedAction)");
        sessionSource.Should().Contain("submission.TryBuildCompositeCommandForTargets(sourceSheet, _targetSheetIds)");
        source.Should().Contain("PageSetupDialogPlanner.PlanValidationFocus(");
        source.Should().Contain("CreateValidationFocusState()");
        source.Should().Contain("PageLayoutStatusPlanner.ResolvePageSetupValidationIssue(");
        sessionSource.Should().Contain("PageLayoutStatusPlanner.PageSetupSubmission");
        source.Should().Contain("PageLayoutStatusPlanner.PlanPageBreakPreviewToggle(");
        source.Should().NotContain("PageSetupDialogModel.ChoiceIndex(");
        source.Should().NotContain("PageSetupDialogModel.ChoiceValue(");
        source.Should().NotContain(".ValueAt(orientationBox.SelectedIndex)");
        source.Should().NotContain(".IndexOf(initial.Orientation)");
        source.Should().NotContain("PageSetupDialogModel.HeaderFooterPresetIndex(");
        source.Should().NotContain("PageSetupDialogModel.HeaderFooterPresetValue(");
        source.Should().NotContain("HeaderFooterEditorPlanner.ApplyCenterPreset(");
        source.Should().NotContain("PageSetupDialogModel.TryBuildCommand(_session.ActiveSheet, fields)");
        source.Should().NotContain("ExecuteReviewCommand(plan.PageSetupCommand)");
        source.Should().NotContain("ExecuteReviewCommand(plan.HeaderFooterCommand)");
        source.Should().NotContain("UiText.Get(\"ShellLoc_PageSetupFailed\")");
        source.Should().NotContain("UiText.Get(\"ShellLoc_PageBreakPreviewOn\")");
        source.Should().NotContain("private bool ApplyPrintArea(");
        source.Should().NotContain("headerCenterBox.Text = PageSetupDialogModel.HeaderFooterPresetValue(");
        source.Should().NotContain("footerCenterBox.Text = PageSetupDialogModel.HeaderFooterPresetValue(");
        source.Should().NotContain("private static int PageSetupPresetIndex");
        source.Should().NotContain("var presetLabels = new[]");
        source.Should().NotContain("initial.PageOrder == WorksheetPageOrder.OverThenDown ? 1 : 0");
        source.Should().NotContain("WorksheetPrintErrorValue ReadErrorValue()");
        source.Should().NotContain("WorksheetPrintComments ReadComments()");
    }

    [Fact]
    public void PageSetupSheet_UsesWpfThreeColumnGridAndControlOrder()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.PageLayout.cs"));
        var start = source.IndexOf("var sheetGrid = new Grid", StringComparison.Ordinal);
        var end = source.IndexOf("var tabs = new TabControl", start, StringComparison.Ordinal);

        start.Should().BeGreaterThanOrEqualTo(0);
        end.Should().BeGreaterThan(start);
        var sheetSource = source[start..end];

        // WPF's 150px label column is a floor here (Auto + MinWidth 150), then a star field and an Auto picker column.
        sheetSource.Should().Contain("new ColumnDefinition(GridLength.Auto) { MinWidth = 150 },");
        sheetSource.Should().Contain("new ColumnDefinition(GridLength.Star),");
        sheetSource.Should().Contain("RowDefinitions = new RowDefinitions(\"Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto,Auto\")");
        sheetSource.Should().Contain("picker.Width = 24;");
        sheetSource.Should().Contain("AddSheetValue(0, printAreaBox, printAreaPicker);");
        sheetSource.Should().Contain("AddSheetValue(1, repeatRowsBox, repeatRowsPicker);");
        sheetSource.Should().Contain("AddSheetValue(2, repeatColumnsBox, repeatColumnsPicker);");
        source.Should().Contain("Margin = new Thickness(12),");

        sheetSource.IndexOf("AddSheetLabel(5, UiText.Get(\"PageSetup_PageOrder\")", StringComparison.Ordinal)
            .Should().BeLessThan(sheetSource.IndexOf("AddSheetValue(6, blackAndWhiteCheck", StringComparison.Ordinal));
        sheetSource.IndexOf("AddSheetValue(6, blackAndWhiteCheck", StringComparison.Ordinal)
            .Should().BeLessThan(sheetSource.IndexOf("AddSheetValue(7, draftQualityCheck", StringComparison.Ordinal));
        sheetSource.Should().Contain("VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden");
    }

    [Fact]
    public void HeaderFooterEditorRoute_PreservesSixPictureScopesAndUsesNamedDocking()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.PageLayout.cs"));
        var plannerSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "PageLayout",
            "HeaderFooterEditorPlanner.cs"));
        var normalizedSource = source.Replace("\r\n", "\n", StringComparison.Ordinal);

        source.Should().Contain("ShowHeaderFooterEditorDialogAsync(");
        source.Should().Contain("customHeaderButton.Click += (_, _) => RunGuarded");
        source.Should().Contain("customFooterButton.Click += (_, _) => RunGuarded");
        source.Should().Contain("openFooterTab: false");
        source.Should().Contain("openFooterTab: true");
        source.Should().Contain("SelectedIndex = openFooterTab ? 1 : 0");
        source.Should().Contain("HeaderFooterEditorState CaptureHeaderFooterEditorState()");
        source.Should().Contain("HeaderFooterEditorState.FromPageSetupFields(initial)");
        source.Should().Contain("headerPictures = edited.HeaderPictures");
        source.Should().Contain("footerPictures = edited.FooterPictures");
        source.Should().Contain("firstPageHeaderPictures = edited.FirstPageHeaderPictures");
        source.Should().Contain("firstPageFooterPictures = edited.FirstPageFooterPictures");
        source.Should().Contain("evenPageHeaderPictures = edited.EvenPageHeaderPictures");
        source.Should().Contain("evenPageFooterPictures = edited.EvenPageFooterPictures");
        source.Should().Contain("HeaderFooterEditorPlanner.BuildResult(");
        plannerSource.Should().Contain("}).PrunePicturesWithoutTokens();");
        source.Should().NotContain("HeaderPictures = HeaderFooterEditorPlanner.PrunePicturesWithoutTokens");
        source.Should().Contain("Width = 760");
        source.Should().Contain("Height = 600");
        source.Should().Contain("MinWidth = 700");
        source.Should().Contain("MinHeight = 520");
        source.Should().Contain("RowDefinitions = new RowDefinitions(\"*,Auto,Auto,Auto\")");
        source.Should().Contain("var tokenToolbar = new Border");
        source.Should().Contain("Grid.SetRow(tokenToolbar, 1);");
        source.Should().NotContain("DockPanel.SetDock(root.Children[");
        source.Should().NotContain("DockPanel.SetDock(tokenToolbar");

        var editorStart = normalizedSource.IndexOf("private async Task<HeaderFooterEditorState?> ShowHeaderFooterEditorDialogAsync", StringComparison.Ordinal);
        editorStart.Should().BeGreaterThanOrEqualTo(0);
        var editorEnd = normalizedSource.IndexOf("\n    }\n}", editorStart, StringComparison.Ordinal);
        editorEnd.Should().BeGreaterThan(editorStart);
        normalizedSource[editorStart..editorEnd].Should().NotContain(".Children[");
        source.Should().Contain("var headerPresetLabel = PageSetupLabel");
        source.Should().Contain("var headerPresetRow = new Grid");
        source.Should().Contain("var headerScroll = new ScrollViewer");
        source.Should().Contain("Grid.SetRow(headerScroll, 1);");
        source.Should().Contain("var footerPresetLabel = PageSetupLabel");
        source.Should().Contain("var footerPresetRow = new Grid");
        source.Should().Contain("var footerScroll = new ScrollViewer");
        source.Should().Contain("Grid.SetRow(footerScroll, 1);");
    }

    [Fact]
    public void HeaderFooterRibbonRoute_UsesDedicatedUndoableGroupedCommandPath()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.PageLayout.cs"));

        source.Should().Contain("private async Task ShowHeaderFooterDialogAsync()");
        source.Should().Contain("CreatePageLayoutCommandSession().PlanHeaderFooter(");
        source.Should().Contain("PlanHeaderFooter(");
        source.Should().Contain("            edited,");
        source.Should().NotContain("PageSetupCommandFactory.BuildHeaderFooterCommand(sheetId, request)");
        source.Should().NotContain("new CompositeWorkbookCommand(\"Header & Footer\", commands)");
        source.Should().NotContain("ShowPageSetupDialogAsync(openHeaderFooterTab: true)");
    }

    [Fact]
    public void PageSetupFooterActions_ValidateApplyAndRouteEachWpfFollowUp()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.PageLayout.cs"));

        source.Should().Contain("await ApplyPageSetupFieldsAsync(");
        source.Should().Contain("dialogResult.Value.RequestedAction");
        source.Should().Contain("PageSetupSubmissionPlanner.TryBuild(_session.ActiveSheet, fields, requestedAction)");
        source.Should().Contain("CreatePageLayoutCommandSession().TryPlanPageSetup(");
        source.Should().Contain("result = (fields, submission.Submission!.RequestedAction);");
        source.Should().Contain("printButton.Click += (_, _) => Accept(PageSetupDialogAction.Print);");
        source.Should().Contain("printPreviewButton.Click += (_, _) => Accept(PageSetupDialogAction.PrintPreview);");
        source.Should().Contain("optionsButton.Click += (_, _) => Accept(PageSetupDialogAction.Options);");
        source.Should().NotContain("printButton.IsEnabled = false;");
        source.Should().NotContain("printPreviewButton.IsEnabled = false;");
        source.Should().NotContain("optionsButton.IsEnabled = false;");

        var submissionIndex = source.IndexOf(
            "var build = CreatePageLayoutCommandSession().TryPlanPageSetup(",
            StringComparison.Ordinal);
        var refreshIndex = source.IndexOf("RefreshShell(status);", submissionIndex, StringComparison.Ordinal);
        var followUpIndex = source.IndexOf(
            "case PageSetupDialogFollowUpAction.ShowPrinterOptions:",
            StringComparison.Ordinal);
        submissionIndex.Should().BeGreaterThanOrEqualTo(0);
        refreshIndex.Should().BeGreaterThan(submissionIndex);
        followUpIndex.Should().BeGreaterThan(refreshIndex);
        source.Should().Contain("await ShowPrintPreviewDialogAsync();");
        source.Should().Contain("await ShowPrintDialogAsync();");
        source.Should().Contain("await ShowPageSetupPrinterOptionsAsync();");
        source.Should().Contain("case PageSetupDialogFollowUpAction.ShowPrinterOptions:");
        source.Should().Contain("case PageSetupDialogFollowUpAction.PrintPreview:");
    }

    [Fact]
    public void PageBreakActions_DelegateMenuPolicyToSharedPlanner()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.PageBreakActions.cs"));
        var mainSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var wireSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.RibbonMenuWires.cs"));

        source.Should().Contain("PageBreakDialogPlanner.BuildDefaultInput(_session.SelectedRange)");
        source.Should().Contain("PageBreakDialogPlanner.TryCreateResult(");
        source.Should().Contain("PageBreakDialogPlanner.PlanPageBreaks(");
        source.Should().Contain("CreatePageLayoutCommandSession().PlanPageBreaks(plan)");
        source.Should().Contain("CreatePageLayoutCommandSession().PlanPageBreakAction(");
        source.Should().Contain("ExecutePageLayoutCommandWithShellRefresh(plan);");
        source.Should().NotContain("private enum PageBreakAction");
        source.Should().NotContain("new SetPageBreaksCommand(");
        source.Should().NotContain("PageBreakActionPlanner.Insert(");
        source.Should().NotContain("PageBreakActionPlanner.Remove(");
        mainSource.Should().Contain("RegisterPageLayoutRibbonActions(ribbonExtraCommands)");
        mainSource.Should().NotContain("[\"Insert Page Break\"] = () => ApplyPageBreakAction(");
        mainSource.Should().NotContain("[\"Remove Page Break\"] = () => ApplyPageBreakAction(");
        mainSource.Should().NotContain("[\"Reset All Page Breaks\"] = () => ApplyPageBreakAction(");
        wireSource.Should().Contain("ApplyPageBreakAction(descriptor.PageBreakAction!.Value)");
    }

    [Fact]
    public void PageLayoutRibbonActions_RegisterSharedPresentationDescriptors()
    {
        var mainSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var wireSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.RibbonMenuWires.cs"));

        mainSource.Should().Contain("RegisterPageLayoutRibbonActions(ribbonExtraCommands)");
        wireSource.Should().Contain("PageLayoutRibbonActionPlanner.RibbonActionDescriptors");
        wireSource.Should().Contain("ShowPageSetupDialogAsync(descriptor.PageSetupOpenSource)");
        wireSource.Should().Contain("ApplyPageMarginsPreset(descriptor.MarginPreset!.Value)");
        wireSource.Should().Contain("ApplyPageOrientationPreset(descriptor.OrientationPreset!.Value)");
        wireSource.Should().Contain("ApplyPaperSizePreset(descriptor.PaperSizePreset!.Value)");
        wireSource.Should().Contain("CreatePageLayoutCommandSession().PlanMarginsPreset(preset)");
        wireSource.Should().Contain("CreatePageLayoutCommandSession().PlanOrientationPreset(preset)");
        wireSource.Should().Contain("CreatePageLayoutCommandSession().PlanPaperSizePreset(preset)");
        wireSource.Should().Contain("CreatePageLayoutCommandSession().PlanSetPrintArea(_session.SelectedRange)");
        wireSource.Should().Contain("CreatePageLayoutCommandSession().PlanClearPrintArea()");
        wireSource.Should().Contain("ExecutePageLayoutCommandWithShellRefresh(");
        wireSource.Should().NotContain("plan.Status!");

        mainSource.Should().NotContain("[\"pageLayout.printArea\"] = () => _ = ShowPageSetupDialogAsync()");
        mainSource.Should().NotContain("[\"Normal\"] = () => ApplyPageMargins(");
        mainSource.Should().NotContain("[\"Portrait\"] = () => ApplyPageOrientation(");
        mainSource.Should().NotContain("[\"Letter\"] = () => ApplyPaperSize(");
        wireSource.Should().NotContain("UiText.Get(\"RibbonWire_PrintAreaSet\")");
        wireSource.Should().NotContain("UiText.Get(\"RibbonWire_PrintAreaClearFailed\")");
    }

    [Fact]
    public void PrintPreview_DelegatesPaginationContextToSharedPresentationModel()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.PrintPreview.cs"));
        var sharedSource = File.ReadAllText(RepoFile("src", "FreeX.App.Presentation", "PageLayout", "PrintPreviewPaginationContext.cs"));
        var renderPlannerSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "PageLayout",
            "WorksheetPrintRenderPlanner.cs"));

        source.Should().Contain("PrintPreviewPaginationContext.TryCreate(");
        source.Should().Contain("AvaloniaPrintPreviewPaginationContext.TryCreate(");
        source.Should().NotContain("internal sealed class PrintPreviewPaginationContext");
        source.Should().NotContain("var plan = PagePaginationPlanner.Paginate(");
        sharedSource.Should().Contain("WorksheetPrintRenderPlanner.TryBuild(");
        renderPlannerSource.Should().Contain("ResolvePrintRanges(sheet, printRangeOverride, ignorePrintArea)");
        renderPlannerSource.Should().Contain("PagePaginationPlanner.BuildPlan(");
    }

    [Fact]
    public void WorkbookProgressStatus_DelegatesOpenAndSaveTextToSharedFormatter()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));

        source.Should().Contain("WorkbookProgressTextFormatter");
        source.Should().Contain(".FormatOpen(\"preparing\", TimeSpan.Zero, percent: null, UiText.Get)");
        source.Should().Contain("WorkbookProgressTextFormatter.FormatOpen(update, UiText.Get).Detail");
        source.Should().Contain(".FormatSave(\"preparing\", TimeSpan.Zero, percent: null, UiText.Get)");
        source.Should().Contain("WorkbookProgressTextFormatter.FormatSave(update, UiText.Get).Detail");

        source.Should().NotContain("private static string FormatOpenStatus(");
        source.Should().NotContain("private static string FormatSaveStatus(");
        source.Should().NotContain("\"Opening...\"");
        source.Should().NotContain("\"Saving...\"");
        source.Should().NotContain("\"Preparing save...\"");
        source.Should().NotContain("\"Writing file...\"");
    }

    [Fact]
    public void ZoomToSelection_DelegatesFitMathToSharedPlanner()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));

        source.Should().Contain("ZoomSelectionPlanner.CalculateFitWholePercent(");
        source.Should().NotContain("ZoomToSelectionDefaultColumnWidth");
        source.Should().NotContain("ZoomToSelectionDefaultRowHeight");
        source.Should().NotContain("CalculateZoomAxisFitPercent(");
        source.Should().NotContain("selectedCount * defaultCellPixels");
    }

    [Fact]
    public void StatusBarZoomSlider_UsesIdenticalMinMiddleMaxMarks()
    {
        var mainSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var statusBarSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.StatusBar.cs"));
        var captureSource = File.ReadAllText(RepoFile("tools", "FreeX.ParityCapture.Avalonia", "Capture", "MainWindow.ParityCapture.cs"));

        mainSource.Should().Contain("var statusZoomPlan = StatusBarZoomSliderPlanner.Build(_session.ZoomPercent);");
        mainSource.Should().Contain("_statusZoomSlider.Minimum = statusZoomPlan.MinimumSliderValue;");
        mainSource.Should().Contain("_statusZoomSlider.Maximum = statusZoomPlan.MaximumSliderValue;");
        mainSource.Should().Contain("var inputPlan = StatusBarZoomSliderPlanner.BuildInput(args.NewValue);");
        mainSource.Should().Contain("foreach (var left in zoomSliderPlan.VisualTickLefts)");
        mainSource.Should().Contain("StatusBarZoomSliderPlanner.BuildThumbPlan(");
        statusBarSource.Should().Contain("var sliderPlan = StatusBarZoomSliderPlanner.Build(rendererPlan.ZoomPercent);");
        mainSource.Should().Contain("Width = 1,");
        mainSource.Should().Contain("Height = 4,");
        mainSource.Should().NotContain("BuildStatusZoomTick(left: 60, isMiddle: true)");
        mainSource.Should().NotContain("isMiddle ? 2 : 1");
        mainSource.Should().NotContain("ZoomLevelMapper.ZoomPercentToSlider(SetWorksheetZoomCommand.MinZoomPercent)");
        mainSource.Should().NotContain("ZoomLevelMapper.SliderToZoomPercent(args.NewValue)");
        captureSource.Should().Contain("foreach (var left in new[] { 8d, 60d, 111d })");
        captureSource.Should().Contain("Canvas.SetLeft(canvas.Children[^1], 55.5);");
        captureSource.Should().NotContain("isMiddle ? 2 : 1");
    }

    [Fact]
    public void LaunchSmokeStatusValue_AllowsSharedStatusBarReadouts()
    {
        var mainSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var statusBarSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.StatusBar.cs"));
        var launchSmokeSource = File.ReadAllText(RepoFile("tools", "FreeX.Validation.Avalonia", "MacOsLaunchSmoke.cs"));

        mainSource.Should().NotContain("HasStatusBarAccessibleValue");
        launchSmokeSource.Should().Contain("HasStatusTextValue: HasStatusBarAccessibleValue(");
        launchSmokeSource.Should().Contain("params TextBlock[] selectionStatisticTexts");
        launchSmokeSource.Should().Contain("!string.IsNullOrWhiteSpace(statusText.Text) ||");
        launchSmokeSource.Should().Contain("selectionStatisticTexts.Any(text => !string.IsNullOrWhiteSpace(text.Text));");
        statusBarSource.Should().Contain("FreeXStatusBarRendererPlanner.BuildRendererPlan(model, _statusBarOptionVisibility);");
        statusBarSource.Should().Contain("_statusText.IsVisible = showTransientStatus || rendererPlan.ReadyTextVisible;");
        statusBarSource.Should().Contain("ApplySelectionStatisticReadouts(rendererPlan);");
        statusBarSource.Should().Contain("_selectionStatsPanel.IsVisible = rendererPlan.VisibleReadoutTextVisible;");
        statusBarSource.Should().Contain("AutomationProperties.SetLiveSetting(textBlock, AutomationLiveSetting.Polite);");
    }

    private static string RepoFile(params string[] parts) =>
        Path.Combine([TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx"), .. parts]);

    private static string ExtractSourceBlock(string source, string start, string end)
    {
        var startIndex = source.IndexOf(start, StringComparison.Ordinal);
        startIndex.Should().BeGreaterThanOrEqualTo(0, $"source should contain '{start}'");
        var endIndex = source.IndexOf(end, startIndex, StringComparison.Ordinal);
        endIndex.Should().BeGreaterThanOrEqualTo(0, $"source should contain '{end}' after '{start}'");
        return source[startIndex..(endIndex + end.Length)];
    }

    private static Key ToAvaloniaKey(WorkbookShortcutKey key) =>
        key switch
        {
            WorkbookShortcutKey.A => Key.A,
            WorkbookShortcutKey.Back => Key.Back,
            WorkbookShortcutKey.B => Key.B,
            WorkbookShortcutKey.C => Key.C,
            WorkbookShortcutKey.D => Key.D,
            WorkbookShortcutKey.D1 => Key.D1,
            WorkbookShortcutKey.D2 => Key.D2,
            WorkbookShortcutKey.D3 => Key.D3,
            WorkbookShortcutKey.D4 => Key.D4,
            WorkbookShortcutKey.D5 => Key.D5,
            WorkbookShortcutKey.D6 => Key.D6,
            WorkbookShortcutKey.D7 => Key.D7,
            WorkbookShortcutKey.Delete => Key.Delete,
            WorkbookShortcutKey.E => Key.E,
            WorkbookShortcutKey.F => Key.F,
            WorkbookShortcutKey.F2 => Key.F2,
            WorkbookShortcutKey.F3 => Key.F3,
            WorkbookShortcutKey.F5 => Key.F5,
            WorkbookShortcutKey.F11 => Key.F11,
            WorkbookShortcutKey.F12 => Key.F12,
            WorkbookShortcutKey.G => Key.G,
            WorkbookShortcutKey.H => Key.H,
            WorkbookShortcutKey.I => Key.I,
            WorkbookShortcutKey.Insert => Key.Insert,
            WorkbookShortcutKey.N => Key.N,
            WorkbookShortcutKey.O => Key.O,
            WorkbookShortcutKey.Oem3 => Key.Oem3,
            WorkbookShortcutKey.OemMinus => Key.OemMinus,
            WorkbookShortcutKey.OemPlus => Key.OemPlus,
            WorkbookShortcutKey.PageDown => Key.PageDown,
            WorkbookShortcutKey.PageUp => Key.PageUp,
            WorkbookShortcutKey.P => Key.P,
            WorkbookShortcutKey.R => Key.R,
            WorkbookShortcutKey.S => Key.S,
            WorkbookShortcutKey.T => Key.T,
            WorkbookShortcutKey.U => Key.U,
            WorkbookShortcutKey.V => Key.V,
            WorkbookShortcutKey.X => Key.X,
            WorkbookShortcutKey.Y => Key.Y,
            WorkbookShortcutKey.Z => Key.Z,
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, null)
        };

    private static KeyModifiers ToAvaloniaModifiers(FreeKeyModifiers modifiers)
    {
        var result = KeyModifiers.None;
        if (modifiers.HasFlag(FreeKeyModifiers.Control))
            result |= KeyModifiers.Control;
        if (modifiers.HasFlag(FreeKeyModifiers.Alt))
            result |= KeyModifiers.Alt;
        if (modifiers.HasFlag(FreeKeyModifiers.Shift))
            result |= KeyModifiers.Shift;
        if (modifiers.HasFlag(FreeKeyModifiers.Meta))
            result |= KeyModifiers.Meta;
        return result;
    }

    private static void AssertBefore(string source, string first, string second)
    {
        source.IndexOf(first, StringComparison.Ordinal)
            .Should()
            .BeLessThan(source.IndexOf(second, StringComparison.Ordinal), $"{first} should appear before {second}");
    }
}
