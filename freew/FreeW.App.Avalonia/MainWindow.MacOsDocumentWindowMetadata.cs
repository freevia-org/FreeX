using Avalonia.Threading;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private MacOsDocumentWindowMetadataRefresh? _macOsDocumentWindowMetadata;

    private void OpenMacOsDocumentWindowMetadata()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        _macOsDocumentWindowMetadata = new(
            new MacOsDocumentWindowMetadata(new MacOsDocumentWindowMetadataSink()),
            () =>
            {
                var handle = TryGetPlatformHandle();
                return (handle?.HandleDescriptor, handle?.Handle ?? 0, _fileWorkflow.CurrentPath, _fileWorkflow.IsDirty);
            },
            action => new MetadataRetryTimer(action));
        RefreshMacOsDocumentWindowMetadata();
    }

    private void RefreshMacOsDocumentWindowMetadata()
    {
        if (_macOsDocumentWindowMetadata is null)
            return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(RefreshMacOsDocumentWindowMetadata);
            return;
        }

        _macOsDocumentWindowMetadata?.Refresh();
    }

    // Extended client decorations can hide the native title-bar proxy even when the
    // NSWindow has a represented URL. AppKit controls that presentation.
    private sealed class MetadataRetryTimer : IDisposable
    {
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(150) };
        private readonly EventHandler _tick;

        internal MetadataRetryTimer(Action action)
        {
            _tick = (_, _) => action();
            _timer.Tick += _tick;
            _timer.Start();
        }

        public void Dispose()
        {
            _timer.Stop();
            _timer.Tick -= _tick;
        }
    }

    private void CloseMacOsDocumentWindowMetadata()
    {
        _macOsDocumentWindowMetadata?.Close();
        _macOsDocumentWindowMetadata = null;
    }
}
