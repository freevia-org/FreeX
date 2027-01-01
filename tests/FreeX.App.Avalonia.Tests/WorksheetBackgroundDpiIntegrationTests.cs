using System.Buffers.Binary;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using FluentAssertions;
using FreeX.App.Avalonia;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class WorksheetBackgroundDpiIntegrationTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(100)]
    [InlineData(150)]
    public async Task BackgroundTiles_UseSourceDensityAndKeepWorksheetPhaseAcrossPanes(int zoom)
    {
        await Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.Workbook.AddSheet("BackgroundDpi");
                window.Session.SelectSheet(sheet.Id);
                sheet.DefaultRowHeight = 20;
                sheet.RowHeights[2] = 23;
                sheet.FrozenRows = 1;
                sheet.FrozenCols = 1;
                sheet.BackgroundImage = new WorksheetBackgroundImage(PngWithDensity(), "image/png");
                window.Session.SetZoomPercent(zoom).Success.Should().BeTrue();
                window.Session.SetViewportOrigin(5, 4).Should().BeTrue();

                var built = window.RebuildSheetGridForTest();
                var grid = built is Grid { Background: not null } own ? own :
                    ((Grid)built).Children.OfType<Grid>().First(g => g.Background is not null);
                var brushes = grid.Children.OfType<Border>().Where(b => !b.IsHitTestVisible)
                    .Select(b => b.Background).OfType<ImageBrush>().ToArray();
                var rows = WorksheetBackgroundLayoutPlanner.Rows(sheet, window.Session.Viewport.RowMetrics);
                var columns = WorksheetBackgroundLayoutPlanner.Columns(sheet, window.Session.Viewport.ColMetrics);
                rows.Count.Should().BeGreaterThan(1);
                columns.Count.Should().BeGreaterThan(1);
                brushes.Length.Should().Be(rows.Count * columns.Count);
                var bitmap = (Bitmap)brushes[0].Source!;
                var scale = zoom / 100.0;
                // PNG pHYs stores pixels per metre. The headless backend may decode a 1x1 bitmap,
                // so use its actual pixel dimensions just as the live brush does.
                var width = Math.Max(1, Math.Round(bitmap.PixelSize.Width * 96.0 / (7560 * 0.0254) * scale, MidpointRounding.AwayFromZero));
                var height = Math.Max(1, Math.Round(bitmap.PixelSize.Height * 96.0 / (3780 * 0.0254) * scale, MidpointRounding.AwayFromZero));
                var index = 0;
                foreach (var row in rows)
                foreach (var column in columns)
                {
                    var brush = brushes[index++];
                    brush.Source.Should().BeSameAs(bitmap);
                    var rect = brush.DestinationRect.Rect;
                    rect.Width.Should().BeApproximately(width, 0.0001);
                    rect.Height.Should().BeApproximately(height, 0.0001);
                    rect.X.Should().BeApproximately(column.Offset * scale % width, 0.0001);
                    rect.Y.Should().BeApproximately(row.Offset * scale % height, 0.0001);
                }
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
    }

    private static byte[] PngWithDensity()
    {
        using var bitmap = new SKBitmap(32, 32);
        bitmap.Erase(SKColors.Red);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var png = encoded.ToArray();
        // Insert a standards-compliant pHYs chunk immediately after IHDR.
        var chunk = new byte[21];
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(0, 4), 9);
        "pHYs"u8.CopyTo(chunk.AsSpan(4, 4));
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(8, 4), 7560);
        BinaryPrimitives.WriteInt32BigEndian(chunk.AsSpan(12, 4), 3780);
        chunk[16] = 1;
        uint crc = uint.MaxValue;
        foreach (var b in chunk.AsSpan(4, 13))
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
        }
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(17, 4), ~crc);
        return [.. png.AsSpan(0, 33), .. chunk, .. png.AsSpan(33)];
    }
}
