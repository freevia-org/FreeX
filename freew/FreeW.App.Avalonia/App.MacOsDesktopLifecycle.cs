using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace FreeW.App.Avalonia;

public sealed partial class App
{
    private MacOsDesktopLifecycle<MainWindow>? _macOsLifecycle;

    private void OnMacOsShutdownRequested(object? sender, ShutdownRequestedEventArgs args)
    {
        if (sender is not IClassicDesktopStyleApplicationLifetime desktop)
            return;

        // Avalonia's native macOS delegate expects an immediate answer. Cancel this attempt
        // and reissue shutdown only after the document workflows have completed.
        args.Cancel = true;
        _macOsLifecycle ??= new MacOsDesktopLifecycle<MainWindow>(
            () => desktop.Windows.OfType<MainWindow>().ToArray(),
            window => window.TryCloseForApplicationQuitAsync(),
            () =>
            {
                desktop.Shutdown();
                return Task.CompletedTask;
            },
            _nativeFileActivationGate);
        AvaloniaUiTaskGuard.Run(_macOsLifecycle.RequestQuitAsync);
    }

    private void ReopenMacOsDocumentWindow()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return;

        MacOsDocumentReopen.Open(
            desktop.Windows.OfType<MainWindow>().ToArray(),
            window => window.IsActive,
            window => window.IsVisible,
            () => CreateNativeDocumentWindow(desktop),
            window => window.Show(),
            window =>
            {
                if (window.WindowState == WindowState.Minimized)
                    window.WindowState = WindowState.Normal;
                window.Activate();
            });
    }
}
