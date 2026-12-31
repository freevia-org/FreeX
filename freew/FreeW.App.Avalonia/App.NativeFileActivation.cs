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
        var fileArgs = args as FileActivatedEventArgs;
        if (!(OperatingSystem.IsMacOS() && args.Kind == ActivationKind.Reopen) &&
            args is not FileActivatedEventArgs { Kind: ActivationKind.File })
            return;

        try
        {
            await _nativeFileActivationGate.WaitAsync();
            try
            {
                async Task HandleOnUiThreadAsync()
                {
                    if (args.Kind == ActivationKind.Reopen)
                        ReopenMacOsDocumentWindow();
                    else if (fileArgs is not null)
                        await OpenNativeFilesAsync(fileArgs.Files);
                }

                if (!Dispatcher.UIThread.CheckAccess())
                    await Dispatcher.UIThread.InvokeAsync(HandleOnUiThreadAsync);
                else
                    await HandleOnUiThreadAsync();
            }
            finally { _nativeFileActivationGate.Release(); }
        }
        catch (Exception exception)
        {
            System.Diagnostics.Trace.TraceError("FreeW file activation failed: {0}", exception);
        }
    }

    private static MainWindow CreateNativeDocumentWindow(IClassicDesktopStyleApplicationLifetime desktop)
    {
        var window = new MainWindow([], null, ApplicationOptionsStore<FreeWOptions>.Create(),
            suppressStartupRecoveryOffer: true);
        desktop.MainWindow = window;
        return window;
    }

    internal async Task<bool> OpenNativeFilesAsync(IReadOnlyList<IStorageItem> files, MainWindow? dialogOwner = null)
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            foreach (var file in files) file.Dispose();
            return false;
        }

        if (dialogOwner is not null)
        {
            return await dialogOwner.OpenDialogFilesAsync(files, () => desktop.Windows.OfType<MainWindow>());
        }

        var openedAny = false;
        foreach (var item in files)
        {
            if (item is IStorageFile && item.TryGetLocalPath() is { } path
                && MainWindow.FindNativeFileWindow(desktop.Windows.OfType<MainWindow>(), path) is { } existing)
            {
                existing.Activate();
                item.Dispose();
                openedAny = true;
                continue;
            }

            var owner = desktop.Windows.OfType<MainWindow>().FirstOrDefault(window => window.IsActive)
                ?? desktop.Windows.OfType<MainWindow>().FirstOrDefault(window => window.IsVisible);
            var target = owner ?? CreateNativeDocumentWindow(desktop);
            if (owner is null) target.Show();
            try
            {
                openedAny |= await target.OpenNativeFileAsync(item);
            }
            catch (Exception exception)
            {
                item.Dispose();
                System.Diagnostics.Trace.TraceError("FreeW file activation failed: {0}", exception);
            }
        }
        return openedAny;
    }
}
