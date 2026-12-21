using Avalonia.Headless;
using Avalonia.Input;
using Free.Shared.AppServices;
using Free.Shared.AppServices.Printing;
using FreeX.App.Presentation.DrawingUI;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.App.Presentation.Editing;
using FreeX.App.Services;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Avalonia.Tests;

// Routed exclusively to CaptureTests Batch6: its headless windowing uses the production Skia
// framebuffer. The ordinary Avalonia test host intentionally cannot encode rendered visuals.
[Collection(AvaloniaHeadlessCollectionOrderer.ParityCaptureCollectionName)]
public sealed class ChartClipboardPixelTests
{
    private static readonly HeadlessUnitTestSession Session = AvaloniaParityCaptureSession.Session;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CopyOrCutChart_PublishesSeriesPixelsAndPreservesInternalObjectPaste(bool cut) =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            await CopyAsync(window, chart, cut);

            var image = clipboard.Current!.Image;
            image.Should().NotBeNull();
            image!.PixelWidth.Should().Be(320);
            image.PixelHeight.Should().Be(240);
            CountSeriesPixels(image.PngBytes).Should().BeGreaterThan(1000,
                "the picture must contain plotted bars, not a default rectangle with the chart title");
            clipboard.Current.GetText(WorkbookClipboardSession.MarkerFormatName,
                PlatformClipboardFormatScope.Application).Should().NotBeNullOrWhiteSpace();

            window.SelectCellForTest(new CellAddress(sheet.Id, 12, 12));
            await ShortcutAsync(window, Key.V);
            sheet.Pictures.Should().BeEmpty("FreeX must paste its chart object rather than its external PNG flavor");
            sheet.Charts.Should().HaveCount(cut ? 1 : 2);
            sheet.Charts.Last().Type.Should().Be(ChartType.Column);
        });

    [Fact]
    public Task CopyChart_ChangesSeriesPixelsAfterRelativeDataChanges() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            await CopyAsync(window, chart);
            var before = clipboard.Current!.Image!.PngBytes;
            var originalCount = CountSeriesPixels(before);

            // The maximum stays 40, so the scale stays fixed while the first bar grows from 10 to 30.
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(30));
            await CopyAsync(window, chart);
            var after = clipboard.Current!.Image!.PngBytes;
            after.Should().NotEqual(before);
            CountSeriesPixels(after).Should().BeGreaterThan(originalCount + 500);
        });

    [Fact]
    public Task CopyChart_RotatedDataLabelsChangeRasterWithoutChangingSeriesPixels() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.ShowDataLabels = true;
            chart.ShowDataLabelValue = true;
            await CopyAsync(window, chart);
            var horizontalPng = clipboard.Current!.Image!.PngBytes;
            using var horizontalBitmap = SKBitmap.Decode(horizontalPng);
            horizontalBitmap.Should().NotBeNull();
            var horizontalSeriesPixels = CountSeriesPixels(horizontalPng);

            chart.DataLabelAngle = 45;
            await CopyAsync(window, chart);
            var rotatedPng = clipboard.Current!.Image!.PngBytes;
            using var rotatedBitmap = SKBitmap.Decode(rotatedPng);
            rotatedBitmap.Should().NotBeNull();

            var changedPixels = Enumerable.Range(0, horizontalBitmap!.Width * horizontalBitmap.Height)
                .Count(index => horizontalBitmap.GetPixel(index % horizontalBitmap.Width, index / horizontalBitmap.Width) !=
                                rotatedBitmap!.GetPixel(index % rotatedBitmap.Width, index / rotatedBitmap.Width));
            changedPixels.Should().BeGreaterThan(20,
                "the production Skia copy should paint the value labels at the authored angle");
            CountSeriesPixels(rotatedPng).Should().Be(horizontalSeriesPixels,
                "rotating data labels must not alter the plotted series geometry");
        });

    [Fact]
    public Task CopyLineChart_RendersAuthoredStrokeAlphaIntoPixels() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.Type = ChartType.Line;
            chart.SeriesFormats =
            [
                new ChartSeriesFormat(
                    SeriesIndex: 0,
                    StrokeColor: new CellColor(17, 90, 150),
                    StrokeAlpha: 1)
            ];
            await CopyAsync(window, chart);
            var opaquePng = clipboard.Current!.Image!.PngBytes;
            using var opaqueBitmap = SKBitmap.Decode(opaquePng);
            opaqueBitmap.Should().NotBeNull();
            var opaqueStrokePixels = Enumerable.Range(0, opaqueBitmap!.Width * opaqueBitmap.Height)
                .Where(index => opaqueBitmap.GetPixel(index % opaqueBitmap.Width, index / opaqueBitmap.Width) == new SKColor(17, 90, 150))
                .ToArray();
            opaqueStrokePixels.Should().NotBeEmpty("the opaque control chart must contain exact series-stroke pixels");

            var edit = ChartFormatPanePlanner.Plan(chart, ChartElementRef.ForSeries(0),
                ChartFormatPanePlanner.RowSeriesLineTransparency, "75");
            edit.Should().NotBeNull();
            chart.SeriesFormats = edit!.SeriesFormats!.ToList();
            await CopyAsync(window, chart);
            using var translucentBitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            translucentBitmap.Should().NotBeNull();
            var changedPixels = opaqueStrokePixels.Count(index =>
                translucentBitmap!.GetPixel(index % translucentBitmap.Width, index / translucentBitmap.Width) != new SKColor(17, 90, 150));
            changedPixels.Should().BeGreaterThan(0,
                "the production Skia-backed chart copy should composite the series stroke using its authored alpha");
        });

    [Fact]
    public Task CopyAreaChart_RendersOxyPlotDefaultFillAlphaAndAuthoredOverride() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.Type = ChartType.Area;
            await CopyAsync(window, chart);
            using var defaultBitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            defaultBitmap.Should().NotBeNull();
            CountColorPixels(defaultBitmap!, new SKColor(162, 190, 214)).Should().BeGreaterThan(100,
                "the OxyPlot-compatible alpha-100 default should be composited over the white plot background");
            chart.SeriesFormats[0] = chart.SeriesFormats[0] with { FillAlpha = 0.4 };
            await CopyAsync(window, chart);
            using var authoredBitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            authoredBitmap.Should().NotBeNull();
            CountColorPixels(authoredBitmap!, new SKColor(160, 189, 213)).Should().BeGreaterThan(100,
                "the authored FillAlpha should override OxyPlot's default area fill opacity");
        });

    [Theory]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.Area)]
    public Task CopyChartWithBlankGap_RasterKeepsBothSeriesRunsSeparated(ChartType chartType) =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
            var values = new (string Category, double? Value)[]
            {
                ("A", 10), ("B", 20), ("C", null), ("D", 40), ("E", 50),
            };
            for (var index = 0; index < values.Length; index++)
            {
                var row = (uint)index + 2;
                sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(values[index].Category));
                if (values[index].Value is { } value)
                    sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(value));
            }

            var seriesColor = new CellColor(17, 90, 150);
            var chart = new ChartModel
            {
                Title = "Sales",
                Type = chartType,
                BlankDisplayMode = ChartBlankDisplayMode.Gap,
                Width = 320,
                Height = 240,
                ShowLegend = false,
                DataRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 6, 2)),
                SeriesFormats =
                [
                    new ChartSeriesFormat(0, FillColor: seriesColor, StrokeColor: seriesColor, StrokeThickness: 2),
                ],
            };
            sheet.Charts.Add(chart);

            await CopyAsync(window, chart);
            using var bitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            bitmap.Should().NotBeNull();
            var seriesXs = Enumerable.Range(0, bitmap!.Width)
                .Where(x => Enumerable.Range(0, bitmap.Height)
                    .Any(y => bitmap.GetPixel(x, y) == new SKColor(seriesColor.R, seriesColor.G, seriesColor.B)))
                .ToArray();

            seriesXs.Should().NotBeEmpty("both chart types must rasterize their authored series stroke");
            seriesXs.Zip(seriesXs.Skip(1), (left, right) => right - left).Max().Should().BeGreaterThan(10,
                "the raster should have a visible horizontal gap where category C has no value");
        });

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Bar)]
    [InlineData(ChartType.ThreeDColumn)]
    [InlineData(ChartType.ThreeDBar)]
    public Task CopyBarChart_InvertsOnlyNegativePointsWhenEnabled(ChartType type) =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.Type = type;
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(-10));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(-20));
            await CopyAsync(window, chart);
            using var normal = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            normal.Should().NotBeNull();
            var color = new SKColor(17, 90, 150);
            var normalPixels = CountColorPixels(normal!, color);

            chart.SeriesFormats[0] = chart.SeriesFormats[0] with { InvertIfNegative = true };
            await CopyAsync(window, chart);
            using var inverted = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            inverted.Should().NotBeNull();
            var invertedPixels = CountColorPixels(inverted!, color);
            invertedPixels.Should().BeGreaterThan(100, "positive bars retain their series fill");
            normalPixels.Should().BeGreaterThan(invertedPixels + 100,
                "negative bars should use the inverted white fill");
        });

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.Doughnut)]
    [InlineData(ChartType.BarOfPie)]
    public Task CopyChart_RendersAuthoredPointFillOpacity(ChartType type) =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.Type = type;
            chart.PointFillColors = [
                new ChartPointFillFormat(0, 0, new CellColor(200, 30, 40)),
                new ChartPointFillFormat(0, 2, new CellColor(200, 30, 40)),
            ];
            await CopyAsync(window, chart);
            using var opaque = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            opaque.Should().NotBeNull();
            CountColorPixels(opaque!, new SKColor(200, 30, 40)).Should().BeGreaterThan(100);

            chart.PointFillColors = chart.PointFillColors.Select(point => point with { FillAlpha = 0.4 }).ToList();
            await CopyAsync(window, chart);
            using var translucent = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            translucent.Should().NotBeNull();
            CountColorPixels(translucent!, new SKColor(200, 30, 40)).Should().Be(0);
            CountColorPixels(translucent!, new SKColor(233, 165, 169)).Should().BeGreaterThan(100,
                "point fills should composite their authored opacity over the chart surface");
        });

    [Fact]
    public Task CopyChart_CustomErrorBarsFollowLiveCells() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.Type = ChartType.Line;
            chart.YAxisMinimum = 0;
            chart.YAxisMaximum = 100;
            chart.ShowErrorBars = true;
            chart.ErrorBarKind = ChartErrorBarKind.Custom;
            chart.ErrorBarDirection = ChartErrorBarDirection.Plus;
            chart.ErrorBarPlusRangeFormula = "$D$2:$D$4";
            chart.ErrorBarPlusRangeCacheXml = "<numCache><pt idx='0'><v>30</v></pt></numCache>";
            chart.ErrorBarColor = new CellColor(210, 20, 40);
            chart.ErrorBarThickness = 3;
            for (uint row = 2; row <= 4; row++)
                sheet.SetCell(new CellAddress(sheet.Id, row, 4), new NumberValue(2));
            await CopyAsync(window, chart);
            using var small = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            small.Should().NotBeNull();
            var smallCount = CountColorPixels(small!, new SKColor(210, 20, 40));
            smallCount.Should().BeGreaterThan(0);

            for (uint row = 2; row <= 4; row++)
                sheet.SetCell(new CellAddress(sheet.Id, row, 4), new NumberValue(20));
            await CopyAsync(window, chart);
            using var large = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            large.Should().NotBeNull();
            CountColorPixels(large!, new SKColor(210, 20, 40)).Should().BeGreaterThan(smallCount + 50,
                "custom whiskers should use the current worksheet values");
        });

    [Theory]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public Task CopyChart_RendersIndependentPointMarkerOpacity(ChartType type) =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.Type = type;
            if (type == ChartType.Bubble)
            {
                sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Size"));
                for (uint i = 0; i < 3; i++)
                {
                    sheet.SetCell(new CellAddress(sheet.Id, i + 2, 1), new NumberValue(i + 1));
                    sheet.SetCell(new CellAddress(sheet.Id, i + 2, 3), new NumberValue(20 + i * 10));
                }
                chart.DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3));
            }
            chart.PointMarkerFormats = [new ChartPointMarkerFormat(0, 1,
                MarkerStyle: ChartMarkerStyle.Circle, MarkerSize: 24,
                FillColor: new CellColor(200, 30, 40), BorderColor: new CellColor(20, 40, 200),
                BorderThickness: 3)];
            await CopyAsync(window, chart);
            using var opaque = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            opaque.Should().NotBeNull();
            CountColorPixels(opaque!, new SKColor(200, 30, 40)).Should().BeGreaterThan(10);
            CountColorPixels(opaque!, new SKColor(20, 40, 200)).Should().BeGreaterThan(5);

            chart.PointMarkerFormats = [chart.PointMarkerFormats[0] with { FillAlpha = 0.4, BorderAlpha = 0.25 }];
            await CopyAsync(window, chart);
            using var translucent = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            translucent.Should().NotBeNull();
            CountColorPixels(translucent!, new SKColor(200, 30, 40)).Should().Be(0);
            CountColorPixels(translucent!, new SKColor(20, 40, 200)).Should().Be(0);
            CountColorPixels(translucent!, new SKColor(233, 165, 169)).Should().BeGreaterThan(10);

            chart.SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(200, 30, 40),
                StrokeColor: new CellColor(20, 40, 200), MarkerStyle: ChartMarkerStyle.None)];
            chart.PointMarkerFormats = [chart.PointMarkerFormats[0] with { FillColor = null, BorderColor = null }];
            await CopyAsync(window, chart);
            using var inherited = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            inherited.Should().NotBeNull();
            CountColorPixels(inherited!, new SKColor(200, 30, 40)).Should().Be(0);
            CountColorPixels(inherited!, new SKColor(233, 165, 169)).Should().BeGreaterThan(10,
                "opacity-only point overrides should retain the series color");
        });

    [Fact]
    public Task CopyColumnChart_RendersIndependentSeriesFillAndStrokeAlpha() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.Type = ChartType.Column;
            chart.SeriesFormats[0] = chart.SeriesFormats[0] with
            {
                FillAlpha = 0.4,
                StrokeColor = new CellColor(200, 30, 40),
                StrokeAlpha = 1,
                StrokeThickness = 2,
            };
            await CopyAsync(window, chart);
            using var opaqueBitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            opaqueBitmap.Should().NotBeNull();
            var opaqueStrokePixels = Enumerable.Range(0, opaqueBitmap!.Width * opaqueBitmap.Height)
                .Where(index => opaqueBitmap.GetPixel(index % opaqueBitmap.Width, index / opaqueBitmap.Width) == new SKColor(200, 30, 40))
                .ToArray();
            opaqueStrokePixels.Should().NotBeEmpty("the opaque control chart should paint the authored border color");

            var edit = ChartFormatPanePlanner.Plan(chart, ChartElementRef.ForSeries(0),
                ChartFormatPanePlanner.RowSeriesLineTransparency, "75");
            edit.Should().NotBeNull();
            chart.SeriesFormats = edit!.SeriesFormats!.ToList();
            await CopyAsync(window, chart);
            using var translucentBitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            translucentBitmap.Should().NotBeNull();

            CountColorPixels(translucentBitmap!, new SKColor(160, 189, 213)).Should().BeGreaterThan(100,
                "the column fill should composite its independent authored 40% opacity over the chart surface");
            var changedStrokePixels = opaqueStrokePixels.Count(index =>
                translucentBitmap!.GetPixel(index % translucentBitmap.Width, index / translucentBitmap.Width) != new SKColor(200, 30, 40));
            changedStrokePixels.Should().BeGreaterThan(20,
                "the bar outline should composite its separate authored 25% opacity while the fill stays at 40%");

            chart.VaryColorsByPoint = true;
            await CopyAsync(window, chart);
            using var variedBitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            variedBitmap.Should().NotBeNull();
            CountColorPixels(variedBitmap!, new SKColor(21, 96, 130)).Should().BeGreaterThan(100);
            CountColorPixels(variedBitmap!, new SKColor(233, 113, 50)).Should().BeGreaterThan(100);
            CountColorPixels(variedBitmap!, new SKColor(25, 107, 36)).Should().BeGreaterThan(100,
                "vary-by-point palette fills should stay opaque even with series FillAlpha authored");
        });

    [Theory]
    [InlineData(ChartType.ThreeDLine)]
    [InlineData(ChartType.ThreeDArea)]
    public Task CopyThreeDChart_RendersAuthoredLineAndAreaView(ChartType type) =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.Type = type;
            await CopyAsync(window, chart);
            using var original = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            chart.ThreeDView = new Chart3DViewModel { RotationX = 45, RotationY = 40, DepthPercent = 200 };
            await CopyAsync(window, chart);
            using var rotated = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            original.Should().NotBeNull();
            rotated.Should().NotBeNull();
            var changed = Enumerable.Range(0, original!.Width * original.Height)
                .Count(i => original.GetPixel(i % original.Width, i / original.Width) !=
                            rotated!.GetPixel(i % rotated.Width, i / rotated.Width));
            changed.Should().BeGreaterThan(100, "the rendered ribbons and faces should follow the authored view");
        });

    [Theory]
    [InlineData(ChartType.ThreeDColumn)]
    [InlineData(ChartType.ThreeDBar)]
    public Task CopyThreeDBarChart_RendersAuthoredRotationAndDepth(ChartType type) =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.Type = type;
            await CopyAsync(window, chart);
            using var original = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            chart.ThreeDView = new Chart3DViewModel { RotationX = 45, RotationY = 40, DepthPercent = 150 };
            await CopyAsync(window, chart);
            using var rotated = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            original.Should().NotBeNull();
            rotated.Should().NotBeNull();
            var changed = Enumerable.Range(0, original!.Width * original.Height)
                .Count(i => original.GetPixel(i % original.Width, i / original.Width) !=
                            rotated!.GetPixel(i % rotated.Width, i / rotated.Width));
            changed.Should().BeGreaterThan(100, "the rendered depth facets should follow the authored view");
        });

    [Theory]
    [InlineData(ChartType.ThreeDColumn)]
    [InlineData(ChartType.ThreeDBar)]
    public Task CopyThreeDBarChart_RendersSeriesFillAlphaIntoFrontAndDepthPixels(ChartType type) =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.Type = type;
            chart.SeriesFormats[0] = chart.SeriesFormats[0] with { FillAlpha = 1 };
            await CopyAsync(window, chart);
            var opaquePng = clipboard.Current!.Image!.PngBytes;
            using var opaqueBitmap = SKBitmap.Decode(opaquePng);
            opaqueBitmap.Should().NotBeNull();
            CountColorPixels(opaqueBitmap!, new SKColor(17, 90, 150)).Should().BeGreaterThan(100,
                "the opaque 3-D control should include exact series-fill pixels on its front faces");

            chart.SeriesFormats[0] = chart.SeriesFormats[0] with { FillAlpha = 0.4 };
            await CopyAsync(window, chart);
            using var translucentBitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            translucentBitmap.Should().NotBeNull();

            var changedPixels = Enumerable.Range(0, opaqueBitmap.Width * opaqueBitmap.Height)
                .Count(index => opaqueBitmap.GetPixel(index % opaqueBitmap.Width, index / opaqueBitmap.Width) !=
                                translucentBitmap!.GetPixel(index % translucentBitmap.Width, index / translucentBitmap.Width));
            changedPixels.Should().BeGreaterThan(500,
                "the production Skia chart-copy path should composite authored FillAlpha across each front face and depth facet");
        });

    [Fact]
    public Task CopyChart_ResolvesOffscreenDataFromReferencedSheet() =>
        Run(async (window, clipboard) =>
        {
            var destination = window.Session.ActiveSheet;
            var source = window.Session.Workbook.AddSheet("Source");
            var chart = AddChart(destination, source, startRow: 1000);
            await CopyAsync(window, chart);
            var original = clipboard.Current!.Image!.PngBytes;
            CountSeriesPixels(original).Should().BeGreaterThan(1000);

            // Identical coordinates on the chart's own sheet must never replace its source cells.
            destination.SetCell(new CellAddress(destination.Id, 1001, 2), new NumberValue(5000));
            await CopyAsync(window, chart);
            clipboard.Current!.Image!.PngBytes.Should().Equal(original);

            source.SetCell(new CellAddress(source.Id, 1001, 2), new NumberValue(30));
            await CopyAsync(window, chart);
            clipboard.Current!.Image!.PngBytes.Should().NotEqual(original);
        });

    [Fact]
    public Task CopyLineChart_DataTableKeyUsesLineAndMarkerStyles() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.Type = ChartType.Line;
            chart.SeriesFormats =
            [
                new ChartSeriesFormat(0, FillColor: new CellColor(20, 180, 60),
                    StrokeColor: new CellColor(210, 40, 100), MarkerStyle: ChartMarkerStyle.Diamond,
                    MarkerBorderColor: new CellColor(20, 180, 60))
            ];
            chart.DataTable = new ChartDataTableModel { ShowLegendKeys = false };
            await CopyAsync(window, chart);
            using var withoutKey = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            chart.DataTable.ShowLegendKeys = true;
            await CopyAsync(window, chart);
            using var withKey = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);

            static int GreenPixels(SKBitmap bitmap) =>
                Enumerable.Range(bitmap.Height / 2, bitmap.Height - bitmap.Height / 2).Sum(y =>
                    Enumerable.Range(0, bitmap.Width).Count(x => bitmap.GetPixel(x, y) == new SKColor(20, 180, 60)));
            GreenPixels(withKey!).Should().BeGreaterThan(GreenPixels(withoutKey!) + 2,
                "the table key should include the series marker fill");
        });

    [Fact]
    public Task CopyChart_DataTableLegendKeysUseSeriesColors() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Costs"));
            for (uint row = 2; row <= 4; row++)
                sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row * 2));
            chart.DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 4, 3));
            chart.SeriesFormats.Add(new ChartSeriesFormat(1, FillColor: new CellColor(210, 40, 100)));
            chart.DataTable = new ChartDataTableModel { ShowLegendKeys = false };
            await CopyAsync(window, chart);
            using var withoutKeys = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            chart.DataTable.ShowLegendKeys = true;
            await CopyAsync(window, chart);
            using var withKeys = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);

            // The keys sit in the table's series-name column, below the plot. Find the bars' lowest
            // row without keys, then count series-colored pixels below it: only the keys are there.
            static int LowestRow(SKBitmap bitmap, SKColor color) =>
                Enumerable.Range(0, bitmap.Height).Where(y =>
                    Enumerable.Range(0, bitmap.Width).Any(x => bitmap.GetPixel(x, y) == color)).DefaultIfEmpty(-1).Max();
            static int PixelsBelow(SKBitmap bitmap, SKColor color, int row) =>
                Enumerable.Range(row + 1, Math.Max(0, bitmap.Height - row - 1)).Sum(y =>
                    Enumerable.Range(0, bitmap.Width).Count(x => bitmap.GetPixel(x, y) == color));

            foreach (var color in new[] { new SKColor(17, 90, 150), new SKColor(210, 40, 100) })
            {
                var barsBottom = LowestRow(withoutKeys, color);
                barsBottom.Should().BeGreaterThan(0);
                PixelsBelow(withoutKeys, color, barsBottom + 1).Should().Be(0);
                PixelsBelow(withKeys, color, barsBottom + 1).Should().BeGreaterThan(15,
                    "each series row of the table shows a key in the series' color");
            }
        });

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public Task CopyChart_DataTableOutlineAndHorizontalBordersAreIndependent(bool outline, bool horizontal) =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.DataTable = new ChartDataTableModel
            {
                ShowOutline = outline,
                ShowHorizontalBorder = horizontal,
                ShowVerticalBorder = false,
                BorderColor = new CellColor(201, 3, 179),
                BorderThickness = 2,
            };

            await CopyAsync(window, chart);
            using var bitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            bitmap.Should().NotBeNull();
            var border = new SKColor(201, 3, 179);
            var bands = 0;
            var previous = false;
            for (var y = 0; y < bitmap!.Height; y++)
            {
                var horizontalLine = Enumerable.Range(0, bitmap.Width).Count(x => bitmap.GetPixel(x, y) == border) > 50;
                if (horizontalLine && !previous)
                    bands++;
                previous = horizontalLine;
            }
            // One series: a category header row and one series row, so one inner horizontal border.
            bands.Should().Be((outline ? 2 : 0) + (horizontal ? 1 : 0));
        });

    [Fact]
    public Task CopyChart_RendersDataTableVerticalCellBorders() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.DataTable = new ChartDataTableModel
            {
                ShowHorizontalBorder = false,
                ShowVerticalBorder = true,
                ShowOutline = false,
                BorderColor = new CellColor(210, 30, 30),
                BorderThickness = 2,
            };

            await CopyAsync(window, chart);

            var image = clipboard.Current!.Image;
            image.Should().NotBeNull();
            using var bitmap = SKBitmap.Decode(image!.PngBytes);
            bitmap.Should().NotBeNull();
            var dividerColumns = Enumerable.Range(0, bitmap!.Width)
                .Count(x => Enumerable.Range(0, bitmap.Height)
                    .Any(y => bitmap.GetPixel(x, y) == new SKColor(210, 30, 30)));
            dividerColumns.Should().BeGreaterThanOrEqualTo(1,
                "the requested vertical cell dividers should be rendered in the chart data table");
        });

    [Fact]
    public Task CopyVolumeStockChart_RendersAccentVolumeColumnsAndOhlcPrices() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Date"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Volume"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Open"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 4), new TextValue("High"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 5), new TextValue("Low"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 6), new TextValue("Close"));
            for (uint row = 2; row <= 4; row++)
            {
                sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"D{row - 1}"));
                sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(100 * (row - 1)));
                sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(18 + row));
                sheet.SetCell(new CellAddress(sheet.Id, row, 4), new NumberValue(22 + row));
                sheet.SetCell(new CellAddress(sheet.Id, row, 5), new NumberValue(16 + row));
                sheet.SetCell(new CellAddress(sheet.Id, row, 6), new NumberValue(20 + row));
            }

            var chart = new ChartModel
            {
                Title = "Volume and Price",
                Type = ChartType.Stock,
                StockSubtype = StockChartSubtype.VolumeOpenHighLowClose,
                Width = 320,
                Height = 240,
                ShowLegend = false,
                DataRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 4, 6)),
            };
            sheet.Charts.Add(chart);
            await CopyAsync(window, chart);

            var image = clipboard.Current!.Image;
            image.Should().NotBeNull();
            var originalPng = image!.PngBytes;
            using var bitmap = SKBitmap.Decode(originalPng);
            bitmap.Should().NotBeNull();
            CountColorPixels(bitmap!, new SKColor(21, 96, 130)).Should().BeGreaterThan(150,
                "the stock volume bars should use Accent 1 on their primary axis");

            // Redirect the high dimension to an independent worksheet range.
            chart.StockDataReferences =
            [
                new(StockChartDimension.Volume, 0, $"'{sheet.Name}'!$B$2:$B$4", CategoryFormula: $"'{sheet.Name}'!$A$2:$A$4"),
                new(StockChartDimension.Open, 1, $"'{sheet.Name}'!$C$2:$C$4", CategoryFormula: $"'{sheet.Name}'!$A$2:$A$4"),
                new(StockChartDimension.High, 2, $"'{sheet.Name}'!$G$2:$G$4", CategoryFormula: $"'{sheet.Name}'!$A$2:$A$4"),
                new(StockChartDimension.Low, 3, $"'{sheet.Name}'!$E$2:$E$4", CategoryFormula: $"'{sheet.Name}'!$A$2:$A$4"),
                new(StockChartDimension.Close, 4, $"'{sheet.Name}'!$F$2:$F$4", CategoryFormula: $"'{sheet.Name}'!$A$2:$A$4")
            ];
            for (uint row = 2; row <= 4; row++)
                sheet.SetCell(new CellAddress(sheet.Id, row, 7), new NumberValue(40 + row * 3));
            await CopyAsync(window, chart);
            clipboard.Current!.Image!.PngBytes.Should().NotEqual(originalPng,
                "the redirected high values must change the rendered stock chart");
            chart.StockDataReferences = [];

            sheet.SetCell(new CellAddress(sheet.Id, 4, 3), new NumberValue(30));
            sheet.SetCell(new CellAddress(sheet.Id, 4, 4), new NumberValue(40));
            sheet.SetCell(new CellAddress(sheet.Id, 4, 5), new NumberValue(27));
            sheet.SetCell(new CellAddress(sheet.Id, 4, 6), new NumberValue(38));
            await CopyAsync(window, chart);
            clipboard.Current!.Image!.PngBytes.Should().NotEqual(originalPng,
                "the OHLC prices must affect rendered pixels while volume data stays unchanged");
        });

    [Fact]
    public Task CopyWaterfallChart_RendersIncreaseDecreaseAndTotalBars()
    {
        return Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Stage"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Cash Flow"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Opening"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(100));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Costs"));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(-30));
            sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new TextValue("Growth"));
            sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(50));
            sheet.SetCell(new CellAddress(sheet.Id, 5, 1), new TextValue("Ending"));
            sheet.SetCell(new CellAddress(sheet.Id, 5, 2), new NumberValue(120));
            var chart = new ChartModel
            {
                Title = "Cash Flow",
                Type = ChartType.Waterfall,
                Width = 320,
                Height = 240,
                ShowLegend = false,
                ShowSeriesLines = true,
                WaterfallTotalPointIndices = [0, 3],
                DataRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 5, 2)),
            };
            sheet.Charts.Add(chart);
            await CopyAsync(window, chart);

            var image = clipboard.Current!.Image;
            image.Should().NotBeNull();
            using var bitmap = SKBitmap.Decode(image!.PngBytes);
            bitmap.Should().NotBeNull();
            CountColorPixels(bitmap!, new SKColor(21, 96, 130)).Should().BeGreaterThan(100,
                "the opening and positive movement bars should use Accent 1");
            CountColorPixels(bitmap!, new SKColor(233, 113, 50)).Should().BeGreaterThan(100,
                "the negative movement bar should use Accent 2");
            CountColorPixels(bitmap!, new SKColor(25, 107, 36)).Should().BeGreaterThan(100,
                "the opening and ending totals should use Accent 3");
        });
    }

    [Fact]
    public Task CopyPieChart_RendersMultipleSliceColors() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Product"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Units"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Alpha"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Beta"));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
            sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new TextValue("Gamma"));
            sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(30));
            var chart = new ChartModel
            {
                Title = "Units by Product",
                Type = ChartType.Pie,
                Width = 320,
                Height = 240,
                ShowLegend = false,
                DataRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 4, 2)),
            };
            sheet.Charts.Add(chart);
            await CopyAsync(window, chart);

            using var baseline = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            baseline.Should().NotBeNull();

            chart.ShowDataLabels = true;
            chart.ShowDataLabelCategoryName = true;
            chart.DataLabelPosition = ChartDataLabelPosition.OutsideEnd;
            await CopyAsync(window, chart);

            var image = clipboard.Current!.Image;
            image.Should().NotBeNull();
            using var bitmap = SKBitmap.Decode(image!.PngBytes);
            bitmap.Should().NotBeNull();
            bitmap!.Width.Should().Be(baseline!.Width);
            bitmap.Height.Should().Be(baseline.Height);
            CountColorPixels(bitmap!, new SKColor(21, 96, 130)).Should().BeGreaterThan(100);
            CountColorPixels(bitmap!, new SKColor(233, 113, 50)).Should().BeGreaterThan(100);
            CountColorPixels(bitmap!, new SKColor(25, 107, 36)).Should().BeGreaterThan(100);

            var changedPixels = 0;
            for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y) != baseline.GetPixel(x, y))
                    changedPixels++;
            }
            changedPixels.Should().BeGreaterThan(40,
                "the production chart-copy raster should include outside category labels and their connectors");
        });

    [Fact]
    public Task CopyThreeDArea_PaintsShadedEndFace() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            chart.Type = ChartType.ThreeDArea;
            chart.SeriesFormats[0] = chart.SeriesFormats[0] with { FillAlpha = 1 };
            await CopyAsync(window, chart);
            using var projected = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            CountColorPixels(projected!, new SKColor(11, 59, 99)).Should().BeGreaterThan(10);
            chart.Type = ChartType.Area;
            await CopyAsync(window, chart);
            using var flat = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            CountColorPixels(flat!, new SKColor(11, 59, 99)).Should().Be(0);
        });

    [Fact]
    public Task CopyThreeDLine_PaintsShadedRibbon() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            var chart = AddChart(sheet, sheet);
            for (uint row = 2; row <= 4; row++)
                sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(10));
            chart.Type = ChartType.ThreeDLine;
            chart.SeriesFormats[0] = new ChartSeriesFormat(0, StrokeColor: new CellColor(150, 90, 60));
            await CopyAsync(window, chart);
            using var projected = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            CountColorPixels(projected!, new SKColor(120, 72, 48)).Should().BeGreaterThan(10);
            chart.Type = ChartType.Line;
            await CopyAsync(window, chart);
            using var flat = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            CountColorPixels(flat!, new SKColor(120, 72, 48)).Should().Be(0);
        });

    [Fact]
    public Task CopyThreeDPie_PaintsProjectedFrontWall() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Product"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Units"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Alpha"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
            var chart = new ChartModel
            {
                Type = ChartType.ThreeDPie, Width = 320, Height = 240, ShowLegend = false,
                DataRange = GridRange.Parse("A1:B2", sheet.Id),
                SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(190, 35, 45))]
            };
            sheet.Charts.Add(chart);
            await CopyAsync(window, chart);
            using var projected = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            CountColorPixels(projected!, new SKColor(125, 23, 29)).Should().BeGreaterThan(100);
            CountColorPixels(projected!, new SKColor(190, 35, 45)).Should().BeGreaterThan(1000);

            chart.Type = ChartType.Pie;
            await CopyAsync(window, chart);
            using var flat = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            CountColorPixels(flat!, new SKColor(125, 23, 29)).Should().Be(0);
        });

    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.Doughnut)]
    public Task CopyPieFamily_WithOnePositiveValueRendersAFullCircle(ChartType type) =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Product"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Units"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Alpha"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
            var chart = new ChartModel
            {
                Type = type,
                Width = 320,
                Height = 240,
                ShowLegend = false,
                DoughnutHoleSize = 0.4,
                DataRange = GridRange.Parse("A1:B2", sheet.Id)
            };
            sheet.Charts.Add(chart);
            await CopyAsync(window, chart);
            using var bitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            bitmap.Should().NotBeNull();
            CountColorPixels(bitmap!, new SKColor(21, 96, 130)).Should().BeGreaterThan(10000,
                "a single positive slice occupies the full pie or ring");
            var center = bitmap!.GetPixel(bitmap.Width / 2, bitmap.Height / 2);
            center.Should().Be(type == ChartType.Pie ? new SKColor(21, 96, 130) : SKColors.White,
                "the full doughnut keeps its hole while the pie fills its center");
        });

    [Theory]
    [InlineData(ChartType.Pie)]
    [InlineData(ChartType.Doughnut)]
    public Task CopyPieFamily_RespectsPointSeriesAndPaletteFillPrecedence(ChartType type) =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Product"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Units"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Alpha"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Beta"));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
            sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new TextValue("Gamma"));
            sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(30));
            var chart = new ChartModel
            {
                Title = "Units by Product",
                Type = type,
                DoughnutHoleSize = 0.4,
                Width = 320,
                Height = 240,
                ShowLegend = false,
                DataRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 4, 2)),
                SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(17, 90, 150), FillAlpha: 0.4)],
                PointFillColors = [new ChartPointFillFormat(0, 0, FillColor: new CellColor(190, 35, 45))],
            };
            sheet.Charts.Add(chart);
            await CopyAsync(window, chart);

            using var explicitBitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            explicitBitmap.Should().NotBeNull();
            CountColorPixels(explicitBitmap!, new SKColor(190, 35, 45)).Should().BeGreaterThan(100,
                "the per-point override should remain fully opaque");
            CountColorPixels(explicitBitmap!, new SKColor(160, 189, 213)).Should().BeGreaterThan(100,
                "the remaining slices should composite the explicit series fill at its authored 40% opacity");
            CountColorPixels(explicitBitmap!, new SKColor(17, 90, 150)).Should().Be(0,
                "the explicit series fill should not paint as fully opaque");

            chart.SeriesFormats[0] = new ChartSeriesFormat(0, FillAlpha: 0.4);
            chart.PointFillColors.Clear();
            await CopyAsync(window, chart);
            using var paletteBitmap = SKBitmap.Decode(clipboard.Current!.Image!.PngBytes);
            paletteBitmap.Should().NotBeNull();
            CountColorPixels(paletteBitmap!, new SKColor(21, 96, 130)).Should().BeGreaterThan(100,
                "palette fills should stay opaque even when only series FillAlpha is authored");
            CountColorPixels(paletteBitmap!, new SKColor(233, 113, 50)).Should().BeGreaterThan(100);
        });

    [Fact]
    public Task CopyDoughnutChart_RendersMultipleSeriesAsConcentricRings() =>
        Run(async (window, clipboard) =>
        {
            var sheet = window.Session.ActiveSheet;
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Product"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Current"));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Previous"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Alpha"));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
            sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(15));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Beta"));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
            sheet.SetCell(new CellAddress(sheet.Id, 3, 3), new NumberValue(25));
            sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new TextValue("Gamma"));
            sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(30));
            sheet.SetCell(new CellAddress(sheet.Id, 4, 3), new NumberValue(35));
            var chart = new ChartModel
            {
                Title = "Sales by Product",
                Type = ChartType.Doughnut,
                DoughnutHoleSize = 0.4,
                Width = 320,
                Height = 240,
                ShowLegend = false,
                DataRange = new GridRange(
                    new CellAddress(sheet.Id, 1, 1),
                    new CellAddress(sheet.Id, 4, 3)),
            };
            sheet.Charts.Add(chart);
            await CopyAsync(window, chart);

            var image = clipboard.Current!.Image;
            image.Should().NotBeNull();
            using var bitmap = SKBitmap.Decode(image!.PngBytes);
            bitmap.Should().NotBeNull();
            var center = new SKPoint(bitmap!.Width / 2f, bitmap.Height / 2f);
            int PixelsInBand(float radius, float tolerance) => Enumerable.Range(0, bitmap.Width * bitmap.Height).Count(index =>
            {
                var x = index % bitmap.Width;
                var y = index / bitmap.Width;
                var distance = SKPoint.Distance(center, new SKPoint(x, y));
                return Math.Abs(distance - radius) <= tolerance && bitmap.GetPixel(x, y) != SKColors.White;
            });

            PixelsInBand(42, 4).Should().BeGreaterThan(100,
                "the first data series should render as an inner doughnut ring");
            PixelsInBand(78, 4).Should().BeGreaterThan(100,
                "the second data series should render as an outer doughnut ring");
            bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2).Should().Be(SKColors.White,
                "the configured doughnut hole should stay clear of all series rings");
        });

    internal static Task Run(Func<MainWindow, Clipboard, Task> test) => Session.Dispatch(async () =>
    {
        var clipboard = new Clipboard();
        var window = new MainWindow([], WorkbookShareSheetServiceFactory.Create("macOS Share Sheet"),
            WorkbookFileAccessServiceFactory.Create(),
            PlatformPrintServiceSelector.Select(windowsFactory: null,
                cupsFactory: static () => new CupsPrintService(discoveryMode: CupsPrinterDiscoveryMode.DestinationNames)),
            clipboard);
        try
        {
            var sheet = window.Session.ActiveSheet;
            sheet.Charts.Clear();
            sheet.Pictures.Clear();
            sheet.DrawingShapes.Clear();
            sheet.TextBoxes.Clear();
            await test(window, clipboard);
        }
        finally
        {
            window.AllowCloseWithoutDirtyPromptForParityCapture();
            window.Close();
        }
        return true;
    }, CancellationToken.None);

    private static ChartModel AddChart(Sheet destination, Sheet source, uint startRow = 1)
    {
        source.SetCell(new CellAddress(source.Id, startRow, 1), new TextValue("Category"));
        source.SetCell(new CellAddress(source.Id, startRow, 2), new TextValue("Sales"));
        for (uint i = 0; i < 3; i++)
        {
            source.SetCell(new CellAddress(source.Id, startRow + i + 1, 1), new TextValue($"Item {i}"));
            source.SetCell(new CellAddress(source.Id, startRow + i + 1, 2), new NumberValue(10 * (1 << (int)i)));
        }
        var chart = new ChartModel
        {
            Title = "Sales", Type = ChartType.Column, Width = 320, Height = 240, ShowLegend = false,
            DataRange = new GridRange(new CellAddress(source.Id, startRow, 1), new CellAddress(source.Id, startRow + 3, 2)),
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(17, 90, 150))],
        };
        destination.Charts.Add(chart);
        return chart;
    }

    private static Task CopyAsync(MainWindow window, ChartModel chart, bool cut = false)
    {
        var sheet = window.Session.ActiveSheet;
        window.SelectDrawingObjectForTest(SelectionPaneObjectKind.Chart, chart.Id, new CellAddress(sheet.Id, 1, 1));
        return ShortcutAsync(window, cut ? Key.X : Key.C);
    }

    internal static Task ShortcutAsync(MainWindow window, Key key) => window.RaiseKeyDownForTest(new KeyEventArgs
    {
        Key = key,
        KeyModifiers = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control,
    });

    private static int CountSeriesPixels(byte[] png)
    {
        using var bitmap = SKBitmap.Decode(png);
        bitmap.Should().NotBeNull("the clipboard image must be a decodable PNG");
        return bitmap!.Pixels.Count(pixel => pixel == new SKColor(17, 90, 150));
    }

    private static int CountColorPixels(SKBitmap bitmap, SKColor color) =>
        bitmap.Pixels.Count(pixel => pixel == color);

    internal sealed class Clipboard : IPlatformClipboard
    {
        public PlatformClipboardContent? Current { get; private set; }

        public ValueTask<PlatformClipboardReadResult<PlatformClipboardContent>> ReadAsync(
            PlatformClipboardReadRequest request, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Current is { } content
                ? PlatformClipboardReadResult<PlatformClipboardContent>.Success(content)
                : PlatformClipboardReadResult<PlatformClipboardContent>.Empty());

        public ValueTask<PlatformClipboardWriteResult> WriteAsync(
            PlatformClipboardContent content, CancellationToken cancellationToken = default)
        {
            Current = content;
            return ValueTask.FromResult(PlatformClipboardWriteResult.Success());
        }

        public ValueTask<PlatformClipboardWriteResult> ClearAsync(CancellationToken cancellationToken = default)
        {
            Current = null;
            return ValueTask.FromResult(PlatformClipboardWriteResult.Success());
        }
    }
}
