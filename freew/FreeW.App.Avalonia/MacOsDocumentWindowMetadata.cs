using System.Runtime.InteropServices;

namespace FreeW.App.Avalonia;

/// <summary>Tracks the file represented by a native document window and its edited indicator.</summary>
internal sealed class MacOsDocumentWindowMetadata(IMacOsDocumentWindowMetadataSink sink)
{
    private (string Descriptor, nint Handle, string? Path, bool Edited)? _last;
    private bool _closed;

    internal bool Update(string? descriptor, nint handle, string? path, bool edited)
    {
        if (_closed || handle == 0 || descriptor is not ("NSWindow" or "NSView"))
            return false;

        // AppKit takes a filesystem path and performs URL escaping itself.
        var representedPath = !string.IsNullOrEmpty(path) && !path.Contains('\0')
            && Path.IsPathFullyQualified(path) ? path : null;
        var state = (descriptor, handle, representedPath, edited);
        if (_last == state)
            return true;
        if (!sink.TryApply(descriptor, handle, representedPath, edited))
            return false;
        _last = state;
        return true;
    }

    // The native handle is borrowed from Avalonia. It must not be used after Closed.
    internal void Close()
    {
        _closed = true;
        _last = null;
    }
}


/// <summary>Retries transient native-window creation failures on the UI thread, with a fixed bound.</summary>
internal sealed class MacOsDocumentWindowMetadataRefresh(
    MacOsDocumentWindowMetadata metadata,
    Func<(string? Descriptor, nint Handle, string? Path, bool Edited)> snapshot,
    Func<Action, IDisposable> schedule)
{
    internal const int MaximumRetries = 5;
    private IDisposable? _pending;
    private int _remaining;
    private int _generation;
    private bool _closed;

    // Called on the UI thread. A new workflow change gets a new bounded retry opportunity.
    internal void Refresh()
    {
        if (_closed)
            return;
        _remaining = MaximumRetries;
        TryUpdate();
    }

    private void TryUpdate()
    {
        if (_closed)
            return;
        var state = snapshot();
        if (metadata.Update(state.Descriptor, state.Handle, state.Path, state.Edited))
        {
            CancelPending();
            return;
        }

        if (_pending is null && _remaining > 0)
        {
            var generation = ++_generation;
            _pending = schedule(() =>
            {
                if (_closed || generation != _generation)
                    return;
                _pending?.Dispose();
                _pending = null;
                _remaining--;
                TryUpdate();
            });
        }
    }

    private void CancelPending()
    {
        _generation++;
        _pending?.Dispose();
        _pending = null;
    }

    internal void Close()
    {
        _closed = true;
        CancelPending();
        metadata.Close();
    }
}

internal interface IMacOsDocumentWindowMetadataSink
{
    bool TryApply(string descriptor, nint handle, string? path, bool edited);
}

/// <summary>Updates an Avalonia-owned NSWindow on the AppKit main thread.</summary>
internal sealed class MacOsDocumentWindowMetadataSink : IMacOsDocumentWindowMetadataSink
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private const string SystemLibrary = "/usr/lib/libSystem.B.dylib";

    public bool TryApply(string descriptor, nint handle, string? path, bool edited)
    {
        if (!OperatingSystem.IsMacOS() || handle == 0 || descriptor is not ("NSWindow" or "NSView"))
            return false;

        try
        {
            if (Native.PthreadMain() == 0)
                return false;
            var pool = Native.PoolPush();
            try
            {
                var window = descriptor == "NSView"
                    ? Native.Send(handle, Native.Selector("window")) : handle;
                if (window == 0)
                    return false;

                nint url = 0;
                if (path is not null)
                {
                    var cls = Native.GetClass("NSURL");
                    var stringClass = Native.GetClass("NSString");
                    if (cls == 0 || stringClass == 0)
                        return false;
                    var utf8 = Marshal.StringToCoTaskMemUTF8(path);
                    try
                    {
                        var nativePath = Native.SendPointer(stringClass, Native.Selector("stringWithUTF8String:"), utf8);
                        if (nativePath == 0)
                            return false;
                        url = Native.SendPointer(cls, Native.Selector("fileURLWithPath:"), nativePath);
                        if (url == 0)
                            return false;
                    }
                    finally { Marshal.FreeCoTaskMem(utf8); }
                }

                Native.SendVoidPointer(window, Native.Selector("setRepresentedURL:"), url);
                // Objective-C BOOL is one byte on both supported macOS architectures.
                Native.SendVoidBool(window, Native.Selector("setDocumentEdited:"), edited ? (byte)1 : (byte)0);
                return true;
            }
            finally { Native.PoolPop(pool); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    private static class Native
    {
        [DllImport(SystemLibrary, EntryPoint = "pthread_main_np")]
        internal static extern int PthreadMain();
        [DllImport(ObjC, EntryPoint = "objc_getClass")]
        internal static extern nint GetClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        [DllImport(ObjC, EntryPoint = "sel_registerName")]
        internal static extern nint Selector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        [DllImport(ObjC, EntryPoint = "objc_autoreleasePoolPush")]
        internal static extern nint PoolPush();
        [DllImport(ObjC, EntryPoint = "objc_autoreleasePoolPop")]
        internal static extern void PoolPop(nint pool);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        internal static extern nint Send(nint receiver, nint selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        internal static extern nint SendPointer(nint receiver, nint selector, nint argument);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        internal static extern void SendVoidPointer(nint receiver, nint selector, nint argument);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        internal static extern void SendVoidBool(nint receiver, nint selector, byte argument);
    }
}
