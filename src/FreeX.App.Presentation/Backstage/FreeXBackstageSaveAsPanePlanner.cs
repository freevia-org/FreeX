using Free.Shared.AppServices;
using Free.Shared.IO;

using FileFormatDescriptor = Free.Shared.IO.FileFormatDescriptor;

namespace FreeX.App.Presentation.Backstage;

public sealed record FreeXBackstageSaveAsFileTypeOption(
    string DisplayName,
    string Extension,
    int FilterIndex);

public sealed record FreeXBackstageSaveAsPanePlan(
    string TitleKey,
    string BrowseLabelKey,
    string RecentLocationsLabelKey,
    string SuggestedFileName,
    IReadOnlyList<string> RecentFolders,
    IReadOnlyList<FreeXBackstageSaveAsFileTypeOption> FileTypes,
    int DefaultFileTypeIndex);

/// <summary>Builds the renderer-neutral Save As surface from the workbook and recent-file history.</summary>
public static class FreeXBackstageSaveAsPanePlanner
{
    public const string BrowseAutomationId = "BackstageSaveAsBrowseButton";
    public const string RecentLocationsAutomationId = "BackstageSaveAsRecentLocations";

    public static string RecentFolderAutomationId(int index) => $"BackstageSaveAsRecentFolder{index + 1}";

    public static FreeXBackstageSaveAsPanePlan Build(
        string? currentPath,
        IReadOnlyList<RecentFileEntry> recentFiles,
        string suggestedFileName,
        IEnumerable<FileFormatDescriptor> saveFormats,
        string defaultExtension)
    {
        ArgumentNullException.ThrowIfNull(recentFiles);
        ArgumentNullException.ThrowIfNull(saveFormats);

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

        var formats = saveFormats
            .Where(format => format.CanSave)
            .Select((format, index) => new FreeXBackstageSaveAsFileTypeOption(
                format.FormatName,
                FileDialogFilterBuilder.NormalizeExtension(format.Extension),
                index + 1))
            .ToArray();
        var normalizedDefault = FileDialogFilterBuilder.NormalizeExtension(defaultExtension);
        var defaultType = Array.FindIndex(
            formats,
            format => string.Equals(format.Extension, normalizedDefault, StringComparison.OrdinalIgnoreCase));

        return new FreeXBackstageSaveAsPanePlan(
            "MainWindow_Text_SaveAs",
            "GetData_BrowseButton",
            "MainWindow_Text_Recent",
            string.IsNullOrWhiteSpace(suggestedFileName)
                ? Path.GetFileName(currentPath ?? "")
                : suggestedFileName,
            folders,
            formats,
            defaultType < 0 ? 0 : defaultType);
    }
}
