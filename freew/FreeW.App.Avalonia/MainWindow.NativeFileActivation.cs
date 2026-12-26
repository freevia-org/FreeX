using Avalonia.Platform.Storage;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    // Keep the storage item alive while its document is open so macOS can retain access.
    private readonly List<IStorageItem> _nativeFileAccess = [];

    internal async Task OpenNativeFileAsync(IStorageItem item)
    {
        var path = item is IStorageFile ? item.TryGetLocalPath() : null;
        if (string.IsNullOrWhiteSpace(path))
        {
            item.Dispose();
            await _fileWorkflow.ShowFileCommandErrorAsync("Open", new IOException(
                "The selected file is not available as a local path."));
            return;
        }

        if (_fileWorkflow.CurrentPath is { } current
            && string.Equals(Path.GetFullPath(current), Path.GetFullPath(path), StringComparison.Ordinal))
        {
            Activate();
            item.Dispose();
            return;
        }

        // Open in a separate window whenever the current document contains work.
        if (_fileWorkflow.IsDirty || _fileWorkflow.CurrentPath is not null)
        {
            var window = new MainWindow([], _options, _optionsStore, suppressStartupRecoveryOffer: true);
            window.Show();
            await window.OpenNativeFileAsync(item);
            return;
        }

        Activate();
        if (await _fileCommands.OpenSelectedPathAsync(path))
        {
            _nativeFileAccess.Add(item);
            Closed += ReleaseNativeFileAccess;
        }
        else
            item.Dispose();
    }

    private void ReleaseNativeFileAccess(object? sender, EventArgs args)
    {
        foreach (var item in _nativeFileAccess) item.Dispose();
        _nativeFileAccess.Clear();
        Closed -= ReleaseNativeFileAccess;
    }
}
