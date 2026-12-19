using Avalonia;
using Avalonia.Media.Imaging;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class WorksheetBackgroundPixelTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task WorksheetPicture_RetainsAuthoredOrientationOnRightToLeftSheets(bool rightToLeft, bool flipHorizontal) =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            using var source = new SKBitmap(20, 10);
            using (var canvas = new SKCanvas(source))
            using (var paint = new SKPaint { Color = SKColors.Red })
            {
                canvas.Clear(SKColors.Blue);
                canvas.DrawRect(0, 0, 10, 10, paint);
            }
            using var image = SKImage.FromBitmap(source);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.IsRightToLeft = rightToLeft;
                sheet.ShowHeadings = false;
                sheet.ShowGridlines = false;
                sheet.Pictures.Add(new PictureModel
                {
                    Anchor = new CellAddress(sheet.Id, 2, 2),
                    Kind = PictureKind.Image,
                    ImageBytes = encoded.ToArray(),
                    ContentType = "image/png",
                    FlipHorizontal = flipHorizontal,
                    Width = 40,
                    Height = 20
                });
                window.Session.UpdateViewportSize(140, 360);
                var grid = window.RebuildSheetGridForTest();
                var root = new global::Avalonia.Controls.Grid
                {
                    FlowDirection = global::Avalonia.Media.FlowDirection.LeftToRight,
                    Children = { grid }
                };
                root.Measure(new Size(360, 140));
                root.Arrange(new Rect(0, 0, 360, 140));
                using var rendered = new RenderTargetBitmap(new PixelSize(360, 140), new Vector(96, 96));
                rendered.Render(root);
                using var png = new MemoryStream();
                rendered.Save(png);
                using var bitmap = SKBitmap.Decode(png.ToArray());
                var red = new List<int>();
                var blue = new List<int>();
                for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    if (pixel.Red > 240 && pixel.Green < 20 && pixel.Blue < 20) red.Add(x);
                    if (pixel.Blue > 240 && pixel.Red < 20 && pixel.Green < 20) blue.Add(x);
                }
                red.Should().NotBeEmpty("the picture must render");
                blue.Should().NotBeEmpty("the picture must render");
                (red.Average() > blue.Average()).Should().Be(flipHorizontal,
                    "the authored flip determines picture orientation regardless of sheet direction");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task BackgroundTilesRemainVisibleThroughUnfilledCells() =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            using var source = new SKBitmap(8, 8);
            using (var canvas = new SKCanvas(source))
            using (var paint = new SKPaint { Color = SKColors.Red })
            {
                canvas.Clear(SKColors.Blue);
                canvas.DrawRect(0, 0, 4, 8, paint);
            }
            using var image = SKImage.FromBitmap(source);
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.ShowHeadings = false;
                sheet.ShowGridlines = false;
                sheet.BackgroundImage = new WorksheetBackgroundImage(encoded.ToArray(), "image/png", "tiles.png");
                window.Session.UpdateViewportSize(160, 240);
                var grid = window.RebuildSheetGridForTest();
                grid.Measure(new Size(240, 160));
                grid.Arrange(new Rect(0, 0, 240, 160));
                using var rendered = new RenderTargetBitmap(new PixelSize(240, 160), new Vector(96, 96));
                rendered.Render(grid);
                using var png = new MemoryStream();
                rendered.Save(png);
                using var bitmap = SKBitmap.Decode(png.ToArray());
                var redPixels = 0;
                var bluePixels = 0;
                var repeatedPixels = 0;
                for (var y = 0; y < bitmap.Height; y++)
                for (var x = 0; x < bitmap.Width - 8; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    if (pixel.Red > 240 && pixel.Green < 20 && pixel.Blue < 20)
                        redPixels++;
                    else if (pixel.Blue > 240 && pixel.Green < 20 && pixel.Red < 20)
                        bluePixels++;
                    else
                        continue;
                    if (pixel == bitmap.GetPixel(x + 8, y))
                        repeatedPixels++;
                }
                redPixels.Should().BeGreaterThan(100);
                bluePixels.Should().BeGreaterThan(100);
                repeatedPixels.Should().BeGreaterThan(100, "the image should repeat across unfilled cells");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
            return true;
        }, CancellationToken.None);
}
