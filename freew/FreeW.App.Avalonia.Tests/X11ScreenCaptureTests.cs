using System.Runtime.InteropServices;
using FreeW.App.Avalonia.Editing;
using FreeW.App.Presentation.Dialogs;

namespace FreeW.App.Avalonia.Tests;

public sealed class X11ScreenCaptureTests
{
    [Fact]
    public void Decodes_padded_rows_and_both_byte_orders()
    {
        var little = X11ScreenCapture.DecodeBgra(
            [0x33, 0x22, 0x11, 0, 0x66, 0x55, 0x44, 0], 1, 2, 4, 24, true,
            0xff0000, 0x00ff00, 0x0000ff);
        Assert.Equal(new byte[] { 0x33, 0x22, 0x11, 255, 0x66, 0x55, 0x44, 255 }, little);
        var big = X11ScreenCapture.DecodeBgra(
            [0x11, 0x22, 0x33, 0], 1, 1, 4, 24, false, 0xff0000, 0x00ff00, 0x0000ff);
        Assert.Equal(new byte[] { 0x33, 0x22, 0x11, 255 }, big);
    }

    [Fact]
    public void Scales_rgb565_and_rejects_invalid_layouts()
    {
        Assert.Equal(new byte[] { 255, 255, 255, 255 },
            X11ScreenCapture.DecodeBgra([255, 255], 1, 1, 2, 16, true, 0xf800, 0x07e0, 0x001f));
        Assert.Null(X11ScreenCapture.DecodeBgra([0], 1, 1, 1, 32, true, 0xff0000, 0xff00, 0xff));
        Assert.Null(X11ScreenCapture.DecodeBgra([0, 0, 0, 0], 1, 1, 4, 32, true, 0xff00, 0xff00, 0xff));
        Assert.Null(X11ScreenCapture.DecodeBgra([0, 0, 0, 0], 1, 1, 4, 32, true, 0xa0000, 0xff00, 0xff));
    }

    [Fact]
    public void Captures_painted_x11_window_when_display_test_is_enabled()
    {
        if (Environment.GetEnvironmentVariable("FREEW_TEST_X11_CAPTURE") != "1")
            return;

        var display = XOpenDisplay(IntPtr.Zero);
        Assert.NotEqual(IntPtr.Zero, display);
        var screen = XDefaultScreen(display);
        var root = XRootWindow(display, screen);
        var window = XCreateSimpleWindow(display, root, 20, 30, 40, 20, 0,
            XBlackPixel(display, screen), XWhitePixel(display, screen));
        var gc = XCreateGC(display, window, 0, IntPtr.Zero);
        try
        {
            XMapRaised(display, window);
            XSync(display, false);
            XSetForeground(display, gc, XBlackPixel(display, screen));
            XFillRectangle(display, window, gc, 0, 0, 20, 20);
            XSync(display, false);
            var pixels = X11ScreenCapture.TryCaptureBgra(new ScreenPixelRect(20, 30, 40, 20));
            Assert.NotNull(pixels);
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, pixels![..4]);
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, pixels[(30 * 4)..(31 * 4)]);
            Assert.Null(X11ScreenCapture.TryCaptureBgra(new ScreenPixelRect(-1, 0, 10, 10)));
        }
        finally
        {
            XFreeGC(display, gc);
            XDestroyWindow(display, window);
            XCloseDisplay(display);
        }
    }

    private const string X11 = "libX11.so.6";
    [DllImport(X11)] private static extern IntPtr XOpenDisplay(IntPtr name);
    [DllImport(X11)] private static extern int XCloseDisplay(IntPtr display);
    [DllImport(X11)] private static extern int XDefaultScreen(IntPtr display);
    [DllImport(X11)] private static extern nuint XRootWindow(IntPtr display, int screen);
    [DllImport(X11)] private static extern nuint XBlackPixel(IntPtr display, int screen);
    [DllImport(X11)] private static extern nuint XWhitePixel(IntPtr display, int screen);
    [DllImport(X11)] private static extern nuint XCreateSimpleWindow(IntPtr display, nuint parent,
        int x, int y, uint width, uint height, uint borderWidth, nuint border, nuint background);
    [DllImport(X11)] private static extern IntPtr XCreateGC(IntPtr display, nuint drawable, nuint mask, IntPtr values);
    [DllImport(X11)] private static extern int XMapRaised(IntPtr display, nuint window);
    [DllImport(X11)] private static extern int XSync(IntPtr display, bool discard);
    [DllImport(X11)] private static extern int XSetForeground(IntPtr display, IntPtr gc, nuint foreground);
    [DllImport(X11)] private static extern int XFillRectangle(IntPtr display, nuint drawable, IntPtr gc,
        int x, int y, uint width, uint height);
    [DllImport(X11)] private static extern int XFreeGC(IntPtr display, IntPtr gc);
    [DllImport(X11)] private static extern int XDestroyWindow(IntPtr display, nuint window);
}
