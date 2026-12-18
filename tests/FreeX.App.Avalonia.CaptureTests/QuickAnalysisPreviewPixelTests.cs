using System.Reflection;
using System.Threading;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;

using FluentAssertions;

using FreeX.App.Presentation.QuickAnalysis;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class QuickAnalysisPreviewPixelTests
{
    private static readonly HeadlessUnitTestSession Session = AvaloniaParityCaptureSession.Session;

    [Theory]
    [InlineData("format.databars")]
    [InlineData("format.colorscale")]
    [InlineData("format.iconset")]
    [InlineData("format.greaterthan")]
    [InlineData("format.top10")]
    [InlineData("format.aboveaverage")]
    [InlineData("format.belowaverage")]
    [InlineData("chart.clusteredcolumn")]
    [InlineData("chart.line")]
    [InlineData("chart.pie")]
    [InlineData("chart.bar")]
    [InlineData("total.sum")]
    [InlineData("total.average")]
    [InlineData("total.count")]
    [InlineData("total.percenttotal")]
    [InlineData("total.runningtotal")]
    [InlineData("table.table")]
    [InlineData("table.pivottable")]
    [InlineData("sparkline.line")]
    [InlineData("sparkline.column")]
    [InlineData("sparkline.winloss")]
    public Task HoverPreview_RendersItsVisualAndClearsWhenDismissed(string itemId) =>
        Session.Dispatch(() =>
        {
            var window = new MainWindow([]);
            try
            {
                window.Show();
                var sheet = window.Session.ActiveSheet;
                sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
                sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
                sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(2));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(3));
                sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(4));
                if (itemId == "format.databars")
                {
                    sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(8));
                    sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(-4));
                    sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(4));
                    sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(-8));
                }
                else if (itemId is "format.colorscale" or "format.iconset")
                {
                    // Arrange values out of row-major order so a position-based preview cannot pass.
                    sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(4));
                    sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(1));
                    sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(3));
                    sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(2));
                }
                var selection = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 3, 3));
                window.Session.SelectRange(selection);
                window.Session.UpdateViewportSize(881, 1440);
                typeof(MainWindow).GetMethod("RefreshShell", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, ["Ready"]);
                if (itemId == "chart.pie")
                {
                    // Pie is intentionally offered only for one numeric series; turn the first
                    // column into category labels so the fixture matches that workbook shape.
                    sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
                    sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Q2"));
                }
                window.Measure(new Size(1120, 720));
                window.Arrange(new Rect(0, 0, 1120, 720));

                var session = GetPrivateField<QuickAnalysisShellSession>(window, "_quickAnalysisSession");
                session.Should().NotBeNull();
                var item = session!.FindOpenItem(
                    sheet,
                    selection,
                    QuickAnalysisShellCapabilities.DialogBacked,
                    itemId);
                item.Should().NotBeNull();
                item!.HoverPreview.PreviewVisual.Kind.Should().NotBe(QuickAnalysisPreviewVisualKind.None);

                typeof(MainWindow).GetMethod("ShowQuickAnalysisPreview", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [item]);

                var layer = GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer");
                layer.Should().NotBeNull();
                layer!.Children.Count.Should().BeGreaterThan(1,
                    $"the {itemId} preview should draw its visual in addition to the selection frame");
                layer.Width.Should().BeGreaterThan(0);
                layer.Height.Should().BeGreaterThan(0);
                layer.Measure(new Size(layer.Width, layer.Height));
                layer.Arrange(new Rect(0, 0, layer.Width, layer.Height));

                using var rendered = new RenderTargetBitmap(
                    new PixelSize((int)Math.Ceiling(layer.Width), (int)Math.Ceiling(layer.Height)),
                    new Vector(96, 96));
                rendered.Render(layer);
                using var png = new MemoryStream();
                rendered.Save(png);
                using var bitmap = SKBitmap.Decode(png.ToArray());
                bitmap.Should().NotBeNull($"the Quick Analysis {itemId} overlay should rasterize");
                var renderedPixels = 0;
                var blueDataBarPixels = 0;
                for (var y = 0; y < bitmap!.Height; y++)
                for (var x = 0; x < bitmap.Width; x++)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    if (pixel.Alpha > 0)
                        renderedPixels++;
                    if (pixel.Blue > pixel.Red + 30 && pixel.Blue > pixel.Green + 20)
                        blueDataBarPixels++;
                }
                renderedPixels.Should().BeGreaterThan(100,
                    $"the {itemId} preview should contain visible pixels");
                if (itemId is "format.aboveaverage" or "format.belowaverage")
                {
                    var highlights = layer.Children.OfType<Border>()
                        .Where(border => border.Background is ISolidColorBrush brush &&
                            brush.Color == Color.FromArgb(96, 255, 235, 156))
                        .OrderBy(border => Canvas.GetTop(border))
                        .ThenBy(border => Canvas.GetLeft(border))
                        .ToArray();
                    highlights.Should().HaveCount(2, "only numeric cells strictly on the selected side of the average match");
                    var firstRow = itemId == "format.aboveaverage" ? 1 : 0;
                    Canvas.GetTop(highlights[0]).Should().BeApproximately(
                        Canvas.GetTop(highlights[1]), 0.01, "both matches are on the same row");
                    var frame = layer.Children.OfType<Border>().First();
                    Canvas.GetTop(highlights[0]).Should().BeGreaterThan(Canvas.GetTop(frame));
                    if (firstRow == 1)
                        Canvas.GetTop(highlights[0]).Should().BeGreaterThan(
                            (Canvas.GetTop(frame) + frame.Height / 2), "above-average values occupy the last data row");
                    else
                        Canvas.GetTop(highlights[0]).Should().BeLessThan(
                            (Canvas.GetTop(frame) + frame.Height / 2), "below-average values occupy the first data row");
                }
                else if (itemId == "format.databars")
                {
                    blueDataBarPixels.Should().BeGreaterThan(100,
                        "the data-bar preview should contain blue value bars, not only an empty selection frame");
                    var dataBars = layer.Children.OfType<Border>()
                        .Where(border => border.Background is ISolidColorBrush brush &&
                            brush.Color == Color.FromArgb(156, 99, 142, 198))
                        .OrderBy(border => Canvas.GetTop(border))
                        .ThenBy(border => Canvas.GetLeft(border))
                        .ToArray();
                    dataBars.Should().HaveCount(2,
                        "the two positive values use the preset's blue fill");
                    layer.Children.OfType<Border>().Count(border => border.Background is ISolidColorBrush brush &&
                        brush.Color == Color.FromArgb(156, 255, 0, 0)).Should().Be(2,
                        "negative values use red bars on the other side of zero");
                    var positiveBars = dataBars.OrderBy(border => Canvas.GetTop(border)).ToArray();
                    Canvas.GetLeft(positiveBars[0]).Should().BeApproximately(Canvas.GetLeft(positiveBars[1]), 0.01,
                        "positive values in the same column share the left inset");
                    positiveBars[0].Width.Should().BeApproximately(positiveBars[1].Width * 2, 0.01,
                        "a positive value at half the maximum receives half the available width");
                }
                else if (itemId == "format.colorscale")
                {
                    var scaleFills = layer.Children.OfType<Border>()
                        .Where(border => border.Background is ISolidColorBrush brush && brush.Color.A == 176)
                        .Select(border => (Border: border, Color: ((ISolidColorBrush)border.Background!).Color))
                        .OrderBy(item => Canvas.GetTop(item.Border))
                        .ThenBy(item => Canvas.GetLeft(item.Border))
                        .Select(item => item.Color)
                        .ToArray();
                    scaleFills.Should().HaveCount(4, "text and blank cells do not receive a color scale");
                    scaleFills[0].Should().Be(Color.FromArgb(176, 248, 105, 107), "the maximum is red");
                    scaleFills[1].Should().Be(Color.FromArgb(176, 99, 190, 123), "the minimum is green");
                    scaleFills[2].Should().NotBe(scaleFills[3], "intermediate values have different interpolated colors");
                }
                else if (itemId == "format.iconset")
                {
                    var iconColors = layer.Children.OfType<Ellipse>()
                        .Select(icon => ((ISolidColorBrush)icon.Fill!).Color)
                        .ToArray();
                    iconColors.Should().HaveCount(4, "text and blank cells do not receive icons");
                    iconColors.Should().Equal(
                        Color.FromRgb(99, 190, 123), Color.FromRgb(248, 105, 107),
                        Color.FromRgb(255, 192, 0), Color.FromRgb(255, 192, 0));
                }
                else if (itemId == "chart.pie")
                {
                    layer.Children.OfType<Line>().Should().BeEmpty(
                        "WPF Pie previews draw no chart axes");
                    var pieShapes = layer.Children.OfType<Ellipse>().ToArray();
                    pieShapes.Should().HaveCount(2,
                        "the fill circle is followed by a separate outline painted over the wedge");
                    ((ISolidColorBrush)pieShapes[^1].Stroke!).Color.Should().Be(Color.FromRgb(89, 89, 89));
                    Canvas.GetLeft(pieShapes[^1]).Should().Be(Canvas.GetLeft(pieShapes[0]));
                    Canvas.GetTop(pieShapes[^1]).Should().Be(Canvas.GetTop(pieShapes[0]));
                    layer.Children[^1].Should().BeSameAs(pieShapes[^1],
                        "the outer outline must be rendered after the accent wedge");
                }

                typeof(MainWindow).GetMethod("ClearQuickAnalysisPreview", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(window, [true]);
                GetPrivateField<Canvas>(window, "_quickAnalysisPreviewLayer").Should().BeNull();
            }
            finally
            {
                window.AllowCloseWithoutDirtyPromptForParityCapture();
                window.Close();
            }

            return true;
        }, CancellationToken.None);

    private static T? GetPrivateField<T>(object owner, string name) where T : class =>
        owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(owner) as T;
}
