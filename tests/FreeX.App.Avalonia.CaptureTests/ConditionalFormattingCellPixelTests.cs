using Free.Shared.Drawing.ConditionalFormatting;
using System.Threading;
using System.Reflection;
using Avalonia;
using Avalonia.Media.Imaging;
using FreeX.App.Presentation.ConditionalFormatting;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class ConditionalIconCellPixelTests
{
    [Theory]
    [InlineData(80, 20, false)]
    [InlineData(80, 20, true)]
    [InlineData(14, 12, false)]
    [InlineData(14, 12, true)]
    public Task GlyphPaintsInsideCellAtPlannedPosition(int width, int height, bool rtl) =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            var icon = new CfIconRenderInstruction(ConditionalIconGlyphKind.Arrow, 1, 3, "#C00000", true, 20);
            var panel = new ConditionalIconCellPanel(icon, 1, rtl);
            panel.Measure(new Size(width, height));
            panel.Arrange(new Rect(0, 0, width, height));
            using var target = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            target.Render(panel);
            using var png = new MemoryStream();
            target.Save(png);
            using var bitmap = SKBitmap.Decode(png.ToArray())!;
            var pixels = (from y in Enumerable.Range(0, height)
                          from x in Enumerable.Range(0, width)
                          let color = bitmap.GetPixel(x, y)
                          where color.Alpha > 80 && color.Red > color.Green + 40
                          select (x, y)).ToArray();
            Assert.NotEmpty(pixels);
            var layout = ConditionalIconCellLayoutPlanner.CalculateCellLayout(0, 0, width, height, false, rtl);
            Assert.All(pixels, p =>
            {
                Assert.InRange(p.x, (int)layout.IconLeft - 1, (int)(layout.IconLeft + layout.IconSize));
                Assert.InRange(p.y, (int)layout.IconTop - 1, (int)(layout.IconTop + layout.IconSize));
            });
        }, CancellationToken.None);
}

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class ConditionalDataBarCellPixelTests
{
    [Theory]
    [InlineData(80, 20, 1, true)]
    [InlineData(160, 40, 2, true)]
    [InlineData(4, 20, 1, false)]
    [InlineData(80, 6, 1, false)]
    public Task BarAndAxisStayInsideDrawableCell(int width, int height, double zoom, bool hasArea) =>
        AvaloniaParityCaptureSession.Session.Dispatch(() =>
        {
            var create = typeof(MainWindow).GetMethod("CreateConditionalDataBarLayer", BindingFlags.NonPublic | BindingFlags.Static)!;
            var bar = new CfDataBarRenderInstruction(0.5, 1, new PresentationRgb(30, 100, 200),
                false, false, 2, 3, AxisFraction: 0.5);
            var panel = (global::Avalonia.Controls.Control)create.Invoke(null, [bar, zoom])!;
            panel.Measure(new Size(width, height));
            panel.Arrange(new Rect(0, 0, width, height));
            using var target = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
            target.Render(panel);
            using var png = new MemoryStream();
            target.Save(png);
            using var bitmap = SKBitmap.Decode(png.ToArray())!;
            var pixels = (from y in Enumerable.Range(0, height)
                          from x in Enumerable.Range(0, width)
                          where bitmap.GetPixel(x, y).Alpha > 80
                          select (x, y)).ToArray();
            if (!hasArea)
            {
                Assert.Empty(pixels);
                return;
            }
            Assert.NotEmpty(pixels);
            Assert.All(pixels, p =>
            {
                Assert.InRange(p.y, (int)(3 * zoom), height - (int)(3 * zoom) - 1);
                Assert.InRange(p.x, (int)(width / 2 - zoom), width - (int)(2 * zoom));
            });
        }, CancellationToken.None);
}
