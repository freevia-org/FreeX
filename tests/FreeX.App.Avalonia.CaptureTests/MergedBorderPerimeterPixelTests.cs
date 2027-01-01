using System.Reflection;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class MergedBorderPerimeterPixelTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task LiveWorksheet_DiagonalKeepsPhysicalDirection(bool upward, bool merged) =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                sheet.IsRightToLeft = true;
                var address = new CellAddress(sheet.Id, 2, 2);
                sheet.SetStyleOnly(2, 2, window.Session.Workbook.RegisterStyle(new CellStyle
                {
                    BorderDiagonalDown = upward ? default : new CellBorder(BorderStyle.Thick, CellColor.Black),
                    BorderDiagonalUp = upward ? new CellBorder(BorderStyle.Thick, CellColor.Black) : default
                }));
                if (merged)
                    sheet.AddMergedRegion(new GridRange(address, new CellAddress(sheet.Id, 2, 3)));
                window.Show();
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                var grid = (Control)typeof(MainWindow).GetMethod("BuildSheetGrid",
                    BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, null)!;
                var root = new Grid { FlowDirection = FlowDirection.LeftToRight, Children = { grid } };
                root.Measure(new Size(500, 140));
                root.Arrange(new Rect(0, 0, 500, 140));
                var panel = Assert.Single(root.GetVisualDescendants().OfType<CellBorderPanel>());
                var p0 = panel.TranslatePoint(new Point(0, 0), root)!.Value;
                var p1 = panel.TranslatePoint(new Point(panel.Bounds.Width, panel.Bounds.Height), root)!.Value;
                var left = (int)Math.Ceiling(Math.Min(p0.X, p1.X)) + 3;
                var right = (int)Math.Floor(Math.Max(p0.X, p1.X)) - 3;
                var top = (int)Math.Ceiling(Math.Min(p0.Y, p1.Y)) + 3;
                var bottom = (int)Math.Floor(Math.Max(p0.Y, p1.Y)) - 3;
                using var target = new RenderTargetBitmap(new PixelSize(500, 140), new Vector(96, 96));
                target.Render(root);
                using var png = new MemoryStream();
                target.Save(png);
                using var bitmap = SKBitmap.Decode(png.ToArray());
                var ink = (from y in Enumerable.Range(top, bottom - top)
                           from x in Enumerable.Range(left, right - left)
                           let color = bitmap.GetPixel(x, y)
                           where color.Red < 80 && color.Green < 80 && color.Blue < 80
                           select (X: x, Y: y)).ToArray();
                Assert.True(ink.Length > 10);
                var meanX = ink.Average(p => p.X);
                var meanY = ink.Average(p => p.Y);
                var covariance = ink.Sum(p => (p.X - meanX) * (p.Y - meanY));
                Assert.True(upward ? covariance < 0 : covariance > 0, $"Diagonal covariance was {covariance}");
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    public Task CopyScreenPicture_DiagonalKeepsPhysicalDirection(bool rightToLeft, bool upward, bool merged) =>
        ChartClipboardPixelTests.Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.IsRightToLeft = rightToLeft;
            var diagonal = new CellBorder(BorderStyle.Thick, CellColor.Black);
            sheet.SetStyleOnly(1, 1, window.Session.Workbook.RegisterStyle(new CellStyle
            {
                BorderDiagonalDown = upward ? default : diagonal,
                BorderDiagonalUp = upward ? diagonal : default
            }));
            var range = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, merged ? 2u : 1u));
            if (merged)
                sheet.AddMergedRegion(range);
            window.Session.SelectRange(range);
            var copy = typeof(MainWindow).GetMethod("CopySelectedRangeAsShownOnScreenPictureAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            await (Task)copy.Invoke(window, null)!;
            using var bitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            var ink = (from y in Enumerable.Range(2, bitmap.Height - 4)
                       from x in Enumerable.Range(3, bitmap.Width - 6)
                       let color = bitmap.GetPixel(x, y)
                       where color.Red < 80 && color.Green < 80 && color.Blue < 80
                       select (X: x, Y: y)).ToArray();
            Assert.True(ink.Length > 10);
            var meanX = ink.Average(p => p.X);
            var meanY = ink.Average(p => p.Y);
            var covariance = ink.Sum(p => (p.X - meanX) * (p.Y - meanY));
            Assert.True(upward ? covariance < 0 : covariance > 0, $"Diagonal covariance was {covariance}");
        });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CopyScreenPicture_PreservesSharedWorksheetBorder(bool rightToLeft) =>
        ChartClipboardPixelTests.Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.IsRightToLeft = rightToLeft;
            var workbook = window.Session.Workbook;
            sheet.SetStyleOnly(1, 1, workbook.RegisterStyle(new CellStyle
            {
                BorderRight = new CellBorder(BorderStyle.Thick, CellColor.Black)
            }));
            sheet.SetStyleOnly(1, 2, workbook.RegisterStyle(new CellStyle
            {
                BorderLeft = new CellBorder(BorderStyle.Thin, new CellColor(255, 0, 0))
            }));
            window.Session.SelectRange(new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 2)));
            var copy = typeof(MainWindow).GetMethod("CopySelectedRangeAsShownOnScreenPictureAsync",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            await (Task)copy.Invoke(window, null)!;
            using var bitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            var middle = bitmap.Width / 2;
            var ink = Enumerable.Range(middle - 5, 11)
                .Select(x => bitmap.GetPixel(x, bitmap.Height / 2)).ToArray();
            Assert.InRange(ink.Count(color => color.Red < 100), 2, 4);
            Assert.DoesNotContain(ink, color => color.Red > 200 && color.Green < 100);
        });

    [Fact]
    public Task AdjacentWorksheetBordersShareOneRasterEdge() =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            var thick = new CellBorder(BorderStyle.Thick, CellColor.Black);
            var thin = new CellBorder(BorderStyle.Thin, new CellColor(255, 0, 0));
            var canvas = new Canvas { Width = 60, Height = 40, Background = Brushes.White };
            var upper = new CellBorderPanel(new CellStyle { BorderBottom = thick },
                new CellBorderNeighborEdges(Below: thin), centerEdges: true) { Width = 60, Height = 20 };
            var lower = new CellBorderPanel(new CellStyle { BorderTop = thin },
                new CellBorderNeighborEdges(Above: thick), centerEdges: true) { Width = 60, Height = 20 };
            Canvas.SetTop(lower, 20);
            canvas.Children.Add(upper);
            canvas.Children.Add(lower);
            canvas.Measure(new Size(60, 40));
            canvas.Arrange(new Rect(0, 0, 60, 40));
            using var target = new RenderTargetBitmap(new PixelSize(60, 40), new Vector(96, 96));
            target.Render(canvas);
            using var png = new MemoryStream();
            target.Save(png);
            using var bitmap = SKBitmap.Decode(png.ToArray());
            Assert.NotNull(bitmap);
            var inkRows = Enumerable.Range(15, 10)
                .Where(y => bitmap.GetPixel(30, y).Red < 128).ToArray();
            Assert.InRange(inkRows.Length, 2, 4);
            Assert.Contains(inkRows, y => y < 20);
            Assert.Contains(inkRows, y => y >= 20);
        }, CancellationToken.None);

    [Fact]
    public Task WorksheetBuildAddsPerimeterForMergedCells() =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var anchor = new CellAddress(sheet.Id, 2, 2);
                var other = new CellAddress(sheet.Id, 2, 3);
                sheet.AddMergedRegion(new GridRange(anchor, new CellAddress(sheet.Id, 3, 3)));
                sheet.SetCell(anchor, new BlankValue());
                sheet.SetCell(other, new BlankValue());
                sheet.GetCell(anchor)!.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle
                {
                    BorderTop = new CellBorder(BorderStyle.Thick, new CellColor(220, 20, 20))
                });
                sheet.GetCell(other)!.StyleId = window.Session.Workbook.RegisterStyle(new CellStyle
                {
                    BorderTop = new CellBorder(BorderStyle.Thick, new CellColor(20, 40, 220))
                });
                window.Show();
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));
                window.UpdateLayout();
                Assert.Contains(window.GetVisualDescendants().OfType<Canvas>(),
                    canvas => canvas.Children.OfType<CellBorderPanel>().Count() == 2);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);

    [Fact]
    public Task DifferentTopEdgeStylesRemainOnTheirOwnSegments() =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet;
                var workbook = window.Session.Workbook;
                void SetTop(uint col, CellColor color)
                {
                    var address = new CellAddress(sheet.Id, 2, col);
                    sheet.SetStyleOnly(address.Row, address.Col, workbook.RegisterStyle(new CellStyle
                    {
                        BorderTop = new CellBorder(BorderStyle.Thick, color)
                    }));
                }

                SetTop(2, new CellColor(220, 20, 20));
                var conditionalAddress = new CellAddress(sheet.Id, 2, 3);
                sheet.SetCell(conditionalAddress, new NumberValue(5));
                sheet.GetCell(conditionalAddress)!.StyleId = workbook.RegisterStyle(new CellStyle
                {
                    BorderTop = new CellBorder(BorderStyle.Thick, new CellColor(220, 20, 20))
                });
                sheet.ConditionalFormats.Add(new ConditionalFormat
                {
                    RuleType = CfRuleType.CellValue,
                    Operator = CfOperator.GreaterThan,
                    Value1 = "1",
                    AppliesTo = new GridRange(conditionalAddress, conditionalAddress),
                    FormatIfTrue = new CellStyle { BorderTop = new CellBorder(BorderStyle.Thick, new CellColor(20, 40, 220)) }
                });
                // Start a new grid render after changing the sheet, as the live view does.
                typeof(MainWindow).GetMethod("BuildSheetGrid", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, null);
                var method = typeof(MainWindow).GetMethod("CreateMergedBorderPerimeter",
                    BindingFlags.Instance | BindingFlags.NonPublic)!;
                var merge = new GridRange(new CellAddress(sheet.Id, 2, 2), new CellAddress(sheet.Id, 3, 3));
                var canvas = (Canvas)method.Invoke(window, [merge,
                    new RowMetric[] { new(2, 20, 0), new(3, 20, 20) },
                    new ColMetric[] { new(2, 60, 0), new(3, 60, 60) }, 0, 0, 2, 2, 1.0, null, false])!;
                canvas.Width = 120;
                canvas.Height = 40;
                canvas.Measure(new Size(120, 40));
                canvas.Arrange(new Rect(0, 0, 120, 40));
                using var target = new RenderTargetBitmap(new PixelSize(120, 40), new Vector(96, 96));
                target.Render(canvas);
                using var png = new MemoryStream();
                target.Save(png);
                using var bitmap = SKBitmap.Decode(png.ToArray());
                Assert.NotNull(bitmap);
                Assert.Contains(Enumerable.Range(0, 6), y => bitmap.GetPixel(30, y) == new SKColor(220, 20, 20));
                Assert.Contains(Enumerable.Range(0, 6), y => bitmap.GetPixel(90, y) == new SKColor(20, 40, 220));
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
}
