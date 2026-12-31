using Avalonia.Platform.Storage;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    // Keep the storage item alive while its document is open so macOS can retain access.
    private readonly List<IStorageItem> _nativeFileAccess = [];

    // The first selection follows File > Open's existing save/discard gate. Subsequent
    // selections get their own windows, and each successful open retains its access item.
    internal async Task<bool> OpenDialogFilesAsync(
        IReadOnlyList<IStorageItem> files, Func<IEnumerable<MainWindow>> windows,
        Func<MainWindow>? createSibling = null,
        Func<MainWindow, IStorageItem, Task<bool>>? openFile = null)
    {
        var usedOwner = false;
        var openedAny = false;
        for (var index = 0; index < files.Count; index++)
        {
            var item = files[index];
            if (item is IStorageFile && item.TryGetLocalPath() is { } path
                && FindNativeFileWindow(windows(), path) is { } existing)
            {
                existing.Activate();
                item.Dispose();
                usedOwner = true;
                openedAny = true;
                continue;
            }

            MainWindow? sibling = null;
            try
            {
                var target = this;
                if (usedOwner)
                {
                    sibling = createSibling?.Invoke()
                        ?? new MainWindow([], _options, _optionsStore, suppressStartupRecoveryOffer: true);
                    sibling.Show();
                    target = sibling;
                }
                usedOwner = true;
                var opened = openFile is null
                    ? await target.OpenNativeFileAsync(item, fromOpenDialog: true, replaceCurrent: true)
                    : await openFile(target, item);
                if (opened)
                {
                    openedAny = true;
                    continue;
                }
                sibling?.Close();
            }
            catch (Exception exception)
            {
                item.Dispose();
                sibling?.Close();
                System.Diagnostics.Trace.TraceError("FreeW file open failed: {0}", exception);
            }

            // Cancellation or failure stops the batch without opening the remaining files.
            for (var remaining = index + 1; remaining < files.Count; remaining++)
                files[remaining].Dispose();
            break;
        }
        return openedAny;
    }

    internal async Task<bool> OpenNativeFileAsync(IStorageItem item, bool fromOpenDialog = false, bool replaceCurrent = false)
    {
        var path = item is IStorageFile ? item.TryGetLocalPath() : null;
        if (string.IsNullOrWhiteSpace(path))
        {
            item.Dispose();
            await _fileWorkflow.ShowFileCommandErrorAsync("Open", new IOException(
                "The selected file is not available as a local path."));
            return false;
        }

        if (FindNativeFileWindow([this], path) is not null)
        {
            Activate();
            item.Dispose();
            return true;
        }

        // Open in a separate window whenever the current document contains work.
        if (!replaceCurrent && (_fileWorkflow.IsDirty || _fileWorkflow.CurrentPath is not null))
        {
            var window = new MainWindow([], _options, _optionsStore, suppressStartupRecoveryOffer: true);
            window.Show();
            var openedInWindow = await window.OpenNativeFileAsync(item, fromOpenDialog);
            if (!openedInWindow) window.Close();
            return openedInWindow;
        }

        Activate();
        var opened = fromOpenDialog
            ? await _fileCommands.OpenSelectedPathAsync(path)
            : await _fileCommands.OpenNativePathAsync(path);
        if (opened)
        {
            ReleaseNativeFileAccess(null, EventArgs.Empty);
            _nativeFileAccess.Add(item);
            Closed += ReleaseNativeFileAccess;
        }
        else
            item.Dispose();
        return opened;
    }

    internal static MainWindow? FindNativeFileWindow(IEnumerable<MainWindow> windows, string path)
    {
        var identity = CanonicalNativePath(path);
        if (identity is null) return null;
        return windows.FirstOrDefault(window => window._fileWorkflow.CurrentPath is { } current
            && string.Equals(CanonicalNativePath(current), identity,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
    }

    private static string? CanonicalNativePath(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root)) return null;
            var resolved = root;
            foreach (var segment in full[root.Length..].Split(
                [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
            {
                var candidate = Path.Combine(resolved, segment);
                // On case insensitive macOS volumes, use the actual directory entry spelling.
                if (OperatingSystem.IsMacOS() && Directory.Exists(resolved)
                    && (File.Exists(candidate) || Directory.Exists(candidate)))
                {
                    var entries = Directory.EnumerateFileSystemEntries(resolved)
                        .Where(entry => string.Equals(Path.GetFileName(entry), segment, StringComparison.OrdinalIgnoreCase))
                        .ToArray();
                    var exact = entries.FirstOrDefault(entry => string.Equals(Path.GetFileName(entry), segment, StringComparison.Ordinal));
                    if (exact is not null) candidate = exact;
                    else if (entries.Length == 1) candidate = entries[0];
                }

                FileSystemInfo entryInfo = Directory.Exists(candidate)
                    ? new DirectoryInfo(candidate) : new FileInfo(candidate);
                resolved = entryInfo.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? candidate;
            }
            return resolved;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private void ReleaseNativeFileAccess(object? sender, EventArgs args)
    {
        foreach (var item in _nativeFileAccess) item.Dispose();
        _nativeFileAccess.Clear();
        Closed -= ReleaseNativeFileAccess;
    }
}
