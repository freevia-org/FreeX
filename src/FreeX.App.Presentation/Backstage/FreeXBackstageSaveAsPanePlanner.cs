using Free.Shared.AppServices;

namespace FreeX.App.Presentation.Backstage;

public sealed record FreeXBackstageSaveAsPanePlan(
    string TitleKey,
    string BrowseLabelKey,
    string RecentLocationsLabelKey,
    string? CurrentFileName,
    IReadOnlyList<string> RecentFolders);

/// <summary>Builds the renderer-neutral Save As surface from the workbook and recent-file history.</summary>
public static class FreeXBackstageSaveAsPanePlanner
{
    public const string BrowseAutomationId = "BackstageSaveAsBrowseButton";
    public const string RecentLocationsAutomationId = "BackstageSaveAsRecentLocations";

    public static string RecentFolderAutomationId(int index) => $"BackstageSaveAsRecentFolder{index + 1}";

    public static FreeXBackstageSaveAsPanePlan Build(
        string? currentPath,
        IReadOnlyList<RecentFileEntry> recentFiles)
    {
        ArgumentNullException.ThrowIfNull(recentFiles);

        var folders = new List<string>();
        var seen = new HashSet<string>(OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal);
        foreach (var entry in recentFiles)
        {
            if (string.IsNullOrWhiteSpace(entry.Path))
                continue;

            var folder = Path.GetDirectoryName(entry.Path);
            if (!string.IsNullOrWhiteSpace(folder) && seen.Add(folder))
                folders.Add(folder);
            if (folders.Count == 6)
                break;
        }

        return new FreeXBackstageSaveAsPanePlan(
            "MainWindow_Text_SaveAs",
            "GetData_BrowseButton",
            "MainWindow_Text_Recent",
            string.IsNullOrWhiteSpace(currentPath) ? null : Path.GetFileName(currentPath),
            folders);
    }
}
