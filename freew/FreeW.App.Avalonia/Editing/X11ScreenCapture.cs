using System.Numerics;
using System.Runtime.InteropServices;
using FreeW.App.Presentation.Dialogs;

namespace FreeW.App.Avalonia.Editing;

internal static class X11ScreenCapture
{
    private const string X11 = "libX11.so.6";
    private const int ZPixmap = 2;
    private const int MaxPixels = 100_000_000;

    public static byte[]? TryCaptureBgra(ScreenPixelRect region)
    {
        if (!OperatingSystem.IsLinux() || region.IsEmpty
            || (long)region.Width * region.Height > MaxPixels)
            return null;

        try
        {
            var display = XOpenDisplay(IntPtr.Zero);
            if (display == IntPtr.Zero)
                return null;
            try
            {
                var screen = XDefaultScreen(display);
                var root = XRootWindow(display, screen);
                if (XGetGeometry(display, root, out _, out _, out _, out var width, out var height,
                        out _, out _) == 0
                    || region.X < 0 || region.Y < 0
                    || (long)region.X + region.Width > width || (long)region.Y + region.Height > height)
                    return null;

                var image = XGetImage(display, root, region.X, region.Y,
                    (uint)region.Width, (uint)region.Height, nuint.MaxValue, ZPixmap);
                if (image == IntPtr.Zero)
                    return null;
                try
                {
                    var info = Marshal.PtrToStructure<XImage>(image);
                    if (info.Data == IntPtr.Zero || info.Width != region.Width || info.Height != region.Height
                        || info.BytesPerLine <= 0 || (long)info.BytesPerLine * info.Height > int.MaxValue)
                        return null;
                    var source = new byte[info.BytesPerLine * info.Height];
                    Marshal.Copy(info.Data, source, 0, source.Length);
                    return DecodeBgra(source, info.Width, info.Height, info.BytesPerLine, info.BitsPerPixel,
                        info.ByteOrder == 0, info.RedMask, info.GreenMask, info.BlueMask);
                }
                finally
                {
                    XDestroyImage(image);
                }
            }
            finally
            {
                XCloseDisplay(display);
            }
        }
        catch (DllNotFoundException) { return null; }
        catch (EntryPointNotFoundException) { return null; }
    }

    internal static byte[]? DecodeBgra(byte[] source, int width, int height, int stride, int bitsPerPixel,
        bool littleEndian, ulong redMask, ulong greenMask, ulong blueMask)
    {
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels
            || bitsPerPixel is not (16 or 24 or 32)
            || stride < (long)width * (bitsPerPixel / 8) || (long)stride * height > source.Length
            || !ValidMask(redMask) || !ValidMask(greenMask) || !ValidMask(blueMask)
            || (redMask & greenMask) != 0 || (redMask & blueMask) != 0 || (greenMask & blueMask) != 0
            || ((redMask | greenMask | blueMask) >> bitsPerPixel) != 0)
            return null;

        var result = new byte[checked(width * height * 4)];
        var bytes = bitsPerPixel / 8;
        var rShift = BitOperations.TrailingZeroCount(redMask);
        var gShift = BitOperations.TrailingZeroCount(greenMask);
        var bShift = BitOperations.TrailingZeroCount(blueMask);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var offset = y * stride + x * bytes;
            ulong pixel = 0;
            for (var i = 0; i < bytes; i++)
                pixel |= (ulong)source[offset + i] << (8 * (littleEndian ? i : bytes - 1 - i));
            var target = (y * width + x) * 4;
            result[target] = Channel(pixel, blueMask, bShift);
            result[target + 1] = Channel(pixel, greenMask, gShift);
            result[target + 2] = Channel(pixel, redMask, rShift);
            result[target + 3] = 255;
        }
        return result;
    }

    private static bool ValidMask(ulong mask)
    {
        if (mask == 0 || mask > uint.MaxValue)
            return false;
        var normalized = mask >> BitOperations.TrailingZeroCount(mask);
        return (normalized & (normalized + 1)) == 0;
    }

    private static byte Channel(ulong pixel, ulong mask, int shift) =>
        (byte)((((pixel & mask) >> shift) * 255 + ((mask >> shift) / 2)) / (mask >> shift));

    [StructLayout(LayoutKind.Sequential)]
    private struct XImage
    {
        public int Width, Height, XOffset, Format;
        public IntPtr Data;
        public int ByteOrder, BitmapUnit, BitmapBitOrder, BitmapPad, Depth, BytesPerLine, BitsPerPixel;
        public nuint RedMask, GreenMask, BlueMask;
    }

    [DllImport(X11)] private static extern IntPtr XOpenDisplay(IntPtr name);
    [DllImport(X11)] private static extern int XCloseDisplay(IntPtr display);
    [DllImport(X11)] private static extern int XDefaultScreen(IntPtr display);
    [DllImport(X11)] private static extern nuint XRootWindow(IntPtr display, int screen);
    [DllImport(X11)] private static extern int XGetGeometry(IntPtr display, nuint drawable,
        out nuint root, out int x, out int y, out uint width, out uint height, out uint border, out uint depth);
    [DllImport(X11)] private static extern IntPtr XGetImage(IntPtr display, nuint drawable,
        int x, int y, uint width, uint height, nuint planeMask, int format);
    [DllImport(X11)] private static extern int XDestroyImage(IntPtr image);
}
