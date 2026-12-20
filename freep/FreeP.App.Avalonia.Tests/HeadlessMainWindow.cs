using System;
using System.IO;
using System.Threading.Tasks;
using Free.Shared.AppServices;
using FreeP.App.Avalonia;

namespace FreeP.App.Avalonia.Tests;

internal static class HeadlessMainWindow
{
    internal static Func<RecentFilesStore> IsolatedRecentStore()
    {
        var path = Path.Combine(Path.GetTempPath(), "FreeP-headless-" + Guid.NewGuid().ToString("N"), "recent.json");
        return () => RecentFilesStore.Load(path);
    }

    internal static MainWindow Create()
    {
        // Never consult the user's recovery or recent-file state in ordinary window tests.
        var path = Path.Combine(Path.GetTempPath(), "FreeP-headless-" + Guid.NewGuid().ToString("N"), "recent.json");
        var window = new MainWindow(
            Array.Empty<string>(),
            loadRecentFilesStore: () => RecentFilesStore.Load(path),
            promptSaveChangesAsync: _ => Task.FromResult(SaveChangesPrompt.DontSave),
            suppressStartupRecoveryOffer: true);
        window.Closed += (_, _) =>
        {
            var directory = Path.GetDirectoryName(path)!;
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        };
        return window;
    }
}
