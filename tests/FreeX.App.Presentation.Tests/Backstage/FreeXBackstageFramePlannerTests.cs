using FluentAssertions;
using FreeX.App.Presentation.Backstage;

namespace FreeX.App.Presentation.Tests.Backstage;

public sealed class FreeXBackstageFramePlannerTests
{
    [Fact]
    public void Build_ComposesNavigationWithPaneFlowsAndCommandWorkflows()
    {
        var plan = FreeXBackstageFramePlanner.Build();

        plan.Entries.Select(entry => entry.Kind)
            .Should().Equal(FreeXBackstageNavigationPlanner.Build().Select(entry => entry.Kind));

        var home = plan.Entries.Single(entry => entry.PaneFlow?.Pane == FreeXBackstagePaneId.Home);
        home.StableId.Should().Be("freex.backstage.pane.home");
        home.Navigation.AutomationId.Should().Be(FreeXBackstageNavigationPlanner.HomePaneAutomationId);
        home.PaneFlow!.RefreshGreeting.Should().BeTrue();
        home.PaneFlow.ResetRecentTab.Should().BeTrue();
        home.CommandWorkflow.Should().BeNull();

        // Excel: File > New lands on a template-selection page instead of creating a workbook at once.
        var newPane = plan.Entries.Single(entry => entry.PaneFlow?.Pane == FreeXBackstagePaneId.New);
        newPane.StableId.Should().Be("freex.backstage.pane.new");
        newPane.Navigation.AutomationId.Should().Be(FreeXBackstageNavigationPlanner.NewPaneAutomationId);
        newPane.Navigation.AutomationId.Should().Be("BackstageNewButton");
        newPane.Navigation.KeyTip.Should().Be("N");
        newPane.CommandWorkflow.Should().BeNull();
        plan.Entries.Should().NotContain(entry => entry.CommandWorkflow != null
            && entry.CommandWorkflow.Command == FreeXBackstageCommandId.New);

        var open = plan.Entries.Single(entry => entry.PaneFlow?.Pane == FreeXBackstagePaneId.Open);
        open.StableId.Should().Be("freex.backstage.pane.open");
        open.Navigation.AutomationId.Should().Be(FreeXBackstageNavigationPlanner.OpenPaneAutomationId);
        open.PaneFlow!.RefreshRecentFiles.Should().BeTrue();
        open.CommandWorkflow.Should().BeNull();

        var print = plan.Entries.Single(entry => entry.PaneFlow?.Pane == FreeXBackstagePaneId.Print);
        print.PaneFlow!.ResetPrintPreviewSettings.Should().BeTrue();
        print.PaneFlow.RefreshPrintOptions.Should().BeTrue();
        print.PaneFlow.FocusTarget.Should().Be(FreeXBackstagePaneFocusTarget.PrintNowButton);

        // Excel: File > Save As lands on a page (Browse + folders); F12 keeps the dialog route.
        var saveAs = plan.Entries.Single(entry => entry.PaneFlow?.Pane == FreeXBackstagePaneId.SaveAs);
        saveAs.StableId.Should().Be("freex.backstage.pane.saveas");

        plan.Entries.Single(entry => entry.CommandWorkflow?.Command == FreeXBackstageCommandId.Feedback)
            .StableId.Should().Be("freex.backstage.command.feedback");
        saveAs.Navigation.AutomationId.Should().Be("BackstageSaveAsButton");
        saveAs.CommandWorkflow.Should().BeNull();
        FreeXBackstageFlowPlanner.BuildCommandWorkflow(FreeXBackstageCommandId.SaveAs)
            .ForcesSaveAsDialog.Should().BeTrue();
    }

    [Fact]
    public void Build_ExposesLanguageInvariantPaneSelectionTargets()
    {
        var selection = FreeXBackstageFramePlanner.Build().Selection;

        selection.DefaultPane.Should().Be(FreeXBackstagePaneId.Home);
        selection.DefaultPaneAutomationId.Should().Be(FreeXBackstageNavigationPlanner.HomePaneAutomationId);
        selection.For(FreeXBackstagePaneId.Home).Should().Be(FreeXBackstageNavigationPlanner.HomePaneAutomationId);
        selection.For(FreeXBackstagePaneId.New).Should().Be(FreeXBackstageNavigationPlanner.NewPaneAutomationId);
        selection.For(FreeXBackstagePaneId.Open).Should().Be(FreeXBackstageNavigationPlanner.OpenPaneAutomationId);
        selection.For(FreeXBackstagePaneId.SaveAs).Should().Be(FreeXBackstageNavigationPlanner.SaveAsPaneAutomationId);
        selection.For(FreeXBackstagePaneId.Info).Should().Be(FreeXBackstageNavigationPlanner.InfoPaneAutomationId);
        selection.For(FreeXBackstagePaneId.Print).Should().Be(FreeXBackstageNavigationPlanner.PrintPaneAutomationId);
    }

    [Fact]
    public void Build_LeavesDividersWithoutPaneOrCommandPolicy()
    {
        var dividers = FreeXBackstageFramePlanner.Build().Entries
            .Where(entry => entry.Kind == FreeXBackstageNavigationEntryKind.Divider);

        dividers.Should().OnlyContain(entry =>
            entry.StableId == null &&
            entry.PaneFlow == null &&
            entry.CommandWorkflow == null);
    }
}
