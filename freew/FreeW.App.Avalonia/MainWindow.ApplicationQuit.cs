namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    internal async Task<bool> TryCloseForApplicationQuitAsync()
    {
        var closed = false;
        void OnClosed(object? sender, EventArgs args) => closed = true;

        Closed += OnClosed;
        try
        {
            Close();
            if (closed)
                return true;

            // Closing cancels synchronously while the existing dirty-document workflow runs.
            var pending = _closeCoordinator.PendingClose;
            if (pending is null)
                return false;

            await pending;
            return closed;
        }
        finally
        {
            Closed -= OnClosed;
        }
    }
}
