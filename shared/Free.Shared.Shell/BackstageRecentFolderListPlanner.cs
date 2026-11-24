using Free.Shared.AppServices;
using Free.Shared.IO;

namespace Free.Shared.Shell;

public sealed record BackstageRecentFolderViewModel(
    string Path,
    string FolderName,
    string LastOpenedText);

public static class BackstageRecentFolderListPlanner
{
    public static IReadOnlyList<BackstageRecentFolderViewModel> Build(
        IEnumerable<RecentFileEntry> entries,
        string? filter,
        Func<string, bool>? pathExists = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var recentFiles = BackstageRecentFileListPlanner.Build(entries, filter: null, pathExists).AllItems;
        var comparison = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        var folders = new HashSet<string>(comparison);
        var result = new List<BackstageRecentFolderViewModel>();
        var normalizedFilter = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();

        // Recent files are already ordered newest first, so the first file in each folder
        // supplies the folder's latest-opened label and the final ordering.
        foreach (var file in recentFiles)
        {
            if (!FilePathPolicy.TryGetDirectoryName(file.Path, out var folder) || !folders.Add(folder))
                continue;

            var folderName = GetFolderName(folder);
            if (normalizedFilter is not null &&
                !folderName.Contains(normalizedFilter, StringComparison.OrdinalIgnoreCase) &&
                !folder.Contains(normalizedFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            result.Add(new BackstageRecentFolderViewModel(folder, folderName, file.LastOpenedText));
        }

        return result;
    }

    private static string GetFolderName(string path)
    {
        var trimmed = path.TrimEnd('/', '\\');
        var separator = trimmed.LastIndexOfAny(['/', '\\']);
        return separator >= 0 && separator < trimmed.Length - 1
            ? trimmed[(separator + 1)..]
            : path;
    }
}
