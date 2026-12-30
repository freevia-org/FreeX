using Avalonia;
using Avalonia.Media.Imaging;
using Free.Shared.Metafiles;
using Free.Shared.Metafiles.Avalonia;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

/// <summary>Renders a bounded, runtime-only preview while retaining the original document media.</summary>
internal static class AvaloniaMetafilePreview
{
    // At 144 dpi, one document point occupies two pixels. Bound both dimensions
    // and total allocation for very large or corrupt document geometry.
    private const int MaxEdge = 4096;
    private const long MaxPixels = 16 * 1024 * 1024;

    internal static MetafileDrawing? TryParse(InlineImage image) => image.Format switch
    {
        ImageFormat.Emf => EmfParser.TryParseSupportedRecords(image.DisplayBytes),
        ImageFormat.Wmf => WmfParser.TryParse(image.DisplayBytes),
        _ => null
    };

    internal static Bitmap? TryRender(InlineImage image)
    {
        var drawing = TryParse(image);
        if (drawing is null || drawing.Commands.Count == 0
            || !double.IsFinite(image.WidthPt) || !double.IsFinite(image.HeightPt)
            || image.WidthPt <= 0 || image.HeightPt <= 0)
            return null;

        var width = image.WidthPt * 2;
        var height = image.HeightPt * 2;
        if (!double.IsFinite(width) || !double.IsFinite(height))
            return null;
        var scale = Math.Min(1, Math.Min(MaxEdge / width, MaxEdge / height));
        scale = Math.Min(scale, Math.Sqrt(MaxPixels / width / height));
        var pixels = new PixelSize(
            Math.Max(1, (int)Math.Round(width * scale)),
            Math.Max(1, (int)Math.Round(height * scale)));
        var bitmap = new RenderTargetBitmap(pixels, new Vector(96, 96));
        try
        {
            using var context = bitmap.CreateDrawingContext();
            AvaloniaMetafileRenderer.Draw(context, drawing, new Rect(0, 0, pixels.Width, pixels.Height));
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }
}
