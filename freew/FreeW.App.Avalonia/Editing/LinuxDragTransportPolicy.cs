namespace FreeW.App.Avalonia.Editing;

internal static class LinuxDragTransportPolicy
{
    public static bool IsX11Surface(string? descriptor, nint handle) =>
        handle != 0 && descriptor == "XID";

    public static bool CanUseNativeFallback(string? descriptor, nint handle, bool hasWaylandDisplay) =>
        // XWayland can expose both an XID and WAYLAND_DISPLAY. The window still uses X11.
        descriptor != "XID" && (hasWaylandDisplay || handle != 0);
}
