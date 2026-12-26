using FluentAssertions;
using FreeX.App.Services;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

public sealed class PictureClipboardRenderingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CopyPicture_StretchesFullSourceAndPreservesOutsets(bool outset)
    {
        using var session = new WorkbookSessionFactory().CreateNew(viewportHeight: 240, viewportWidth: 320);
        var sheet = session.ActiveSheet;
        using var source = new SKBitmap(8, 2);
        source.Erase(SKColors.Red);
        for (var y = 0; y < 2; y++)
        for (var x = 4; x < 8; x++)
            source.SetPixel(x, y, SKColors.Blue);
        using var image = SKImage.FromBitmap(source);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        var picture = new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 1, 1),
            ImageBytes = png.ToArray(),
            Width = 60,
            Height = 60,
            CropLeft = outset ? -0.5 : 0,
        };
        sheet.Pictures.Add(picture);

        var result = DrawingObjectClipboardImageRenderer.TryRender(sheet, session.Workbook, SelectionPaneObjectKind.Picture, picture.Id);
        result.Should().NotBeNull();
        using var rendered = SKBitmap.Decode(result!.PngBytes);
        if (outset)
            rendered.GetPixel(5, 30).Alpha.Should().Be(0);
        else
            rendered.GetPixel(5, 30).Should().Be(SKColors.Red);
        rendered.GetPixel(25, 30).Should().Be(SKColors.Red);
        rendered.GetPixel(55, 30).Should().Be(SKColors.Blue);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void CopyPicture_RetainsCropAndOrientation(bool flip, bool rotate)
    {
        using var session = new WorkbookSessionFactory().CreateNew(viewportHeight: 240, viewportWidth: 320);
        var sheet = session.ActiveSheet;
        using var source = new SKBitmap(4, 2);
        var colors = new[] { SKColors.Red, SKColors.Green, SKColors.Blue, SKColors.Yellow };
        for (var y = 0; y < 2; y++)
        for (var x = 0; x < 4; x++)
            source.SetPixel(x, y, colors[x]);

        using var image = SKImage.FromBitmap(source);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        var picture = new PictureModel
        {
            Kind = PictureKind.Image,
            Anchor = new CellAddress(sheet.Id, 1, 1),
            ImageBytes = png.ToArray(),
            Width = 30,
            Height = 20,
            CropLeft = 0.25,
            FlipHorizontal = flip,
            RotationDegrees = rotate ? 90 : 0
        };
        sheet.Pictures.Add(picture);

        var result = DrawingObjectClipboardImageRenderer.TryRender(sheet, session.Workbook, SelectionPaneObjectKind.Picture, picture.Id);
        result.Should().NotBeNull();
        using var rendered = SKBitmap.Decode(result!.PngBytes);
        rendered.Width.Should().Be(rotate ? 20 : 30);
        rendered.Height.Should().Be(rotate ? 30 : 20);
        rendered.GetPixel(rotate ? 10 : 2, rotate ? 2 : 10).Should().Be(flip ? SKColors.Yellow : SKColors.Green);
        rendered.GetPixel(rotate ? 10 : 27, rotate ? 27 : 10).Should().Be(flip ? SKColors.Green : SKColors.Yellow);
    }
}
