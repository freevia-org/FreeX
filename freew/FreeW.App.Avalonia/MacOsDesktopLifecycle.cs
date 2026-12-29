namespace FreeW.App.Avalonia;

/// <summary>Serializes a quit request through the normal, cancellable document close path.</summary>
internal sealed class MacOsDesktopLifecycle<T>(
    Func<IReadOnlyList<T>> getDocuments,
    Func<T, Task<bool>> tryClose,
    Func<Task> shutdown,
    SemaphoreSlim activationGate) where T : notnull
{
    private Task? _quit;
    private readonly object _quitLock = new();

    // Publish the task before starting work: even a yielded continuation can run
    // before an async method's returned task is assigned.
    internal Task RequestQuitAsync()
    {
        TaskCompletionSource completion;
        lock (_quitLock)
        {
            if (_quit is not null)
                return _quit;
            completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _quit = completion.Task;
        }
        _ = CompleteQuitAsync(completion);
        return completion.Task;
    }

    private async Task CompleteQuitAsync(TaskCompletionSource completion)
    {
        Exception? error = null;
        try
        {
            await QuitCoreAsync();
        }
        catch (Exception ex)
        {
            error = ex;
        }
        lock (_quitLock)
        {
            _quit = null;
            if (error is OperationCanceledException canceled)
                completion.TrySetCanceled(canceled.CancellationToken);
            else if (error is not null)
                completion.TrySetException(error);
            else
                completion.TrySetResult();
        }
    }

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
