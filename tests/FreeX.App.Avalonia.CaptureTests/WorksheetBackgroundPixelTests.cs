using Avalonia;
using Avalonia.Media.Imaging;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class WorksheetBackgroundPixelTests
{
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
