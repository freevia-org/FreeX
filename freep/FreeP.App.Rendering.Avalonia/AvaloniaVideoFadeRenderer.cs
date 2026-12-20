using System.IO;
using Avalonia;
using Avalonia.Media.Imaging;

namespace FreeP.App.Rendering.Avalonia;

public static class AvaloniaVideoFadeRenderer
{
    // Called on the same UI thread as SlideRenderer.RenderToBytes.
    public static byte[] Render(byte[] outgoing, byte[] incoming, double progress)
    {
        using var fromStream = new MemoryStream(outgoing);
        using var toStream = new MemoryStream(incoming);
        using var from = new Bitmap(fromStream);
        using var to = new Bitmap(toStream);
        var bounds = new Rect(0, 0, to.PixelSize.Width, to.PixelSize.Height);
        using var bitmap = new RenderTargetBitmap(to.PixelSize);
        using (var context = bitmap.CreateDrawingContext())
        {
            context.DrawImage(from, bounds);
            using var opacity = context.PushOpacity(Math.Clamp(progress, 0, 1));
            context.DrawImage(to, bounds);
        }
        using var output = new MemoryStream();
        bitmap.Save(output);
        return output.ToArray();
    }
}
