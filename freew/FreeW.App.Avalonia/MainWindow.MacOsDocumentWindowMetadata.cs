using Avalonia.Threading;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private MacOsDocumentWindowMetadata? _macOsDocumentWindowMetadata;

    private void OpenMacOsDocumentWindowMetadata()
    {
        if (!OperatingSystem.IsMacOS())
            return;
        _macOsDocumentWindowMetadata = new(new MacOsDocumentWindowMetadataSink());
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

        var handle = TryGetPlatformHandle();
        _macOsDocumentWindowMetadata?.Update(handle?.HandleDescriptor, handle?.Handle ?? 0,
            _fileWorkflow.CurrentPath, _fileWorkflow.IsDirty);
    }

    private void CloseMacOsDocumentWindowMetadata()
    {
        _macOsDocumentWindowMetadata?.Close();
        _macOsDocumentWindowMetadata = null;
    }
}
