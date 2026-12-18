using System.Reflection;
using System.Threading;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

public sealed class EmbeddedImagePreviewPixelTests
{
    [Fact]
    public Task CachedPreviewPreservesImagePixelsAndAspectRatio() =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            using var source = new SKBitmap(8, 4);
            using (var canvas = new SKCanvas(source))
            {
                canvas.Clear(SKColors.Red);
                using var blue = new SKPaint { Color = SKColors.Blue };
                canvas.DrawRect(4, 0, 4, 4, blue);
            }
            using var image = SKImage.FromBitmap(source);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            var method = typeof(MainWindow).GetMethod("TryCreateEmbeddedImagePreview", BindingFlags.Static | BindingFlags.NonPublic)!;
            var result = method.Invoke(null, [encoded.ToArray()]);
            result.Should().NotBeNull();
            var preview = ((byte[] Png, FreeX.App.Services.PictureInsertionSize Size))result!;
            preview.Size.Width.Should().BeApproximately(8, .01);
            preview.Size.Height.Should().BeApproximately(4, .01);
            using var decoded = SKBitmap.Decode(preview.Png);
            decoded.GetPixel(1, 1).Should().Be(SKColors.Red);
            decoded.GetPixel(6, 1).Should().Be(SKColors.Blue);
            return true;
        }, CancellationToken.None);
}
