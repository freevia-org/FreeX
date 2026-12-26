using System.Reflection;
using System.Threading;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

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
    [InlineData("format.textcontains")]
    [InlineData("format.dateoccurring")]
    [InlineData("format.duplicatevalues")]
    [InlineData("chart.clusteredcolumn")]
    [InlineData("chart.line")]
    [InlineData("chart.pie")]
    [InlineData("chart.bar")]
    [InlineData("total.sum")]
    [InlineData("total.sum.row")]
    [InlineData("total.average.row")]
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
                if (itemId is "format.textcontains" or "format.dateoccurring" or "format.duplicatevalues")
                {
                    for (uint row = 1; row <= 3; row++)
                    for (uint col = 1; col <= 2; col++)
                    {
                        ScalarValue value = itemId switch
                        {
                            "format.dateoccurring" => new DateTimeValue(DateTime.Today.AddDays(row == 1 ? 0 : -1).ToOADate()),
                            "format.duplicatevalues" => new TextValue(row == 1 ? "repeat" : $"{row}-{col}"),
                            _ => new TextValue(row == 1 ? "Apple" : "fig")
                        };
                        sheet.SetCell(new CellAddress(sheet.Id, row, col), value);
                    }
                }
                else if (itemId == "format.greaterthan")
                {
                    sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(-1));
                    sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(0));
                    sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(1));
                }
                else if (itemId == "format.databars")
                {
                    sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(8));
                    sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(-4));
                    sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(4));
                    sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(-8));
                }
                else if (itemId == "format.top10")
                {
                    sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(0));
                    sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("ignore"));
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
                    new CellAddress(sheet.Id, 3, itemId is "chart.pie" or "table.pivottable" or
                        "format.textcontains" or "format.dateoccurring" or "format.duplicatevalues" ? 2u : 3u));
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
                if (itemId is "format.textcontains" or "format.dateoccurring" or "format.duplicatevalues" or
                    "format.aboveaverage" or "format.belowaverage" or "format.greaterthan" or "format.top10")
                {
                    var highlighted = layer.Children.OfType<Border>().Where(border =>
                        border.Background is ISolidColorBrush brush && brush.Color == Color.FromRgb(255, 199, 206)).ToArray();
                    highlighted.Should().NotBeEmpty();
                    highlighted.All(border => border.GetVisualDescendants().OfType<TextBlock>()
                        .Any(text => text.FontWeight == FontWeight.Bold &&
                            text.Foreground is ISolidColorBrush foreground && foreground.Color == Color.FromRgb(156, 0, 6)))
                        .Should().BeTrue("the preview uses the preset's dark red bold text");
                }
                if (itemId is "format.textcontains" or "format.dateoccurring" or "format.duplicatevalues")
                {
                    layer.Children.OfType<Border>().Count(border => border.Background is ISolidColorBrush brush &&
                        brush.Color == Color.FromRgb(255, 199, 206)).Should().Be(2,
                        "only matching cells are highlighted");
                }
                else if (itemId is "format.aboveaverage" or "format.belowaverage")
                {
                    layer.Children.OfType<Border>().Count(border => border.Background is ISolidColorBrush brush &&
                        brush.Color == Color.FromRgb(255, 199, 206)).Should().Be(2,
                        "the two numeric values on the selected side of the average are highlighted");
                }
                else if (itemId == "format.greaterthan")
                {
                    layer.Children.OfType<Border>().Count(border => border.Background is ISolidColorBrush brush &&
                        brush.Color == Color.FromRgb(255, 199, 206)).Should().Be(2,
                        "only values above the default threshold are highlighted");
                }
                else if (itemId == "format.top10")
                {
                    var highlights = layer.Children.OfType<Border>()
                        .Where(border => border.Background is ISolidColorBrush brush &&
                            brush.Color == Color.FromRgb(255, 199, 206))
                        .ToArray();
                    highlights.Should().HaveCount(3, "only numeric cells receive the top-ten highlight");
                }
                else if (itemId == "format.databars")
                {
                    blueDataBarPixels.Should().BeGreaterThan(100,
                        "the data-bar preview should contain blue value bars, not only an empty selection frame");
                    var dataBars = layer.Children.OfType<Panel>()
                        .Where(panel => panel.GetType().Name == "ConditionalDataBarPanel")
                        .OrderBy(panel => Canvas.GetTop(panel))
                        .ThenBy(panel => Canvas.GetLeft(panel))
                        .ToArray();
                    dataBars.Should().HaveCount(4, "each numeric cell receives a data bar");
                    var positiveBars = dataBars.Where(panel => panel.Children[0] is Rectangle
                        { Fill: LinearGradientBrush gradient } &&
                        gradient.GradientStops.Any(stop => stop.Color == Color.FromRgb(99, 142, 198)))
                        .ToArray();
                    positiveBars.Should().HaveCount(2, "positive values use the preset's blue gradient");
                    dataBars.Count(panel => panel.Children[0] is Rectangle
                        { Fill: LinearGradientBrush gradient } &&
                        gradient.GradientStops.Any(stop => stop.Color == Color.FromRgb(255, 0, 0)))
                        .Should().Be(2, "negative values use red gradients");
                    positiveBars[0].Children[0].Bounds.X.Should().BeApproximately(
                        positiveBars[1].Children[0].Bounds.X, 0.01,
                        "positive values share the zero-axis position");
                    positiveBars[0].Children[0].Bounds.Width.Should().BeApproximately(
                        positiveBars[1].Children[0].Bounds.Width * 2, 0.01,
                        "a positive value at half the maximum receives half the available width");
                }
                else if (itemId == "format.colorscale")
                {
                    var scaleFills = layer.Children.OfType<Border>()
                        .Where(border => border.Background is ISolidColorBrush brush && brush.Color.A == 255)
                        .Select(border => (Border: border, Color: ((ISolidColorBrush)border.Background!).Color))
                        .OrderBy(item => Canvas.GetTop(item.Border))
                        .ThenBy(item => Canvas.GetLeft(item.Border))
                        .Select(item => item.Color)
                        .ToArray();
                    scaleFills.Should().HaveCount(4, "text and blank cells do not receive a color scale");
                    scaleFills[0].Should().Be(Color.FromRgb(248, 105, 107), "the maximum is red");
                    scaleFills[1].Should().Be(Color.FromRgb(99, 190, 123), "the minimum is green");
                    scaleFills[2].Should().NotBe(scaleFills[3], "intermediate values have different interpolated colors");
                    var firstScale = layer.Children.OfType<Border>().First(border =>
                        border.Background is ISolidColorBrush brush && brush.Color == scaleFills[0]);
                    var x = (int)Math.Ceiling(Canvas.GetLeft(firstScale)) + 1;
                    var y = (int)Math.Ceiling(Canvas.GetTop(firstScale)) + 1;
                    var corner = bitmap!.GetPixel(x, y);
                    corner.Should().Be(new SKColor(248, 105, 107),
                        "the scale fills the cell through its corner");
                }
                else if (itemId == "format.iconset")
                {
                    var icons = layer.GetVisualDescendants().OfType<Panel>()
                        .Where(panel => panel.GetType().Name == "ConditionalIconCellPanel")
                        .Select(panel => (Viewbox)panel.Children[0])
                        .ToArray();
                    icons.Should().HaveCount(4, "text and blank cells do not receive icons");
                    var iconColors = icons.Select(icon => ((Canvas)icon.Child!).Children.OfType<Ellipse>()
                        .Select(shape => (shape.Fill as ISolidColorBrush)?.Color)
                        .First(color => color is not null))
                        .ToArray();
                    iconColors.Should().Equal(
                        Color.FromRgb(0, 176, 80), Color.FromRgb(192, 0, 0),
                        Color.FromRgb(255, 192, 0), Color.FromRgb(255, 192, 0));
                    icons.Should().OnlyContain(icon => icon.Bounds.Width > 0 && icon.Bounds.Height == icon.Bounds.Width);
                    var previewCells = layer.Children.OfType<Border>()
                        .Where(border => border.GetVisualDescendants().Any(v => v.GetType().Name == "ConditionalIconCellPanel"))
                        .ToArray();
                    previewCells.Should().HaveCount(4);
                    previewCells.Should().OnlyContain(border => border.GetVisualDescendants().OfType<TextBlock>()
                        .Any(text => text.Margin.Left > 0), "the cell value reserves space for the icon");
                }
                else if (itemId is "total.sum.row" or "total.average.row")
                {
                    item.HoverPreview.Range.Should().Be(new GridRange(
                        new CellAddress(sheet.Id, 4, 1), new CellAddress(sheet.Id, 4, 3)));
                    var targets = layer.Children.OfType<Border>()
                        .Where(border => border.BorderBrush is ISolidColorBrush brush &&
                            brush.Color == Color.FromRgb(84, 130, 53) && border.Child is null)
                        .OrderBy(Canvas.GetLeft).ToArray();
                    targets.Should().HaveCount(3, "each destination has a green preview outline");
                    targets.Select(target => Canvas.GetTop(target)).Distinct().Should().ContainSingle();
                    var values = targets.Select(target => layer.Children.OfType<Border>().Single(border =>
                        border.Child is not null && Canvas.GetLeft(border) == Canvas.GetLeft(target) &&
                        Canvas.GetTop(border) == Canvas.GetTop(target))
                        .GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray()).ToArray();
                    values[0].Should().Contain(itemId == "total.sum.row" ? "4" : "2");
                    values[1].Should().Contain(itemId == "total.sum.row" ? "6" : "3");
                }
                else if (itemId.StartsWith("sparkline.", StringComparison.Ordinal))
                {
                    var sparklines = layer.Children.OfType<Panel>()
                        .Where(panel => panel.GetType().Name == "SparklineCellPanel")
                        .OrderBy(panel => Canvas.GetTop(panel))
                        .ToArray();
                    sparklines.Should().HaveCount(2, "the header row has no sparkline");
                    GetPrivateField<IReadOnlyList<double>>(sparklines[0], "_values").Should().Equal(1d, 2d);
                    GetPrivateField<IReadOnlyList<double>>(sparklines[1], "_values").Should().Equal(3d, 4d);
                    var models = sparklines.Select(panel => GetPrivateField<SparklineModel>(panel, "_sparkline")!).ToArray();
                    models.Select(model => model.Location.Col).Should().Equal(4u, 4u);
                    var expectedKind = itemId switch
                    {
                        "sparkline.column" => SparklineKind.Column,
                        "sparkline.winloss" => SparklineKind.WinLoss,
                        _ => SparklineKind.Line
                    };
                    models.Should().OnlyContain(model => model.Kind == expectedKind);
                }
                else if (itemId == "chart.pie")
                {
                    var chartCard = layer.Children.OfType<Border>().Single(border => border.Child is Viewbox);
                    var chartCanvas = ((Viewbox)chartCard.Child!).Child.Should().BeOfType<Canvas>().Subject;
                    chartCanvas.Children.OfType<Line>().Should().BeEmpty("pie charts have no axes");
                    chartCanvas.Children.OfType<global::Avalonia.Controls.Shapes.Path>()
                        .Count(path => path.Fill is not null).Should().BeGreaterThan(0, "pie slices use filled paths");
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
