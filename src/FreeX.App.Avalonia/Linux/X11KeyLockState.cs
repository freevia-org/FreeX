using System.Runtime.InteropServices;

namespace FreeX.App.Avalonia;

/// <summary>
/// Best-effort read of the X server's named Caps Lock and Num Lock indicators. Returns false when
/// no X11 display or named indicator is available, allowing the shell's key-down tracker to remain
/// authoritative on desktops that do not expose XKB through XWayland.
/// </summary>
internal static class X11KeyLockState
{
    private const uint UseCoreKeyboard = 0x0100;
    private const int XSuccess = 0;

    internal static bool TryGetToggleStates(out bool capsLockOn, out bool numLockOn)
    {
        capsLockOn = false;
        numLockOn = false;

        IntPtr display;
        try
        {
            display = XOpenDisplay(IntPtr.Zero);
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }

        if (display == IntPtr.Zero)
            return false;

        try
        {
            var xkbMajorVersion = 1;
            var xkbMinorVersion = 0;
            if (XkbQueryExtension(
                    display,
                    out _,
                    out _,
                    out _,
                    ref xkbMajorVersion,
                    ref xkbMinorVersion) == 0)
            {
                return false;
            }

            var capsLockAtom = XInternAtom(display, "Caps Lock", onlyIfExists: 1);
            var numLockAtom = XInternAtom(display, "Num Lock", onlyIfExists: 1);
            if (capsLockAtom == UIntPtr.Zero || numLockAtom == UIntPtr.Zero ||
                XkbGetNamedIndicator(
                    display,
                    capsLockAtom,
                    out var capsLockIndex,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero) == 0 ||
                XkbGetNamedIndicator(
                    display,
                    numLockAtom,
                    out var numLockIndex,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero) == 0 ||
                capsLockIndex is < 0 or >= 32 ||
                numLockIndex is < 0 or >= 32 ||
                XkbGetIndicatorState(display, UseCoreKeyboard, out var indicatorState) != XSuccess)
            {
                return false;
            }

            capsLockOn = (indicatorState & (1u << capsLockIndex)) != 0;
            numLockOn = (indicatorState & (1u << numLockIndex)) != 0;
            return true;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            XCloseDisplay(display);
        }
    }

    [DllImport("libX11.so.6", EntryPoint = "XOpenDisplay")]
    private static extern IntPtr XOpenDisplay(IntPtr displayName);

    [DllImport("libX11.so.6", EntryPoint = "XInternAtom", CharSet = CharSet.Ansi)]
    private static extern UIntPtr XInternAtom(IntPtr display, string atomName, int onlyIfExists);

    [DllImport("libX11.so.6", EntryPoint = "XkbQueryExtension")]
    private static extern int XkbQueryExtension(
        IntPtr display,
        out int opcode,
        out int eventBase,
        out int errorBase,
        ref int majorVersion,
        ref int minorVersion);

    [DllImport("libX11.so.6", EntryPoint = "XkbGetNamedIndicator")]
    private static extern int XkbGetNamedIndicator(
        IntPtr display,
        UIntPtr indicatorName,
        out int indicatorIndex,
        IntPtr indicatorMap,
        IntPtr isReal,
        IntPtr isVirtual);

    [DllImport("libX11.so.6", EntryPoint = "XkbGetIndicatorState")]
    private static extern int XkbGetIndicatorState(IntPtr display, uint deviceSpec, out uint state);

    [DllImport("libX11.so.6", EntryPoint = "XCloseDisplay")]
    private static extern int XCloseDisplay(IntPtr display);
}
