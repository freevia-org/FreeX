using System;
using System.IO;
using System.Text;
using Avalonia.Native.Interop;
using Avalonia.Platform.Storage;

namespace Avalonia.Native.UnitTests;

/// <summary>
/// Test-only access to the actual packaged managed Native storage provider. The interop
/// recorder models acquisition/release; it never loads AppKit or grants OS permissions.
/// </summary>
public sealed class FreeXStorageBookmarkGateway : IDisposable
{
    private readonly StorageProviderApi _api;
    private readonly RecordingStorageProvider _native;

    public FreeXStorageBookmarkGateway(string localPath, bool sandboxEnabled = true, Action? onScopeOpen = null)
    {
        var uri = new Uri(Path.GetFullPath(localPath));
        _native = new RecordingStorageProvider(uri, onScopeOpen);
        _api = new StorageProviderApi(_native, sandboxEnabled);
        // Only picker methods need a native top level. Bookmark operations do not use it.
        Provider = new StorageProviderImpl(null!, _api);
        // Exercise the real package's encoder rather than copying its opaque bookmark format.
        Bookmark = _api.SaveBookmark(uri) ?? throw new InvalidOperationException("Synthetic bookmark encoding failed.");
    }

    public IStorageProvider Provider { get; }
    public string Bookmark { get; }
    public int NativeOpenCalls => _native.OpenCalls;
    public int NativeCloseCalls => _native.CloseCalls;
    public int NativeActiveScopes => _native.ActiveScopes;
    public int NativeResolveCalls => _native.ResolveCalls;
    public bool IsScopeActive => NativeActiveScopes > 0;

    public void Dispose() => _api.Dispose();

    private sealed unsafe class RecordingStorageProvider(Uri resolvedUri, Action? onScopeOpen)
        : NativeCallbackBase, IAvnStorageProvider
    {
        private const string Payload = "synthetic-storage-bookmark";

        public int OpenCalls { get; private set; }
        public int CloseCalls { get; private set; }
        public int ActiveScopes { get; private set; }
        public int ResolveCalls { get; private set; }

        public IAvnString SaveBookmarkToBytes(IAvnString fileUri, void** error)
        {
            RequireUri(fileUri);
            if (error != null)
                *error = null;
            return new AvnString(Payload);
        }

        public IAvnString ReadBookmarkFromBytes(void* bytes, int length)
        {
            if (Encoding.UTF8.GetString((byte*)bytes, length) != Payload)
                throw new InvalidOperationException("Unexpected synthetic bookmark payload.");
            ResolveCalls++;
            return new AvnString(resolvedUri.AbsoluteUri);
        }

        public int OpenSecurityScope(IAvnString fileUri)
        {
            RequireUri(fileUri);
            OpenCalls++;
            onScopeOpen?.Invoke();
            ActiveScopes++;
            return 1;
        }

        public void CloseSecurityScope(IAvnString fileUri)
        {
            RequireUri(fileUri);
            CloseCalls++;
            ActiveScopes--;
        }

        public void ReleaseBookmark(IAvnString fileUri) => RequireUri(fileUri);

        public IAvnString TryResolveFileReferenceUri(IAvnString fileUri)
        {
            RequireUri(fileUri);
            return new AvnString(resolvedUri.AbsoluteUri);
        }

        public void SelectFolderDialog(IAvnTopLevel parentTopLevel, IAvnSystemDialogEvents events,
            int allowMultiple, string title, string initialPath) => throw UnexpectedPicker();

        public void OpenFileDialog(IAvnTopLevel parentTopLevel, IAvnSystemDialogEvents events,
            int allowMultiple, string title, string initialDirectory, string initialFile,
            IAvnFilePickerFileTypes filters) => throw UnexpectedPicker();

        public void SaveFileDialog(IAvnTopLevel parentTopLevel, IAvnSystemDialogEvents events,
            string title, string initialDirectory, string initialFile,
            IAvnFilePickerFileTypes filters) => throw UnexpectedPicker();

        private void RequireUri(IAvnString fileUri)
        {
            if (fileUri.String != resolvedUri.AbsoluteUri)
                throw new InvalidOperationException("The actual provider used an unexpected scope URI.");
        }

        private static InvalidOperationException UnexpectedPicker() =>
            new("Bookmark lifetime tests must not invoke a native picker.");
    }
}
