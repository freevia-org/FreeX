namespace FreeW.App.Avalonia.Editing;

internal static class LinuxDragTransportPolicy
{
    public static bool IsX11Surface(string? descriptor, nint handle) =>
        handle != 0 && descriptor == "XID";

    public static bool CanUseNativeFallback(string? descriptor, nint handle, bool hasWaylandDisplay) =>
        hasWaylandDisplay || (handle != 0 && !IsX11Surface(descriptor, handle));
}
