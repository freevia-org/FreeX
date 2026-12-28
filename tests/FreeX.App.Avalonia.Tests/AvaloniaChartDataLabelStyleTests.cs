using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;

using Free.Shared.Pdf;
using FreeX.App.Avalonia.Charts;
using FreeX.App.Services;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

[Collection("AvaloniaHeadless")]
public sealed class AvaloniaChartDataLabelStyleTests
{
    [Fact]
    public async Task CustomLabelPreservesRichRunFormatting()
    {
        await Session.Dispatch(() =>
        {
            const string xml = """
                <c:tx xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                      xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                  <c:rich><a:p><a:r><a:rPr b="1"><a:solidFill><a:srgbClr val="D21428"/></a:solidFill></a:rPr><a:t>First</a:t></a:r>
                    <a:br/><a:r><a:rPr i="1" u="sng"/><a:t>Last</a:t></a:r></a:p></c:rich>
                </c:tx>
                """;
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false,
                PointDataLabelFormats = [new(0, 0, CustomTextXml: xml)]
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10] }],
                PlotArea = new PlotRect(40, 35, 240, 150), TextMeasurer = new AvaloniaTextMeasurer()
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 340, 250);
            var label = canvas.Children.OfType<Canvas>().SelectMany(c => c.Children.OfType<TextBlock>())
                .Single(text => text.Inlines?.OfType<Run>().Any(run => run.Text == "First") == true);
            var runs = label.Inlines!.OfType<Run>().ToArray();
            runs.Single(run => run.Text == "First").FontWeight.Should().Be(FontWeight.Bold);
            ((ISolidColorBrush)runs.Single(run => run.Text == "First").Foreground!).Color.Should().Be(Color.FromRgb(210, 20, 40));
            runs.Single(run => run.Text == "Last").FontStyle.Should().Be(FontStyle.Italic);
            runs.Single(run => run.Text == "Last").TextDecorations.Should().BeSameAs(TextDecorations.Underline);
        }, CancellationToken.None);
    }

    [Fact]
    public async Task CustomLabelRendersDrawingMlLineBreaks()
    {
        await Session.Dispatch(() =>
        {
            var chart = new ChartModel
            {
                Type = ChartType.Column, ShowLegend = false,
                PointDataLabelFormats = [new(0, 0, CustomTextXml: """
                    <c:tx xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                          xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                      <c:rich><a:bodyPr/><a:p><a:r><a:t>First</a:t></a:r><a:br/>
                        <a:r><a:t>Last</a:t></a:r></a:p></c:rich>
                    </c:tx>
                    """)]
            };
            var layout = ChartLayoutEngine.Layout(new ChartLayoutRequest
            {
                Chart = chart, Categories = ["A"],
                Series = [new ChartSeriesData { SeriesIndex = 0, Values = [10] }],
                PlotArea = new PlotRect(40, 35, 240, 150), TextMeasurer = new AvaloniaTextMeasurer()
            });
            var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 340, 250);
            var label = canvas.Children.OfType<Canvas>().SelectMany(c => c.Children.OfType<TextBlock>())
                .Single(text => text.Text == "First\nLast");
            Assert.True(label.Height > label.FontSize);
        }, CancellationToken.None);
    }

    private static readonly HeadlessUnitTestSession Session =
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(RibbonHeadlessApp).Assembly);

    [Fact]
    public void PdfExport_PreservesRichCustomLabelRuns()
    {
        var workbook = new Workbook("Rich label");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("First"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(2));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:B2", sheet.Id),
            FirstRowIsHeader = true, FirstColIsCategories = true, ShowLegend = false,
            PointDataLabelFormats = [new(0, 0, CustomTextXml: """
                <c:tx xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                      xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                  <c:rich><a:p><a:r><a:rPr b="1"/><a:t>BoldPart</a:t></a:r>
                    <a:r><a:rPr i="1"/><a:t>ItalicPart</a:t></a:r></a:p></c:rich>
                </c:tx>
                """)],
            Left = 150, Top = 60, Width = 360, Height = 240,
        });
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan).Pages.Should().ContainSingle().Subject;
        var texts = Flatten(page.Ops).OfType<PdfText>().ToArray();
        texts.Should().ContainSingle(text => text.Text == "BoldPart" && text.Face == PdfFontFace.Bold);
        texts.Should().ContainSingle(text => text.Text == "ItalicPart" && text.Face == PdfFontFace.Italic);
    }

    [Fact]
    public void Render_UsesPointLabelStyleAndOmitsDeletedLabels()
    {
        _ = Session;
        var fill = new CellColor(210, 230, 250);
        var border = new CellColor(30, 70, 110);
        var text = new CellColor(90, 20, 40);
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            PointDataLabelFormats =
            [
                new ChartPointDataLabelFormat(
                    SeriesIndex: 0,
                    PointIndex: 0,
                    FillColor: fill,
                    BorderColor: border,
                    BorderThickness: 2.5,
                    TextColor: text,
                    FontSize: 18),
                new ChartPointDataLabelFormat(SeriesIndex: 0, PointIndex: 1, IsDeleted: true),
            ],
        };
        var layout = new ChartLayout
        {
            Type = ChartType.Column,
            PlotArea = new LayoutRect(0, 0, 100, 100),
            Series = [],
            DataLabels =
            [
                new DataLabelBox(0, 0, "authored", new LayoutPoint(30, 30), new LayoutRect(25, 25, 10, 10)),
                new DataLabelBox(0, 1, "deleted", new LayoutPoint(70, 70), new LayoutRect(65, 65, 10, 10)),
            ],
        };

        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 100, 100);

        var label = canvas.GetVisualDescendants().OfType<TextBlock>().Should().ContainSingle().Subject;
        label.Text.Should().Be("authored");
        label.FontSize.Should().Be(18);
        ((ISolidColorBrush)label.Foreground!).Color.Should().Be(Color.FromRgb(text.R, text.G, text.B));
        var labelBox = canvas.GetVisualDescendants().OfType<Rectangle>().Single(rectangle => rectangle.StrokeThickness == 2.5);
        labelBox.StrokeThickness.Should().Be(2.5);
        ((ISolidColorBrush)labelBox.Stroke!).Color.Should().Be(Color.FromRgb(border.R, border.G, border.B));
        ((ISolidColorBrush)labelBox.Fill!).Color.Should().Be(Color.FromRgb(fill.R, fill.G, fill.B));
        var labelHost = canvas.Children.OfType<Canvas>()
            .Single(child => child.Children.OfType<TextBlock>().Contains(label));
        Canvas.GetLeft(labelHost).Should().BeLessThan(30, "the larger authored font remains centered on the layout anchor");
    }

    [Fact]
    public void PdfExport_UsesPointLabelStyleAndOmitsDeletedLabels()
    {
        var fill = new CellColor(210, 230, 250);
        var border = new CellColor(30, 70, 110);
        var textColor = new CellColor(90, 20, 40);
        var workbook = new Workbook("Point data labels");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("First"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Second"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(5));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:B3", sheet.Id),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            ShowLegend = false,
            ShowDataLabels = true,
            DataLabelFontSize = 8,
            PointDataLabelFormats =
            [
                new ChartPointDataLabelFormat(0, 0, FillColor: fill, BorderColor: border, BorderThickness: 2, TextColor: textColor, FontSize: 18),
                new ChartPointDataLabelFormat(0, 1, IsDeleted: true),
            ],
            Left = 150,
            Top = 60,
            Width = 360,
            Height = 240,
        });

        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(
            workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        printPlan.IsReady.Should().BeTrue(printPlan.StatusText);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        pdfPlan.IsReady.Should().BeTrue(pdfPlan.StatusText);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan).Pages.Should().ContainSingle().Subject;
        var operations = Flatten(page.Ops).ToArray();
        var pdfFill = new PdfColor(fill.R, fill.G, fill.B);
        var pdfBorder = new PdfColor(border.R, border.G, border.B);
        var pdfTextColor = new PdfColor(textColor.R, textColor.G, textColor.B);

        operations.OfType<PdfFillRect>().Should().ContainSingle(rectangle => rectangle.Color == pdfFill);
        operations.OfType<PdfStrokeRect>().Should().ContainSingle(rectangle => rectangle.Color == pdfBorder);
        var authoredLabel = operations.OfType<PdfText>().Should().ContainSingle(text =>
            text.Color == pdfTextColor && text.Text == "2").Subject;
        authoredLabel.FontSize.Should().BeGreaterThan(8,
            "the point-specific font size should override the smaller chart-wide setting");
        operations.OfType<PdfText>().Should().NotContain(text =>
            text.Color == pdfTextColor && text.Text == "5",
            "a point label marked deleted should not be exported");
    }

    [Fact]
    public void PdfExport_RotatesDataLabelTextAndCalloutAsOneGroup()
    {
        var fill = new CellColor(210, 230, 250);
        var border = new CellColor(30, 70, 110);
        var workbook = new Workbook("Rotated data label");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("First"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Second"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(5));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column,
            DataRange = GridRange.Parse("A1:B3", sheet.Id),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            ShowLegend = false,
            ShowDataLabels = true,
            ShowDataLabelValue = true,
            DataLabelAngle = 45,
            DataLabelFillColor = fill,
            DataLabelBorderColor = border,
            DataLabelBorderThickness = 2,
            Left = 150,
            Top = 60,
            Width = 360,
            Height = 240,
        });

        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(
            workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        printPlan.IsReady.Should().BeTrue(printPlan.StatusText);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        pdfPlan.IsReady.Should().BeTrue(pdfPlan.StatusText);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan).Pages.Should().ContainSingle().Subject;
        var operations = Flatten(page.Ops).ToArray();
        var rotated = operations.OfType<PdfRotationGroup>()
            .Where(group => group.RotationDegrees == 45)
            .ToArray();
        rotated.Should().HaveCount(2, "each value label receives the chart-wide rotation");
        foreach (var group in rotated)
        {
            group.Ops.OfType<PdfText>().Should().ContainSingle();
            group.Ops.OfType<PdfFillRect>().Should().ContainSingle(rectangle =>
                rectangle.Color == new PdfColor(fill.R, fill.G, fill.B));
            group.Ops.OfType<PdfStrokeRect>().Should().ContainSingle(rectangle =>
                rectangle.Color == new PdfColor(border.R, border.G, border.B));
        }
    }

    [Fact]
    public void Render_AndPdfPaintDashedLineLegendKeys()
    {
        _ = Session;
        var color = new CellColor(12, 34, 56);
        var chart = new ChartModel
        {
            Type = ChartType.Line, ShowDataLabels = true, ShowDataLabelValue = false,
            ShowDataLabelLegendKey = true
        };
        chart.SeriesFormats.Add(new ChartSeriesFormat(0, StrokeColor: color,
            DashStyle: ChartLineDashStyle.Dash, MarkerStyle: ChartMarkerStyle.Square));
        var layout = new ChartLayout
        {
            Type = ChartType.Line, PlotArea = new LayoutRect(0, 0, 100, 100),
            Series = [new SeriesLayout { SeriesIndex = 0, Kind = SeriesGeometryKind.Line }],
            DataLabels = [new DataLabelBox(0, 0, "", new LayoutPoint(50, 50),
                new LayoutRect(45, 45, 10, 10), 11, LegendKeyWidth: 10)]
        };
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 100, 100);
        canvas.GetVisualDescendants().OfType<Line>().Should().Contain(line =>
            line.StrokeDashArray != null && ((ISolidColorBrush)line.Stroke!).Color == Color.FromRgb(12, 34, 56));

        var workbook = new Workbook("Line keys");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("First"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(2));
        chart.DataRange = GridRange.Parse("A1:B2", sheet.Id);
        chart.FirstRowIsHeader = true;
        chart.FirstColIsCategories = true;
        chart.Left = 24;
        chart.Top = 24;
        chart.Width = 300;
        chart.Height = 200;
        sheet.Charts.Add(chart);
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan).Pages.Should().ContainSingle().Subject;
        Flatten(page.Ops).OfType<PdfPath>().Should().Contain(path =>
            path.StrokeColor == new PdfColor(12, 34, 56) && path.StrokeDash != null);
    }

    [Fact]
    public void Render_AndPdfPaintKeyOnlyDataLabels()
    {
        _ = Session;
        var color = new CellColor(12, 34, 56);
        var chart = new ChartModel
        {
            Type = ChartType.Column, ShowDataLabels = true, ShowDataLabelValue = false,
            ShowDataLabelLegendKey = true
        };
        chart.PointFillColors.Add(new ChartPointFillFormat(0, 0, FillColor: color));
        var layout = new ChartLayout
        {
            Type = ChartType.Column, PlotArea = new LayoutRect(0, 0, 100, 100), Series = [],
            DataLabels = [new DataLabelBox(0, 0, "", new LayoutPoint(50, 50),
                new LayoutRect(45, 45, 10, 10), 11, LegendKeyWidth: 10)]
        };
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 100, 100);
        canvas.GetVisualDescendants().OfType<Rectangle>()
            .Should().ContainSingle(r => r.Fill != null && ((ISolidColorBrush)r.Fill).Color == Color.FromRgb(12, 34, 56));

        var workbook = new Workbook("Keys");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("First"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(2));
        chart.DataRange = GridRange.Parse("A1:B2", sheet.Id);
        chart.FirstRowIsHeader = true;
        chart.FirstColIsCategories = true;
        chart.Left = 24;
        chart.Top = 24;
        chart.Width = 300;
        chart.Height = 200;
        sheet.Charts.Add(chart);
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan).Pages.Should().ContainSingle().Subject;
        Flatten(page.Ops).OfType<PdfFillRect>().Should().Contain(r =>
            r.Color == new PdfColor(12, 34, 56) && r.Width < 20 && r.Height < 20);
    }

    [Theory]
    [InlineData(ChartLineDashStyle.Solid)]
    [InlineData(ChartLineDashStyle.Dash)]
    [InlineData(ChartLineDashStyle.Dot)]
    public void PdfExport_LeaderLinesUseTheirOwnColorAndThickness(ChartLineDashStyle dashStyle)
    {
        var workbook = new Workbook("Leader line style");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("Category"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Value"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new TextValue("First"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new TextValue("Second"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(5));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Pie,
            DataRange = GridRange.Parse("A1:B3", sheet.Id),
            FirstRowIsHeader = true,
            FirstColIsCategories = true,
            ShowLegend = false,
            ShowDataLabels = true,
            DataLabelPosition = ChartDataLabelPosition.OutsideEnd,
            ShowDataLabelCallouts = true,
            DataLabelTextColor = new CellColor(210, 20, 40),
            DataLabelLeaderLineColor = new CellColor(40, 100, 160),
            DataLabelLeaderLineThickness = 2,
            DataLabelLeaderLineDashStyle = dashStyle,
            Left = 24, Top = 24, Width = 300, Height = 200,
        });
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0),
            WorkbookExportPrintSurface.MacOs);
        var pdfPlan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        var page = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, pdfPlan).Pages.Should().ContainSingle().Subject;
        if (dashStyle == ChartLineDashStyle.Solid)
        {
            var lines = Flatten(page.Ops).OfType<PdfLine>().Where(line => line.Color == new PdfColor(40, 100, 160)).ToArray();
            lines.Should().NotBeEmpty();
            lines.Should().OnlyContain(line => line.LineWidth > 1);
        }
        else
        {
            var paths = Flatten(page.Ops).OfType<PdfPath>()
                .Where(path => path.StrokeColor == new PdfColor(40, 100, 160)).ToArray();
            paths.Should().NotBeEmpty();
            paths.Should().OnlyContain(path => path.StrokeWidth > 1 && path.StrokeDash != null);
            paths[0].StrokeDash!.Segments[0].Should().BeApproximately(
                paths[0].StrokeWidth * (dashStyle == ChartLineDashStyle.Dash ? 4 : 1.5), 0.001);
        }
    }

    [Theory]
    [InlineData(ChartLineDashStyle.Solid)]
    [InlineData(ChartLineDashStyle.Dash)]
    [InlineData(ChartLineDashStyle.Dot)]
    public void Render_LeaderLinesUseTheirOwnColorAndThickness(ChartLineDashStyle dashStyle)
    {
        _ = Session;
        var chart = new ChartModel
        {
            Type = ChartType.Pie,
            DataLabelTextColor = new CellColor(210, 20, 40),
            DataLabelLeaderLineColor = new CellColor(40, 100, 160),
            DataLabelLeaderLineThickness = 2,
            DataLabelLeaderLineDashStyle = dashStyle,
        };
        var layout = new ChartLayout
        {
            Type = ChartType.Pie,
            PlotArea = new LayoutRect(0, 0, 100, 100),
            Series = [],
            DataLabels = [new DataLabelBox(0, 0, "label", new LayoutPoint(50, 50),
                new LayoutRect(40, 40, 20, 20), LeaderLinePoints: [new LayoutPoint(10, 10), new LayoutPoint(30, 30)])],
        };
        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 100, 100);
        var line = canvas.GetVisualDescendants().OfType<Polyline>().Single();
        ((ISolidColorBrush)line.Stroke!).Color.Should().Be(Color.FromRgb(40, 100, 160));
        line.StrokeThickness.Should().Be(2);
        if (dashStyle == ChartLineDashStyle.Solid)
            line.StrokeDashArray.Should().BeNull();
        else
            line.StrokeDashArray![0].Should().Be(dashStyle == ChartLineDashStyle.Dash ? 4 : 1.5);
    }

    [Fact]
    public void Render_CalloutUsesLeaderColorAndTranslucentWhiteFill()
    {
        _ = Session;
        var leader = new CellColor(40, 100, 160);
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            ShowDataLabelCallouts = true,
            DataLabelLeaderLineColor = leader,
            DataLabelLeaderLineThickness = 2,
        };
        var layout = new ChartLayout
        {
            Type = ChartType.Column,
            PlotArea = new LayoutRect(0, 0, 100, 100),
            Series = [],
            DataLabels = [new DataLabelBox(0, 0, "callout", new LayoutPoint(50, 50), new LayoutRect(40, 40, 20, 20))],
        };

        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 100, 100);
        var box = canvas.GetVisualDescendants().OfType<Rectangle>().Single(rectangle => rectangle.StrokeThickness == 2);

        ((ISolidColorBrush)box.Stroke!).Color.Should().Be(Color.FromRgb(leader.R, leader.G, leader.B));
        ((ISolidColorBrush)box.Fill!).Color.A.Should().Be(235);
    }

    [Fact]
    public void Render_RotatesDataLabelTextAndCalloutTogetherAroundItsAnchor()
    {
        _ = Session;
        var fill = new CellColor(210, 230, 250);
        var border = new CellColor(30, 70, 110);
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            DataLabelAngle = 45,
            DataLabelFillColor = fill,
            DataLabelBorderColor = border,
            DataLabelBorderThickness = 2,
        };
        var anchor = new LayoutPoint(50, 50);
        var bounds = new LayoutRect(40, 45, 20, 10);
        var layout = new ChartLayout
        {
            Type = ChartType.Column,
            PlotArea = new LayoutRect(0, 0, 100, 100),
            Series = [],
            DataLabels = [new DataLabelBox(0, 0, "rotated", anchor, bounds)],
        };

        var canvas = new AvaloniaChartRenderer(chart, WorkbookTheme.Office).Render(layout, 100, 100);

        var labelVisual = canvas.Children.OfType<Canvas>()
            .Single(child => child.RenderTransform is RotateTransform);
        var rotation = (RotateTransform)labelVisual.RenderTransform!;
        rotation.Angle.Should().Be(45);
        labelVisual.RenderTransformOrigin.Should().Be(new RelativePoint(0.5, 0.5, RelativeUnit.Relative));
        (Canvas.GetLeft(labelVisual) + labelVisual.Width / 2).Should().Be(anchor.X);
        (Canvas.GetTop(labelVisual) + labelVisual.Height / 2).Should().Be(anchor.Y);
        labelVisual.Children.OfType<TextBlock>().Should().ContainSingle(text => text.Text == "rotated");
        var callout = labelVisual.Children.OfType<Rectangle>().Should().ContainSingle().Subject;
        ((ISolidColorBrush)callout.Fill!).Color.Should().Be(Color.FromRgb(fill.R, fill.G, fill.B));
        ((ISolidColorBrush)callout.Stroke!).Color.Should().Be(Color.FromRgb(border.R, border.G, border.B));
    }

    [Fact]
    public async Task Layout_UsesPerPointTextAndVisibilityOverrides()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            ShowDataLabels = false,
            SeriesDataLabelFormats =
            [new ChartSeriesDataLabelFormat(SeriesIndex: 0, ShowValue: true)],
            PointDataLabelFormats =
            [
                new ChartPointDataLabelFormat(
                    SeriesIndex: 0,
                    PointIndex: 0,
                    CustomTextXml: "<c:tx xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><c:rich><a:p><a:r><a:t>Manual </a:t></a:r><a:r><a:t>label</a:t></a:r></a:p></c:rich></c:tx>"),
                new ChartPointDataLabelFormat(SeriesIndex: 0, PointIndex: 1, IsDeleted: true),
            ],
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart,
            Categories = ["Q1", "Q2"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Revenue", Values = [10, 20] }],
            PlotArea = new PlotRect(0, 0, 300, 200),
            TextMeasurer = new AvaloniaTextMeasurer(),
        };

        IReadOnlyList<DataLabelBox>? labels = null;
        await Session.Dispatch(() => labels = ChartLayoutEngine.Layout(request).DataLabels, CancellationToken.None);

        labels.Should().NotBeNull().And.ContainSingle();
        labels![0].Text.Should().Be("Manual label");
        labels[0].PointIndex.Should().Be(0);
    }

    [Fact]
    public async Task Layout_UsesSeriesAndPointPositionOverrides()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            ShowDataLabels = true,
            DataLabelPosition = ChartDataLabelPosition.Top,
            SeriesDataLabelFormats =
            [new ChartSeriesDataLabelFormat(SeriesIndex: 0, Position: ChartDataLabelPosition.Bottom)],
            PointDataLabelFormats =
            [
                new ChartPointDataLabelFormat(SeriesIndex: 0, PointIndex: 0, Position: ChartDataLabelPosition.Left),
                new ChartPointDataLabelFormat(SeriesIndex: 0, PointIndex: 2, Position: ChartDataLabelPosition.InsideBase),
            ],
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart,
            Categories = ["Q1", "Q2", "Q3"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Revenue", Values = [10, 20, 30] }],
            PlotArea = new PlotRect(0, 0, 300, 200),
            TextMeasurer = new AvaloniaTextMeasurer(),
        };

        ChartLayout? layout = null;
        await Session.Dispatch(() => layout = ChartLayoutEngine.Layout(request), CancellationToken.None);

        var bars = layout!.Series.Single().Bars.OrderBy(bar => bar.PointIndex).ToArray();
        var labels = layout.DataLabels.OrderBy(label => label.PointIndex).ToArray();
        labels.Should().HaveCount(3);
        labels[0].Anchor.X.Should().BeLessThan(bars[0].Rect.Center.X,
            "the point-specific Left position overrides the series and chart positions");
        labels[1].Anchor.Y.Should().BeGreaterThan(bars[1].Rect.Top,
            "the series Bottom position overrides the chart-wide Top position");
        labels[2].Anchor.Y.Should().BeInRange(bars[2].Rect.Top, bars[2].Rect.Bottom,
            "Inside Base anchors the label within the column near its baseline");
    }

    [Fact]
    public async Task Layout_UsesResolvedPointAndSeriesFontSizeForLabelGeometry()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Column,
            ShowDataLabels = true,
            DataLabelFontSize = 10,
            DataLabelPosition = ChartDataLabelPosition.OutsideEnd,
            SeriesDataLabelFormats =
            [new ChartSeriesDataLabelFormat(SeriesIndex: 0, FontSize: 16)],
            PointDataLabelFormats =
            [new ChartPointDataLabelFormat(SeriesIndex: 0, PointIndex: 0, FontSize: 24)],
        };
        var measurer = new AvaloniaTextMeasurer();
        var request = new ChartLayoutRequest
        {
            Chart = chart,
            Categories = ["Point override", "Series fallback"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Revenue", Values = [10, 20] }],
            PlotArea = new PlotRect(0, 0, 360, 240),
            TextMeasurer = measurer,
        };

        ChartLayout? layout = null;
        await Session.Dispatch(() => layout = ChartLayoutEngine.Layout(request), CancellationToken.None);

        var bars = layout!.Series.Single().Bars.OrderBy(bar => bar.PointIndex).ToArray();
        var labels = layout.DataLabels.OrderBy(label => label.PointIndex).ToArray();
        labels[0].FontSize.Should().Be(24, "a point font overrides its series font");
        labels[1].FontSize.Should().Be(16, "a series font overrides the chart-wide font");
        LayoutRect[] measuredSizes = [];
        await Session.Dispatch(() => measuredSizes = labels
            .Select(label =>
            {
                var size = measurer.Measure(label.Text, null, label.FontSize!.Value, false, false);
                return new LayoutRect(0, 0, size.Width, size.Height);
            })
            .ToArray(), CancellationToken.None);
        for (var index = 0; index < labels.Length; index++)
        {
            var label = labels[index];
            var measured = measuredSizes[index];
            label.Bounds.Width.Should().BeApproximately(measured.Width, 0.001);
            label.Bounds.Height.Should().BeApproximately(measured.Height, 0.001);
            label.Anchor.Y.Should().BeApproximately(bars[label.PointIndex].Rect.Top - measured.Height / 2 - 2, 0.001,
                "the outside-end offset uses the same resolved font size as the painted text");
        }
    }

    [Fact]
    public async Task Layout_HorizontalBarsPlaceInsideAndOutsideEndLabelsAlongValueAxis()
    {
        var chart = new ChartModel
        {
            Type = ChartType.Bar,
            ShowDataLabels = true,
            DataLabelPosition = ChartDataLabelPosition.OutsideEnd,
            PointDataLabelFormats =
            [new ChartPointDataLabelFormat(SeriesIndex: 0, PointIndex: 0, Position: ChartDataLabelPosition.InsideEnd)],
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart,
            Categories = ["Gain", "Loss"],
            Series = [new ChartSeriesData { SeriesIndex = 0, Name = "Change", Values = [10, -20] }],
            PlotArea = new PlotRect(0, 0, 300, 200),
            TextMeasurer = new AvaloniaTextMeasurer(),
        };

        ChartLayout? layout = null;
        await Session.Dispatch(() => layout = ChartLayoutEngine.Layout(request), CancellationToken.None);

        var bars = layout!.Series.Single().Bars.OrderBy(bar => bar.PointIndex).ToArray();
        var labels = layout.DataLabels.OrderBy(label => label.PointIndex).ToArray();
        labels.Should().HaveCount(2);
        labels[0].Anchor.X.Should().BeLessThan(bars[0].Rect.Right)
            .And.BeGreaterThan(bars[0].Rect.Left,
                "the point-specific Inside End position moves inward from the positive bar tip");
        labels[1].Anchor.X.Should().BeLessThan(bars[1].Rect.Left,
            "the chart-wide Outside End position moves past the negative bar tip");
    }

    [Theory]
    [InlineData(ChartType.StackedColumn)]
    [InlineData(ChartType.PercentStackedColumn)]
    [InlineData(ChartType.StackedBar)]
    [InlineData(ChartType.PercentStackedBar)]
    public async Task Layout_StackedBarsAndColumnsHonorSegmentPositionOverrides(ChartType type)
    {
        var chart = new ChartModel
        {
            Type = type,
            ShowDataLabels = true,
            DataLabelPosition = ChartDataLabelPosition.OutsideEnd,
            SeriesDataLabelFormats =
            [
                new ChartSeriesDataLabelFormat(SeriesIndex: 0, Position: ChartDataLabelPosition.InsideEnd),
                new ChartSeriesDataLabelFormat(SeriesIndex: 1, Position: ChartDataLabelPosition.InsideBase),
            ],
        };
        var request = new ChartLayoutRequest
        {
            Chart = chart,
            Categories = ["A"],
            Series =
            [
                new ChartSeriesData { SeriesIndex = 0, Name = "First", Values = [10] },
                new ChartSeriesData { SeriesIndex = 1, Name = "Second", Values = [20] },
            ],
            PlotArea = new PlotRect(0, 0, 300, 200),
            TextMeasurer = new AvaloniaTextMeasurer(),
        };

        ChartLayout? layout = null;
        await Session.Dispatch(() => layout = ChartLayoutEngine.Layout(request), CancellationToken.None);

        var firstBar = layout!.Series.Single(series => series.SeriesIndex == 0).Bars.Single();
        var secondBar = layout.Series.Single(series => series.SeriesIndex == 1).Bars.Single();
        var insideEnd = layout.DataLabels.Single(label => label.SeriesIndex == 0).Anchor;
        var insideBase = layout.DataLabels.Single(label => label.SeriesIndex == 1).Anchor;
        if (type is ChartType.StackedBar or ChartType.PercentStackedBar)
        {
            insideEnd.X.Should().BeInRange(firstBar.Rect.Left, firstBar.Rect.Right);
            insideBase.X.Should().BeInRange(secondBar.Rect.Left, secondBar.Rect.Right);
        }
        else
        {
            insideEnd.Y.Should().BeInRange(firstBar.Rect.Top, firstBar.Rect.Bottom);
            insideBase.Y.Should().BeInRange(secondBar.Rect.Top, secondBar.Rect.Bottom);
        }

        ChartLayout? defaultLayout = null;
        var defaultRequest = new ChartLayoutRequest
        {
            Chart = new ChartModel { Type = type, ShowDataLabels = true },
            Categories = request.Categories,
            Series = request.Series,
            PlotArea = request.PlotArea,
            TextMeasurer = request.TextMeasurer,
        };
        await Session.Dispatch(() => defaultLayout = ChartLayoutEngine.Layout(defaultRequest), CancellationToken.None);
        foreach (var defaultSeries in defaultLayout!.Series)
        {
            var defaultLabel = defaultLayout.DataLabels.Single(label => label.SeriesIndex == defaultSeries.SeriesIndex);
            var defaultBar = defaultSeries.Bars.Single();
            defaultLabel.Anchor.X.Should().BeApproximately(defaultBar.Rect.Center.X, 0.001);
            defaultLabel.Anchor.Y.Should().BeApproximately(defaultBar.Rect.Center.Y, 0.001,
                "the default Best Fit placement keeps stacked labels centered in their segments");
        }
    }

    [Fact]
    public void TextPlanner_CombinesSeriesAndPointVisibilityOverrides()
    {
        var chart = new ChartModel { ShowDataLabelValue = true };
        var seriesFormat = new ChartSeriesDataLabelFormat(
            SeriesIndex: 0,
            ShowValue: false,
            ShowCategoryName: true);
        var pointFormat = new ChartPointDataLabelFormat(
            SeriesIndex: 0,
            PointIndex: 2,
            ShowSeriesName: true,
            SeparatorText: " | ");

        ChartDataLabelTextPlanner.FormatDataLabel(
                chart,
                "Revenue",
                "Q3",
                75,
                seriesFormat,
                pointFormat)
            .Should().Be("Revenue | Q3");
    }

    [Fact]
    public void TextPlanner_UsesPointThenSeriesNumberFormatsAndSeparators()
    {
        var chart = new ChartModel
        {
            DataLabelNumberFormatCode = "0.00",
            DataLabelSeparator = ChartDataLabelSeparator.Semicolon,
        };
        var seriesFormat = new ChartSeriesDataLabelFormat(
            SeriesIndex: 0,
            ShowSeriesName: true,
            ShowValue: true,
            NumberFormatCode: "#,##0.0",
            SeparatorText: " / ");
        var pointFormat = new ChartPointDataLabelFormat(
            SeriesIndex: 0,
            PointIndex: 0,
            ShowCategoryName: true,
            NumberFormatCode: "$#,##0.00",
            SeparatorText: " | ");

        ChartDataLabelTextPlanner.FormatDataLabel(
                chart,
                "Revenue",
                "Q1",
                1234.5,
                seriesFormat,
                pointFormat)
            .Should().Be("Revenue | Q1 | $1,234.50");

        ChartDataLabelTextPlanner.FormatDataLabel(
                chart,
                "Revenue",
                "Q1",
                1234.5,
                seriesFormat)
            .Should().Be("Revenue / 1,234.5");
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
}
