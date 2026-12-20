using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FreeP.App.Host;

internal static class WpfVideoFadeRenderer
{
    public static byte[] Render(byte[] outgoing, byte[] incoming, double progress)
    {
        byte[]? result = null;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { result = RenderOnSta(outgoing, incoming, progress); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
            ExceptionDispatchInfo.Capture(error).Throw();
        return result ?? throw new InvalidOperationException("Fade rendering failed.");
    }

    private static byte[] RenderOnSta(byte[] outgoing, byte[] incoming, double progress)
    {
        static BitmapImage Decode(byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            return image;
        }

        var from = Decode(outgoing);
        var to = Decode(incoming);
        var bounds = new Rect(0, 0, to.PixelWidth, to.PixelHeight);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawImage(from, bounds);
            context.PushOpacity(Math.Clamp(progress, 0, 1));
            context.DrawImage(to, bounds);
            context.Pop();
        }
        var bitmap = new RenderTargetBitmap(to.PixelWidth, to.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }
}
