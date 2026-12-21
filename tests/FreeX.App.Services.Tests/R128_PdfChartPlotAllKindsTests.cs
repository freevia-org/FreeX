using System.IO;
using FluentAssertions;
using Free.Shared.Pdf;
using Free.Shared.Pdf.Skia;
using FreeX.Core.IO;
using FreeX.Core.Model;
using SkiaSharp;

namespace FreeX.App.Services.Tests;

/// <summary>
/// R128-services-pdf-chart-plot-kinds-4: <c>WorkbookPdfContentBuilder.AddChartPlotOps</c> switched on
/// <see cref="SeriesGeometryKind"/> but only implemented <c>Columns</c>/<c>Bars</c> and <c>Line</c> --
/// every other kind the layout engine produces (<c>Area</c>, <c>ScatterPoints</c>, <c>PieSlices</c>,
/// <c>Bubbles</c>, <c>RadarPolyline</c>, <c>StockBars</c>, <c>BoxWhiskers</c>, <c>TreemapTiles</c>,
/// <c>SurfaceCells</c>) fell through the switch silently, so Pie/Scatter/Radar/Stock/Area/Bubble/
/// Box-and-Whisker/Treemap/Surface charts printed and exported to PDF as an empty bordered box --
/// only the chart-area fill/outline rectangle (drawn by the caller before <c>AddChartPlotOps</c> runs)
/// ever appeared. Both Avalonia File &gt; Export to PDF and File &gt; Print reach this same builder
/// (<c>MainWindow.Print.cs</c> documents Print deliberately reusing the PDF-export renderer), so the
/// gap affected both actions identically. The WPF host is unaffected: <c>PrintRenderer.DrawingObjects.cs</c>
/// draws charts via <c>ChartRenderer.Render</c>, the full on-screen renderer, not this switch.
///
/// These tests drive the real product entry point end-to-end
/// (<see cref="WorkbookExportPrintPlanner"/> -&gt; <see cref="PortablePdfExportPlanner"/> -&gt;
/// <see cref="WorkbookPdfContentBuilder"/>), matching the shape of the existing
/// <c>PortablePdfVectorDrawingTests</c> Column/Line coverage, and assert on the actual drawn ops --
/// never a hand-built <see cref="ChartLayout"/> model.
/// </summary>
public sealed class R128_PdfChartPlotAllKindsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildWithPageSetup_ChartColorsFollowBlackAndWhitePrintSetting(bool blackAndWhite)
    {
        var workbook = new Workbook { Name = "ChartPrintColors.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.PrintBlackAndWhite = blackAndWhite;
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false,
            Title = "Red title", ChartTitleTextColor = new CellColor(255, 0, 0),
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(0, 0, 255))]
        };
        sheet.Charts.Add(chart);
        var ops = Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops).ToArray();
        ops.OfType<PdfText>().Single(text => text.Text == "Red title").Color
            .Should().Be(blackAndWhite ? new PdfColor(54, 54, 54) : new PdfColor(255, 0, 0));
        var seriesColor = blackAndWhite ? new PdfColor(18, 18, 18) : new PdfColor(0, 0, 255);
        ops.OfType<PdfFillRect>().Should().Contain(rect => rect.Color == seriesColor);
        chart.ChartTitleTextColor.Should().Be(new CellColor(255, 0, 0));
        chart.SeriesFormats[0].FillColor.Should().Be(new CellColor(0, 0, 255));
    }

    [Theory]
    [InlineData(ChartType.Histogram, false)]
    [InlineData(ChartType.Waterfall, false)]
    [InlineData(ChartType.Column, true)]
    public void BuildWithPageSetup_ChartExPlotHasNoDefaultBorder(ChartType type, bool defaultBorder)
    {
        int CountBorders(CellColor? color, bool noLine, PdfColor expected)
        {
            var workbook = new Workbook { Name = "PlotBorder.xlsx" };
            var sheet = workbook.AddSheet("Sheet1");
            PopulateChartSource(sheet);
            sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
            sheet.Charts.Add(new ChartModel
            {
                Type = type, DataRange = GridRange.Parse("A1:B4", sheet.Id),
                FirstRowIsHeader = true, FirstColIsCategories = type != ChartType.Histogram,
                Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false,
                PlotAreaBorderColor = color, PlotAreaNoLine = noLine ? true : null
            });
            var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
                .Pages.Single().Ops;
            return Flatten(ops).OfType<PdfStrokeRect>()
                .Count(rect => rect.Color == expected && rect.Width > 100 && rect.Height > 50);
        }

        // The chart's outer border can share the default plot color.
        var gray = new PdfColor(0xD9, 0xD9, 0xD9);
        var explicitColor = new PdfColor(12, 34, 56);
        CountBorders(null, false, gray).Should().Be(CountBorders(null, true, gray) + (defaultBorder ? 1 : 0));
        CountBorders(new CellColor(12, 34, 56), false, explicitColor).Should().Be(1);
        CountBorders(new CellColor(12, 34, 56), true, explicitColor).Should().Be(0);
    }

    [Theory]
    [InlineData(ChartType.Line, false)]
    [InlineData(ChartType.ThreeDLine, true)]
    public void BuildWithPageSetup_ThreeDLineEmitsShadedRibbon(ChartType type, bool hasRibbon)
    {
        var workbook = new Workbook { Name = "LineRibbon.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = type, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false,
            SeriesFormats = [new ChartSeriesFormat(0, StrokeColor: new CellColor(150, 90, 60))]
        });
        var paths = Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops).OfType<PdfPath>();
        paths.Any(path => path.FillColor == new PdfColor(120, 72, 48)).Should().Be(hasRibbon);
    }

    [Theory]
    [InlineData(ChartType.Area, false)]
    [InlineData(ChartType.ThreeDArea, true)]
    public void BuildWithPageSetup_ThreeDAreaEmitsShadedFaces(ChartType type, bool hasFaces)
    {
        var workbook = new Workbook { Name = "AreaFaces.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = type, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false,
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(150, 90, 60))]
        });
        var paths = Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops).OfType<PdfPath>();
        paths.Any(path => path.FillColor == new PdfColor(99, 59, 39)).Should().Be(hasFaces);
    }

    [Theory]
    [InlineData(ChartType.Pie, false)]
    [InlineData(ChartType.ThreeDPie, true)]
    public void BuildWithPageSetup_ThreeDPieEmitsShadedFrontWall(ChartType type, bool hasWall)
    {
        var workbook = new Workbook { Name = "PieWall.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = type, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false,
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(150, 90, 60))]
        });
        var paths = Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops).OfType<PdfPath>();
        paths.Any(path => path.FillColor == new PdfColor(99, 59, 39)).Should().Be(hasWall);
    }

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Pie)]
    public void BuildWithPageSetup_UsesIndividualPointOutline(ChartType type)
    {
        var workbook = new Workbook { Name = "PointOutline.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = type, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false,
            PointFillColors = [
                new ChartPointFillFormat(0, 0, StrokeColor: new CellColor(210, 30, 40), StrokeThickness: 2),
                new ChartPointFillFormat(0, 1, NoLine: true)]
        });
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var ops = Flatten(document.Pages.Should().ContainSingle().Subject.Ops);
        var color = new PdfColor(210, 30, 40);
        if (type == ChartType.Column)
            ops.OfType<PdfStrokeRect>().Should().ContainSingle(op => op.Color == color);
        else
            ops.OfType<PdfPath>().Should().ContainSingle(op => op.StrokeColor == color);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BuildWithPageSetup_RadarDrawsGridAndRespectsAxisLabelFormatting(bool showLabels)
    {
        var workbook = new Workbook { Name = "Radar.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Other"));
        for (uint row = 2; row <= 4; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(row * 2));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Radar, DataRange = GridRange.Parse("A1:C4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, ShowLegend = false,
            Left = 24, Top = 24, Width = 360, Height = 240,
            ShowXAxisLabels = showLabels, ShowYAxisLabels = showLabels,
            XAxisLabelTextColor = new CellColor(180, 20, 40), XAxisLabelFontSize = 16,
            YAxisLabelTextColor = new CellColor(20, 70, 180), YAxisLabelFontSize = 14,
            YAxisNumberFormatCode = "0.00"
        });
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var ops = Flatten(document.Pages.Single().Ops).ToArray();
        ops.OfType<PdfStrokeEllipse>().Should().Contain(op => op.Color == new PdfColor(0x40, 0, 0));
        ops.OfType<PdfLine>().Count(op => op.Color == new PdfColor(0x40, 0, 0)).Should().Be(3,
            "the grid is drawn once for the chart even with multiple series");
        var categoryLabels = ops.OfType<PdfText>().Where(op => op.Color == new PdfColor(180, 20, 40)).ToArray();
        var valueLabels = ops.OfType<PdfText>().Where(op => op.Color == new PdfColor(20, 70, 180)).ToArray();
        if (showLabels)
        {
            categoryLabels.Select(op => op.Text).Should().BeEquivalentTo(["Jan", "Feb", "Mar"]);
            valueLabels.Should().Contain(op => op.Text == "0.00");
            valueLabels.Should().OnlyContain(op => op.Text.EndsWith(".00"));
        }
        else
        {
            categoryLabels.Should().BeEmpty();
            valueLabels.Should().BeEmpty();
        }
    }

    [Fact]
    public void BuildWithPageSetup_RadarRotatesBothAxisLabels()
    {
        var workbook = new Workbook { Name = "RadarRotation.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Radar, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, ShowLegend = false,
            Left = 24, Top = 24, Width = 360, Height = 240,
            XAxisLabelAngle = 45, YAxisLabelAngle = -30,
            XAxisLabelTextColor = new CellColor(180, 20, 40),
            YAxisLabelTextColor = new CellColor(20, 70, 180), YAxisNumberFormatCode = "0.00"
        });
        var groups = Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops).OfType<PdfRotationGroup>().ToArray();
        groups.Should().Contain(g => g.RotationDegrees == 45 &&
            g.Ops.OfType<PdfText>().Any(t => t.Text == "Jan" && t.Color == new PdfColor(180, 20, 40)));
        groups.Should().Contain(g => g.RotationDegrees == -30 &&
            g.Ops.OfType<PdfText>().Any(t => t.Text == "0.00" && t.Color == new PdfColor(20, 70, 180)));
    }

    [Fact]
    public void BuildWithPageSetup_LongRadarCategoryLabelsAreFitted()
    {
        var workbook = new Workbook { Name = "Radar.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        var label = new string('W', 150);
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue(label));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var color = new CellColor(180, 20, 40);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Radar, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, ShowLegend = false,
            Left = 24, Top = 24, Width = 360, Height = 240, XAxisLabelTextColor = color
        });
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var labels = Flatten(document.Pages.Single().Ops).OfType<PdfText>()
            .Where(op => op.Color == new PdfColor(180, 20, 40)).ToArray();
        labels.Should().Contain(op => op.Text.EndsWith("…") && op.Text.Length < label.Length);
        labels.Should().NotContain(op => op.Text == label);
    }

    [Fact]
    public void BuildWithPageSetup_LongRadarValueLabelsAreFitted()
    {
        var workbook = new Workbook { Name = "Radar.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Radar, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, ShowLegend = false,
            Left = 24, Top = 24, Width = 360, Height = 240,
            YAxisLabelTextColor = new CellColor(20, 70, 180),
            YAxisNumberFormatCode = "\"Revenue in United States dollars per reporting period \"0"
        });
        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var labels = Flatten(document.Pages.Single().Ops).OfType<PdfText>()
            .Where(op => op.Color == new PdfColor(20, 70, 180)).ToArray();
        labels.Should().Contain(op => op.Text.Contains("Revenue") && op.Text.EndsWith("…"));
    }

    [Fact]
    public void BuildWithPageSetup_ManualTitleSizeChangesPdfText()
    {
        var workbook = new Workbook { Name = "TitleSize.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var chart = new ChartModel
        {
            Type = ChartType.Column, Title = "Regional revenue", ChartTitleFontSize = 36,
            DataRange = GridRange.Parse("A1:B4", sheet.Id), FirstRowIsHeader = true,
            FirstColIsCategories = true, Left = 24, Top = 24, Width = 360, Height = 240,
            ShowLegend = false
        };
        sheet.Charts.Add(chart);
        PdfText Title() => Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops).OfType<PdfText>().Single(text => text.Text == chart.Title);
        var automatic = Title();
        chart.TitleLayout = new ChartManualLayoutModel
        {
            XMode = "edge", YMode = "edge", X = .2, Y = .3, Width = .3, Height = .2
        };
        var sized = Title();
        sized.FontSize.Should().BeLessThan(automatic.FontSize);
        sized.Y.Should().NotBe(automatic.Y);
    }

    [Fact]
    public void BuildWithPageSetup_TitleOverlayRetainsPlotHeight()
    {
        var workbook = new Workbook { Name = "TitleOverlay.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var chart = new ChartModel
        {
            Type = ChartType.Column, Title = "Revenue", ChartTitleFontSize = 36,
            DataRange = GridRange.Parse("A1:B4", sheet.Id), FirstRowIsHeader = true,
            FirstColIsCategories = true, Left = 24, Top = 24, Width = 360, Height = 240,
            ShowLegend = false, PlotAreaFillColor = new CellColor(210, 30, 40)
        };
        sheet.Charts.Add(chart);
        double PlotHeight()
        {
            var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
            return Flatten(document.Pages.Single().Ops).OfType<PdfFillRect>()
                .Single(op => op.Color == new PdfColor(210, 30, 40)).Height;
        }
        var outside = PlotHeight();
        chart.TitleOverlay = true;
        PlotHeight().Should().BeGreaterThan(outside);
    }

    [Fact]
    public void BuildWithPageSetup_LineDataTableKeyUsesMarkerAndStroke()
    {
        var workbook = new Workbook { Name = "LineKey.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var chart = new ChartModel
        {
            Type = ChartType.Line, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false,
            DataTable = new ChartDataTableModel { ShowLegendKeys = false },
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(20, 180, 60),
                StrokeColor: new CellColor(210, 40, 100), MarkerStyle: ChartMarkerStyle.Diamond)]
        };
        sheet.Charts.Add(chart);
        (int Markers, int Lines) KeyCounts()
        {
            var paths = Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
                .Pages.Single().Ops).OfType<PdfPath>().ToArray();
            return (paths.Count(path => path.FillColor == new PdfColor(20, 180, 60)),
                paths.Count(path => path.StrokeColor == new PdfColor(210, 40, 100)));
        }
        var withoutKey = KeyCounts();
        chart.DataTable.ShowLegendKeys = true;
        var withKey = KeyCounts();
        withKey.Markers.Should().BeGreaterThan(withoutKey.Markers, "the table key includes the authored diamond marker");
        withKey.Lines.Should().BeGreaterThan(withoutKey.Lines, "the table key includes the authored series stroke");
    }

    [Fact]
    public void BuildWithPageSetup_StackedErrorBarsFollowAllSeriesFills()
    {
        var workbook = new Workbook { Name = "StackedWhiskers.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        void Set(uint row, uint col, ScalarValue value) => sheet.SetCell(new CellAddress(sheet.Id, row, col), value);
        Set(1, 1, new TextValue("Category"));
        Set(1, 2, new TextValue("Lower"));
        Set(1, 3, new TextValue("Upper"));
        Set(2, 1, new TextValue("A"));
        Set(2, 2, new NumberValue(10));
        Set(2, 3, new NumberValue(15));
        Set(3, 1, new TextValue("B"));
        Set(3, 2, new NumberValue(20));
        Set(3, 3, new NumberValue(25));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.StackedColumn, DataRange = GridRange.Parse("A1:C3", sheet.Id),
            Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false, ShowErrorBars = true,
            SeriesFormats = [new ChartSeriesFormat(1, FillColor: new CellColor(20, 180, 90))],
            SeriesErrorBars = [new ChartSeriesErrorBars
            {
                SeriesIndex = 0, Kind = ChartErrorBarKind.FixedValue, Value = 5,
                Color = new CellColor(210, 20, 40), Thickness = 2
            }]
        });
        var ops = Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Should().ContainSingle().Subject.Ops).ToList();
        var upperFill = ops.FindLastIndex(op => op is PdfFillRect rect && rect.Color == new PdfColor(20, 180, 90)
            || op is PdfPath path && path.FillColor == new PdfColor(20, 180, 90));
        var firstWhisker = ops.FindIndex(op => op is PdfLine line && line.Color == new PdfColor(210, 20, 40));
        upperFill.Should().BeGreaterThanOrEqualTo(0);
        firstWhisker.Should().BeGreaterThan(upperFill);
    }

    [Fact]
    public void BuildWithPageSetup_CachedStockTableUsesAuthoredDimensionNames()
    {
        var workbook = new Workbook { Name = "CachedStock.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Stock,
            StockSubtype = StockChartSubtype.VolumeHighLowClose,
            DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = true,
            ShowLegend = false,
            Left = 24, Top = 24, Width = 360, Height = 240,
            DataTable = new ChartDataTableModel { ShowLegendKeys = true },
            EmbeddedSeriesData =
            [
                new ChartEmbeddedSeriesData(0, "Peak", ["D1"], [15], StockVolumeValues: [100], StockVolumeName: "Trades"),
                new ChartEmbeddedSeriesData(1, "Floor", ["D1"], [8]),
                new ChartEmbeddedSeriesData(2, "Close", ["D1"], [12])
            ]
        });
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Should().ContainSingle().Subject;
        page.Ops.OfType<PdfText>().Select(text => text.Text)
            .Should().Contain(["Trades", "Peak", "Floor", "Close", "D1", "100", "15"]);
    }

    [Fact]
    public void BuildWithPageSetup_ChartsheetLegendFitsInsidePdfPage()
    {
        var fixture = FindRepositoryFile("test-corpus/public/tealeg-xlsx/testchartsheet.xlsx");
        var adapter = new XlsxFileAdapter();
        using var source = File.OpenRead(fixture);
        var workbook = adapter.Load(source);
        var sheet = workbook.Sheets.Single(candidate => candidate.IsChartsheet);
        var chart = sheet.ChartsheetChart;
        chart.Should().NotBeNull();
        chart!.ShowLegend.Should().BeTrue();

        var sheetIndex = workbook.Sheets.Select((candidate, index) => (candidate, index))
            .Single(pair => ReferenceEquals(pair.candidate, sheet)).index;
        var exportPlan = CreatePageSetupPdfPlan(workbook, sheetIndex);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, exportPlan)
            .Pages.Should().ContainSingle().Subject;

        Flatten(page.Ops).OfType<PdfText>().Select(text => text.Text)
            .Should().Contain("Value",
                "the right-side chartsheet legend must be emitted by the shared PDF/Print rendering path");
        Flatten(page.Ops).OfType<PdfText>().Where(text => text.Text == "Value")
            .Should().OnlyContain(text => text.X >= 0 && text.X < page.WidthPoints && text.Y >= 0 && text.Y <= page.HeightPoints,
                "the legend text baseline must remain inside the PDF media box");
    }

    [Fact]
    public void BuildWithPageSetup_EmitsPercentStackedAreaValueAndPercentageLabels()
    {
        var workbook = new Workbook { Name = "StackedAreaLabels.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        void Set(uint row, uint col, ScalarValue value) => sheet.SetCell(new CellAddress(sheet.Id, row, col), value);
        Set(1, 1, new TextValue("Category"));
        Set(1, 2, new TextValue("Lower"));
        Set(1, 3, new TextValue("Upper"));
        Set(2, 1, new TextValue("A"));
        Set(2, 2, new NumberValue(10));
        Set(2, 3, new NumberValue(30));
        Set(3, 1, new TextValue("B"));
        Set(3, 2, new NumberValue(20));
        Set(3, 3, new NumberValue(20));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.PercentStackedArea,
            DataRange = GridRange.Parse("A1:C3", sheet.Id),
            Left = 24, Top = 24, Width = 360, Height = 240,
            ShowLegend = false, ShowDataLabels = true, ShowDataLabelValue = true, ShowDataLabelPercentage = true,
            DataLabelSeparator = ChartDataLabelSeparator.Custom, DataLabelSeparatorText = " | "
        });
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Should().ContainSingle().Subject;
        page.Ops.OfType<PdfText>().Select(text => text.Text).Should().Contain("30 | 75%");
    }

    [Theory]
    [InlineData(ChartType.Column)]
    [InlineData(ChartType.Bar)]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public void BuildWithPageSetup_ValueFromCellsLabelsReachPdf(ChartType type)
    {
        var workbook = new Workbook("Range labels");
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        if (type == ChartType.Bubble)
        {
            sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Size"));
            for (uint row = 2; row <= 4; row++)
            {
                sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
                sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(2));
            }
        }
        var chart = new ChartModel
        {
            Type = type, DataRange = GridRange.Parse(type == ChartType.Bubble ? "A1:C4" : "A1:B4", sheet.Id),
            Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false
        };
        chart.RangeDataLabels.Add(new ChartRangeDataLabel(0, 0, "Cell annotation"));
        sheet.Charts.Add(chart);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Should().ContainSingle().Subject;
        Flatten(page.Ops).OfType<PdfText>().Select(text => text.Text).Should().Contain("Cell annotation");
    }

    [Theory]
    [InlineData(ChartBlankDisplayMode.Gap, false)]
    [InlineData(ChartBlankDisplayMode.Span, true)]
    public void BuildWithPageSetup_RespectsLineChartBlankDisplayMode(ChartBlankDisplayMode mode, bool connects)
    {
        var workbook = new Workbook { Name = "BlankLine.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        void Set(uint row, uint col, ScalarValue value) => sheet.SetCell(new CellAddress(sheet.Id, row, col), value);
        Set(1, 1, new TextValue("Category"));
        Set(1, 2, new TextValue("Values"));
        Set(2, 1, new TextValue("A"));
        Set(3, 1, new TextValue("B"));
        Set(4, 1, new TextValue("C"));
        Set(2, 2, new NumberValue(10));
        Set(4, 2, new NumberValue(20));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Line, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false,
            BlankDisplayMode = mode, SeriesFormats = [new ChartSeriesFormat(0, StrokeColor: new CellColor(35, 75, 135))]
        });
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Should().ContainSingle().Subject.Ops;
        ops.OfType<PdfPath>().Any(path => path.StrokeColor == new PdfColor(35, 75, 135)).Should().Be(connects);
    }

    [Theory]
    [InlineData(1d)]
    [InlineData(0.4d)]
    public void BuildWithPageSetup_ChartDataTableEmitsRowsFillAndConfiguredBorders(double seriesOpacity)
    {
        var workbook = new Workbook { Name = "ChartDataTablePdf.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var fill = new CellColor(246, 228, 201);
        var border = new CellColor(19, 73, 121);
        var seriesColor = new CellColor(17, 90, 150);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            Left = 24,
            Top = 24,
            Width = 360,
            Height = 240,
            ShowLegend = false,
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: seriesColor, FillAlpha: seriesOpacity)],
            DataTable = new ChartDataTableModel
            {
                ShowLegendKeys = true,
                ShowHorizontalBorder = true,
                ShowVerticalBorder = true,
                ShowOutline = true,
                FillColor = fill,
                BorderColor = border,
                BorderThickness = 1.5,
            },
        });

        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Should().ContainSingle().Subject;

        page.Ops.OfType<PdfText>().Select(text => text.Text)
            .Should().Contain(["Sales", "Jan", "8", "Mar", "11"],
                "the PDF table should contain its series name, source categories, and source values");
        page.Ops.OfType<PdfText>().Select(text => text.Text).Should().NotContain("* Sales");
        var keyOps = seriesOpacity == 1
            ? page.Ops
            : page.Ops.OfType<PdfOpacityGroup>()
                .Where(group => Math.Abs(group.Opacity - seriesOpacity) < 0.001)
                .SelectMany(group => group.Ops);
        keyOps.OfType<PdfFillRect>().Should().Contain(
            rect => rect.Color == new PdfColor(seriesColor.R, seriesColor.G, seriesColor.B) &&
                rect.Width <= 8 && rect.Height <= 8,
            "the series key should be a colored swatch");
        page.Ops.OfType<PdfFillRect>()
            .Should().Contain(rect => rect.Color == new PdfColor(fill.R, fill.G, fill.B),
                "the configured data-table fill should be emitted as PDF vector geometry");
        // Excel's series-by-category table: the header row (categories) starts at the plot's left
        // edge and replaces the category axis labels; the series rows extend left of the plot for
        // the series names. So the table fill comes in two parts.
        var tableFills = page.Ops.OfType<PdfFillRect>().Where(rect => rect.Color == new PdfColor(fill.R, fill.G, fill.B)).ToArray();
        tableFills.Should().HaveCount(2);
        var header = tableFills.MaxBy(rect => rect.Y)!;
        var body = tableFills.MinBy(rect => rect.Y)!;
        header.X.Should().BeGreaterThan(body.X, "the empty top-left cell is not part of the table");
        var chartTexts = page.Ops.OfType<PdfText>().Where(text => text.FontFamily is null).ToArray();
        chartTexts.Should().Contain(text => text.Text == "Jan" && text.Y > header.Y && text.Y < header.Y + header.Height,
            "the categories head the table's columns");
        chartTexts.Count(text => text.Text == "Jan").Should().Be(1, "the table replaces the category axis labels");
        chartTexts.Should().Contain(text => text.Text == "Sales" && text.Y > body.Y && text.Y < body.Y + body.Height &&
            text.X < header.X, "the series name sits left of the plot area");
        page.Ops.OfType<PdfLine>()
            .Should().Contain(line => line.Color == new PdfColor(border.R, border.G, border.B) && line.LineWidth > 0,
                "the configured data-table borders should be emitted as visible PDF lines");
    }

    [Theory]
    [InlineData(ChartType.Scatter)]
    [InlineData(ChartType.Bubble)]
    public void BuildWithPageSetup_XYDataTableUsesVisibleSeries(ChartType type)
    {
        var workbook = new Workbook { Name = "XYTablePdf.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var headers = type == ChartType.Bubble
            ? new[] { "X", "Visible", "Size", "Hidden", "HiddenSize" }
            : new[] { "X", "Visible", "Hidden" };
        for (var col = 0; col < headers.Length; col++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, 30, (uint)col + 1), new TextValue(headers[col]));
            for (uint row = 31; row <= 33; row++)
                sheet.SetCell(new CellAddress(sheet.Id, row, (uint)col + 1), new NumberValue(row * 10 + col));
        }
        sheet.HiddenCols.Add(type == ChartType.Bubble ? 4u : 3u);
        sheet.Charts.Add(new ChartModel
        {
            Type = type, FirstColIsCategories = false, FirstRowIsHeader = true,
            DataRange = new GridRange(new CellAddress(sheet.Id, 30, 1), new CellAddress(sheet.Id, 33, (uint)headers.Length)),
            Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false,
            DataTable = new ChartDataTableModel { ShowLegendKeys = true }
        });

        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Should().ContainSingle().Subject;
        var labels = Flatten(page.Ops).OfType<PdfText>().Select(text => text.Text).ToArray();
        labels.Should().Contain("Visible");
        labels.Should().NotContain("Hidden");
        labels.Should().NotContain("HiddenSize");
        if (type == ChartType.Bubble)
            labels.Should().Contain("Visible Size");
    }

    [Fact]
    public void BuildWithPageSetup_StockTableOmitsUnusedColumnsAndHiddenPoints()
    {
        var workbook = new Workbook { Name = "StockTablePdf.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var headers = new[] { "Date", "Trades", "Open", "High", "Low", "Close", "Unused" };
        for (var col = 0; col < headers.Length; col++)
            sheet.SetCell(new CellAddress(sheet.Id, 30, (uint)col + 1), new TextValue(headers[col]));
        for (uint row = 31; row <= 33; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"Day{row}"));
            for (uint col = 2; col <= 7; col++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * 10 + col));
        }
        sheet.HiddenRows.Add(32);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Stock, StockSubtype = StockChartSubtype.VolumeOpenHighLowClose,
            DataRange = GridRange.Parse("A30:G33", sheet.Id), Left = 24, Top = 24, Width = 360, Height = 240,
            ShowLegend = false, DataTable = new ChartDataTableModel { ShowLegendKeys = true }
        });

        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Should().ContainSingle().Subject;
        var labels = Flatten(page.Ops).OfType<PdfText>().Select(text => text.Text).ToArray();
        labels.Should().Contain(["Trades", "Open", "High", "Low", "Close", "Day31", "Day33"]);
        labels.Should().NotContain("Unused");
        labels.Should().NotContain("Day32");
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void BuildWithPageSetup_ChartDataTableBordersAreIndependent(bool outline, bool horizontal, bool vertical)
    {
        var workbook = new Workbook { Name = "TableBorders.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var border = new CellColor(201, 3, 179);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            Left = 24, Top = 24, Width = 360, Height = 240,
            ShowLegend = false,
            DataTable = new ChartDataTableModel
            {
                ShowOutline = outline,
                ShowHorizontalBorder = horizontal,
                ShowVerticalBorder = vertical,
                BorderColor = border,
            }
        });

        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops.OfType<PdfLine>()
            .Where(line => line.Color == new PdfColor(border.R, border.G, border.B)).ToArray();
        // One series over three categories: a header row plus one series row, and a series-name
        // column plus three category columns. The outline steps around the empty top-left cell.
        ops.Count(line => line.Y1 == line.Y2).Should().Be((outline ? 3 : 0) + (horizontal ? 1 : 0));
        ops.Count(line => line.X1 == line.X2).Should().Be((outline ? 3 : 0) + (vertical ? 3 : 0));
    }

    [Fact]
    public void BuildWithPageSetup_EmitsPieSlicePlotOpsFromSharedChartLayout()
    {
        var workbook = new Workbook { Name = "PieVectorEvidence.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Pie,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            Title = "Pie vector chart",
            Left = 24,
            Top = 24,
            Width = 260,
            Height = 180,
        });
        var exportPlan = CreatePageSetupPdfPlan(workbook);

        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, exportPlan);
        var ops = document.Pages.Should().ContainSingle().Subject.Ops;

        // THE FIX: a pie chart's three data points must each produce a filled wedge path (not just
        // the chart-area border rectangle from the caller).
        ops.OfType<PdfPath>()
            .Should()
            .HaveCount(3, "each of the three plotted slices should emit one filled wedge path")
            .And.OnlyContain(path => path.FillColor != null && path.Contours.Count == 1);
    }

    [Theory]
    [InlineData(ChartType.Pie, 1)]
    [InlineData(ChartType.Doughnut, 2)]
    public void BuildWithPageSetup_FullPieOrRingStrokesOnlyCircularBoundaries(ChartType type, int boundaryCount)
    {
        var workbook = new Workbook { Name = "FullCircle.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Alpha"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = type, DataRange = GridRange.Parse("A1:B2", sheet.Id),
            ShowLegend = false, Left = 24, Top = 24, Width = 260, Height = 180,
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(20, 90, 150),
                StrokeColor: new CellColor(47, 84, 150))]
        });

        var paths = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops.OfType<PdfPath>().ToArray();
        paths.Where(path => path.FillColor == new PdfColor(20, 90, 150)).Should().ContainSingle()
            .Which.StrokeColor.Should().BeNull();
        var boundaries = paths.Where(path => path.StrokeColor == new PdfColor(47, 84, 150)).ToArray();
        boundaries.Should().HaveCount(boundaryCount);
        boundaries.Should().OnlyContain(path => path.Contours.Single().Segments.Count == 89);
    }

    [Fact]
    public void BuildWithPageSetup_EmitsAreaChartFillAndStrokeOpsFromSharedChartLayout()
    {
        var workbook = new Workbook { Name = "AreaVectorEvidence.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Area,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            Title = "Area vector chart",
            Left = 24,
            Top = 24,
            Width = 260,
            Height = 180,
            SeriesFormats =
            [
                new ChartSeriesFormat(
                    0,
                    FillColor: new CellColor(91, 155, 213),
                    StrokeColor: new CellColor(47, 84, 150),
                    StrokeThickness: 2,
                    FillAlpha: 0.3,
                    StrokeAlpha: 0.55)
            ]
        });
        var exportPlan = CreatePageSetupPdfPlan(workbook);

        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, exportPlan);
        var ops = document.Pages.Should().ContainSingle().Subject.Ops;

        // Fill and stroke have independent authored alpha values, matching Avalonia's separate
        // Polygon brushes for the area body and outline.
        ops.OfType<PdfOpacityGroup>()
            .Should().Contain(group => Math.Abs(group.Opacity - 0.3) < 0.001 &&
                group.Ops.OfType<PdfPath>().Any(path => path.FillColor == new PdfColor(91, 155, 213)))
            .And.Contain(group => Math.Abs(group.Opacity - 0.55) < 0.001 &&
                group.Ops.OfType<PdfPath>().Any(path => path.StrokeColor == new PdfColor(47, 84, 150) && path.FillColor == null));
    }

    [Theory]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.Scatter)]
    public void BuildWithPageSetup_LineAndScatterLegendUsesSeriesMarkerAndBorder(ChartType type)
    {
        IEnumerable<PdfDrawOp> Build(bool legend)
        {
            var workbook = new Workbook { Name = "MarkerLegend.pdf" };
            var sheet = workbook.AddSheet("Sheet1");
            PopulateChartSource(sheet);
            sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
            sheet.Charts.Add(new ChartModel
            {
                Type = type, DataRange = GridRange.Parse("A1:B4", sheet.Id),
                FirstRowIsHeader = true, FirstColIsCategories = true,
                ShowLegend = legend, LegendPosition = ChartLegendPosition.Right,
                Left = 24, Top = 24, Width = 260, Height = 180,
                SeriesFormats = [new ChartSeriesFormat(0, MarkerStyle: ChartMarkerStyle.Square,
                    MarkerBorderColor: new CellColor(200, 30, 40), MarkerBorderThickness: 3)],
            });
            return Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
                .Pages.Single().Ops).ToArray();
        }

        int CountBorders(bool legend) => Build(legend).OfType<PdfStrokeRect>()
            .Count(rect => rect.Color == new PdfColor(200, 30, 40));
        CountBorders(true).Should().Be(CountBorders(false) + 1);
    }

    [Fact]
    public void BuildWithPageSetup_TrendlineLabelPreservesFormattingAndRotation()
    {
        var workbook = new Workbook { Name = "TrendLabel.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Line, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, ShowLegend = false,
            ShowLinearTrendline = true, ShowTrendlineEquation = true,
            TrendlineLabelFontSize = 18, TrendlineLabelAngle = 45,
            TrendlineLabelTextColor = new CellColor(12, 34, 56),
            TrendlineLabelFillColor = new CellColor(210, 220, 230),
            TrendlineLabelBorderColor = new CellColor(70, 80, 90), TrendlineLabelBorderThickness = 3,
            TrendlineLabelLayout = new ChartManualLayoutModel { XMode = "edge", YMode = "edge", X = 0.2, Y = 0.3 },
            Left = 24, Top = 24, Width = 260, Height = 180,
        });
        var ops = Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops).ToArray();
        ops.OfType<PdfRotationGroup>().Any(group => group.RotationDegrees == 45 &&
            group.Ops.OfType<PdfText>().Any(text => text.Text.StartsWith("y = ") &&
                text.Color == new PdfColor(12, 34, 56) && text.FontSize > 10) &&
            group.Ops.OfType<PdfFillRect>().Any(fill => fill.Color == new PdfColor(210, 220, 230)) &&
            group.Ops.OfType<PdfStrokeRect>().Any(border => border.Color == new PdfColor(70, 80, 90)))
            .Should().BeTrue();
    }

    [Fact]
    public void BuildWithPageSetup_TrendlineLegendPreservesDashStyle()
    {
        int CountDottedPaths(bool legend)
        {
            var workbook = new Workbook { Name = "TrendLegend.pdf" };
            var sheet = workbook.AddSheet("Sheet1");
            PopulateChartSource(sheet);
            sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
            sheet.Charts.Add(new ChartModel
            {
                Type = ChartType.Line, DataRange = GridRange.Parse("A1:B4", sheet.Id),
                FirstRowIsHeader = true, FirstColIsCategories = true,
                ShowLegend = legend, LegendPosition = ChartLegendPosition.Right,
                ShowLinearTrendline = true, TrendlineColor = new CellColor(200, 30, 40),
                TrendlineDashStyle = ChartLineDashStyle.Dot,
                Left = 24, Top = 24, Width = 260, Height = 180,
            });
            return Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
                .Pages.Single().Ops).OfType<PdfPath>().Count(path =>
                    path.StrokeColor == new PdfColor(200, 30, 40) && path.StrokeDash is not null);
        }

        CountDottedPaths(true).Should().Be(CountDottedPaths(false) + 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildWithPageSetup_MinorGridlinesAreIndependentOfMinorTicks(bool showGridlines)
    {
        var workbook = new Workbook { Name = "MinorGridlines.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            ShowLegend = false, YAxisMinimum = 0, YAxisMaximum = 20,
            YAxisMajorUnit = 10, YAxisMinorUnit = 5,
            YAxisMinorTickStyle = ChartAxisTickStyle.Inside,
            ShowYAxisMinorGridlines = showGridlines, YAxisMinorGridlineColor = new CellColor(200, 30, 40),
            Left = 24, Top = 24, Width = 260, Height = 180,
        });
        var lines = Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops).OfType<PdfLine>().ToArray();
        lines.Any(line => line.Color == new PdfColor(200, 30, 40)).Should().Be(showGridlines);
        lines.Should().Contain(line => Math.Abs(Math.Abs(line.X2 - line.X1) - 2.4 * 0.75) < 0.01 &&
            Math.Abs(line.Y2 - line.Y1) < 0.01);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void BuildWithPageSetup_PieRespectsNoFillAndNoLine(bool noFill, bool noLine)
    {
        var workbook = new Workbook { Name = "PieFormatting.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Pie,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            ShowLegend = false,
            Left = 24, Top = 24, Width = 260, Height = 180,
            SeriesFormats = [new ChartSeriesFormat(0,
                FillColor: new CellColor(91, 155, 213), StrokeColor: new CellColor(47, 84, 150),
                NoFill: noFill, NoLine: noLine)],
            PointFillColors = [new ChartPointFillFormat(0, 0, new CellColor(200, 30, 40))]
        });

        var pageOps = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops;
        var paths = pageOps.OfType<PdfPath>()
            .Concat(pageOps.OfType<PdfOpacityGroup>().SelectMany(group => group.Ops.OfType<PdfPath>()))
            .ToArray();
        paths.Any(path => path.FillColor == new PdfColor(200, 30, 40)).Should().BeTrue();
        paths.Any(path => path.FillColor == new PdfColor(91, 155, 213)).Should().Be(!noFill);
        paths.Any(path => path.StrokeColor == new PdfColor(47, 84, 150)).Should().Be(!noLine);
    }

    [Theory]
    [InlineData(ChartType.Line)]
    [InlineData(ChartType.Area)]
    public void BuildWithPageSetup_DashedSeriesBreakAtBlankCells(ChartType type)
    {
        var workbook = new Workbook { Name = "DashedGaps.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        for (uint row = 2; row <= 6; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue($"Item {row}"));
            if (row != 4)
                sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row));
        }

        sheet.Charts.Add(new ChartModel
        {
            Type = type, DataRange = GridRange.Parse("A1:B6", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            BlankDisplayMode = ChartBlankDisplayMode.Gap, ShowLegend = false,
            Left = 24, Top = 24, Width = 260, Height = 180,
            SeriesFormats = [new ChartSeriesFormat(0, StrokeColor: new CellColor(35, 75, 135),
                StrokeThickness: 2, DashStyle: ChartLineDashStyle.Dash, MarkerStyle: ChartMarkerStyle.Circle)]
        });

        var ops = Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops).ToArray();
        var paths = ops.OfType<PdfPath>().Where(path => path.StrokeColor == new PdfColor(35, 75, 135)).ToArray();
        paths.Should().HaveCount(2);
        foreach (var path in paths)
        {
            path.StrokeDash.Should().NotBeNull();
            path.StrokeDash!.Segments.Should().Equal(4 * path.StrokeWidth, 3 * path.StrokeWidth);
            path.Contours.Single().Closed.Should().Be(type == ChartType.Area);
        }
        ops.OfType<PdfFillEllipse>().Should().HaveCount(4, "blank cells do not produce markers");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildWithPageSetup_PieLegendMatchesPointAndSeriesFills(bool noFill)
    {
        var workbook = new Workbook { Name = "PieLegendFormatting.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Pie,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            ShowLegend = true, LegendPosition = ChartLegendPosition.Right,
            Left = 24, Top = 24, Width = 260, Height = 180,
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(91, 155, 213), FillAlpha: 0.6, NoFill: noFill)],
            PointFillColors = [new ChartPointFillFormat(0, 0, new CellColor(200, 30, 40), FillAlpha: 0.4)]
        });

        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook)).Pages.Single().Ops;
        bool HasSwatch(PdfColor color, double opacity) => ops.OfType<PdfOpacityGroup>()
            .Any(group => Math.Abs(group.Opacity - opacity) < 0.001 &&
                group.Ops.OfType<PdfFillRect>().Any(rect => rect.Color == color));
        HasSwatch(new PdfColor(200, 30, 40), 0.4).Should().BeTrue();
        HasSwatch(new PdfColor(91, 155, 213), 0.6).Should().Be(!noFill);
    }

    [Theory]
    [InlineData(ChartLegendPosition.Left)]
    [InlineData(ChartLegendPosition.Right)]
    public void BuildWithPageSetup_LongSideLegendTextIsFitted(ChartLegendPosition position)
    {
        var workbook = new Workbook { Name = "LongLegend.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        var longName = new string('W', 160);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue(longName));
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true,
            ShowLegend = true, LegendPosition = position,
            Left = 24, Top = 24, Width = 260, Height = 180
        });

        var texts = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops.OfType<PdfText>().Select(text => text.Text);
        texts.Should().Contain(text => text.StartsWith("WWW") && text.EndsWith("…"));
        texts.Should().NotContain(longName);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void BuildWithPageSetup_AreaRespectsNoFillAndNoLine(bool noFill, bool noLine)
    {
        var workbook = new Workbook { Name = "AreaFormatting.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Area,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            ShowLegend = false,
            Left = 24, Top = 24, Width = 260, Height = 180,
            SeriesFormats = [new ChartSeriesFormat(0,
                FillColor: new CellColor(91, 155, 213), StrokeColor: new CellColor(47, 84, 150),
                NoFill: noFill, NoLine: noLine)]
        });

        var pageOps = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops;
        var ops = pageOps.OfType<PdfPath>()
            .Concat(pageOps.OfType<PdfOpacityGroup>().SelectMany(group => group.Ops.OfType<PdfPath>()))
            .ToArray();
        ops.Any(path => path.FillColor == new PdfColor(91, 155, 213)).Should().Be(!noFill);
        ops.Any(path => path.StrokeColor == new PdfColor(47, 84, 150)).Should().Be(!noLine);
    }

    [Fact]
    public void BuildWithPageSetup_MarkerBordersUseSeriesAndPointOverrides()
    {
        var workbook = new Workbook { Name = "MarkerBorders.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Line, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, ShowLegend = false,
            Left = 24, Top = 24, Width = 260, Height = 180,
            SeriesFormats = [new ChartSeriesFormat(0, StrokeColor: new CellColor(10, 20, 30),
                StrokeThickness: 2, MarkerStyle: ChartMarkerStyle.Circle,
                MarkerBorderColor: new CellColor(200, 30, 40), MarkerBorderThickness: 4)],
            PointMarkerFormats = [new ChartPointMarkerFormat(0, 0,
                BorderColor: new CellColor(30, 200, 40), BorderThickness: 6)]
        });
        var ops = Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops).ToArray();
        var borders = ops.OfType<PdfStrokeEllipse>().ToArray();
        borders.Should().ContainSingle(border => border.Color == new PdfColor(30, 200, 40))
            .Which.LineWidth.Should().BeApproximately(6 * 0.75, 1e-8);
        borders.Where(border => border.Color == new PdfColor(200, 30, 40))
            .Should().HaveCount(2).And.OnlyContain(border => Math.Abs(border.LineWidth - 4 * 0.75) < 1e-8);
        ops.OfType<PdfPath>().Should().Contain(path => path.StrokeColor == new PdfColor(10, 20, 30)
            && Math.Abs(path.StrokeWidth - 2 * 0.75) < 1e-8);
    }

    [Theory]
    [InlineData(ChartMarkerStyle.Dash)]
    [InlineData(ChartMarkerStyle.Square)]
    public void BuildWithPageSetup_DashAndSquareMarkersUseSquareGeometry(ChartMarkerStyle markerStyle)
    {
        var workbook = new Workbook { Name = "SquareMarkers.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var fill = new CellColor(40, 120, 210);
        var stroke = new CellColor(120, 30, 60);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Line, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            ShowLegend = false, ShowXAxisLabels = false, ShowYAxisLabels = false,
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: fill, StrokeColor: stroke,
                MarkerStyle: markerStyle, MarkerSize: 10, NoLine: true)]
        });

        var ops = Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops);
        var fills = ops.OfType<PdfFillRect>().Where(rect => rect.Color == new PdfColor(fill.R, fill.G, fill.B)).ToArray();
        var borders = ops.OfType<PdfStrokeRect>().Where(rect => rect.Color == new PdfColor(stroke.R, stroke.G, stroke.B)).ToArray();
        fills.Should().HaveCount(3);
        borders.Should().HaveCount(3);
        fills.Should().OnlyContain(rect => Math.Abs(rect.Width / rect.Height - 1) < 1e-8);
        foreach (var fillRect in fills)
            borders.Should().Contain(rect => Math.Abs(rect.Width - fillRect.Width) < 1e-8 &&
                Math.Abs(rect.Height - fillRect.Height) < 1e-8);
    }

    [Fact]
    public void BuildWithPageSetup_LineMarkersUseExcelDefaultAndClampPointSizes()
    {
        var workbook = new Workbook { Name = "MarkerSizes.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var fill = new CellColor(40, 120, 210);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Line, DataRange = GridRange.Parse("A1:B4", sheet.Id),
            ShowLegend = false, ShowXAxisLabels = false, ShowYAxisLabels = false,
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: fill, MarkerStyle: ChartMarkerStyle.Circle, NoLine: true)],
            PointMarkerFormats =
            [
                new ChartPointMarkerFormat(0, 0, MarkerSize: 0),
                new ChartPointMarkerFormat(0, 1, MarkerSize: 45),
            ]
        });

        var ops = Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops);
        var widths = ops.OfType<PdfFillEllipse>()
            .Where(ellipse => ellipse.Color == new PdfColor(fill.R, fill.G, fill.B))
            .Select(ellipse => ellipse.Width).OrderBy(width => width).ToArray();
        widths.Should().HaveCount(3);
        widths[1].Should().BeApproximately(widths[0] * 5, 0.001, "the default is five points");
        widths[2].Should().BeApproximately(widths[0] * 30, 0.001, "the maximum is thirty points");
    }

    [Fact]
    public void BuildWithPageSetup_LineChartEmitsPointMarkerOverridesAndIndependentSeriesAlpha()
    {
        var workbook = new Workbook { Name = "LineMarkersAndAlpha.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var seriesFill = new CellColor(40, 120, 210);
        var seriesStroke = new CellColor(25, 55, 95);
        var pointFill = new CellColor(225, 70, 60);
        var pointStroke = new CellColor(120, 25, 20);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Line,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            ShowLegend = false,
            ShowXAxisLabels = false,
            ShowYAxisLabels = false,
            SeriesFormats =
            [
                new ChartSeriesFormat(
                    0,
                    FillColor: seriesFill,
                    StrokeColor: seriesStroke,
                    StrokeThickness: 2,
                    MarkerStyle: ChartMarkerStyle.Circle,
                    MarkerSize: 12,
                    NoLine: true,
                    FillAlpha: 0.4,
                    StrokeAlpha: 0.25),
            ],
            PointMarkerFormats =
            [
                new ChartPointMarkerFormat(
                    0,
                    0,
                    MarkerStyle: ChartMarkerStyle.Square,
                    MarkerSize: 6,
                    FillColor: pointFill,
                    BorderColor: pointStroke),
            ],
        });

        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var page = document.Pages.Should().ContainSingle().Subject;
        var operations = Flatten(page.Ops).ToArray();
        var seriesCircleFills = operations.OfType<PdfOpacityGroup>()
            .Where(group => group.Ops.OfType<PdfFillEllipse>().Any(ellipse =>
                ellipse.Color == new PdfColor(seriesFill.R, seriesFill.G, seriesFill.B)))
            .ToArray();
        seriesCircleFills.Should().HaveCount(2,
            "the two unmodified points keep the series Circle marker while the first point uses its authored Square override");
        seriesCircleFills.Should().OnlyContain(group => Math.Abs(group.Opacity - 0.4) < 0.001,
            "series FillAlpha applies to markers that do not have a point fill override");
        var seriesCircleMarkers = seriesCircleFills
            .SelectMany(group => group.Ops.OfType<PdfFillEllipse>())
            .Select(ellipse => ellipse.Width)
            .ToArray();

        var pointSquare = operations.OfType<PdfFillRect>()
            .Should().ContainSingle(rectangle => rectangle.Color == new PdfColor(pointFill.R, pointFill.G, pointFill.B))
            .Subject;
        var pointSquareStroke = operations.OfType<PdfStrokeRect>()
            .Should().ContainSingle(rectangle => rectangle.Color == new PdfColor(pointStroke.R, pointStroke.G, pointStroke.B))
            .Subject;
        pointSquare.Width.Should().BeApproximately(pointSquareStroke.Width, 0.001);
        pointSquare.Width.Should().BeApproximately(seriesCircleMarkers[0] / 2, 0.01,
            "the point's 6 pt marker is half the series' 12 pt markers");

        operations.OfType<PdfOpacityGroup>()
            .Should().Contain(group => Math.Abs(group.Opacity - 0.25) < 0.001 &&
                group.Ops.OfType<PdfStrokeEllipse>().Any(ellipse =>
                    ellipse.Color == new PdfColor(seriesStroke.R, seriesStroke.G, seriesStroke.B)),
                "series StrokeAlpha applies to unmodified marker outlines");
        operations.OfType<PdfOpacityGroup>()
            .Should().NotContain(group => group.Ops.OfType<PdfStrokeRect>().Any(rectangle =>
                rectangle.Color == new PdfColor(pointStroke.R, pointStroke.G, pointStroke.B)),
                "a point-specific border color remains opaque like the Avalonia renderer");
        operations.OfType<PdfLine>().Should().NotContain(line =>
            line.Color == new PdfColor(seriesStroke.R, seriesStroke.G, seriesStroke.B),
            "NoLine suppresses the series path while leaving its markers visible");

        using var bitmap = SKBitmap.Decode(SkiaPdfWriter.RenderPagesToPng(document, dpi: 72).Should().ContainSingle().Subject);
        bitmap.Should().NotBeNull();
        var marker = seriesCircleFills[0].Ops.OfType<PdfFillEllipse>().Single();
        var pixelX = (int)Math.Floor(marker.X + marker.Width / 2);
        var pixelY = bitmap!.Height - 1 - (int)Math.Floor(marker.Y + marker.Height / 2);
        var centerPixel = bitmap.GetPixel(pixelX, pixelY);
        centerPixel.Red.Should().BeInRange(160, 178);
        centerPixel.Green.Should().BeInRange(192, 210);
        centerPixel.Blue.Should().BeInRange(228, 246,
            "the final PDF raster blends the series marker over the white plot at its authored 40% opacity");
    }

    [Fact]
    public void BuildWithPageSetup_ScatterChartEmitsSmoothedConnectedSeriesWithStrokeAlpha()
    {
        var workbook = new Workbook { Name = "ConnectedScatterAlpha.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var stroke = new CellColor(35, 75, 135);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Scatter,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            FirstColIsCategories = true,
            ShowLegend = false,
            SeriesFormats =
            [
                new ChartSeriesFormat(
                    0,
                    StrokeColor: stroke,
                    StrokeThickness: 2,
                    MarkerStyle: ChartMarkerStyle.None,
                    Smooth: true,
                    StrokeAlpha: 0.35),
            ],
        });

        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Should().ContainSingle().Subject;
        var operations = Flatten(page.Ops).ToArray();
        var connectedPath = operations.OfType<PdfOpacityGroup>()
            .Where(group => Math.Abs(group.Opacity - 0.35) < 0.001)
            .SelectMany(group => group.Ops.OfType<PdfPath>())
            .Single(path => path.StrokeColor == new PdfColor(stroke.R, stroke.G, stroke.B));
        connectedPath.Contours.Single().Segments.Count.Should().BeGreaterThan(2,
            "the smoothed scatter path contains more segments than its two source-point intervals");
        connectedPath.Contours.Single().Closed.Should().BeFalse();
        operations.OfType<PdfFillEllipse>().Should().BeEmpty(
            "the authored markers-only suppression remains in effect for the connected series");
    }

    [Fact]
    public void BuildWithPageSetup_BubbleChartEmitsIndependentSeriesFillAndStrokeAlpha()
    {
        var workbook = new Workbook { Name = "BubbleSeriesAlpha.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("X"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Y"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Size"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(1));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(5));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(8));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 3), new NumberValue(30));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new NumberValue(3));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(6));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 3), new NumberValue(20));
        var fill = new CellColor(50, 140, 205);
        var stroke = new CellColor(20, 50, 90);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Bubble,
            DataRange = GridRange.Parse("A1:C4", sheet.Id),
            FirstRowIsHeader = true,
            ShowLegend = false,
            SeriesFormats =
            [
                new ChartSeriesFormat(0, FillColor: fill, StrokeColor: stroke, FillAlpha: 0.2, StrokeAlpha: 0.65),
            ],
        });

        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Should().ContainSingle().Subject;
        var operations = Flatten(page.Ops).ToArray();
        operations.OfType<PdfOpacityGroup>()
            .Should().Contain(group => Math.Abs(group.Opacity - 0.2) < 0.001 &&
                group.Ops.OfType<PdfFillEllipse>().Any(ellipse => ellipse.Color == new PdfColor(fill.R, fill.G, fill.B)));
        operations.OfType<PdfOpacityGroup>()
            .Should().Contain(group => Math.Abs(group.Opacity - 0.65) < 0.001 &&
                group.Ops.OfType<PdfStrokeEllipse>().Any(ellipse => ellipse.Color == new PdfColor(stroke.R, stroke.G, stroke.B)));
    }

    [Theory]
    [InlineData(ChartType.ThreeDColumn)]
    [InlineData(ChartType.ThreeDBar)]
    public void BuildWithPageSetup_BoxThreeDChartsPaintFacetsAndInvertNegativeValues(ChartType type)
    {
        var workbook = new Workbook { Name = "ThreeDFacets.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        void Set(uint row, uint col, ScalarValue value) => sheet.SetCell(new CellAddress(sheet.Id, row, col), value);
        Set(1, 1, new TextValue("Category"));
        Set(1, 2, new TextValue("Sales"));
        Set(2, 1, new TextValue("A"));
        Set(2, 2, new NumberValue(10));
        Set(3, 1, new TextValue("B"));
        Set(3, 2, new NumberValue(-5));
        sheet.Charts.Add(new ChartModel
        {
            Type = type, DataRange = GridRange.Parse("A1:B3", sheet.Id),
            Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false,
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(100, 150, 200),
                FillAlpha: 0.5, InvertIfNegative: true)]
        });
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops;
        var flat = Flatten(ops).ToArray();
        flat.OfType<PdfOpacityGroup>().Should().Contain(group => Math.Abs(group.Opacity - 0.5) < 0.001 &&
            group.Ops.OfType<PdfPath>().Any(path => path.FillColor == new PdfColor(66, 99, 132)));
        flat.OfType<PdfOpacityGroup>().Should().Contain(group => Math.Abs(group.Opacity - 0.5) < 0.001 &&
            group.Ops.OfType<PdfPath>().Any(path => path.FillColor == new PdfColor(82, 122, 164)));
        flat.OfType<PdfPath>().Should().Contain(path => path.FillColor == new PdfColor(168, 168, 168),
            "the negative bar's inverted white fill has its own shaded side facet");
    }

    [Theory]
    [InlineData(ChartType.StackedColumn)]
    [InlineData(ChartType.PercentStackedColumn)]
    [InlineData(ChartType.StackedBar)]
    [InlineData(ChartType.PercentStackedBar)]
    public void BuildWithPageSetup_StackedSeriesLinesFollowVisibilityAndStyle(ChartType type)
    {
        bool HasConnector(bool show)
        {
            var workbook = new Workbook { Name = "StackedConnectors.xlsx" };
            var sheet = workbook.AddSheet("Sheet1");
            sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
            void Set(uint row, uint col, ScalarValue value) => sheet.SetCell(new CellAddress(sheet.Id, row, col), value);
            Set(1, 1, new TextValue("Category"));
            Set(1, 2, new TextValue("First"));
            Set(1, 3, new TextValue("Second"));
            for (uint row = 2; row <= 4; row++)
            {
                Set(row, 1, new TextValue($"Item {row}"));
                Set(row, 2, new NumberValue(row * 10));
                Set(row, 3, new NumberValue(row * 5 + 2));
            }
            sheet.Charts.Add(new ChartModel
            {
                Type = type, DataRange = GridRange.Parse("A1:C4", sheet.Id),
                Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false,
                ShowSeriesLines = show, SeriesLineColor = new CellColor(12, 34, 56),
                SeriesLineThickness = 2, SeriesLineDashStyle = ChartLineDashStyle.Dash
            });
            var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
                .Pages.Single().Ops;
            return Flatten(ops).OfType<PdfPath>().Any(path => path.StrokeColor == new PdfColor(12, 34, 56) &&
                path.StrokeDash is not null);
        }

        HasConnector(false).Should().BeFalse();
        HasConnector(true).Should().BeTrue();
    }

    [Fact]
    public void BuildWithPageSetup_WaterfallSeriesLinesFollowVisibilityAndStyle()
    {
        bool HasConnector(bool show, double thickness = 2)
        {
            var workbook = new Workbook { Name = "WaterfallConnectors.xlsx" };
            var sheet = workbook.AddSheet("Sheet1");
            sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
            void Set(uint row, uint col, ScalarValue value) => sheet.SetCell(new CellAddress(sheet.Id, row, col), value);
            Set(1, 1, new TextValue("Category"));
            Set(1, 2, new TextValue("Change"));
            Set(2, 1, new TextValue("A"));
            Set(2, 2, new NumberValue(10));
            Set(3, 1, new TextValue("B"));
            Set(3, 2, new NumberValue(-3));
            Set(4, 1, new TextValue("C"));
            Set(4, 2, new NumberValue(5));
            sheet.Charts.Add(new ChartModel
            {
                Type = ChartType.Waterfall, DataRange = GridRange.Parse("A1:B4", sheet.Id),
                Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false,
                ShowSeriesLines = show, SeriesLineColor = new CellColor(12, 34, 56),
                SeriesLineThickness = thickness, SeriesLineDashStyle = ChartLineDashStyle.Dash
            });
            return WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
                .Pages.Single().Ops.OfType<PdfPath>().Any(path => path.StrokeColor == new PdfColor(12, 34, 56) &&
                    path.StrokeDash is not null);
        }

        HasConnector(false).Should().BeFalse();
        HasConnector(true).Should().BeTrue();
        HasConnector(true, 0).Should().BeFalse();
    }

    [Fact]
    public void BuildWithPageSetup_HistogramSeparatesUnoutlinedBinsWithWhiteRules()
    {
        var workbook = new Workbook { Name = "HistogramRules.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Values"));
        for (uint row = 2; row <= 7; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Histogram, DataRange = GridRange.Parse("A1:A7", sheet.Id),
            FirstColIsCategories = false,
            Left = 24, Top = 24, Width = 360, Height = 240, ShowLegend = false,
            SeriesFormats = [new ChartSeriesFormat(0, NoLine: true)]
        });
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Single().Ops;
        Flatten(ops).OfType<PdfStrokeRect>().Should().Contain(rect =>
            rect.Color == new PdfColor(255, 255, 255) && rect.Width > 1 && rect.Height > 1);
    }

    [Fact]
    public void BuildWithPageSetup_BubbleChartHonorsPointMarkerStyleAndColor()
    {
        var workbook = new Workbook { Name = "BubbleMarkers.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        for (uint row = 2; row <= 4; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new NumberValue(row));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 2));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(10));
        }
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Bubble,
            DataRange = GridRange.Parse("A1:C4", sheet.Id),
            FirstRowIsHeader = true,
            ShowLegend = false,
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: new CellColor(30, 90, 180))],
            PointMarkerFormats =
            [
                new ChartPointMarkerFormat(0, 0, MarkerStyle: ChartMarkerStyle.Diamond, FillColor: new CellColor(220, 30, 40)),
                new ChartPointMarkerFormat(0, 1, MarkerStyle: ChartMarkerStyle.None),
            ],
        });
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Should().ContainSingle().Subject;
        var ops = Flatten(page.Ops).ToArray();
        ops.OfType<PdfPath>().Should().ContainSingle(path =>
            path.FillColor == new PdfColor(220, 30, 40) && path.Contours.Single().Segments.Count == 3);
        ops.OfType<PdfFillEllipse>().Should().ContainSingle(ellipse => ellipse.Color == new PdfColor(30, 90, 180));
    }

    [Fact]
    public void BuildWithPageSetup_FilledRadarKeepsFillAndStrokeAlphaWithoutPointMarkers()
    {
        var workbook = new Workbook { Name = "FilledRadarAlpha.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var fill = new CellColor(70, 145, 210);
        var stroke = new CellColor(20, 45, 80);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Radar,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            RadarFilled = true,
            ShowLegend = false,
            SeriesFormats =
            [
                new ChartSeriesFormat(
                    0,
                    FillColor: fill,
                    StrokeColor: stroke,
                    StrokeThickness: 2,
                    MarkerStyle: ChartMarkerStyle.Circle,
                    FillAlpha: 0.3,
                    StrokeAlpha: 0.6),
            ],
        });

        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Should().ContainSingle().Subject;
        var operations = Flatten(page.Ops).ToArray();
        operations.OfType<PdfOpacityGroup>()
            .Should().Contain(group => Math.Abs(group.Opacity - 0.3) < 0.001 &&
                group.Ops.OfType<PdfPath>().Any(path => path.FillColor == new PdfColor(fill.R, fill.G, fill.B)));
        operations.OfType<PdfOpacityGroup>()
            .Should().Contain(group => Math.Abs(group.Opacity - 0.6) < 0.001 &&
                group.Ops.OfType<PdfPath>().Any(path => path.StrokeColor == new PdfColor(stroke.R, stroke.G, stroke.B)));
        operations.OfType<PdfFillEllipse>().Should().BeEmpty(
            "Filled Radar intentionally has no point markers, even when the series marker format requests them");
    }

    [Fact]
    public void BuildWithPageSetup_FilledRadarHonorsNoFillWithStoredColor()
    {
        var workbook = new Workbook { Name = "UnfilledRadar.pdf" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var fill = new CellColor(210, 30, 50);
        var stroke = new CellColor(20, 45, 80);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Radar,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            RadarFilled = true,
            ShowLegend = false,
            SeriesFormats = [new ChartSeriesFormat(0, FillColor: fill, StrokeColor: stroke, NoFill: true)],
        });

        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook))
            .Pages.Should().ContainSingle().Subject;
        var paths = Flatten(page.Ops).OfType<PdfPath>().ToArray();
        paths.Should().NotContain(path => path.FillColor == new PdfColor(fill.R, fill.G, fill.B));
        paths.Should().Contain(path => path.StrokeColor == new PdfColor(stroke.R, stroke.G, stroke.B));
    }

    [Fact]
    public void BuildWithPageSetup_ColumnAndLineChartPlotOpsAreUnaffectedByNewChartKinds()
    {
        // No-regression sibling: the two chart kinds AddChartPlotOps already handled (Columns/Bars via
        // AddChartBarOps, Line via AddChartLineOps) must keep emitting exactly the same ops after the
        // switch grew new cases alongside them.
        var workbook = new Workbook { Name = "ColumnLineRegression.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        PopulateChartSource(sheet);
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:B4", sheet.Id),
            Title = "Column regression chart",
            Left = 24,
            Top = 24,
            Width = 260,
            Height = 180,
            SeriesFormats =
            [
                new ChartSeriesFormat(
                    0,
                    FillColor: new CellColor(91, 155, 213),
                    StrokeColor: new CellColor(47, 84, 150),
                    StrokeThickness: 0.75,
                    FillAlpha: 0.45,
                    StrokeAlpha: 0.25)
            ]
        });
        var exportPlan = CreatePageSetupPdfPlan(workbook);

        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, exportPlan);
        var ops = document.Pages.Should().ContainSingle().Subject.Ops;

        var plottedOps = Flatten(ops).ToArray();
        plottedOps.OfType<PdfOpacityGroup>()
            .Where(group => Math.Abs(group.Opacity - 0.45) < 0.001)
            .SelectMany(group => group.Ops.OfType<PdfFillRect>())
            .Where(rect => rect.Color == new PdfColor(91, 155, 213) && rect.Height > rect.Width)
            .Should()
            .HaveCount(3, "the simple column chart should still emit one tall vector plot rectangle per data point; the square matching legend swatch is not a data bar");
        plottedOps.OfType<PdfOpacityGroup>()
            .Should().Contain(group => Math.Abs(group.Opacity - 0.25) < 0.001 &&
                group.Ops.OfType<PdfStrokeRect>().Any(rectangle => rectangle.Color == new PdfColor(47, 84, 150)),
                "the authored bar-outline alpha is independent of its fill alpha");
    }

    [Fact]
    public void BuildWithPageSetup_SurfaceBandFormattingFlowsIntoPdfPaths()
    {
        var workbook = new Workbook { Name = "SurfaceBandFormatting.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:C3", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("North"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("South"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(5));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 3), new NumberValue(8));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Q2"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(15));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 3), new NumberValue(18));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.ThreeDSurface,
            DataRange = GridRange.Parse("A1:C3", sheet.Id),
            YAxisMinimum = 0,
            YAxisMaximum = 30,
            YAxisMajorUnit = 10,
            SurfaceBandFormats =
            [
                new ChartSurfaceBandFormatModel(0, new ChartSurfaceFormatModel
                {
                    FillColor = new CellColor(240, 20, 180),
                    BorderColor = new CellColor(10, 200, 230),
                    BorderThickness = 2.25
                })
            ]
        });

        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var paths = Flatten(document.Pages.Should().ContainSingle().Subject.Ops).OfType<PdfPath>();

        paths.Should().Contain(path =>
            path.FillColor == new PdfColor(240, 20, 180)
            && path.StrokeColor == new PdfColor(10, 200, 230));
    }

    [Theory]
    [InlineData(ChartType.Funnel)]
    [InlineData(ChartType.Histogram)]
    [InlineData(ChartType.Pareto)]
    [InlineData(ChartType.BoxAndWhisker)]
    [InlineData(ChartType.Treemap)]
    [InlineData(ChartType.Sunburst)]
    [InlineData(ChartType.Surface)]
    [InlineData(ChartType.ThreeDSurface)]
    public void BuildWithPageSetup_AdvancedChartFamilyEmitsVisibleSeriesGeometry(ChartType chartType)
    {
        var workbook = new Workbook { Name = $"{chartType}PdfChart.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        var rows = new (string Category, double FirstSeries, double SecondSeries)[]
        {
            ("North", 8, 4),
            ("South", 24, 12),
            ("East", 15, 9),
            ("West", 31, 18),
        };
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 3), new TextValue("Costs"));
        for (var index = 0; index < rows.Length; index++)
        {
            var row = (uint)index + 2;
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue(rows[index].Category));
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(rows[index].FirstSeries));
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(rows[index].SecondSeries));
        }

        sheet.Charts.Add(new ChartModel
        {
            Type = chartType,
            DataRange = GridRange.Parse("A1:C5", sheet.Id),
            Left = 160,
            Top = 100,
            Width = 360,
            Height = 240,
            ShowLegend = false,
        });

        var document = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, CreatePageSetupPdfPlan(workbook));
        var page = document.Pages.Should().ContainSingle().Subject;
        var plottedOps = Flatten(page.Ops).ToArray();
        var coloredFills = plottedOps.OfType<PdfFillRect>()
            .Count(rect => rect.Color != new PdfColor(255, 255, 255));
        var filledPaths = plottedOps.OfType<PdfPath>()
            .Count(path => path.FillColor is not null);
        (coloredFills + filledPaths).Should().BeGreaterThan(0,
            $"the PDF {chartType} output should contain filled series geometry beyond the white chart background");
        if (chartType == ChartType.ThreeDSurface)
        {
            plottedOps.OfType<PdfText>().Select(text => text.Text)
                .Should().Contain("35",
                    "the surface chart's value axis should retain its automatically calculated maximum label");
        }

        if (Environment.GetEnvironmentVariable("FREEX_PARITY_PDF_CAPTURE_DIR") is { Length: > 0 } captureDirectory)
        {
            Directory.CreateDirectory(captureDirectory);
            File.WriteAllBytes(Path.Combine(captureDirectory, $"{chartType}.pdf"), SkiaPdfWriter.WriteToBytes(document));
        }

        var png = SkiaPdfWriter.RenderPagesToPng(document, dpi: 72).Should().ContainSingle().Subject;
        using var bitmap = SKBitmap.Decode(png);
        bitmap.Should().NotBeNull($"the PDF {chartType} page should rasterize through the Skia PDF renderer");
        var inkPixels = 0;
        for (var y = 0; y < bitmap!.Height; y++)
        for (var x = 0; x < bitmap.Width; x++)
        {
            var pixel = bitmap.GetPixel(x, y);
            if (pixel.Alpha > 0 && (pixel.Red < 235 || pixel.Green < 235 || pixel.Blue < 235))
                inkPixels++;
        }
        inkPixels.Should().BeGreaterThan(500,
            $"the PDF {chartType} page should rasterize visible chart content, not only its print frame");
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

    private static PortablePdfExportPlan CreatePageSetupPdfPlan(Workbook workbook, int activeSheetIndex = 0)
    {
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(
            workbook,
            new WorkbookExportPrintIntent(
                WorkbookExportPrintScope.ActiveSheet,
                WorkbookExportPrintOutputKind.Pdf,
                ActiveSheetIndex: activeSheetIndex));

        printPlan.IsReady.Should().BeTrue(printPlan.StatusText);
        return PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
    }

    private static void PopulateChartSource(Sheet sheet)
    {
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Month"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Jan"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(8));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Feb"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(14));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), new TextValue("Mar"));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(11));
    }

    private static string FindRepositoryFile(string relativePath) =>
        TestWorkspaceFileLocator.FindFromWorkspaceRoot(relativePath.Split('/', StringSplitOptions.RemoveEmptyEntries));
}
