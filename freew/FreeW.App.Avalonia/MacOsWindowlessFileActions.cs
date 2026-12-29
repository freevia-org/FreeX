namespace FreeW.App.Avalonia;

/// <summary>Routes application-menu actions without replacing an existing document window.</summary>
internal static class MacOsWindowlessFileActions
{
    internal static async Task ExecuteAsync<T>(
        bool open,
        Func<T?> resolveWindow,
        Func<T> createWindow,
        Action<T> showWindow,
        Action<T> newInWindow,
        Func<T, Task<bool>> openInWindow,
        Func<T, bool> isPristine,
        Func<T, Task<bool>> closeWindow) where T : class
    {
        var existing = resolveWindow();
        if (existing is not null)
        {
            if (open)
                await openInWindow(existing);
            else
                newInWindow(existing);
            return;
        }

        var window = createWindow();
        showWindow(window);
        if (!open)
            return; // A newly created window already contains a blank document.

        var selected = false;
        try
        {
            selected = await openInWindow(window);
        }
        finally
        {
            // The picker is asynchronous. Never discard work performed while it was open.
            if (!selected && isPristine(window))
                await closeWindow(window);
        }
    }
}
