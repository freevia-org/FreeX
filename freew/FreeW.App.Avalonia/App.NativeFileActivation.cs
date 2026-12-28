using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Free.Shared.AppServices;
using FreeW.App.Presentation.Options;

namespace FreeW.App.Avalonia;

public sealed partial class App
{
    private readonly SemaphoreSlim _nativeFileActivationGate = new(1, 1);

    private async Task HandleNativeActivationAsync(ActivatedEventArgs args)
    {
        if (args is not FileActivatedEventArgs { Kind: ActivationKind.File } fileArgs)
            return;

        try
        {
            await _nativeFileActivationGate.WaitAsync();
            try
            {
                if (!Dispatcher.UIThread.CheckAccess())
                {
                    await Dispatcher.UIThread.InvokeAsync(() => OpenNativeFilesAsync(fileArgs.Files));
                    return;
                }
                await OpenNativeFilesAsync(fileArgs.Files);
            }
            finally { _nativeFileActivationGate.Release(); }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError("FreeW file activation failed: {0}", exception);
        }
    }

    internal async Task OpenNativeFilesAsync(IReadOnlyList<IStorageItem> files, MainWindow? dialogOwner = null)
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            foreach (var file in files) file.Dispose();
            return;
        }

        if (dialogOwner is not null)
        {
            await dialogOwner.OpenDialogFilesAsync(files, () => desktop.Windows.OfType<MainWindow>());
            return;
        }

        foreach (var item in files)
        {
            if (item is IStorageFile && item.TryGetLocalPath() is { } path
                && MainWindow.FindNativeFileWindow(desktop.Windows.OfType<MainWindow>(), path) is { } existing)
            {
                existing.Activate();
                item.Dispose();
                continue;
            }

            var owner = desktop.Windows.OfType<MainWindow>().FirstOrDefault(window => window.IsActive)
                ?? desktop.Windows.OfType<MainWindow>().FirstOrDefault(window => window.IsVisible);
            var target = owner ?? new MainWindow([], null, ApplicationOptionsStore<FreeWOptions>.Create(),
                suppressStartupRecoveryOffer: true);
            if (owner is null) target.Show();
            try
            {
                await target.OpenNativeFileAsync(item);
            }
            catch (Exception exception)
            {
                item.Dispose();
                System.Diagnostics.Trace.TraceError("FreeW file activation failed: {0}", exception);
            }
        }
    }
}
