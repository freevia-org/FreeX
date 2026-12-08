using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FluentAssertions;
using FreeX.App.UI;
using FreeX.Core.Model;

namespace FreeX.App.UI.Tests;

public sealed class ScreenPictureSurfaceTests
{
    [Fact]
    public void RenderScreenPictureSurface_UsesLiveCellStyleWithoutHeadersOrSelectionOutline()
    {
        WpfTestThread.Run(() =>
        {
        var sheetId = SheetId.New();
        var range = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 1, 1));
        var style = new CellStyle { FillColor = new CellColor(238, 24, 32) };
        var viewport = new ViewportModel(
            [new DisplayCell(1, 1, null, string.Empty, null, default, null, style)],
            [new RowMetric(1, 30, 0)],
            [new ColMetric(1, 60, 0)]);
        var grid = new GridView
        {
            Width = 60,
            Height = 30,
            Viewport = viewport,
            WorkbookTheme = WorkbookTheme.Office,
            ShowHeaders = true,
            ShowGridLines = true,
            ZoomFactor = 1,
            SelectedRange = range,
            ActiveCell = range.Start
        };
        grid.Measure(new Size(60, 30));
        grid.Arrange(new Rect(0, 0, 60, 30));
        grid.UpdateLayout();

        var image = grid.RenderScreenPictureSurface(viewport, 60, 30);

        image.Should().NotBeNull();
        image!.PixelWidth.Should().Be(60);
        image.PixelHeight.Should().Be(30);
        grid.ShowHeaders.Should().BeTrue("the live grid's state is restored after the offscreen render");
        grid.Viewport.Should().BeSameAs(viewport);
        PixelAt(image, 30, 15).Should().Be(new Color { A = 255, R = 238, G = 24, B = 32 });
        });
    }

    private static Color PixelAt(BitmapSource bitmap, int x, int y)
    {
        var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        converted.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
        return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
    }
}
