using System.IO;

using FluentAssertions;

namespace FreeX.App.Avalonia.Tests;

public sealed class AvaloniaChartQuickCommandSourceTests
{
    [Fact]
    public void ChartFormatTextTabQuickCommands_UseSharedCatalogAndPlanner()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartFormatTextTabs.cs"));
        var workflowSource = File.ReadAllText(RepoFile(
            "src",
            "FreeX.App.Presentation",
            "Charts",
            "Editing",
            "ChartCommandWorkflowPlanner.cs"));

        source.Should().Contain("ChartQuickCommandCatalog.ComboSeries");
        source.Should().Contain("ChartQuickCommandCatalog.ChartTitleColor");
        source.Should().Contain("ChartQuickCommandCatalog.DataLabelTextColor");
        source.Should().Contain("ChartQuickCommandCatalog.SeriesDash");
        source.Should().Contain("ChartQuickCommandCatalog.SeriesMarkerSize");
        source.Should().Contain("ChartQuickCommandCatalog.SecondaryAxisSeries");
        source.Should().Contain("private void ExecuteChartQuickCommand(");
        source.Should().Contain("ChartCommandWorkflowPlanner.PlanQuickCommand(");
        source.Should().Contain("_session.ExecuteRepeatableCommandPreservingSelection(");
        source.Should().NotContain("ChartQuickCommandPlanner.CanApply(");
        source.Should().Contain("ChartCommandWorkflowPlanner.PlanSecondaryAxisForSeries(");
        source.Should().NotContain("ChartQuickCommandPlanner.Plan(");
        workflowSource.Should().Contain("ChartQuickCommandPlanner.CanApply(chart, command.Command, seriesIndex)");
        workflowSource.Should().Contain("ChartQuickCommandPlanner.Plan(chart, command.Command, seriesIndex, pointIndex)");
        source.Should().Contain("GetSelectedChartElement(chart)");
        source.Should().Contain("!ChartQuickCommandPlanner.IsSeriesIndexInRange(chart, element.SeriesIndex)");
        source.Should().Contain("ChartWorkflowTargetPolicy.SelectedOrFirst, command, element.SeriesIndex");
        source.Should().Contain("ChartWorkflowUnsupportedStatus(ChartWorkflowCommandCatalog.ComboChart)");
        source.Should().Contain("ChartWorkflowUnsupportedStatus(ChartWorkflowCommandCatalog.FormatDataSeries)");
        source.Should().Contain("ChartQuickUnsupportedStatus(command)");

        source.Should().NotContain("ChartQuickFormatCycler.");
        source.Should().NotContain("UiText.Get(\"ChartLoc_ComboChartsNeed\")");
        source.Should().NotContain("UiText.Get(\"ChartLoc_NoDataSeriesToFormat\")");
        source.Should().NotContain("UiText.Get(\"ChartLoc_MarkersAvailableOn\")");
        source.Should().NotContain("new ChartLayoutOptions(");
        source.Should().NotContain("\"Chart Title Color\"");
        source.Should().NotContain("\"Combo Chart Series\"");
        source.Should().NotContain("\"Series Dash\"");
    }

    [Fact]
    public void ComboChartRibbonRoute_MatchesWpfImmediateToggle()
    {
        var contextualSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ContextualTabs.cs"));
        var quickSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartFormatTextTabs.cs"));

        contextualSource.Should().Contain("[\"Combo Chart\"] = CycleChartCombo");
        contextualSource.Should().NotContain("[\"Combo Chart\"] = () => RunGuarded(ShowChartComboDialog)");
        quickSource.Should().Contain("private void CycleChartCombo()");
        quickSource.Should().Contain("ChartQuickCommandCatalog.ComboToggle");
    }

    [Fact]
    public void SeriesColorRibbonRoute_MatchesWpfFullSeriesFormatDialog()
    {
        var source = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ContextualTabs.cs"));

        source.Should().Contain("[\"Series Color\"] = () => RunGuarded(ShowChartSeriesFormatDialog)");
        source.Should().Contain("[\"Series Width\"] = CycleChartSeriesWidth");
        var quickSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartFormatTextTabs.cs"));
        quickSource.Should().Contain("ChartQuickCommandCatalog.SeriesWidth");
        source.Should().NotContain("[\"Series Color\"] = () => RunGuarded(ShowChartSeriesColorDialog)");
        var dialogSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartFormatDialogs.cs"));
        dialogSource.Should().Contain("ChartSeriesFormatPlanner");
    }

    [Fact]
    public void SecondaryAxisSeriesRibbonRoute_UsesWpfSharedQuickCommand()
    {
        var contextualSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ContextualTabs.cs"));
        var quickSource = File.ReadAllText(RepoFile("src", "FreeX.App.Avalonia", "MainWindow.ChartFormatTextTabs.cs"));
        var definitionSource = File.ReadAllText(RepoFile(
            "src", "FreeX.Ribbon.Definitions", "FreeXRibbonDefinition.cs"));

        contextualSource.Should().Contain("[\"Secondary Axis Series\"] = CycleChartSecondaryAxisSeries");
        quickSource.Should().Contain("private void CycleChartSecondaryAxisSeries()");
        quickSource.Should().Contain("ChartQuickCommandCatalog.SecondaryAxisSeries");
        quickSource.Should().Contain("MainWindowMessage_ChartSecondaryAxisUnsupported");
        definitionSource.Should().Contain(".Medium(\"Secondary Axis Series\", \"Secondary Axis Series\"");
    }

    private static string RepoFile(params string[] parts) =>
        Path.Combine([TestWorkspaceFileLocator.FindDirectoryContainingFileFromBaseDirectory("FreeX.slnx"), .. parts]);
}
