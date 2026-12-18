using System.IO;

using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

public sealed class AvaloniaPrintPreviewSourceTests
{
    [Fact]
    public void PrintPreview_DelegatesSettingsSurfaceChoicesToSharedPresentationPlanners()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.PrintPreview.cs"));

        source.Should().Contain("PrintPreviewSurfacePlanner.CreateTopToolbarPlan(");
        source.Should().Contain("PrintPreviewSurfacePlanner.CreateDocumentToolbarPlan(");
        source.Should().Contain("PrintPreviewSurfacePlanner.CreateFindBarPlan(");
        source.Should().Contain("PrintPreviewSurfacePlanner.CreateSettingsRailPlan(");
        source.Should().Contain("PrintPreviewSettingsTextResolver");
        source.Should().Contain("Content = topToolbarPlan.PrintButtonText");
        source.Should().Contain("Header = plan.CloseButtonText");
        source.Should().Contain("AutomationProperties.SetAutomationId(overflowButton, PrintPreviewDialogPlanner.CloseButtonAutomationId)");
        source.Should().Contain("CreatePreviewToolbarButton(documentToolbarPlan.NavigationButtons[0])");
        source.Should().Contain("AutomationProperties.SetAutomationId(button, plan.AutomationId)");
        source.Should().Contain("CreatePreviewChoiceComboBox(plan.ChoiceComboWidth, printWhatOptions, plan.Settings.PrintWhatSelectedIndex)");
        source.Should().Contain("var printWhatOptions = plan.Settings.PrintWhatOptions;");
        source.Should().Contain("AvaloniaPrintPreviewPaginationContext.TryCreateWorkbook(");
        source.Should().NotContain("DisableUnsupportedPrintWhatScopes");
        source.Should().Contain("CreatePreviewChoiceComboBox(plan.ChoiceComboWidth, plan.Settings.SidesOptions, plan.Settings.SidesSelectedIndex)");
        source.Should().Contain("CreatePreviewChoiceComboBox(plan.ChoiceComboWidth, plan.Settings.CollationOptions, plan.Settings.CollationSelectedIndex)");
        source.Should().Contain("CreatePreviewChoiceComboBox(plan.ChoiceComboWidth, plan.Settings.OrientationOptions, plan.Settings.OrientationSelectedIndex)");
        source.Should().Contain("CreatePreviewChoiceComboBox(plan.ChoiceComboWidth, plan.Settings.PaperSizeOptions, plan.Settings.PaperSizeSelectedIndex)");
        source.Should().Contain("CreatePreviewChoiceComboBox(plan.ChoiceComboWidth, plan.Settings.MarginOptions, plan.Settings.MarginsSelectedIndex)");
        source.Should().Contain("CreatePreviewChoiceComboBox(plan.ChoiceComboWidth, plan.Settings.ScalingOptions, plan.Settings.ScalingSelectedIndex)");
        source.Should().Contain("RenderPreviewInstructions(canvas, painting.Instructions, workbook)");
        source.Should().Contain("embedded chart object blocks");
        source.Should().Contain("IsChecked = plan.Settings.PrintGridlines");
        source.Should().Contain("Content = plan.PrintHeadingsText");
        source.Should().Contain("IsChecked = plan.Settings.PrintHeadings");
        source.Should().Contain("IsEnabled = plan.Settings.IgnorePrintAreaEnabled");
        source.Should().Contain("Func<int, Control>? externalPageViewFactory = null");
        source.Should().Contain("externalPageViewFactory?.Invoke(pageIndex)");
        source.Should().Contain("AvaloniaRibbonIcons.BuildMonochrome");
        source.Should().Contain("PrintPreviewSurfacePlanner.DocumentToolbarChrome");
        source.Should().Contain("CreateDocumentToolbarIcon(RibbonCommandIconKind.Print");
        source.Should().Contain("PrintPreviewSurfacePlanner.ParityClientWidth");
        source.Should().Contain("PrintPreviewSurfacePlanner.ParityClientHeight");
        source.Should().Contain("HorizontalAlignment = AvaloniaHorizontalAlignment.Left");
        source.Should().Contain("PrintPreviewSurfacePlanner.PreviewPageLeftPadding");
        source.Should().Contain("ScrollBarVisibility.Auto");
        source.Should().Contain("CreateFindNavigationButton");
        source.Should().Contain("Width = plan.BoxWidth");
        source.Should().Contain("Height = plan.BoxHeight");
        source.Should().Contain("Height = plan.BarHeight");
        source.Should().Contain("Margin = new Thickness(plan.BoxLeftOffset, plan.BoxTopOffset, 0, 0)");
        source.Should().Contain("Margin = new Thickness(0, 0, 0, plan.BarBottomGap)");
        source.Should().Contain("foreach (var optionPlan in plan.Options)");
        source.Should().Contain("ToggleType = MenuItemToggleType.CheckBox");
        source.Should().Contain("dropDownButton.ContextMenu = optionsMenu");
        source.Should().Contain("optionsMenu.Open(dropDownButton)");
        source.Should().Contain("AvaloniaContextMenuChrome.Apply(optionsMenu");
        source.Should().Contain("\"PrintPreviewFindOptionsButton\"");
        source.Should().Contain("backward, getFindOptions())");
        source.Should().Contain("boxGrid.Children.Add(previous)");
        source.Should().Contain("boxGrid.Children.Add(next)");
        source.Should().NotContain("ColumnDefinitions(\"240,Auto,Auto,*\")");
        // WPF DocumentViewer find box: #6D6D6D italic placeholder inside an #A0A0A0 frame. The Fluent
        // template's own placeholder is drawn at 0.5 opacity, so the overlay owns the placeholder.
        source.Should().Contain("Foreground = Brush(109, 109, 109)");
        source.Should().Contain("BorderBrush = Brush(160, 160, 160)");
        source.Should().Contain("Text = plan.PlaceholderText");
        source.Should().NotContain("PlaceholderForeground = Brush(96, 96, 96)");
        source.Should().NotContain("PlaceholderText = plan.PlaceholderText");
        source.Should().Contain("new MenuFlyout { Items = { overflowItem } }");
        source.Should().Contain("toolbar.Children.AddRange(controls)");

        source.Should().NotContain("PrintPreviewText(\"PrintPreview_PrintWhatActiveSheets\"");
        source.Should().NotContain("PrintPreviewText(\"PrintPreview_SidesOneSided\"");
        source.Should().NotContain("PrintPreviewText(\"PrintPreview_CollatedOption\"");
        source.Should().NotContain("PrintPreviewText(\"PrintPreview_CopiesSectionLabel\"");
        source.Should().NotContain("PrintPreviewText(\"PrintPreview_PageSetupButton\"");
        source.Should().NotContain("PrintPreviewText(\"PrintPreview_PrintButton\"");
        source.Should().NotContain("PrintPreviewText(\"PrintPreview_CloseButton\"");
        source.Should().NotContain("CreatePreviewComboBox(183, \"Portrait\")");
        source.Should().NotContain("CreatePreviewComboBox(183, \"A4\")");
        source.Should().NotContain("CreatePreviewComboBox(183, \"Narrow\")");
        source.Should().NotContain("CreatePreviewComboBox(82, \"100%\")");
        source.Should().NotContain("AlignCellTextLeft");
        source.Should().NotContain("drawing objects / charts on the page (the page-content model omits them by design)");
    }

    [Fact]
    public void PrintPreview_MatchesWpfDocumentViewerPaperAndSurround()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.PrintPreview.cs"));

        source.Should().Contain("private static readonly IBrush PrintPreviewSurfaceBackground = Brush(240, 240, 240);");
        source.Should().NotContain("PrintPreviewSurfaceBackground = Brush(82, 86, 92)");
        source.Should().Contain("Foreground = Brush(92, 92, 92)");
        source.Should().Contain("Background = Brushes.White");
        source.Should().NotContain("PrintPreviewCapturePage");
        source.Should().NotContain("BuildPreviewParityPageView");
    }

    [Fact]
    public void ParityCapture_UsesTheSharedPrintPreviewFixtureInsteadOfLiveWorksheetPagination()
    {
        var source = File.ReadAllText(RepoFile("tools", "FreeX.ParityCapture.Avalonia", "Capture", "MainWindow.ParityCapture.cs"));
        var shipping = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.PrintPreview.cs"));

        source.Should().Contain("PrintPreviewParityFixture.Pages");
        source.Should().Contain("ShowPrintPreviewDialogAsync(");
        source.Should().Contain("BuildPrintPreviewParityPageView");
        source.Should().Contain("BorderBrush = Brushes.Black");
        source.Should().Contain("OffsetX = 4");
        source.Should().Contain("OffsetY = 4");
        source.Should().Contain("Color = Color.FromArgb(89, 0, 0, 0)");
        shipping.Should().NotContain("SeedPrintPreviewParityReport");
        shipping.Should().NotContain("PrintPreviewParityFixture");
    }

    private static string RepoFile(params string[] parts) =>
        TestWorkspaceFileLocator.Find(parts);
}
