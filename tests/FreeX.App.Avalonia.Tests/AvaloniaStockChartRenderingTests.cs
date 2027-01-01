using System.Threading;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using System.Globalization;

using FluentAssertions;

using Free.Shared.Drawing;
using Free.Shared.Pdf;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Services;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaStockChartRenderingTests
{
    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Theory]
    [InlineData(null, 15.0)]
    [InlineData(45.0, 45.0)]
    public async Task VolumeStockUsesIndependentPriceLabelRotationAndReversedVolumeAxis(
        double? priceAngle, double expectedAngle)
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Stock, ShowLegend = false, YAxisReverseOrder = true,
                YAxisLabelAngle = 15, SecondaryAxisLabelAngle = priceAngle,
                SecondaryAxisNumberFormatCode = "0.00"
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["Day 1", "Day 2"],
                Series = [new ChartSeriesData
                {
                    SeriesIndex = 0, Values = [15, 18], HighValues = [18, 22],
                    LowValues = [10, 12], VolumeValues = [100, 200]
                }],
                PlotArea = new PlotRect(40, 20, 400, 200), ChartWidth = 540, ChartHeight = 280,
                TextMeasurer = new AvaloniaTextMeasurer()
            });
            var volumeAxis = Assert.IsType<AxisLayout>(layout.ValueAxis);
            var priceAxis = Assert.IsType<AxisLayout>(layout.SecondaryValueAxis);
            Assert.True(volumeAxis.Scale.Transform(0) < volumeAxis.Scale.Transform(100));
            Assert.Equal(expectedAngle, priceAxis.LabelAngle);
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 540, 280);
            var priceLabel = priceAxis.Ticks.First(tick => tick.Label.Contains('.')).Label;
            var label = canvas.Children.OfType<TextBlock>().Single(item => item.Text == priceLabel);
            Assert.Equal(expectedAngle, Assert.IsType<RotateTransform>(label.RenderTransform).Angle);
        }, CancellationToken.None);
    }

    [Fact]
    public void OhlcWithoutUpDownBars_RendersHighLowWickAndOpenCloseTicks()
    {
        var canvas = RenderStock(new ChartModel { Type = ChartType.Stock, ShowUpDownBars = false });

        var lines = canvas.Children.OfType<Line>().ToArray();
        lines.Should().HaveCount(3, "OHLC without Up/Down Bars is a wick and two open/close ticks");
        lines.Should().Contain(line =>
            line.StartPoint == new Point(50, 20) && line.EndPoint == new Point(50, 80));
        lines.Should().Contain(line =>
            line.StartPoint == new Point(46, 40) && line.EndPoint == new Point(50, 40));
        lines.Should().Contain(line =>
            line.StartPoint == new Point(50, 60) && line.EndPoint == new Point(54, 60));
        canvas.Children.OfType<Rectangle>().Should().NotContain(rectangle => rectangle.Width == 8,
            "a candle body is reserved for charts with Up/Down Bars enabled");
    }

    [Fact]
    public void OhlcWithUpDownBars_RendersCandlestickBody()
    {
        var canvas = RenderStock(new ChartModel
        {
            Type = ChartType.Stock,
            ShowUpDownBars = true,
            UpDownBarGapWidth = 150,
            UpBarBorderThickness = 1,
            DownBarBorderThickness = 2.5,
        });

        canvas.Children.OfType<Line>().Should().ContainSingle("the high-low wick remains visible");
        var candleBody = canvas.Children.OfType<Rectangle>().Single(rectangle => rectangle.Width == 40);
        Canvas.GetLeft(candleBody).Should().Be(30);
        Canvas.GetTop(candleBody).Should().Be(40);
        candleBody.Height.Should().Be(20);
        candleBody.StrokeThickness.Should().Be(1,
            "the rising candle uses the configured up border thickness");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Candles_UseTheirOwnDirectionBorder(bool rising)
    {
        var up = new CellColor(20, 140, 50);
        var down = new CellColor(180, 30, 40);
        var chart = new ChartModel
        {
            Type = ChartType.Stock, ShowUpDownBars = true,
            UpBarBorderColor = up, DownBarBorderColor = down,
            UpBarBorderThickness = 1, DownBarBorderThickness = 3
        };
        var layout = new ChartLayout
        {
            Type = ChartType.Stock, PlotArea = new LayoutRect(0, 0, 100, 100),
            Series = [new SeriesLayout
            {
                SeriesIndex = 0, Name = "Price", Kind = SeriesGeometryKind.StockBars,
                StockElements = [new StockElement(0, 50, 20, 80, 40, 60,
                    101, 110, 90, rising ? 105 : 95, HasOpen: true)]
            }]
        };
        var body = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 100, 100)
            .Children.OfType<Rectangle>().Single(rectangle => rectangle.Height == 20);
        ((ISolidColorBrush)body.Stroke!).Color.Should().Be(rising
            ? Color.FromRgb(20, 140, 50) : Color.FromRgb(180, 30, 40));
        body.StrokeThickness.Should().Be(rising ? 1 : 3);
    }

    [Fact]
    public void HighLowLineOptions_RenderStyledOverlay()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Stock,
            HighLowLineColor = new CellColor(210, 30, 45),
            HighLowLineThickness = 2.5,
            HighLowLineDashStyle = ChartLineDashStyle.Dot,
            ShowHighLowLines = true,
        };

        var overlay = RenderStock(chart).Children.OfType<Line>()
            .Single(line => line.StrokeThickness == 2.5);

        overlay.StartPoint.Should().Be(new Point(50, 20));
        overlay.EndPoint.Should().Be(new Point(50, 80));
        ((ISolidColorBrush)overlay.Stroke!).Color.Should().Be(Color.FromRgb(210, 30, 45));
        overlay.StrokeDashArray.Should().Equal(1.5, 1.5);
    }

    [Fact]
    public void DropLines_UsePriceAxisAndAuthoredStyle()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Stock,
            ShowDropLines = true,
            DropLineColor = new CellColor(210, 30, 45),
            DropLineThickness = 2.5,
            DropLineDashStyle = ChartLineDashStyle.Dash,
        };

        var line = RenderStock(chart, withPriceAxis: true).Children.OfType<Line>()
            .Single(item => item.StrokeThickness == 2.5);
        line.StartPoint.Should().Be(new Point(50, 50), "the secondary price axis crosses zero halfway up");
        line.EndPoint.Should().Be(new Point(50, 60));
        ((ISolidColorBrush)line.Stroke!).Color.Should().Be(Color.FromRgb(210, 30, 45));
        line.StrokeDashArray.Should().Equal(4, 3);

        chart.ShowDropLines = false;
        RenderStock(chart, withPriceAxis: true).Children.OfType<Line>()
            .Should().NotContain(item => item.StrokeThickness == 2.5);
    }

    [Fact]
    public void PdfStockLines_IncludeAuthoredDropAndHighLowOverlays()
    {
        var drop = new CellColor(210, 30, 45);
        var highLow = new CellColor(30, 170, 45);
        var page = BuildStockPdf(new ChartModel
        {
            Type = ChartType.Stock,
            ShowDropLines = true,
            DropLineColor = drop,
            DropLineThickness = 2.5,
            DropLineDashStyle = ChartLineDashStyle.Dash,
            ShowHighLowLines = true,
            HighLowLineColor = highLow,
            HighLowLineThickness = 3,
            HighLowLineDashStyle = ChartLineDashStyle.Dot,
        });
        var lines = Flatten(page.Ops).OfType<PdfLine>().ToArray();
        lines.Where(line => line.Color == ToPdfColor(drop)).Should().HaveCountGreaterThan(2);
        lines.Where(line => line.Color == ToPdfColor(highLow)).Should().HaveCountGreaterThan(2);
    }

    [Fact]
    public Task StockDateCategories_UseCalendarPositionsAndUniformCategoryScaledCandles() =>
        Session.Dispatch(() =>
        {
        var chart = new ChartModel
        {
            Type = ChartType.Stock,
            ShowUpDownBars = true,
            UpDownBarGapWidth = 150,
            ShowLegend = false,
        };
        var categories = new[] { "2026-01-02", "2026-01-02", "2026-01-09", "2026-03-15" };
        var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
        {
            Chart = chart,
            Categories = categories,
            Series =
            [
                new ChartSeriesData
                {
                    SeriesIndex = 0,
                    Name = "Price",
                    Values = [15, 14, 18, 23],
                    OpenValues = [12, 16, 15, 20],
                    HighValues = [18, 19, 21, 28],
                    LowValues = [10, 11, 13, 17],
                },
            ],
            PlotArea = new PlotRect(40, 20, 500, 220),
            ChartWidth = 600,
            ChartHeight = 300,
            TextMeasurer = new FakeAxisTestMeasurer(),
        });

        var stock = layout.Series.Single(series => series.Kind == SeriesGeometryKind.StockBars);
        stock.StockElements.Should().HaveCount(4);
        stock.StockElements[0].X.Should().Be(stock.StockElements[1].X,
            "duplicate trading dates share a calendar coordinate while retaining both OHLC records");
        stock.StockElements[2].X.Should().BeGreaterThan(stock.StockElements[1].X);
        stock.StockElements[3].X.Should().BeGreaterThan(stock.StockElements[2].X);

        var dateLabels = layout.CategoryAxis!.Ticks
            .Select(tick => tick.Label)
            .Where(label => !string.IsNullOrWhiteSpace(label))
            .Select(label => DateTime.Parse(label, CultureInfo.CurrentCulture).Date)
            .ToArray();
        dateLabels.Distinct().Should().HaveCount(dateLabels.Length,
            "the calendar axis should label a date at most once");

        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 600, 300);
        var candles = canvas.Children.OfType<Rectangle>()
            .Where(rectangle => rectangle.Width is > 0 and < 20 && rectangle.Height > 1)
            .ToArray();
        candles.Should().HaveCount(4);
        var categoryScale = layout.CategoryAxis.Scale;
        var expectedWidth = Math.Max(0.5,
            Math.Abs((categoryScale.ScreenMax - categoryScale.ScreenMin) /
                     (categoryScale.Maximum - categoryScale.Minimum)) * (100d / 250) / 2) * 2;
        candles.Select(rectangle => rectangle.Width)
            .Should().OnlyContain(width => Math.Abs(width - expectedWidth) < 0.01,
                "the configured candle width comes from category-axis scale, not each neighboring trading-date gap");
            return true;
        }, CancellationToken.None);

    [Fact]
    public void PdfOhlcWithoutUpDownBars_UsesWicksAndOpenCloseTicks()
    {
        var page = BuildStockPdf(new ChartModel
        {
            Type = ChartType.Stock,
            StockSubtype = StockChartSubtype.OpenHighLowClose,
            ShowUpDownBars = false,
        });
        var plottedOps = Flatten(page.Ops).ToArray();
        var neutralStockLines = plottedOps.OfType<PdfLine>()
            .Where(line => line.Color == new PdfColor(0x59, 0x59, 0x59))
            .ToArray();

        neutralStockLines.Should().HaveCount(6,
            "each OHLC point should export one high-low wick and two open/close ticks");
        plottedOps.OfType<PdfFillRect>().Should().NotContain(rectangle =>
            rectangle.Width < 30 && rectangle.Height < 100 &&
            (rectangle.Color == new PdfColor(255, 255, 255) || rectangle.Color == new PdfColor(0, 0, 0)),
            "HLC mode must not export small white/black candle bodies");
    }

    [Fact]
    public void PdfCandlesticks_UseAuthoredDirectionFillsAndBorder()
    {
        var upFill = new CellColor(17, 34, 51);
        var downFill = new CellColor(68, 85, 102);
        var border = new CellColor(119, 136, 153);
        var page = BuildStockPdf(new ChartModel
        {
            Type = ChartType.Stock,
            StockSubtype = StockChartSubtype.OpenHighLowClose,
            ShowUpDownBars = true,
            UpBarFillColor = upFill,
            DownBarFillColor = downFill,
            UpBarBorderColor = border,
            DownBarBorderColor = new CellColor(200, 30, 40),
            UpBarBorderThickness = 1,
            DownBarBorderThickness = 3,
        });
        var plottedOps = Flatten(page.Ops).ToArray();

        plottedOps.OfType<PdfFillRect>().Should().Contain(rectangle => rectangle.Color == ToPdfColor(upFill));
        plottedOps.OfType<PdfFillRect>().Should().Contain(rectangle => rectangle.Color == ToPdfColor(downFill));
        plottedOps.OfType<PdfStrokeRect>().Should().Contain(rectangle => rectangle.Color == ToPdfColor(border));
        plottedOps.OfType<PdfStrokeRect>().Should().Contain(rectangle => rectangle.Color == ToPdfColor(new CellColor(200, 30, 40)));
    }

    private static Canvas RenderStock(ChartModel chart, bool withPriceAxis = false)
    {
        var layout = new ChartLayout
        {
            Type = ChartType.Stock,
            PlotArea = new LayoutRect(0, 0, 100, 100),
            ValueAxis = withPriceAxis ? Axis(-20, -10) : null,
            SecondaryValueAxis = withPriceAxis ? Axis(-10, 10) : null,
            Series =
            [
                new SeriesLayout
                {
                    SeriesIndex = 0,
                    Name = "Price",
                    Kind = SeriesGeometryKind.StockBars,
                    StockElements =
                    [
                        new StockElement(0, 50, 20, 80, 40, 60, 101, 110, 90, 105, HasOpen: true),
                    ],
                },
            ],
        };

        return new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 100, 100);
    }

    private static AxisLayout Axis(double min, double max) => new()
    {
        Side = AxisSide.Left,
        Ticks = [],
        Scale = AxisScale.CreateValueAxis(min, max, new PlotRect(0, 0, 100, 100),
            AxisSide.Left, explicitMin: min, explicitMax: max),
    };

    private static PdfContentPage BuildStockPdf(ChartModel chart)
    {
        var workbook = new Workbook("Stock PDF");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        chart.DataRange = GridRange.Parse("A1:E3", sheet.Id);
        chart.FirstRowIsHeader = true;
        chart.FirstColIsCategories = true;
        chart.ShowLegend = false;
        chart.Left = 160;
        chart.Top = 100;
        chart.Width = 360;
        chart.Height = 240;
        chart.EmbeddedSeriesData =
        [
            new ChartEmbeddedSeriesData(0, "Open", ["D1", "D2"], [10d, 20d]),
            new ChartEmbeddedSeriesData(1, "High", ["D1", "D2"], [18d, 28d]),
            new ChartEmbeddedSeriesData(2, "Low", ["D1", "D2"], [8d, 17d]),
            new ChartEmbeddedSeriesData(3, "Close", ["D1", "D2"], [15d, 18d]),
        ];
        sheet.Charts.Add(chart);

        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(
            workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        printPlan.IsReady.Should().BeTrue(printPlan.StatusText);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        pdfPlan.IsReady.Should().BeTrue(pdfPlan.StatusText);
        return WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan)
            .Pages.Should().ContainSingle().Subject;
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> ops)
    {
        foreach (var op in ops)
        {
            yield return op;
            var children = op switch
            {
                PdfClipGroup clip => clip.Ops,
                PdfOpacityGroup opacity => opacity.Ops,
                PdfRotationGroup rotation => rotation.Ops,
                PdfEffectGroup effect => effect.Ops,
                _ => null,
            };
            if (children is null)
                continue;

            foreach (var child in Flatten(children))
                yield return child;
        }
    }

    private static PdfColor ToPdfColor(CellColor color) => new(color.R, color.G, color.B);
}
