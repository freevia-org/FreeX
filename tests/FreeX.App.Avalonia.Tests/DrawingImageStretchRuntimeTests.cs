using System.Reflection;
using System.Threading;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;

using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class DrawingImageStretchRuntimeTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    private static readonly MethodInfo RenderImage = typeof(MainWindow).GetMethod(
        "CreateDrawingImageVisual", BindingFlags.Static | BindingFlags.NonPublic)!;

    private static byte[] WidePng()
    {
        using var bitmap = new SKBitmap(8, 2);
        bitmap.Erase(SKColors.Red);
        bitmap.SetPixel(0, 0, SKColors.Blue);
        bitmap.SetPixel(7, 1, SKColors.Green);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static Border Render(DrawingPictureCrop? crop)
    {
        var bounds = new DrawingObjectBounds(
            SelectionPaneObjectKind.Picture, System.Guid.NewGuid(), "Picture", 1, 1,
            0, 0, 80, 80, PictureKind: PictureKind.Image,
            ImageBytes: WidePng(), ImageContentType: "image/png", PictureCells: []);
        var plan = new DrawingObjectRenderPlan(bounds, DrawingObjectRenderPrimitiveKind.Image, Crop: crop);
        return (Border)RenderImage.Invoke(null, [plan, 80d, 80d])!;
    }

    [Fact]
    public async Task UncroppedPictureStretchesEntireBitmapToAuthoredBounds()
    {
        await Session.Dispatch(() =>
        {
            var frame = Render(null);
            var image = Assert.IsType<Image>(frame.Child);
            // The headless drawing platform substitutes a 1x1 bitmap for the
            // Skia-encoded PNG. Check the visual's stretch policy here.
            using var bitmap = Assert.IsType<Bitmap>(image.Source);
            Assert.Equal(80d, frame.Width);
            Assert.Equal(80d, frame.Height);
            Assert.Equal(Stretch.Fill, image.Stretch);
            Assert.True(frame.ClipToBounds);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task OutsetPictureLeavesTransparentSpaceInsideTheFrame()
    {
        await Session.Dispatch(() =>
        {
            var frame = Render(new DrawingPictureCrop(-1, 0, 0, 0));
            var canvas = Assert.IsType<Canvas>(frame.Child);
            var content = Assert.IsType<Canvas>(Assert.Single(canvas.Children));
            var image = Assert.IsType<Image>(Assert.Single(content.Children));
            using var bitmap = Assert.IsType<Bitmap>(image.Source);
            Assert.Equal(40d, Canvas.GetLeft(content));
            Assert.Equal(40d, content.Width);
            Assert.Equal(80d, content.Height);
            Assert.Equal(Stretch.Fill, image.Stretch);
            Assert.True(content.ClipToBounds);
            Assert.True(frame.ClipToBounds);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CroppedPictureStillUsesSourceRectangleAndFill()
    {
        await Session.Dispatch(() =>
        {
            var frame = Render(new DrawingPictureCrop(.25, 0, .125, 0));
            var brush = Assert.IsType<ImageBrush>(frame.Background);
            using var bitmap = Assert.IsType<Bitmap>(brush.Source);
            Assert.Equal(Stretch.Fill, brush.Stretch);
            Assert.Equal(new RelativeRect(.25, 0, .625, 1, RelativeUnit.Relative), brush.SourceRect);
            Assert.Equal(TileMode.None, brush.TileMode);
            Assert.True(frame.ClipToBounds);
        }, CancellationToken.None);
    }
}
