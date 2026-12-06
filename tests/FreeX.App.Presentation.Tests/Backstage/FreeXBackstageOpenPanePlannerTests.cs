using FluentAssertions;
using Free.Shared.AppServices;
using FreeX.App.Presentation.Backstage;

namespace FreeX.App.Presentation.Tests.Backstage;

public sealed class FreeXBackstageOpenPanePlannerTests
{
    [Fact]
    public void Build_ExposesRecentAndBrowseLocationsWithWorkbookAndFolderTabs()
    {
        var plan = FreeXBackstageOpenPanePlanner.Build();

        plan.SearchAutomationNameKey.Should().Be("MainWindow_AutomationName_SearchRecentFiles");
        plan.Locations.Select(location => location.Id).Should().Equal(
            FreeXBackstageOpenLocationId.Recent,
            FreeXBackstageOpenLocationId.Browse);
        plan.Tabs.Select(tab => tab.Id).Should().Equal(
            FreeXBackstageOpenTabId.Workbooks,
            FreeXBackstageOpenTabId.Folders);
        plan.FolderSearchAutomationNameKey.Should().Be("Backstage_Open_SearchFolders");
    }

    [Theory]
    [InlineData(FreeXBackstageOpenTabId.Workbooks, false, 0, "Backstage_Home_NoRecentWorkbooks")]
    [InlineData(FreeXBackstageOpenTabId.Workbooks, true, 0, "Backstage_Home_NoMatchingWorkbooks")]
    [InlineData(FreeXBackstageOpenTabId.Workbooks, false, 1, null)]
    [InlineData(FreeXBackstageOpenTabId.Workbooks, true, 1, null)]
    [InlineData(FreeXBackstageOpenTabId.Folders, false, 0, "Backstage_Open_NoRecentFolders")]
    [InlineData(FreeXBackstageOpenTabId.Folders, true, 0, "Backstage_Open_NoMatchingFolders")]
    [InlineData(FreeXBackstageOpenTabId.Folders, false, 1, null)]
    [InlineData(FreeXBackstageOpenTabId.Folders, true, 1, null)]
    public void ResolveEmptyStateKey_DistinguishesEmptyHistoryFromNoSearchMatches(
        FreeXBackstageOpenTabId tab,
        bool hasFilter,
        int rowCount,
        string? expected)
    {
        FreeXBackstageOpenPanePlanner.ResolveEmptyStateKey(tab, hasFilter, rowCount).Should().Be(expected);
    }

    [Fact]
    public void BuildRecentFolders_DeduplicatesDirectoriesAndFiltersByFolderPath()
    {
        var entries = new[]
        {
            Recent(Path.Combine("Work", "Finance", "Budget.xlsx"), 3),
            Recent(Path.Combine("Work", "Finance", "Forecast.xlsx"), 2),
            Recent(Path.Combine("Work", "Archive", "Notes.xlsx"), 1),
        };

        var allFolders = FreeXBackstageOpenPanePlanner.BuildRecentFolders(entries, filter: null);
        allFolders.Select(folder => folder.Path).Should().BeEquivalentTo(
            Path.Combine("Work", "Finance"),
            Path.Combine("Work", "Archive"));
        allFolders.Select(folder => folder.AutomationId).Should().OnlyHaveUniqueItems();

        var searchedFolders = FreeXBackstageOpenPanePlanner.BuildRecentFolders(entries, "archive");
        searchedFolders.Select(folder => folder.Path).Should().Equal(Path.Combine("Work", "Archive"));
        FreeXBackstageOpenPanePlanner.BuildRecentFolders(entries, "Budget.xlsx").Should().BeEmpty(
            "the folder search matches directory paths, not workbook filenames");
    }

    [Fact]
    public void BuildRecentFolders_ExcludesFilesThatAreNotAvailable()
    {
        var entries = new[]
        {
            Recent(Path.Combine("Work", "Available", "Budget.xlsx"), 2),
            Recent(Path.Combine("Work", "Missing", "Forecast.xlsx"), 1),
        };

        var folders = FreeXBackstageOpenPanePlanner.BuildRecentFolders(
            entries,
            filter: null,
            filePathExists: path => !path.Contains("Forecast", StringComparison.Ordinal));

        folders.Select(folder => folder.Path).Should().Equal(Path.Combine("Work", "Available"));
    }

    private static RecentFileEntry Recent(string path, int minutesAgo) => new()
    {
        Path = path,
        LastOpened = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo),
    };
}
