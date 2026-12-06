using Free.Shared.AppServices;
using Free.Shared.Shell;

namespace FreeX.App.Presentation.Backstage;

public enum FreeXBackstageOpenLocationId
{
    Recent,
    Browse
}

public enum FreeXBackstageOpenTabId
{
    Workbooks,
    Folders
}

public sealed record FreeXBackstageOpenTabDescriptor(
    FreeXBackstageOpenTabId Id,
    string LabelKey,
    string AutomationId);

public sealed record FreeXBackstageRecentFolder(string Path, string AutomationId);

public sealed record FreeXBackstageOpenLocationDescriptor(
    FreeXBackstageOpenLocationId Id,
    string LabelKey,
    string AutomationId);

public sealed record FreeXBackstageOpenPanePlan(
    string TitleKey,
    string RecentSectionKey,
    string SearchAutomationNameKey,
    string FolderSearchAutomationNameKey,
    IReadOnlyList<FreeXBackstageOpenLocationDescriptor> Locations,
    IReadOnlyList<FreeXBackstageOpenTabDescriptor> Tabs);

public static class FreeXBackstageOpenPanePlanner
{
    public static string? ResolveEmptyStateKey(bool hasFilter, int rowCount)
    {
        if (rowCount > 0)
            return null;

        return hasFilter
            ? "Backstage_Home_NoMatchingWorkbooks"
            : "Backstage_Home_NoRecentWorkbooks";
    }

    public static string? ResolveEmptyStateKey(FreeXBackstageOpenTabId tab, bool hasFilter, int rowCount)
    {
        if (rowCount > 0)
            return null;

        if (hasFilter)
            return tab == FreeXBackstageOpenTabId.Folders
                ? "Backstage_Open_NoMatchingFolders"
                : "Backstage_Home_NoMatchingWorkbooks";

        return tab == FreeXBackstageOpenTabId.Folders
            ? "Backstage_Open_NoRecentFolders"
            : "Backstage_Home_NoRecentWorkbooks";
    }

    public static IReadOnlyList<FreeXBackstageRecentFolder> BuildRecentFolders(
        IEnumerable<RecentFileEntry> recentFiles,
        string? filter,
        Func<string, bool>? filePathExists = null)
    {
        ArgumentNullException.ThrowIfNull(recentFiles);

        var normalizedFilter = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);
        var folders = new List<FreeXBackstageRecentFolder>();
        foreach (var file in BackstageRecentFileListPlanner.Build(recentFiles, null, filePathExists).AllItems)
        {
            var folder = file.Directory;
            if (string.IsNullOrWhiteSpace(folder) ||
                normalizedFilter is not null && !folder.Contains(normalizedFilter, StringComparison.OrdinalIgnoreCase) ||
                !seen.Add(folder))
            {
                continue;
            }

            folders.Add(new FreeXBackstageRecentFolder(folder, $"BackstageOpenRecentFolder{folders.Count + 1}"));
        }

        return folders;
    }

    public static FreeXBackstageOpenPanePlan Build() => new(
        "MainWindow_Text_Open",
        "MainWindow_Text_Recent",
        "MainWindow_AutomationName_SearchRecentFiles",
        "Backstage_Open_SearchFolders",
        [
            new(FreeXBackstageOpenLocationId.Recent, "MainWindow_Text_Recent", "BackstageOpenRecentLocation"),
            new(FreeXBackstageOpenLocationId.Browse, "GetData_BrowseButton", "BackstageOpenBrowseButton"),
        ],
        [
            new(FreeXBackstageOpenTabId.Workbooks, "Backstage_Open_Workbooks", "BackstageOpenWorkbooksTab"),
            new(FreeXBackstageOpenTabId.Folders, "Backstage_Open_Folders", "BackstageOpenFoldersTab"),
        ]);
}
