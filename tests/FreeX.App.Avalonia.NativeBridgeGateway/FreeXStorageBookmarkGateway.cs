using System;
using System.Collections.Generic;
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

    public FreeXStorageBookmarkGateway(string localPath, bool sandboxEnabled = true, Action? onScopeOpen = null,
        string? nativeResolvedUri = null, Func<int, bool>? scopeOpenBehavior = null)
    {
        var uri = new Uri(Path.GetFullPath(localPath));
        _native = new RecordingStorageProvider(nativeResolvedUri ?? uri.AbsoluteUri, onScopeOpen, scopeOpenBehavior);
        _api = new StorageProviderApi(_native, sandboxEnabled);
        // Only picker methods need a native top level. Bookmark operations do not use it.
        Provider = new StorageProviderImpl(null!, _api);
        // Exercise the real package's encoder rather than copying its opaque bookmark format.
        Bookmark = _api.SaveBookmark(uri) ?? throw new InvalidOperationException("Synthetic bookmark encoding failed.");
    }

    public IStorageProvider Provider { get; }
    public string Bookmark { get; }
    public int NativeOpenCalls => _native.Snapshot().Opens;
    public int NativeCloseCalls => _native.Snapshot().Closes;
    public int NativeActiveScopes => _native.Snapshot().Active;
    public int NativeResolveCalls => _native.Snapshot().Resolves;
    public int NativeDisposeCalls => _native.Snapshot().Disposes;
    public IReadOnlyList<string> NativeOpenUris => _native.UriSnapshot(0);
    public IReadOnlyList<string> NativeCloseUris => _native.UriSnapshot(1);
    public IReadOnlyList<string> NativeReleaseUris => _native.UriSnapshot(2);
    public IReadOnlyList<string> NativeSaveUris => _native.UriSnapshot(3);
    public bool IsScopeActive => NativeActiveScopes > 0;

    // The managed counter transition can be coordinated independently of bookmark resolution.
    public IDisposable? AcquireRecordedScope() => _api.OpenSecurityScope(_native.ResolvedUri);
    public void Dispose() => _api.Dispose();

    private sealed unsafe class RecordingStorageProvider(string resolvedUri, Action? onScopeOpen,
        Func<int, bool>? scopeOpenBehavior) : NativeCallbackBase, IAvnStorageProvider
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, string> _bookmarkUris = new();
        private readonly List<string>[] _uris = [[], [], [], []];
        private int _opens, _closes, _active, _resolves, _disposes;
        private bool _disposed;
        public string ResolvedUri => resolvedUri;

        public (int Opens, int Closes, int Active, int Resolves, int Disposes) Snapshot()
        {
            lock (_gate) return (_opens, _closes, _active, _resolves, _disposes);
        }

        public string[] UriSnapshot(int kind)
        {
            lock (_gate) return _uris[kind].ToArray();
        }

        public IAvnString SaveBookmarkToBytes(IAvnString fileUri, void** error)
        {
            lock (_gate)
            {
                RequireAlive();
                var target = fileUri.String ?? throw new InvalidOperationException("Missing bookmark target URI.");
                if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || !uri.IsFile)
                    throw new InvalidOperationException("Bookmark tests must use an absolute synthetic file URI.");
                var payload = "synthetic-storage-bookmark-" + _bookmarkUris.Count;
                _bookmarkUris[payload] = _bookmarkUris.Count == 0 ? resolvedUri : target;
                _uris[3].Add(target);
                if (error != null) *error = null;
                return new AvnString(payload);
            }
        }

        public IAvnString ReadBookmarkFromBytes(void* bytes, int length)
        {
            lock (_gate)
            {
                RequireAlive();
                var payload = Encoding.UTF8.GetString((byte*)bytes, length);
                if (!_bookmarkUris.TryGetValue(payload, out var uri))
                    throw new InvalidOperationException("Unexpected synthetic bookmark payload.");
                _resolves++;
                return new AvnString(uri);
            }
        }

        public int OpenSecurityScope(IAvnString fileUri)
        {
            int call;
            lock (_gate)
            {
                RequireScopeUri(fileUri);
                _uris[0].Add(fileUri.String!);
                call = ++_opens;
            }
            // Deliberately outside the recorder lock: tests may coordinate another caller.
            onScopeOpen?.Invoke();
            if (scopeOpenBehavior is not null && !scopeOpenBehavior(call)) return 0;
            lock (_gate) { RequireAlive(); _active++; }
            return 1;
        }

        public void CloseSecurityScope(IAvnString fileUri)
        {
            lock (_gate)
            {
                RequireScopeUri(fileUri);
                _uris[1].Add(fileUri.String!);
                _closes++;
                _active--;
            }
        }

        public void ReleaseBookmark(IAvnString fileUri)
        {
            lock (_gate)
            {
                RequireAlive();
                _uris[2].Add(fileUri.String ?? "");
            }
        }

        public IAvnString TryResolveFileReferenceUri(IAvnString fileUri)
        {
            lock (_gate) { RequireScopeUri(fileUri); return new AvnString(resolvedUri); }
        }

        protected override void Destroyed()
        {
            lock (_gate) { _disposed = true; _disposes++; }
        }

        public void SelectFolderDialog(IAvnTopLevel parentTopLevel, IAvnSystemDialogEvents events,
            int allowMultiple, string title, string initialPath) => throw UnexpectedPicker();

        public void OpenFileDialog(IAvnTopLevel parentTopLevel, IAvnSystemDialogEvents events,
            int allowMultiple, string title, string initialDirectory, string initialFile,
            IAvnFilePickerFileTypes filters) => throw UnexpectedPicker();

        public void SaveFileDialog(IAvnTopLevel parentTopLevel, IAvnSystemDialogEvents events,
            string title, string initialDirectory, string initialFile,
            IAvnFilePickerFileTypes filters) => throw UnexpectedPicker();

        private void RequireScopeUri(IAvnString fileUri)
        {
            RequireAlive();
            if (fileUri.String != resolvedUri)
                throw new InvalidOperationException("The actual provider changed the exact native scope URI.");
        }

        private void RequireAlive()
        {
            if (_disposed) throw new ObjectDisposedException("Recording native storage proxy");
        }

        private static InvalidOperationException UnexpectedPicker() =>
            new("Bookmark lifetime tests must not invoke a native picker.");
    }
}
