using FluentAssertions;
using Free.Shared.AppServices;
using FreeX.App.Presentation.Backstage;

namespace FreeX.App.Presentation.Tests.Backstage;

public sealed class FreeXBackstageSaveAsPanePlannerTests
{
    [Fact]
    public void Build_DescribesExcelsSaveAsPage()
    {
        var plan = FreeXBackstageSaveAsPanePlanner.Build();

        plan.TitleKey.Should().Be("MainWindow_Text_SaveAs");
        plan.BrowseAutomationId.Should().Be("BackstageSaveAsBrowseButton");
        plan.CurrentFolderSectionKey.Should().Be("Backstage_SaveAs_CurrentFolder");
        plan.RecentFoldersSectionKey.Should().Be("Backstage_SaveAs_RecentFolders");
    }

    [Fact]
    public void BuildFolders_PutsTheCurrentFolderFirst_ThenRecentFoldersWithoutDuplicates()
    {
        var entries = new[]
        {
            Recent(Path.Combine("Work", "Budget.xlsx"), 1),
            Recent(Path.Combine("Home", "Taxes.xlsx"), 2),
            Recent(Path.Combine("Home", "Older.xlsx"), 3),
        };

        var folders = FreeXBackstageSaveAsPanePlanner.BuildFolders(
            Path.Combine("Work", "Current.xlsx"),
            entries,
            filePathExists: _ => true,
            folderExists: _ => true);

        folders.Select(folder => (folder.Path, folder.IsCurrentFolder)).Should().Equal(
            ("Work", true),
            ("Home", false));
        folders.Select(folder => folder.AutomationId).Should().Equal(
            "BackstageSaveAsFolderCurrent",
            "BackstageSaveAsFolder1");
    }

    [Fact]
    public void BuildFolders_SkipsTheCurrentFolderForUnsavedOrMovedWorkbooks()
    {
        var entries = new[] { Recent(Path.Combine("Home", "Taxes.xlsx"), 1) };

        FreeXBackstageSaveAsPanePlanner.BuildFolders(null, entries, _ => true, _ => true)
            .Should().ContainSingle().Which.IsCurrentFolder.Should().BeFalse();
        FreeXBackstageSaveAsPanePlanner.BuildFolders(Path.Combine("Gone", "Book.xlsx"), entries, _ => true, _ => false)
            .Select(folder => folder.Path).Should().Equal("Home");
        FreeXBackstageSaveAsPanePlanner.BuildFolders(null, [], _ => true, _ => true).Should().BeEmpty();
    }

    [Fact]
    public void SaveAsRailEntry_IsAPane_WhileTheSaveAsCommandStillForcesTheDialog()
    {
        var entry = FreeXBackstageNavigationPlanner.Build().Single(entry => entry.AutomationId == "BackstageSaveAsButton");
        entry.Kind.Should().Be(FreeXBackstageNavigationEntryKind.Pane);
        entry.Pane.Should().Be(FreeXBackstagePaneId.SaveAs);
        entry.KeyTip.Should().Be("A");

        // F12 and the native Save As menu keep running this workflow straight to the dialog.
        var workflow = FreeXBackstageFlowPlanner.BuildCommandWorkflow(FreeXBackstageCommandId.SaveAs);
        workflow.ForcesSaveAsDialog.Should().BeTrue();
        workflow.OpensNativeFileDialog.Should().BeTrue();
    }

    private static RecentFileEntry Recent(string path, int minutesAgo) => new()
    {
        Path = path,
        LastOpened = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo),
    };
}
