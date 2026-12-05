using System.Linq;
using Avalonia.Threading;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private void InstallInitialEditorFocus()
    {
        Opened += (_, _) => QueueEditorFocusIfMissing();
        Activated += (_, _) => QueueEditorFocusIfMissing();
    }

    private void QueueEditorFocusIfMissing() => Dispatcher.UIThread.Post(() =>
    {
        // Activation can precede attachment/layout. Wait for the live surface, and never
        // replace a user's toolbar focus or move focus away from a startup dialog.
        if (!IsVisible || !IsActive || FocusManager?.GetFocusedElement() is not null
            || OwnedWindows.Any(window => window.IsVisible))
            return;

        ResolveFindDialogEditor()?.Focus();
    }, DispatcherPriority.Background);
}
