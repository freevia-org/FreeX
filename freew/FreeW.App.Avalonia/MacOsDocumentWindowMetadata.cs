using System.Runtime.InteropServices;

namespace FreeW.App.Avalonia;

/// <summary>Tracks the file represented by a native document window and its edited indicator.</summary>
internal sealed class MacOsDocumentWindowMetadata(IMacOsDocumentWindowMetadataSink sink)
{
    private (string Descriptor, nint Handle, string? Path, bool Edited)? _last;
    private bool _closed;

    internal void Update(string? descriptor, nint handle, string? path, bool edited)
    {
        if (_closed || handle == 0 || descriptor is not ("NSWindow" or "NSView"))
            return;

        // AppKit takes a filesystem path and performs URL escaping itself.
        var representedPath = !string.IsNullOrEmpty(path) && !path.Contains('\0')
            && Path.IsPathFullyQualified(path) ? path : null;
        var state = (descriptor, handle, representedPath, edited);
        if (_last == state)
            return;
        if (sink.TryApply(descriptor, handle, representedPath, edited))
            _last = state;
    }

    // The native handle is borrowed from Avalonia. It must not be used after Closed.
    internal void Close()
    {
        _closed = true;
        _last = null;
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
