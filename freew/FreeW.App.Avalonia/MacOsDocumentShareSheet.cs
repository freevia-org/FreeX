using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;

namespace FreeW.App.Avalonia;

/// <summary>Owns the AppKit sharing picker while its document window is alive.</summary>
internal sealed class MacOsDocumentShareSheet
{
    private Window? _owner;
    private nint _picker;

    internal async Task<bool> ShowAsync(Window owner, string path)
    {
        if (!OperatingSystem.IsMacOS() || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return false;
        return await Dispatcher.UIThread.InvokeAsync(() => ShowOnUiThread(owner, Path.GetFullPath(path)));
    }

    private bool ShowOnUiThread(Window owner, string path)
    {
        if (!owner.IsVisible || owner.TryGetPlatformHandle() is not IMacOSTopLevelPlatformHandle { NSView: not 0 } handle)
            return false;

        try
        {
            var pool = Native.PoolPush();
            try
            {
                var stringClass = Native.GetClass("NSString");
                var urlClass = Native.GetClass("NSURL");
                var pickerClass = Native.GetClass("NSSharingServicePicker");
                var arrayClass = Native.GetClass("NSArray");
                if (stringClass == 0 || urlClass == 0 || pickerClass == 0 || arrayClass == 0)
                    return false;
                var text = Marshal.StringToCoTaskMemUTF8(path);
                nint nativePath;
                try { nativePath = Native.SendPointer(stringClass, Native.Selector("stringWithUTF8String:"), text); }
                finally { Marshal.FreeCoTaskMem(text); }
                if (nativePath == 0) return false;
                var url = Native.SendPointer(urlClass, Native.Selector("fileURLWithPath:"), nativePath);
                if (url == 0) return false;
                var items = Native.SendPointer(arrayClass, Native.Selector("arrayWithObject:"), url);
                var allocated = Native.Send(pickerClass, Native.Selector("alloc"));
                if (items == 0 || allocated == 0) return false;
                var picker = Native.SendPointer(allocated, Native.Selector("initWithItems:"), items);
                if (picker == 0) return false;

                ReleasePicker();
                _picker = picker;
                _owner = owner;
                owner.Closed += OnOwnerClosed;
                Native.Show(picker, Native.Selector("showRelativeToRect:ofView:preferredEdge:"), default, handle.NSView, 1);
                return true;
            }
            finally { Native.PoolPop(pool); }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            ReleasePicker();
            return false;
        }
    }

    private void OnOwnerClosed(object? sender, EventArgs args) => ReleasePicker();

    private void ReleasePicker()
    {
        if (_owner is null) return;
        _owner.Closed -= OnOwnerClosed;
        _owner = null;
        var picker = _picker;
        _picker = 0;
        if (picker == 0) return;
        if (OperatingSystem.IsMacOSVersionAtLeast(13))
            Native.SendVoid(picker, Native.Selector("close"));
        Native.SendVoid(picker, Native.Selector("release"));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public double X, Y, Width, Height;
    }

    private static class Native
    {
        private const string ObjC = "/usr/lib/libobjc.A.dylib";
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
        internal static extern void SendVoid(nint receiver, nint selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        internal static extern void Show(nint receiver, nint selector, NativeRect rect, nint view, nuint edge);
    }
}
