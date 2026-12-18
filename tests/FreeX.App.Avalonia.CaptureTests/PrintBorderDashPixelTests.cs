using System.Reflection;
using System.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.ConditionalFormatting;
using Free.Shared.Drawing;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class PrintBorderDashPixelTests
{
    [Fact]
    public Task PreviewLinePaintsVisibleDashGaps() => AvaloniaParityCaptureSession.Session.Dispatch(() =>
    {
        var addLine = typeof(MainWindow).GetMethod("AddPreviewLine", BindingFlags.NonPublic | BindingFlags.Static,
            [typeof(Canvas), typeof(PrintPreviewPaintInstruction)])!;
        int CountInk(IReadOnlyList<double>? dash)
        {
            var canvas = new Canvas { Width = 120, Height = 20 };
            var instruction = PrintPreviewPaintInstruction.Line(new LayoutPoint(5, 10), new LayoutPoint(115, 10),
                new PresentationRgb(220, 20, 20), 2) with { StrokeDash = dash };
            addLine.Invoke(null, [canvas, instruction]);
            canvas.Measure(new Size(120, 20));
            canvas.Arrange(new Rect(0, 0, 120, 20));
            using var target = new RenderTargetBitmap(new PixelSize(120, 20), new Vector(96, 96));
            target.Render(canvas);
            using var png = new MemoryStream();
            target.Save(png);
            using var bitmap = SKBitmap.Decode(png.ToArray())!;
            return Enumerable.Range(5, 110).Count(x => bitmap.GetPixel(x, 10).Alpha > 100);
        }

        var solid = CountInk(null);
        var dashed = CountInk([2, 2]);
        Assert.True(solid > 100);
        Assert.InRange(dashed, 25, solid - 20);
    }, CancellationToken.None);
}
