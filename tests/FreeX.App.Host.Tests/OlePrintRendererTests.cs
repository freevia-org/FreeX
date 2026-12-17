using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FluentAssertions;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Host.Tests;

public sealed class OlePrintRendererTests
{
    [Fact]
    public void Print_PaintsVisibleOlePreviewAndSkipsHiddenPreview()
    {
        StaTestRunner.Run(() =>
        {
            var workbook = new Workbook("OLE print");
            var sheet = workbook.AddSheet("Sheet");
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Anchor"));
            var anchor = new DrawingAnchorRange(new DrawingAnchorPoint(1, 0, 1, 0), new DrawingAnchorPoint(3, 0, 4, 0));
            sheet.OleObjects.Add(new OleObjectModel
            {
                Anchor = anchor,
                PreviewImageBytes = CreateSolidColorPngBytes(200, 30, 30),
                PreviewContentType = "image/png"
            });
            sheet.OleObjects.Add(new OleObjectModel
            {
                Anchor = anchor,
                IsVisible = false,
                PreviewImageBytes = CreateSolidColorPngBytes(30, 200, 30),
                PreviewContentType = "image/png"
            });
            var document = PrintRenderer.RenderWorksheet(workbook, sheet.Id, new ViewportService());
            var page = document.Pages[0].GetPageRoot(forceReload: false)!;
            CountApproximateRgbPixels(page, 200, 30, 30).Should().BeGreaterThan(100);
            CountApproximateRgbPixels(page, 30, 200, 30).Should().Be(0);
        });
    }
    /// <summary>Encodes a solid-color raster PNG in-process via WPF's own encoder, matching real picture bytes.</summary>
    private static byte[] CreateSolidColorPngBytes(byte r, byte g, byte b)
    {
        const int size = 8;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(r, g, b)), null, new Rect(0, 0, size, size));

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static int CountApproximateRgbPixels(FrameworkElement page, byte expectedRed, byte expectedGreen, byte expectedBlue)
    {
        var width = Math.Max(1, (int)Math.Ceiling(page.Width));
        var height = Math.Max(1, (int)Math.Ceiling(page.Height));
        var size = new Size(width, height);
        page.Measure(size);
        page.Arrange(new Rect(size));
        page.UpdateLayout();

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(page);
        var pixels = new byte[width * height * 4];
        bitmap.CopyPixels(pixels, width * 4, 0);

        var count = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var blue = pixels[i];
            var green = pixels[i + 1];
            var red = pixels[i + 2];

            if (Math.Abs(red - expectedRed) <= 3 &&
                Math.Abs(green - expectedGreen) <= 3 &&
                Math.Abs(blue - expectedBlue) <= 3)
            {
                count++;
            }
        }

        return count;
    }
}
