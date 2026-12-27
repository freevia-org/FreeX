using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace FreeW.App.Avalonia.Editing;

internal static class ScreenCapturePng
{
    public static byte[] EncodeBgraPng(byte[] pixels, int width, int height)
    {
        using var bitmap = new WriteableBitmap(
            new PixelSize(width, height), new Vector(96, 96),
            PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var framebuffer = bitmap.Lock())
        {
            var stride = checked(width * 4);
            for (var row = 0; row < height; row++)
                Marshal.Copy(pixels, row * stride,
                    IntPtr.Add(framebuffer.Address, row * framebuffer.RowBytes), stride);
        }

        using var output = new MemoryStream();
        bitmap.Save(output);
        return output.ToArray();
    }
}
