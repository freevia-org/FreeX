using System.Reflection;
using FluentAssertions;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class WorksheetBackgroundClipboardPixelTests
{
    [Theory]
    [InlineData(100, false)]
    [InlineData(125, false)]
    [InlineData(110, false)]
    [InlineData(100, true)]
    [InlineData(150, true)]
    public Task CopySelection_KeepsBackgroundPhaseAtWorksheetCoordinates(int zoom, bool hidden) =>
        ChartClipboardPixelTests.Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            using var source = new SKBitmap(13, 11);
            for (var y = 0; y < source.Height; y++)
            for (var x = 0; x < source.Width; x++)
                source.SetPixel(x, y, new SKColor((byte)(x * 17), (byte)(y * 21), 80));
            using var encoded = source.Encode(SKEncodedImageFormat.Png, 100);
            sheet.BackgroundImage = new WorksheetBackgroundImage(encoded.ToArray(), "image/png");
            if (hidden)
            {
                sheet.HiddenRows.Add(2);
                sheet.HiddenCols.Add(2);
            }
            window.Session.SetZoomPercent(zoom).Success.Should().BeTrue();
            var a1 = new CellAddress(sheet.Id, 1, 1);
            var target = new CellAddress(sheet.Id, hidden ? 3u : 2u, hidden ? 3u : 2u);
            var copy = typeof(MainWindow).GetMethod("CopySelectedRangeAsShownOnScreenPictureAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;

            window.Session.SelectRange(new GridRange(a1, target));
            await (Task)copy.Invoke(window, null)!;
            using var full = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);

            window.Session.SelectCell(target);
            await (Task)copy.Invoke(window, null)!;
            using var cell = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);

            var left = full.Width - cell.Width;
            var top = full.Height - cell.Height;
            var matches = 0;
            var total = 0;
            var colors = new HashSet<SKColor>();
            double distance = 0;
            for (var y = 3; y < cell.Height - 3; y++)
            for (var x = 3; x < cell.Width - 3; x++)
            {
                total++;
                colors.Add(cell.GetPixel(x, y));
                var actual = cell.GetPixel(x, y);
                var expected = full.GetPixel(left + x, top + y);
                distance += Math.Abs(actual.Red - expected.Red) + Math.Abs(actual.Green - expected.Green) + Math.Abs(actual.Blue - expected.Blue);
                if (cell.GetPixel(x, y) == full.GetPixel(left + x, top + y))
                    matches++;
            }
            total.Should().BeGreaterThan(100);
            colors.Count.Should().BeGreaterThan(20, "the copied cell must actually contain the patterned background");
            matches.Should().BeGreaterThan((int)(total * 0.9),
                $"the same worksheet pixels should retain their tile phase when copied separately (mean color distance {distance / total:F2}, offsets {left},{top}, sample {cell.GetPixel(5, 5)} vs {full.GetPixel(left + 5, top + 5)})");
        });

    [Theory]
    [InlineData(100, false, 1)]
    [InlineData(125, false, 1)]
    [InlineData(150, true, 1)]
    [InlineData(125, false, 3)]
    public Task CopyRightToLeftSelection_KeepsBackgroundPhaseAtWorksheetCoordinates(int zoom, bool hidden, uint firstColumn) =>
        ChartClipboardPixelTests.Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.IsRightToLeft = true;
            sheet.ColumnWidths[2] = 11.25;
            using var source = new SKBitmap(13, 11);
            for (var y = 0; y < source.Height; y++)
            for (var x = 0; x < source.Width; x++)
                source.SetPixel(x, y, new SKColor((byte)(x * 17), (byte)(y * 21), 80));
            using var encoded = source.Encode(SKEncodedImageFormat.Png, 100);
            sheet.BackgroundImage = new WorksheetBackgroundImage(encoded.ToArray(), "image/png");
            if (hidden)
            {
                sheet.HiddenRows.Add(2);
                sheet.HiddenCols.Add(2);
            }
            window.Session.SetZoomPercent(zoom).Success.Should().BeTrue();
            var start = new CellAddress(sheet.Id, 1, firstColumn);
            var target = new CellAddress(sheet.Id, hidden ? 3u : 2u, firstColumn + (hidden ? 2u : 1u));
            var copy = typeof(MainWindow).GetMethod("CopySelectedRangeAsShownOnScreenPictureAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            window.Session.SelectRange(new GridRange(start, target));
            await (Task)copy.Invoke(window, null)!;
            using var full = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            window.Session.SelectCell(target);
            await (Task)copy.Invoke(window, null)!;
            using var cell = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            var top = full.Height - cell.Height;
            var matches = 0;
            var total = 0;
            var colors = new HashSet<SKColor>();
            for (var y = 3; y < cell.Height - 3; y++)
            for (var x = 3; x < cell.Width - 3; x++)
            {
                total++;
                colors.Add(cell.GetPixel(x, y));
                if (cell.GetPixel(x, y) == full.GetPixel(x, top + y))
                    matches++;
            }
            total.Should().BeGreaterThan(100);
            colors.Count.Should().BeGreaterThan(20);
            matches.Should().BeGreaterThan((int)(total * 0.9), "the last RTL cell is at the left edge of the copied range");
        });
}
