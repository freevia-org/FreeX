using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class FormulaTraceMarkerPixelTests
{
    [Fact]
    public Task CrossSheetMarker_PaintsBlueRingAroundEndpoint() =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                var sheet = window.Session.ActiveSheet.Id;
                var other = window.Session.Workbook.AddSheet("OtherTraceSheet").Id;
                var arrows = (List<FormulaTraceArrow>)typeof(MainWindow)
                    .GetField("_formulaTraceArrows", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .GetValue(window)!;
                var addOverlay = typeof(MainWindow).GetMethod(
                    "AddFormulaTraceArrowOverlay", BindingFlags.Instance | BindingFlags.NonPublic)!;

                int CountBluePixels(CellAddress target)
                {
                    arrows.Clear();
                    arrows.Add(new FormulaTraceArrow(new CellAddress(sheet, 2, 2), target));
                    var overlay = new Canvas { Width = 400, Height = 200 };
                    addOverlay.Invoke(window, [overlay, window.Session.Viewport]);
                    overlay.Children.Should().ContainSingle();
                    overlay.Measure(new Size(400, 200));
                    overlay.Arrange(new Rect(0, 0, 400, 200));
                    using var rendered = new RenderTargetBitmap(new PixelSize(400, 200), new Vector(96, 96));
                    rendered.Render(overlay);
                    using var stream = new MemoryStream();
                    rendered.Save(stream);
                    using var bitmap = SKBitmap.Decode(stream.ToArray());
                    var count = 0;
                    for (var y = 0; y < bitmap.Height; y++)
                        for (var x = 0; x < bitmap.Width; x++)
                        {
                            var pixel = bitmap.GetPixel(x, y);
                            if (pixel.Red == 0 && pixel.Green == 102 && pixel.Blue == 204 && pixel.Alpha > 0)
                                count++;
                        }
                    return count;
                }

                var offscreen = CountBluePixels(new CellAddress(sheet, 200, 2));
                var crossSheet = CountBluePixels(new CellAddress(other, 2, 2));
                offscreen.Should().BeGreaterThan(30);
                crossSheet.Should().BeGreaterThan(offscreen + 15);
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }
        }, CancellationToken.None);
}
