using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Threading;
using Free.Shared.AppServices;
using FreeP.App.Avalonia;

namespace FreeP.App.Avalonia.Tests;

internal static class HeadlessMainWindow
{
    private static readonly System.Threading.AsyncLocal<WindowScope?> CurrentScope = new();

    internal sealed class WindowScope : IDisposable
    {
        private readonly WindowScope? _previous;
        private readonly List<MainWindow> _windows = new();

        internal WindowScope()
        {
            Dispatcher.UIThread.VerifyAccess();
            _previous = CurrentScope.Value;
            CurrentScope.Value = this;
        }

        internal void Track(MainWindow window)
        {
            _windows.Add(window);
            window.Closed += (_, _) => _windows.Remove(window);
        }

        internal async Task CloseAsync()
        {
            Dispatcher.UIThread.VerifyAccess();
            foreach (var window in _windows.ToArray())
                await CloseWindowAsync(window);
        }

        public void Dispose() => CurrentScope.Value = _previous;
    }

    internal static async Task CloseWindowAsync(MainWindow window)
    {
        Dispatcher.UIThread.VerifyAccess();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        EventHandler handler = (_, _) => closed.TrySetResult();
        window.Closed += handler;
        try
        {
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(15));
        }
        finally
        {
            window.Closed -= handler;
        }
    }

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
        CurrentScope.Value?.Track(window);
        return window;
    }
}
