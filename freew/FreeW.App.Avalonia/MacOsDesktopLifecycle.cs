namespace FreeW.App.Avalonia;

/// <summary>Serializes a quit request through the normal, cancellable document close path.</summary>
internal sealed class MacOsDesktopLifecycle<T>(
    Func<IReadOnlyList<T>> getDocuments,
    Func<T, Task<bool>> tryClose,
    Func<Task> shutdown,
    SemaphoreSlim activationGate) where T : notnull
{
    private Task? _quit;

    // Called on the UI thread. Repeated native quit requests share the same operation.
    internal Task RequestQuitAsync() => _quit ??= QuitCoreAsync();

    private async Task QuitCoreAsync()
    {
        // ShutdownRequested is synchronous. Leave the native callback before closing windows.
        await Task.Yield();
        await activationGate.WaitAsync();
        try
        {
            var closed = new HashSet<T>();
            while (true)
            {
                // A new document can be opened while a save prompt is showing.
                var remaining = getDocuments().Where(document => !closed.Contains(document)).ToArray();
                if (remaining.Length == 0)
                    break;
                foreach (var document in remaining)
                {
                    if (!await tryClose(document))
                        return;
                    closed.Add(document);
                }
            }

            // Shutdown() is forced in Avalonia. It is safe only after every document closed.
            await shutdown();
        }
        finally
        {
            activationGate.Release();
            _quit = null;
        }
    }
}

internal static class MacOsDocumentReopen
{
    internal static void Open<T>(
        IReadOnlyList<T> windows,
        Func<T, bool> isActive,
        Func<T, bool> isVisible,
        Func<T> create,
        Action<T> show,
        Action<T> activate) where T : class
    {
        var window = windows.FirstOrDefault(isActive)
            ?? windows.FirstOrDefault(isVisible)
            ?? windows.FirstOrDefault()
            ?? create();
        if (!isVisible(window))
            show(window);
        activate(window);
    }
}
