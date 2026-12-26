using System.Threading;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;

using FluentAssertions;

using FreeX.App.Avalonia.Charts;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using Free.Shared.Drawing;

using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed partial class AdvancedChartFamilyPixelTests
{
    private static readonly HeadlessUnitTestSession Session = AvaloniaParityCaptureSession.Session;

    [Fact]
    public Task CategoryAxisWithoutSource_RendersNumberedLabels() => Session.Dispatch(() =>
    {
        const int width = 400, height = 280;
        var chart = new ChartModel
        {
            Type = ChartType.Line, ShowLegend = false,
            XAxisLabelTextColor = new CellColor(210, 0, 0)
        };
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart, Categories = [],
            Series = [new ChartSeriesData { SeriesIndex = 0, Name = "S", Values = [1, 2, 3, 4] }],
            PlotArea = new PlotRect(40, 20, width - 80, height - 60),
            ChartWidth = width, ChartHeight = height, TextMeasurer = new AvaloniaTextMeasurer()
        });
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, width, height);
        canvas.Measure(new Size(width, height));
        canvas.Arrange(new Rect(0, 0, width, height));
        canvas.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text)
            .Should().Contain(["1", "2", "3", "4"]);
        using var rendered = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        // Small digits rarely cover whole pixels (that depends on the platform font and its
        // hinting), so count antialiased label ink: red clearly above the green/blue channels.
        // Gray axis glyphs keep equal channels because chart text uses grayscale antialiasing.
        bitmap.Pixels.Count(pixel => pixel.Red > 140 && pixel.Red - pixel.Green > 80 && pixel.Red - pixel.Blue > 80)
            .Should().BeGreaterThan(20, "the numbered category labels are visible in the raster");
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(ChartLegendPosition.Left)]
    [InlineData(ChartLegendPosition.Right)]
    public Task LongSideLegendText_StaysInItsGutter(ChartLegendPosition position) => Session.Dispatch(() =>
    {
        const int width = 400, height = 280;
        var chart = new ChartModel
        {
            Type = ChartType.Column, ShowLegend = true, LegendPosition = position,
            LegendTextColor = new CellColor(210, 0, 0)
        };
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Name = new string('W', 160), Values = [10] }],
            PlotArea = new PlotRect(20, 20, width - 40, height - 40),
            ChartWidth = width, ChartHeight = height, TextMeasurer = new AvaloniaTextMeasurer()
        });
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, width, height);
        canvas.Measure(new Size(width, height));
        canvas.Arrange(new Rect(0, 0, width, height));
        using var rendered = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        var ink = new List<int>();
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            // Windows subpixel antialiasing can tint gray axis glyphs (#8d4040).
            // Select the saturated legend color so those glyphs do not count as legend ink.
            if (pixel.Red > 140 && pixel.Green < 25 && pixel.Blue < 25)
                ink.Add(x);
        }
        ink.Should().NotBeEmpty();
        ink.Min().Should().BeGreaterThanOrEqualTo((int)layout.Legend.Bounds.Left);
        ink.Max().Should().BeLessThanOrEqualTo((int)layout.Legend.Bounds.Right);
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task RotatedCategoryLabelsAndTitle_StayInsideChart(bool top, bool title) => Session.Dispatch(() =>
    {
        const int width = 440, height = 320;
        var chart = new ChartModel
        {
            Type = ChartType.Column, ShowLegend = false,
            XAxisCrosses = top ? ChartAxisCrosses.Maximum : ChartAxisCrosses.Minimum,
            XAxisLabelAngle = 60, XAxisLabelFontSize = 18, XAxisLabelTextColor = new CellColor(210, 0, 0),
            XAxisTitle = title ? "Category title" : null, XAxisTitleFontSize = 18,
            XAxisTitleTextColor = new CellColor(0, 150, 0)
        };
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart, Categories = ["Long category label one", "Long category label two"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] }],
            PlotArea = new PlotRect(28, 28, width - 56, height - 56),
            ChartWidth = width, ChartHeight = height, TextMeasurer = new AvaloniaTextMeasurer()
        });
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, width, height);
        canvas.Measure(new Size(width, height));
        canvas.Arrange(new Rect(0, 0, width, height));
        using var rendered = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        var labelRows = new List<int>();
        var titleRows = new List<int>();
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.Red > 140 && pixel.Green < 70 && pixel.Blue < 70) labelRows.Add(y);
            if (pixel.Green > 90 && pixel.Red < 70 && pixel.Blue < 70) titleRows.Add(y);
        }
        labelRows.Should().NotBeEmpty();
        labelRows.Min().Should().BeGreaterThan(2);
        labelRows.Max().Should().BeLessThan(height - 3);
        if (title)
        {
            titleRows.Should().NotBeEmpty();
            titleRows.Min().Should().BeGreaterThan(2);
            titleRows.Max().Should().BeLessThan(height - 3);
            if (top) titleRows.Max().Should().BeLessThan(labelRows.Min());
            else titleRows.Min().Should().BeGreaterThan(labelRows.Max());
        }
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Bar)]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public Task ValueFromCells_RendersAtPlottedEndpoint(ChartType type) => Session.Dispatch(() =>
    {
        const int width = 400, height = 300;
        var chart = new ChartModel
        {
            Type = type, ShowLegend = false, DataLabelTextColor = new CellColor(210, 0, 0),
            ShowSecondaryAxis = type == ChartType.Column, SecondaryAxisSeriesIndexes = [1],
            YAxisMinimum = 0, YAxisMaximum = 1000, SecondaryAxisMinimum = 0, SecondaryAxisMaximum = 10
        };
        chart.RangeDataLabels.Add(new ChartRangeDataLabel(1, 0, "Growth"));
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A", "B"],
            Series =
            [
                new ChartSeriesData { SeriesIndex = 0, Values = [100, 200], XValues = [1, 2], SizeValues = [1, 1] },
                new ChartSeriesData { SeriesIndex = 1, Values = [5, 6], XValues = [3, 4], SizeValues = [1, 1] }
            ],
            PlotArea = new PlotRect(28, 20, 340, 250), ChartWidth = width, ChartHeight = height,
            TextMeasurer = new AvaloniaTextMeasurer()
        });
        var label = layout.DataLabels.Single(item => item.Text == "Growth");
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, width, height);
        canvas.Measure(new Size(width, height));
        canvas.Arrange(new Rect(0, 0, width, height));
        using var rendered = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        var ink = 0;
        for (var y = Math.Max(0, (int)label.Bounds.Top - 3); y < Math.Min(height, (int)label.Bounds.Bottom + 3); y++)
        for (var x = Math.Max(0, (int)label.Bounds.Left - 3); x < Math.Min(width, (int)label.Bounds.Right + 3); x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.Red > 150 && pixel.Green < 80 && pixel.Blue < 80) ink++;
        }
        ink.Should().BeGreaterThan(10, "the value-from-cells text should be painted at its laid-out position");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task SecondaryAxis_LargeTickLabelsStayInsideChart() => Session.Dispatch(() =>
    {
        const int width = 400, height = 300;
        var chart = new ChartModel
        {
            Type = ChartType.Column, ShowLegend = false, ShowSecondaryAxis = true,
            SecondaryAxisSeriesIndexes = [1], YAxisLabelFontSize = 10,
            SecondaryAxisLabelFontSize = 32, SecondaryAxisLabelTextColor = new CellColor(0, 160, 0)
        };
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A", "B"],
            Series =
            [
                new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] },
                new ChartSeriesData { SeriesIndex = 1, Values = [100, 200] }
            ],
            PlotArea = new PlotRect(30, 20, 350, 240), ChartWidth = width, ChartHeight = height,
            TextMeasurer = new AvaloniaTextMeasurer()
        });
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, width, height);
        canvas.Measure(new Size(width, height));
        canvas.Arrange(new Rect(0, 0, width, height));
        using var rendered = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        var ink = 0;
        var clippedEdgeInk = 0;
        for (var y = 0; y < height; y++)
        for (var x = (int)layout.PlotArea.Right + 5; x < width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.Green > 90 && pixel.Red < 80 && pixel.Blue < 80)
            {
                ink++;
                if (x >= width - 3) clippedEdgeInk++;
            }
        }
        ink.Should().BeGreaterThan(50);
        clippedEdgeInk.Should().Be(0, "plot right is {0}, axis at {1}, labels {2}", layout.PlotArea.Right, layout.SecondaryValueAxis!.LinePosition, string.Join("|", layout.SecondaryValueAxis.Ticks.Select(t => t.Label)));
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task StackedErrorBars_PaintOverLaterSeries() => Session.Dispatch(() =>
    {
        var chart = new ChartModel
        {
            Type = ChartType.StackedColumn, ShowLegend = false, ShowErrorBars = true,
            ErrorBarKind = ChartErrorBarKind.FixedValue, ErrorBarValue = 5,
            ErrorBarColor = new CellColor(210, 20, 40), ErrorBarThickness = 2,
            SeriesErrorBars = [new ChartSeriesErrorBars
            {
                SeriesIndex = 0, Kind = ChartErrorBarKind.FixedValue, Value = 5,
                Color = new CellColor(210, 20, 40), Thickness = 2
            }]
        };
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A", "B"],
            Series =
            [
                new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] },
                new ChartSeriesData { SeriesIndex = 1, Values = [15, 25] }
            ],
            PlotArea = new PlotRect(8, 8, 304, 224), ChartWidth = 320, ChartHeight = 240,
            TextMeasurer = new AvaloniaTextMeasurer()
        });
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 320, 240);
        canvas.Measure(new Size(320, 240));
        canvas.Arrange(new Rect(0, 0, 320, 240));
        using var rendered = new RenderTargetBitmap(new PixelSize(320, 240), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        var whiskers = layout.Series[0].ErrorBars!.Whiskers;
        whiskers.Should().HaveCount(2);
        foreach (var whisker in whiskers)
        {
            var x = (int)Math.Round((whisker.Center.X + whisker.PlusEnd.X) / 2);
            var y = (int)Math.Round((whisker.Center.Y + whisker.PlusEnd.Y) / 2);
            var redInk = false;
            for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
            {
                var pixel = bitmap.GetPixel(x + dx, y + dy);
                redInk |= pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100;
            }
            redInk.Should().BeTrue("the next stacked series must not cover the whisker");
        }
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(ChartType.Bar)]
    [InlineData(ChartType.StackedColumn)]
    [InlineData(ChartType.StackedBar)]
    public Task ErrorBars_RenderAtTheOwningBarEndpoint(ChartType type) => Session.Dispatch(() =>
    {
        var chart = new ChartModel
        {
            Type = type, ShowLegend = false, ShowErrorBars = true,
            ErrorBarKind = ChartErrorBarKind.FixedValue, ErrorBarValue = 5,
            ErrorBarColor = new CellColor(210, 20, 40), ErrorBarThickness = 2,
            SeriesErrorBars = [new ChartSeriesErrorBars
            {
                SeriesIndex = 1, Kind = ChartErrorBarKind.FixedValue, Value = 5,
                Color = new CellColor(210, 20, 40), Thickness = 2
            }]
        };
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A", "B"],
            Series =
            [
                new ChartSeriesData { SeriesIndex = 0, Values = [10, 20] },
                new ChartSeriesData { SeriesIndex = 1, Values = [15, 25] }
            ],
            PlotArea = new PlotRect(8, 8, 304, 224), ChartWidth = 320, ChartHeight = 240,
            TextMeasurer = new AvaloniaTextMeasurer()
        });
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 320, 240);
        canvas.Measure(new Size(320, 240));
        canvas.Arrange(new Rect(0, 0, 320, 240));
        using var rendered = new RenderTargetBitmap(new PixelSize(320, 240), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        var whiskers = layout.Series[1].ErrorBars!.Whiskers;
        whiskers.Should().HaveCount(2);
        foreach (var whisker in whiskers)
        {
            var x = (int)Math.Round((whisker.Center.X + whisker.PlusEnd.X) / 2);
            var y = (int)Math.Round((whisker.Center.Y + whisker.PlusEnd.Y) / 2);
            var found = false;
            for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
            {
                if (x + dx < 0 || x + dx >= bitmap.Width || y + dy < 0 || y + dy >= bitmap.Height)
                    continue;
                var pixel = bitmap.GetPixel(x + dx, y + dy);
                found |= pixel.Red > 150 && pixel.Green < 100 && pixel.Blue < 100;
            }
            found.Should().BeTrue();
        }
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task BubblePoints_RespectMarkerStyleAndColorOverrides() => Session.Dispatch(() =>
    {
        var chart = new ChartModel
        {
            Type = ChartType.Bubble,
            ShowLegend = false,
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(30, 90, 180))],
            PointMarkerFormats =
            [
                new ChartPointMarkerFormat(0, 0, MarkerStyle: ChartMarkerStyle.Diamond, FillColor: new CellColor(220, 30, 40)),
                new ChartPointMarkerFormat(0, 1, MarkerStyle: ChartMarkerStyle.None),
            ],
        };
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart, Categories = ["A", "B", "C"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Values = [5, 9, 6], XValues = [1, 2, 3], SizeValues = [20, 20, 20] }],
            PlotArea = new PlotRect(8, 8, 304, 224), ChartWidth = 320, ChartHeight = 240,
            TextMeasurer = new AvaloniaTextMeasurer(),
        });
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 320, 240);
        canvas.Measure(new Size(320, 240));
        canvas.Arrange(new Rect(0, 0, 320, 240));
        using var rendered = new RenderTargetBitmap(new PixelSize(320, 240), new Vector(96, 96));
        rendered.Render(canvas);
        using var png = new MemoryStream();
        rendered.Save(png);
        using var bitmap = SKBitmap.Decode(png.ToArray())!;
        var redPixels = 0;
        for (var y = 0; y < bitmap.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
            if (bitmap.GetPixel(x, y) == new SKColor(220, 30, 40))
                redPixels++;
        redPixels.Should().BeGreaterThan(10);
        canvas.Children.OfType<global::Avalonia.Controls.Shapes.Path>()
            .Where(path => path.Fill is ISolidColorBrush brush && brush.Color == Color.FromRgb(220, 30, 40))
            .Should().ContainSingle();
        canvas.Children.OfType<Ellipse>().Should().ContainSingle("the hidden point should have no marker");
        return true;
    }, CancellationToken.None);

    [Theory]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.Area)]
    public Task Span_RendersAcrossBlankCategories(ChartType type) => Session.Dispatch(() =>
    {
        var chart = new ChartModel { Type = type, ShowLegend = false };
        (SKBitmap Bitmap, LayoutPoint Middle) Capture(ChartBlankDisplayMode mode)
        {
            chart.BlankDisplayMode = mode;
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A", "B", "C"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Series", Values = [10, null, 10] }],
                PlotArea = new PlotRect(8, 8, 304, 224), ChartWidth = 320, ChartHeight = 240,
                TextMeasurer = new AvaloniaTextMeasurer()
            });
            var points = layout.Series[0].Points.Where(point => double.IsFinite(point.Position.Y)).ToArray();
            var middle = new LayoutPoint((points[0].Position.X + points[1].Position.X) / 2, points[0].Position.Y);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 320, 240);
            canvas.Measure(new Size(320, 240));
            canvas.Arrange(new Rect(0, 0, 320, 240));
            using var rendered = new RenderTargetBitmap(new PixelSize(320, 240), new Vector(96, 96));
            rendered.Render(canvas);
            using var png = new MemoryStream();
            rendered.Save(png);
            return (SKBitmap.Decode(png.ToArray())!, middle);
        }
        var (gap, middle) = Capture(ChartBlankDisplayMode.Gap);
        var (span, _) = Capture(ChartBlankDisplayMode.Span);
        using (gap)
        using (span)
        {
            int CountBlue(SKBitmap bitmap)
            {
                var count = 0;
                for (var y = Math.Max(0, (int)middle.Y - 2); y < Math.Min(240, (int)middle.Y + 12); y++)
                for (var x = Math.Max(0, (int)middle.X - 5); x < Math.Min(320, (int)middle.X + 6); x++)
                {
                    var color = bitmap.GetPixel(x, y);
                    if (color.Blue > color.Red + 20) count++;
                }
                return count;
            }
            CountBlue(span).Should().BeGreaterThan(CountBlue(gap) + 10);
        }
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task StackedArea_RendersLabelsAtCumulativeBandEdges() => Session.Dispatch(() =>
    {
        var chart = new ChartModel { Type = ChartType.StackedArea, ShowLegend = false };
        ChartLayoutRequest Request() => new()
        {
            Chart = chart,
            Categories = ["A", "B", "C"],
            Series =
            [
                new ChartSeriesData { SeriesIndex = 0, Name = "Lower", Values = [10, 20, 15] },
                new ChartSeriesData { SeriesIndex = 1, Name = "Upper", Values = [5, null, 9] }
            ],
            PlotArea = new PlotRect(8, 8, 304, 224),
            ChartWidth = 320,
            ChartHeight = 240,
            TextMeasurer = new AvaloniaTextMeasurer()
        };
        SKBitmap Capture()
        {
            var layout = ChartLayoutEngine.Layout(Request());
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 320, 240);
            canvas.Measure(new Size(320, 240));
            canvas.Arrange(new Rect(0, 0, 320, 240));
            using var rendered = new RenderTargetBitmap(new PixelSize(320, 240), new Vector(96, 96));
            rendered.Render(canvas);
            using var png = new MemoryStream();
            rendered.Save(png);
            return SKBitmap.Decode(png.ToArray())!;
        }
        using var withoutLabels = Capture();
        chart.ShowDataLabels = true;
        var labeledLayout = ChartLayoutEngine.Layout(Request());
        labeledLayout.DataLabels.Should().HaveCount(5);
        var labeledCanvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(labeledLayout, 320, 240);
        labeledCanvas.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text)
            .Should().Contain(["10", "20", "15", "5", "9"]);
        using var withLabels = Capture();
        var changed = 0;
        for (var y = 0; y < 240; y++)
        for (var x = 0; x < 320; x++)
            if (withLabels.GetPixel(x, y) != withoutLabels.GetPixel(x, y)) changed++;
        changed.Should().BeGreaterThan(30, "the label text must be painted in the chart raster");
        return true;
    }, CancellationToken.None);

    [Fact]
    public Task BoxAndWhisker_UsesWpfBoxPaletteAndRendersOutlierMarkers() =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.BoxAndWhisker, ShowLegend = false };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["Revenue", "Cost"],
                Series =
                [
                    new ChartSeriesData { SeriesIndex = 0, Name = "North", Values = [1, 2, 3, 4, 100] },
                    new ChartSeriesData { SeriesIndex = 1, Name = "South", Values = [10, 20, 30, 40, 400] },
                ],
                PlotArea = new PlotRect(8, 8, 304, 224),
                ChartWidth = 320,
                ChartHeight = 240,
                TextMeasurer = new AvaloniaTextMeasurer(),
            };
            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 320, 240);
            canvas.Measure(new Size(320, 240));
            canvas.Arrange(new Rect(0, 0, 320, 240));

            using var rendered = new RenderTargetBitmap(new PixelSize(320, 240), new Vector(96, 96));
            rendered.Render(canvas);
            using var png = new MemoryStream();
            rendered.Save(png);
            using var bitmap = SKBitmap.Decode(png.ToArray());
            bitmap.Should().NotBeNull();

            CountColorPixels(bitmap!, new SKColor(0x5B, 0x9B, 0xD5)).Should().BeGreaterThan(100,
                "box bodies should use WPF/OxyPlot's fixed blue fill");
            CountColorPixels(bitmap!, new SKColor(0x1F, 0x49, 0x7D)).Should().BeGreaterThan(100,
                "whiskers and box outlines should use WPF's dark-blue 1.5-point stroke");

            var outliers = layout.Series.Single(series => series.SeriesIndex == -3).Points;
            outliers.Should().HaveCount(2, "both deliberately extreme values are outside the 1.5×IQR fence");
            foreach (var outlier in outliers)
            {
                var centerX = (int)Math.Round(outlier.Position.X);
                var centerY = (int)Math.Round(outlier.Position.Y);
                var borderPixelsNearOutlier = Enumerable.Range(Math.Max(0, centerY - 5), Math.Min(bitmap!.Height, centerY + 6) - Math.Max(0, centerY - 5))
                    .SelectMany(y => Enumerable.Range(Math.Max(0, centerX - 5), Math.Min(bitmap.Width, centerX + 6) - Math.Max(0, centerX - 5))
                        .Select(x => bitmap.GetPixel(x, y)))
                    .Count(color => color == new SKColor(0x1F, 0x49, 0x7D));
                borderPixelsNearOutlier.Should().BeGreaterThan(0,
                    "each outlier should have the matching dark-blue, 2-point circle outline");
            }
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task Funnel_UsesTranslucentThemeStagesAndCenteredWhiteTenPointLabels() =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Funnel, ShowLegend = false };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["Qualified", "Proposal", "Closed"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Pipeline", Values = [100, 60, 30] }],
                PlotArea = new PlotRect(8, 8, 304, 224),
                ChartWidth = 320,
                ChartHeight = 240,
                TextMeasurer = new AvaloniaTextMeasurer(),
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 320, 240);
            var stages = canvas.Children.OfType<Rectangle>()
                .Where(rectangle => rectangle.Fill is ISolidColorBrush brush && brush.Color.A == 210)
                .ToArray();
            stages.Should().HaveCount(3);
            foreach (var stage in stages)
            {
                stage.Stroke.Should().BeAssignableTo<ISolidColorBrush>().Which.Color.Should().Be(Color.FromRgb(255, 255, 255));
                stage.StrokeThickness.Should().Be(1.5);
            }

            var labels = canvas.GetVisualDescendants().OfType<TextBlock>().ToArray();
            labels.Select(label => label.Text).Should().Equal("Qualified", "Proposal", "Closed");
            foreach (var label in labels)
            {
                label.FontSize.Should().Be(10);
                label.Foreground.Should().BeAssignableTo<ISolidColorBrush>().Which.Color.Should().Be(Color.FromRgb(255, 255, 255));
            }

            canvas.Measure(new Size(320, 240));
            canvas.Arrange(new Rect(0, 0, 320, 240));
            using var rendered = new RenderTargetBitmap(new PixelSize(320, 240), new Vector(96, 96));
            rendered.Render(canvas);
            using var png = new MemoryStream();
            rendered.Save(png);
            using var bitmap = SKBitmap.Decode(png.ToArray());
            bitmap.Should().NotBeNull();
            CountColorPixels(bitmap!, new SKColor(62, 124, 152)).Should().BeGreaterThan(100,
                "the Accent 1 funnel stage should use WPF's 210/255 fill alpha over the chart surface");
            return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Funnel_EmptyOrAllZeroInputHasNoStagesOrLabels(bool allZero) =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Funnel, ShowLegend = false };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["First", "Second"],
                Series =
                [
                    new ChartSeriesData
                    {
                        SeriesIndex = 0,
                        Name = "Pipeline",
                        Values = allZero ? [0, 0] : [],
                    },
                ],
                PlotArea = new PlotRect(8, 8, 304, 224),
                ChartWidth = 320,
                ChartHeight = 240,
                TextMeasurer = new AvaloniaTextMeasurer(),
            });
            layout.Series.Should().BeEmpty();
            layout.DataLabels.Should().BeEmpty();

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 320, 240);
            canvas.Children.OfType<Rectangle>()
                .Where(rectangle => rectangle.Fill is ISolidColorBrush brush && brush.Color.A == 210)
                .Should().BeEmpty();
            canvas.Children.OfType<TextBlock>().Should().BeEmpty();
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task Sunburst_UsesPositiveSlicePaletteOutsideValueLabelsAndWpfRingStyling() =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Sunburst, ShowLegend = false };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["North", "Zero", "Negative", "South"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Sales", Values = [10, 0, -5, 30] }],
                PlotArea = new PlotRect(8, 8, 304, 224),
                ChartWidth = 320,
                ChartHeight = 240,
                TextMeasurer = new AvaloniaTextMeasurer(),
            });
            var slices = layout.Series.Single().Slices;
            slices.Should().HaveCount(2, "zero and negative values do not produce Sunburst slices");
            slices.Select(slice => slice.PaletteIndex).Should().Equal(new[] { 0, 1 },
                "the Accent palette advances only across positive slices");
            layout.DataLabels.Select(label => label.Text).Should().Equal("10", "30");
            var center = layout.PlotArea.Center;
            foreach (var label in layout.DataLabels)
            {
                var radius = Math.Sqrt(Math.Pow(label.Anchor.X - center.X, 2) + Math.Pow(label.Anchor.Y - center.Y, 2));
                radius.Should().BeGreaterThan(slices[0].Arc.OuterRadius,
                    "WPF places the numeric labels outside the ring");
            }

            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 320, 240);
            var paths = canvas.Children.OfType<global::Avalonia.Controls.Shapes.Path>().ToArray();
            paths.Should().HaveCount(2);
            paths.Should().OnlyContain(path => path.StrokeThickness == 1.5);
            canvas.GetVisualDescendants().OfType<TextBlock>().Select(label => label.Text).Should().Equal("10", "30");

            canvas.Measure(new Size(320, 240));
            canvas.Arrange(new Rect(0, 0, 320, 240));
            using var rendered = new RenderTargetBitmap(new PixelSize(320, 240), new Vector(96, 96));
            rendered.Render(canvas);
            using var png = new MemoryStream();
            rendered.Save(png);
            using var bitmap = SKBitmap.Decode(png.ToArray());
            bitmap.Should().NotBeNull();
            CountColorPixels(bitmap!, new SKColor(21, 96, 130)).Should().BeGreaterThan(100);
            CountColorPixels(bitmap!, new SKColor(233, 113, 50)).Should().BeGreaterThan(100);
            return true;
        }, CancellationToken.None);

    [Fact]
    public Task Treemap_UsesActiveThemePaletteInPositiveTileOrder() =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel { Type = ChartType.Treemap, ShowLegend = false };
            var theme = WorkbookTheme.Office
                .WithColor(WorkbookThemeColorSlot.Accent1, new CellColor(10, 80, 200))
                .WithColor(WorkbookThemeColorSlot.Accent2, new CellColor(200, 50, 30));
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["First", "Zero", "Negative", "Last"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Sales", Values = [10, 0, -5, 20] }],
                PlotArea = new PlotRect(8, 8, 304, 224),
                ChartWidth = 320,
                ChartHeight = 240,
                TextMeasurer = new AvaloniaTextMeasurer(),
            });
            layout.Series.Single().Bars.Select(bar => bar.PointIndex).Should().Equal(new[] { 0, 3 },
                "the tile source indexes remain intact when non-positive values are skipped");
            layout.DataLabels.Select(label => label.Text).Should().Equal("First", "Last");

            var canvas = new AvaloniaChartRenderer(chart, theme).Render(layout, 320, 240);
            var tiles = canvas.Children.OfType<Rectangle>()
                .Where(rectangle => rectangle.Fill is ISolidColorBrush brush && brush.Color.A == 220)
                .ToArray();
            tiles.Should().HaveCount(2);
            tiles.Select(tile => ((ISolidColorBrush)tile.Fill!).Color)
                .Should().Equal(Color.FromArgb(220, 10, 80, 200), Color.FromArgb(220, 200, 50, 30));
            var labels = canvas.Children.OfType<TextBlock>().ToArray();
            labels.Select(label => label.Text).Should().Equal("First", "Last");
            foreach (var label in labels)
            {
                label.FontSize.Should().Be(10);
                label.Foreground.Should().BeAssignableTo<ISolidColorBrush>().Which.Color.Should().Be(Color.FromRgb(255, 255, 255));
            }

            canvas.Measure(new Size(320, 240));
            canvas.Arrange(new Rect(0, 0, 320, 240));
            using var rendered = new RenderTargetBitmap(new PixelSize(320, 240), new Vector(96, 96));
            rendered.Render(canvas);
            using var png = new MemoryStream();
            rendered.Save(png);
            using var bitmap = SKBitmap.Decode(png.ToArray());
            bitmap.Should().NotBeNull();
            CountColorPixels(bitmap!, new SKColor(44, 104, 208)).Should().BeGreaterThan(100);
            var lastTile = layout.Series.Single().Bars[1].Rect;
            bitmap!.GetPixel((int)lastTile.Left + 10, (int)lastTile.Top + 20)
                .Should().Be(new SKColor(208, 78, 61));
            CountNearColorPixels(bitmap!, new SKColor(208, 78, 61), tolerance: 1).Should().BeGreaterThan(100);
            return true;
        }, CancellationToken.None);

    [Theory]
    [InlineData(ChartType.Funnel, false)]
    [InlineData(ChartType.Histogram, false)]
    [InlineData(ChartType.Pareto, false)]
    [InlineData(ChartType.BoxAndWhisker, false)]
    [InlineData(ChartType.Treemap, false)]
    [InlineData(ChartType.Sunburst, false)]
    [InlineData(ChartType.Surface, false)]
    [InlineData(ChartType.Surface, true)]
    [InlineData(ChartType.ThreeDSurface, false)]
    [InlineData(ChartType.ThreeDSurface, true)]
    public Task AdvancedChartFamily_RendersNonBlankSkiaPixels(ChartType chartType, bool wireframe) =>
        Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = chartType,
                SurfaceWireframe = wireframe,
                ShowLegend = true,
                LegendPosition = ChartLegendPosition.Right,
                Title = $"{chartType} sample",
            };
            var request = new ChartLayoutRequest
            {
                Chart = chart,
                Categories = ["North", "South", "East", "West"],
                Series =
                [
                    new ChartSeriesData { SeriesIndex = 0, Name = "Sales", Values = [8, 24, 15, 31] },
                    new ChartSeriesData { SeriesIndex = 1, Name = "Costs", Values = [4, 12, 9, 18] },
                ],
                PlotArea = new PlotRect(8, 8, 304, 224),
                ChartWidth = 320,
                ChartHeight = 240,
                TextMeasurer = new AvaloniaTextMeasurer(),
            };
            var layout = ChartLayoutEngine.Layout(request);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 320, 240);
            canvas.Measure(new Size(320, 240));
            canvas.Arrange(new Rect(0, 0, 320, 240));

            using var rendered = new RenderTargetBitmap(new PixelSize(320, 240), new Vector(96, 96));
            rendered.Render(canvas);
            using var png = new MemoryStream();
            rendered.Save(png);
            using var bitmap = SKBitmap.Decode(png.ToArray());
            bitmap.Should().NotBeNull($"the Avalonia {chartType} {(wireframe ? "wireframe " : string.Empty)}chart should rasterize");

            var inkPixels = 0;
            for (var y = 0; y < bitmap!.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                if (pixel.Alpha > 0 && (pixel.Red < 235 || pixel.Green < 235 || pixel.Blue < 235))
                    inkPixels++;
            }

            inkPixels.Should().BeGreaterThan(300,
                $"the Avalonia {chartType} {(wireframe ? "wireframe " : string.Empty)}chart should paint chart content instead of only a blank frame");
            return true;
        }, CancellationToken.None);

    private static int CountColorPixels(SKBitmap bitmap, SKColor color) =>
        Enumerable.Range(0, bitmap.Width * bitmap.Height)
            .Count(index => bitmap.GetPixel(index % bitmap.Width, index / bitmap.Width) == color);

    private static int CountNearColorPixels(SKBitmap bitmap, SKColor color, int tolerance) =>
        Enumerable.Range(0, bitmap.Width * bitmap.Height)
            .Select(index => bitmap.GetPixel(index % bitmap.Width, index / bitmap.Width))
            .Count(pixel => Math.Abs(pixel.Red - color.Red) <= tolerance &&
                            Math.Abs(pixel.Green - color.Green) <= tolerance &&
                            Math.Abs(pixel.Blue - color.Blue) <= tolerance);
}
