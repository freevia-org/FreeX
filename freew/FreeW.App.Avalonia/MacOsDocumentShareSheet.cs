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
    private bool _showing;

    internal async Task<bool> ShowAsync(Window owner, string path)
    {
        if (!OperatingSystem.IsMacOSVersionAtLeast(13) || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return false;
        return await Dispatcher.UIThread.InvokeAsync(() => ShowOnUiThread(owner, Path.GetFullPath(path)));
    }

    private bool ShowOnUiThread(Window owner, string path)
    {
        if (_showing) return true;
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
                var menuClass = Native.GetClass("NSMenu");
                if (stringClass == 0 || urlClass == 0 || pickerClass == 0 || arrayClass == 0 || menuClass == 0)
                    return false;
                var text = Marshal.StringToCoTaskMemUTF8(path);
                nint nativePath;
                try { nativePath = Native.SendPointer(stringClass, Native.Selector("stringWithUTF8String:"), text); }
                finally { Marshal.FreeCoTaskMem(text); }
                if (nativePath == 0) return false;
                var url = Native.SendPointer(urlClass, Native.Selector("fileURLWithPath:"), nativePath);
                if (url == 0) return false;
                var items = Native.SendPointer(arrayClass, Native.Selector("arrayWithObject:"), url);
                if (items == 0) return false;
                var allocated = Native.Send(pickerClass, Native.Selector("alloc"));
                if (allocated == 0) return false;
                var picker = Native.SendPointer(allocated, Native.Selector("initWithItems:"), items);
                if (picker == 0) return false;

                // The picker’s view-relative show API requires a mouseDown event. A
                // standard share menu item can instead be presented from a menu.
                var item = Native.Send(picker, Native.Selector("standardShareMenuItem"));
                if (item == 0)
                {
                    Native.SendVoid(picker, Native.Selector("release"));
                    return false;
                }

                var empty = Marshal.StringToCoTaskMemUTF8("");
                nint title;
                try { title = Native.SendPointer(stringClass, Native.Selector("stringWithUTF8String:"), empty); }
                finally { Marshal.FreeCoTaskMem(empty); }
                if (title == 0)
                {
                    Native.SendVoid(picker, Native.Selector("release"));
                    return false;
                }
                var menuAllocation = Native.Send(menuClass, Native.Selector("alloc"));
                var menu = menuAllocation == 0 ? 0 :
                    Native.SendPointer(menuAllocation, Native.Selector("initWithTitle:"), title);
                if (menu == 0)
                {
                    Native.SendVoid(picker, Native.Selector("release"));
                    return false;
                }

                try
                {
                    Native.SendPointerVoid(menu, Native.Selector("addItem:"), item);
                    var shareMenu = Native.Send(item, Native.Selector("submenu"));
                    // Keep the picker alive beyond menu tracking for the selected service.
                    ReleasePicker();
                    _picker = picker;
                    _owner = owner;
                    owner.Closed += OnOwnerClosed;
                    Native.Send(picker, Native.Selector("retain")); // Tracking may close the owner.
                    _showing = true;
                    try
                    {
                        // Menu tracking is synchronous. Dismissal is still a handled
                        // presentation and must not trigger the folder fallback.
                        Native.PopUp(shareMenu == 0 ? menu : shareMenu, Native.Selector("popUpMenuPositioningItem:atLocation:inView:"),
                            0, new NativePoint(16, 16), handle.NSView);
                    }
                    finally
                    {
                        _showing = false;
                        Native.SendVoid(picker, Native.Selector("release"));
                    }
                    return true;
                }
                finally { Native.SendVoid(menu, Native.Selector("release")); }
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
        Native.SendVoid(picker, Native.Selector("release"));
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativePoint(double x, double y)
    {
        public readonly double X = x, Y = y;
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
        internal static extern void SendPointerVoid(nint receiver, nint selector, nint argument);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        internal static extern byte PopUp(nint receiver, nint selector, nint item, NativePoint location, nint view);
    }
}
