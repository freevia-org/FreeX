using Avalonia.Platform.Storage;
using Free.Shared.AppServices;
using FreeX.App.Presentation.Backstage;
using FreeX.App.Services;

namespace FreeX.App.Avalonia;

internal sealed record PersonalTemplatesLibraryResult(
    PersonalTemplatesLocation? Location,
    IReadOnlyList<FreeXBackstageTemplateEntry> Templates,
    bool Unavailable = false,
    bool Canceled = false);

/// <summary>Directory-specific public storage APIs. The workbook file-bookmark reader must not
/// receive folder tokens. Each enumeration/open reacquires its own exact-directory owned lease.</summary>
internal static class PersonalTemplatesFolderLibrary
{
    public static async Task<PersonalTemplatesLibraryResult> ChooseAsync(IStorageProvider provider, string title)
    {
        IReadOnlyList<IStorageFolder> selected = [];
        try
        {
            if (!provider.CanPickFolder)
                return new(null, [], Unavailable: true);
            selected = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
            });
            if (selected.Count == 0)
                return new(null, [], Canceled: true);
            var folder = selected[0];
            if (!folder.CanBookmark || !PersonalTemplatesLocation.TryCreate(
                    folder.TryGetLocalPath(), await folder.SaveBookmarkAsync(), out var location))
                return new(null, [], Unavailable: true);
            return await ReadAsync(provider, location!);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new(null, [], Unavailable: true);
        }
        finally
        {
            foreach (var folder in selected)
                folder.Dispose();
        }
    }

    public static async Task<PersonalTemplatesLibraryResult> ReadAsync(
        IStorageProvider provider, PersonalTemplatesLocation location)
    {
        try
        {
            using var folder = await OpenExactFolderAsync(provider, location);
            if (folder is null)
                return new(null, [], Unavailable: true);
            var files = new List<string>();
            await foreach (var item in folder.GetItemsAsync())
            {
                using (item)
                {
                    if (item is IStorageFile &&
                        PersonalTemplatesLocation.TryNormalizePath(item.TryGetLocalPath(), out var path) &&
                        IsDirectTemplateChild(location, path))
                        files.Add(path);
                }
            }
            var templates = FreeXBackstageNewPanePlanner.BuildPersonalTemplates([location.LocalPath!], _ => files);
            return new(location, templates);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new(null, [], Unavailable: true);
        }
    }

    public static async Task<bool> OpenTemplateAsync(
        IStorageProvider provider, PersonalTemplatesLocation location, string path, Func<IStorageFile, Task> openAsync)
    {
        try
        {
            if (!PersonalTemplatesLocation.TryNormalizePath(path, out var normalized) ||
                !IsDirectTemplateChild(location, normalized))
                return false;
            using var folder = await OpenExactFolderAsync(provider, location);
            if (folder is null)
                return false;
            using var item = await folder.GetFileAsync(Path.GetFileName(normalized));
            if (item is null || !PathsMatch(item.TryGetLocalPath(), normalized))
                return false;
            // Hiding/detaching the pane cannot dispose this local lease before the actual open settles.
            await openAsync(item);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }
    }

    private static async Task<IStorageBookmarkFolder?> OpenExactFolderAsync(
        IStorageProvider provider, PersonalTemplatesLocation location)
    {
        var folder = await provider.OpenFolderBookmarkAsync(location.BookmarkPayload!);
        if (folder is not null && !PathsMatch(folder.TryGetLocalPath(), location.LocalPath!))
        {
            folder.Dispose();
            return null;
        }
        return folder;
    }

    private static bool IsDirectTemplateChild(PersonalTemplatesLocation location, string path) =>
        FreeXBackstageNewPanePlanner.IsTemplatePath(path) &&
        PathsMatch(Path.GetDirectoryName(path), location.LocalPath!);

    private static bool PathsMatch(string? actual, string expected) =>
        PersonalTemplatesLocation.TryNormalizePath(actual, out var normalized) &&
        PlatformPathIdentityComparer.Current.Equals(normalized, expected);
}
