using System.Linq;

using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.App.Services;
using FreeX.App.Presentation.Charts.Selection;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.App.Avalonia.Tests;

public sealed class AvaloniaPdfChartAxisGeometryTests
{
    private static readonly PdfColor XAxisColor = new(220, 20, 60);
    private static readonly PdfColor YAxisColor = new(30, 144, 255);
    private static readonly PdfColor XAxisLabelColor = new(40, 190, 90);

    [Fact]
    public void PdfChart_MultilineCategoryLabelsAlignEachLine()
    {
        var workbook = new Workbook("Multiline category");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Long category\nA"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B2", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, Left = 160, Top = 80, Width = 300, Height = 150,
            XAxisLabelAlignment = ChartAxisLabelAlignment.Left
        };
        sheet.Charts.Add(chart);
        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        PdfText[] Labels() => Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook,
                PortablePdfExportPlanner.CreatePlan(plan, workbook)).Pages.Single().Ops)
            .OfType<PdfText>().Where(text => text.FontFamily is not null &&
                (text.Text == "Long category" || text.Text == "A")).ToArray();

        var labels = Labels();
        var longLine = labels.Single(text => text.Text == "Long category");
        var shortLine = labels.Single(text => text.Text == "A");
        shortLine.X.Should().BeApproximately(longLine.X, 0.01);
        shortLine.Y.Should().BeLessThan(longLine.Y);
        chart.XAxisLabelAlignment = ChartAxisLabelAlignment.Right;
        labels = Labels();
        labels.Single(text => text.Text == "A").X.Should().BeGreaterThan(labels.Single(text => text.Text == "Long category").X);
    }

    [Fact]
    public void PdfChart_CategoryAlignmentMovesLabelsWithinTheirSlots()
    {
        var workbook = new Workbook("Category alignment");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("North"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B2", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, Left = 160, Top = 80, Width = 300, Height = 150,
            XAxisLabelAlignment = ChartAxisLabelAlignment.Left
        };
        sheet.Charts.Add(chart);
        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        double LabelX() => Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook,
                PortablePdfExportPlanner.CreatePlan(plan, workbook)).Pages.Single().Ops)
            .OfType<PdfText>().Where(text => text.Text == "North" && text.FontFamily is not null).Max(text => text.X);
        var left = LabelX();
        chart.XAxisLabelAlignment = ChartAxisLabelAlignment.Right;
        LabelX().Should().BeGreaterThan(left);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PdfChart_ImportedCategoryGroupsArePrinted(bool showDataTable)
    {
        var workbook = new Workbook("Category hierarchy");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Jan"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B2", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, Width = 300, Height = 150,
            DataTable = showDataTable ? new ChartDataTableModel() : null,
            MultiLevelCategoryXml = [new ChartSeriesRawXmlEntry(0, """
                <c:cat xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
                  <c:multiLvlStrRef><c:multiLvlStrCache>
                    <c:lvl><c:pt idx="0"><c:v>Jan</c:v></c:pt></c:lvl>
                    <c:lvl><c:pt idx="0"><c:v>Quarter One</c:v></c:pt></c:lvl>
                  </c:multiLvlStrCache></c:multiLvlStrRef>
                </c:cat>
                """)]
        });
        var plan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook,
            PortablePdfExportPlanner.CreatePlan(plan, workbook)).Pages.Single().Ops)
            .OfType<PdfText>().Select(text => text.Text).Should().Contain("Quarter One");
    }

    [Fact]
    public void PdfChart_HighCategoryLabelsAppearAboveLowLabels()
    {
        var workbook = new Workbook("Axis label positions");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("North"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B2", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, Left = 160, Top = 80, Width = 300, Height = 150,
            XAxisTickLabelPosition = ChartAxisTickLabelPosition.Low
        };
        sheet.Charts.Add(chart);
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        double LabelY() => Flatten(WorkbookPdfContentBuilder.BuildWithPageSetup(workbook,
                PortablePdfExportPlanner.CreatePlan(printPlan, workbook)).Pages.Single().Ops)
            .OfType<PdfText>().Where(text => text.Text == "North" && text.FontFamily is not null).Min(text => text.Y);

        var low = LabelY();
        chart.XAxisTickLabelPosition = ChartAxisTickLabelPosition.High;
        LabelY().Should().BeGreaterThan(low);
    }

    [Fact]
    public void PdfChart_SeriesPaneTransparencyEditsReachIndependentFillAndLinePaint()
    {
        var workbook = new Workbook("Chart transparency");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B2", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, Width = 300, Height = 150
        };
        sheet.Charts.Add(chart);
        var element = ChartElementRef.ForSeries(0);
        chart.SeriesFormats = ChartFormatPanePlanner.Plan(chart, element,
            ChartFormatPanePlanner.RowSeriesFillTransparency, "60")!.SeriesFormats!.ToList();
        chart.SeriesFormats = ChartFormatPanePlanner.Plan(chart, element,
            ChartFormatPanePlanner.RowSeriesLineTransparency, "75")!.SeriesFormats!.ToList();

        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook,
            PortablePdfExportPlanner.CreatePlan(printPlan, workbook)).Pages.Single();
        var groups = Flatten(page.Ops).OfType<PdfOpacityGroup>().ToArray();
        groups.Should().Contain(group => Math.Abs(group.Opacity - 0.4) < 0.00001 &&
            group.Ops.Any(op => op is PdfFillRect));
        groups.Should().Contain(group => Math.Abs(group.Opacity - 0.25) < 0.00001 &&
            group.Ops.Any(op => op is PdfStrokeRect));
    }

    [Fact]
    public void PdfChart_PointMarkerUsesIndependentFillAndBorderOpacity()
    {
        var workbook = new Workbook("Point transparency");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Line, DataRange = GridRange.Parse("A1:B2", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, Width = 300, Height = 150,
            PointMarkerFormats = [new ChartPointMarkerFormat(0, 0,
                MarkerStyle: ChartMarkerStyle.Circle, MarkerSize: 20,
                FillColor: new CellColor(200, 30, 40), BorderColor: new CellColor(20, 40, 200),
                BorderThickness: 3) { FillAlpha = 0.4, BorderAlpha = 0.25 }]
        });
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook,
            PortablePdfExportPlanner.CreatePlan(printPlan, workbook)).Pages.Single();
        var groups = Flatten(page.Ops).OfType<PdfOpacityGroup>().ToArray();
        groups.Should().Contain(group => Math.Abs(group.Opacity - 0.4) < 0.00001 &&
            group.Ops.Any(op => op is PdfFillEllipse));
        groups.Should().Contain(group => Math.Abs(group.Opacity - 0.25) < 0.00001 &&
            group.Ops.Any(op => op is PdfStrokeEllipse));
    }

    private static System.Collections.Generic.IEnumerable<PdfDrawOp> Flatten(
        System.Collections.Generic.IEnumerable<PdfDrawOp> operations)
    {
        foreach (var operation in operations)
        {
            yield return operation;
            var children = operation switch
            {
                PdfClipGroup clip => clip.Ops,
                PdfOpacityGroup opacity => opacity.Ops,
                PdfRotationGroup rotation => rotation.Ops,
                _ => null
            };
            if (children is not null)
                foreach (var child in Flatten(children)) yield return child;
        }
    }

    [Fact]
    public void PdfChart_CrossingColumnBreakIsClippedOnBothPages()
    {
        var workbook = new Workbook("Chart clipping");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:F20", sheet.Id);
        sheet.ColumnPageBreaks.Add(3);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, Title = "Across pages",
            DataRange = GridRange.Parse("A1:B2", sheet.Id), FirstRowIsHeader = true,
            FirstColIsCategories = true, Left = 0, Top = 0, Width = 300, Height = 100
        });
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        var pages = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan).Pages;
        pages.Should().HaveCount(2);
        foreach (var page in pages)
        {
            var clip = page.Ops.OfType<PdfClipGroup>().Single(group =>
                group.Ops.OfType<PdfText>().Any(text => text.Text == "Across pages"));
            clip.Width.Should().BeGreaterThan(0);
            clip.Height.Should().BeGreaterThan(0);
        }
    }

    [Fact]
    public void PdfTextBox_CrossingColumnBreakIsClippedOnBothPages()
    {
        var workbook = new Workbook("Text box clipping");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:F20", sheet.Id);
        sheet.ColumnPageBreaks.Add(3);
        sheet.TextBoxes.Add(new TextBoxModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1), Text = "Across pages",
            Width = 300, Height = 100, RotationDegrees = 10
        });
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        var pages = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook,
            PortablePdfExportPlanner.CreatePlan(printPlan, workbook)).Pages;
        pages.Should().HaveCount(2);
        foreach (var page in pages)
        {
            var clip = page.Ops.OfType<PdfClipGroup>().Single(group =>
                group.Ops.OfType<PdfRotationGroup>().Any());
            clip.Width.Should().BeGreaterThan(0);
            clip.Height.Should().BeGreaterThan(0);
        }
    }

    [Fact]
    public void PdfChart_AxisTitlesUseTheirIndividualSizesAndColors()
    {
        var workbook = new Workbook("Axis title formatting");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("B"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(5));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:B3", sheet.Id),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            XAxisTitle = "Period",
            YAxisTitle = "Revenue",
            XAxisTitleFontSize = 18,
            YAxisTitleFontSize = 9,
            XAxisTitleTextColor = new CellColor(210, 20, 40),
            YAxisTitleTextColor = new CellColor(20, 80, 210),
            XAxisTitleRotation = 2700000,
            YAxisTitleRotation = 0,
            ShowLegend = true,
            LegendEntries = [new ChartLegendEntryModel(0, null, true, true, 17, new CellColor(210, 20, 40))],
            Left = 24, Top = 24, Width = 260, Height = 180,
        });
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan).Pages.Single().Ops;
        var groups = ops.OfType<PdfRotationGroup>().ToArray();
        var xGroup = groups.Single(group => group.Ops.OfType<PdfText>().Any(text => text.Text == "Period"));
        var yGroup = groups.Single(group => group.Ops.OfType<PdfText>().Any(text => text.Text == "Revenue"));
        xGroup.RotationDegrees.Should().Be(45);
        yGroup.RotationDegrees.Should().Be(0);
        var x = xGroup.Ops.OfType<PdfText>().Single();
        var y = yGroup.Ops.OfType<PdfText>().Single();
        x.Color.Should().Be(new PdfColor(210, 20, 40));
        y.Color.Should().Be(new PdfColor(20, 80, 210));
        (x.FontSize / y.FontSize).Should().BeApproximately(2, 1e-8);
        var legend = ops.OfType<PdfText>().Single(text =>
            text.Text == "Value" && text.Color == new PdfColor(210, 20, 40));
        legend.Face.Should().Be(PdfFontFace.BoldItalic);
    }

    [Theory]
    [InlineData(false, -1, -1)]
    [InlineData(true, 1, 1)]
    public void PdfChart_OutsideTickMarksExtendAwayFromPlot(
        bool axesCrossAtMaximum,
        int expectedPdfYDirection,
        int expectedPdfXDirection)
    {
        var workbook = new Workbook("Axis tick direction");
        var sheet = workbook.AddSheet("Data");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("A"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("B"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(5));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            XAxisTitle = "Period",
            YAxisTitle = "Magnitude",
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 2)),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            ShowLegend = true,
            ShowYAxisLabels = false,
            ShowDataLabels = true,
            ShowLinearTrendline = true,
            ShowTrendlineEquation = true,
            ShowErrorBars = true,
            ErrorBarColor = new CellColor(240, 10, 140),
            Left = 40,
            Top = 40,
            Width = 360,
            Height = 240,
            XAxisCrosses = axesCrossAtMaximum ? ChartAxisCrosses.Maximum : ChartAxisCrosses.AutoZero,
            YAxisCrosses = axesCrossAtMaximum ? ChartAxisCrosses.Maximum : ChartAxisCrosses.AutoZero,
            XAxisLineColor = new CellColor(XAxisColor.R, XAxisColor.G, XAxisColor.B),
            YAxisLineColor = new CellColor(YAxisColor.R, YAxisColor.G, YAxisColor.B),
            XAxisLabelTextColor = new CellColor(XAxisLabelColor.R, XAxisLabelColor.G, XAxisLabelColor.B),
            XAxisMajorTickStyle = ChartAxisTickStyle.Outside,
            YAxisMajorTickStyle = ChartAxisTickStyle.Outside,
            ShowYAxisMinorGridlines = true,
            YAxisMinorUnit = 1,
            YAxisGridlineThickness = 1,
            YAxisMinorGridlineThickness = 4,
        });

        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(
            workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        printPlan.IsReady.Should().BeTrue(printPlan.StatusText);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        pdfPlan.IsReady.Should().BeTrue(pdfPlan.StatusText);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan).Pages.Should().ContainSingle().Subject;
        var chartFontFamily = OperatingSystem.IsMacOS() ? "Arial" : "Segoe UI";

        var xAxisLines = page.Ops.OfType<PdfLine>().Where(line => line.Color == XAxisColor).ToArray();
        var yAxisLines = page.Ops.OfType<PdfLine>().Where(line => line.Color == YAxisColor).ToArray();
        var xAxisRule = xAxisLines.Single(line => line.Y1 == line.Y2);
        var yAxisRule = yAxisLines.Single(line => line.X1 == line.X2);
        var xAxisTickDirection = expectedPdfYDirection > 0
            ? xAxisLines.Where(line => line.X1 == line.X2 && line.Y1 != line.Y2)
                .Any(line => line.Y1 == xAxisRule.Y1 && line.Y2 > line.Y1 || line.Y2 == xAxisRule.Y1 && line.Y1 > line.Y2)
            : xAxisLines.Where(line => line.X1 == line.X2 && line.Y1 != line.Y2)
                .Any(line => line.Y1 == xAxisRule.Y1 && line.Y2 < line.Y1 || line.Y2 == xAxisRule.Y1 && line.Y1 < line.Y2);
        var yAxisTickDirection = expectedPdfXDirection > 0
            ? yAxisLines.Where(line => line.Y1 == line.Y2 && line.X1 != line.X2)
                .Any(line => line.X1 == yAxisRule.X1 && line.X2 > line.X1 || line.X2 == yAxisRule.X1 && line.X1 > line.X2)
            : yAxisLines.Where(line => line.Y1 == line.Y2 && line.X1 != line.X2)
                .Any(line => line.X1 == yAxisRule.X1 && line.X2 < line.X1 || line.X2 == yAxisRule.X1 && line.X1 < line.X2);

        xAxisTickDirection.Should().BeTrue("the outside category-axis ticks must point away from the plot");
        yAxisTickDirection.Should().BeTrue("the outside value-axis ticks must point away from the plot");

        var categoryLabels = page.Ops.OfType<PdfText>()
            .Where(text => text.Color == XAxisLabelColor && text.Text is "A" or "B")
            .ToArray();
        categoryLabels.Should().HaveCount(2);
        if (axesCrossAtMaximum)
            categoryLabels.Should().OnlyContain(text => text.Y > xAxisRule.Y1,
                "top-axis labels should sit above the axis rule in PDF coordinates");
        else
            categoryLabels.Should().OnlyContain(text => text.Y < xAxisRule.Y1,
                "bottom-axis labels should sit below the axis rule in PDF coordinates");

        var minorGridlineColor = new PdfColor(0xEB, 0xEB, 0xEB);
        var minorGridlineSegments = page.Ops.OfType<PdfLine>()
            .Where(line => line.Color == minorGridlineColor)
            .ToArray();
        minorGridlineSegments.Should().NotBeEmpty("minor gridlines should be present when enabled");
        minorGridlineSegments.Should().OnlyContain(line => line.LineWidth > 1.5,
            "the authored minor gridline width is independent of the major width");
        minorGridlineSegments.Should().OnlyContain(line =>
            Math.Sqrt(Math.Pow(line.X2 - line.X1, 2) + Math.Pow(line.Y2 - line.Y1, 2)) < 5,
            "minor gridlines should be emitted as dots instead of a single solid line");
        var valueTexts = page.Ops.OfType<PdfText>().Where(text => text.Text == "Value").ToArray();
        valueTexts.Should().HaveCount(2, "one occurrence is the printed cell header and one is the chart legend");
        valueTexts.Where(text => text.FontFamily == chartFontFamily)
            .Should().ContainSingle("the chart-layout legend label should be emitted once");
        page.Ops.OfType<PdfText>()
            .Where(text => text.FontFamily == chartFontFamily)
            .Select(text => text.Text)
            .Should().Contain("A", "category labels should come from shared chart-layout ticks")
            .And.Contain("B");
        page.Ops.OfType<PdfText>()
            .Where(text => text.FontFamily == chartFontFamily)
            .Select(text => text.Text)
            .Should().Contain("2", "chart data labels should come from shared chart-layout boxes")
            .And.Contain("5");
        page.Ops.OfType<PdfText>()
            .Where(text => text.FontFamily == chartFontFamily)
            .Should().Contain(text => text.Text.StartsWith("y =", StringComparison.Ordinal),
                "trendline equation annotations should be exported from shared layout");
        var categoryTitle = page.Ops.OfType<PdfText>().Single(text =>
            text.Text == "Period" && text.FontFamily == chartFontFamily && text.Face == PdfFontFace.Regular);
        if (axesCrossAtMaximum)
            categoryTitle.Y.Should().BeGreaterThan(xAxisRule.Y1,
                "a top category-axis title should remain outside the plot, above its axis");
        else
            categoryTitle.Y.Should().BeLessThan(xAxisRule.Y1,
                "a bottom category-axis title should remain outside the plot, below its axis");
        page.Ops.OfType<PdfRotationGroup>()
            .Where(group => Math.Abs(group.RotationDegrees) == 90)
            .SelectMany(group => group.Ops.OfType<PdfText>())
            .Should().Contain(text => text.Text == "Magnitude",
                "the value-axis title should keep the vertical axis rotation");
        page.Ops.OfType<PdfLine>()
            .Should().Contain(line => line.Color == new PdfColor(240, 10, 140),
                "configured error-bar whiskers and caps should be exported");
    }

    [Fact]
    public void PdfChartDataTable_FollowsFinalPlotAfterValueAxisTitleGutter()
    {
        var withoutTitleX = BuildPdfDataTableHeaderX(includeValueAxisTitle: false);
        var withTitleX = BuildPdfDataTableHeaderX(includeValueAxisTitle: true);

        withTitleX.Should().BeGreaterThan(withoutTitleX + 1,
            "the data-table columns should move with the final plot when a value-axis title reserves a left gutter");
    }

    private static double BuildPdfDataTableHeaderX(bool includeValueAxisTitle)
    {
        var workbook = new Workbook("Chart data table geometry");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Quarter"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Sales"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("Q1"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Q2"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:B3", sheet.Id),
            YAxisTitle = includeValueAxisTitle ? "Revenue" : null,
            DataTable = new ChartDataTableModel { ShowLegendKeys = true },
            ShowLegend = false,
            Left = 24,
            Top = 24,
            Width = 260,
            Height = 180,
        });

        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(
            workbook,
            new WorkbookExportPrintIntent(
                WorkbookExportPrintScope.ActiveSheet,
                WorkbookExportPrintOutputKind.Pdf,
                ActiveSheetIndex: 0),
            WorkbookExportPrintSurface.MacOs);
        printPlan.IsReady.Should().BeTrue(printPlan.StatusText);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        pdfPlan.IsReady.Should().BeTrue(pdfPlan.StatusText);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan)
            .Pages.Should().ContainSingle().Subject;
        // The worksheet header also contains Sales. Chart operations follow worksheet cells.
        return page.Ops.OfType<PdfText>().Last(text => text.Text == "Sales").X;
    }
}
