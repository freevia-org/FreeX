using Free.Shared.AppServices;

namespace FreeX.App.Presentation.Backstage;

public sealed record FreeXBackstageSaveAsFolder(string Path, bool IsCurrentFolder, string AutomationId);

public sealed record FreeXBackstageSaveAsPanePlan(
    string TitleKey,
    string BrowseLabelKey,
    string BrowseAutomationId,
    string CurrentFolderSectionKey,
    string RecentFoldersSectionKey,
    string FolderListAutomationId,
    string NoFoldersKey,
    string EmptyStateAutomationId);

/// <summary>
/// Excel's File &gt; Save As page: a Browse button that opens the Save As dialog, the current
/// workbook's folder, then recent folders. Choosing a folder opens the same dialog started in that
/// folder. Cloud locations (OneDrive, Add a Place) are out of scope. F12 keeps opening the dialog
/// directly, as in Excel.
/// </summary>
public static class FreeXBackstageSaveAsPanePlanner
{
    public const string BrowseAutomationId = "BackstageSaveAsBrowseButton";
    public const string FolderAutomationIdPrefix = "BackstageSaveAsFolder";
    public const int MaximumRecentFolders = 20;

    public static FreeXBackstageSaveAsPanePlan Build() =>
        new(
            TitleKey: "MainWindow_Text_SaveAs",
            BrowseLabelKey: "GetData_BrowseButton",
            BrowseAutomationId: BrowseAutomationId,
            CurrentFolderSectionKey: "Backstage_SaveAs_CurrentFolder",
            RecentFoldersSectionKey: "Backstage_SaveAs_RecentFolders",
            FolderListAutomationId: "BackstageSaveAsFolderList",
            NoFoldersKey: "Backstage_Open_NoRecentFolders",
            EmptyStateAutomationId: "BackstageSaveAsEmptyState");

    /// <summary>
    /// The current workbook's folder (when it has been saved and still exists) followed by the folders
    /// of recent workbooks, without duplicates.
    /// </summary>
    public static IReadOnlyList<FreeXBackstageSaveAsFolder> BuildFolders(
        string? currentFilePath,
        IEnumerable<RecentFileEntry> recentFiles,
        Func<string, bool>? filePathExists = null,
        Func<string, bool>? folderExists = null)
    {
        ArgumentNullException.ThrowIfNull(recentFiles);
        folderExists ??= Directory.Exists;

        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var seen = new HashSet<string>(comparer);
        var folders = new List<FreeXBackstageSaveAsFolder>();

        var currentFolder = string.IsNullOrWhiteSpace(currentFilePath)
            ? null
            : Path.GetDirectoryName(currentFilePath);
        if (!string.IsNullOrWhiteSpace(currentFolder) && folderExists(currentFolder) && seen.Add(currentFolder))
            folders.Add(new FreeXBackstageSaveAsFolder(currentFolder, true, FolderAutomationIdPrefix + "Current"));

        var recentCount = 0;
        foreach (var recent in FreeXBackstageOpenPanePlanner.BuildRecentFolders(recentFiles, null, filePathExists))
        {
            if (recentCount >= MaximumRecentFolders)
                break;
            if (!seen.Add(recent.Path))
                continue;

            recentCount++;
            folders.Add(new FreeXBackstageSaveAsFolder(recent.Path, false, FolderAutomationIdPrefix + recentCount));
        }

        return folders;
    }
}
