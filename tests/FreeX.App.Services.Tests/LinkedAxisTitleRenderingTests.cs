using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using Free.Shared.Pdf;

namespace FreeX.App.Services.Tests;

public sealed class LinkedAxisTitleRenderingTests
{
    [Fact]
    public void PdfUsesCurrentAxisTitle()
    {
        var workbook = new Workbook("Axes");
        var sheet = workbook.AddSheet("Data");
        var labels = workbook.AddSheet("Labels");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        labels.SetCell(new CellAddress(labels.Id, 1, 1), new TextValue("Current axis"));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false, Width = 400, Height = 240,
            XAxisTitle = "Cached axis", XAxisTitleVerbatimXml = """
                <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
                  <c:tx><c:strRef><c:f>Labels!$A$1</c:f></c:strRef></c:tx>
                </c:title>
                """
        });
        var print = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0));
        var pages = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(print, workbook)).Pages;
        static IEnumerable<PdfText> Text(IEnumerable<PdfDrawOp> ops) => ops.SelectMany(op => op switch
        {
            PdfText text => new[] { text },
            PdfClipGroup clip => Text(clip.Ops),
            PdfRotationGroup rotation => Text(rotation.Ops),
            PdfOpacityGroup opacity => Text(opacity.Ops),
            _ => []
        });
        Assert.Contains(pages.SelectMany(page => Text(page.Ops)), text => text.Text == "Current axis");
    }

    [Fact]
    public void AxisTitlesResolveCurrentCellsAndLeaveSourceUntouched()
    {
        var workbook = new Workbook("Linked axes");
        var sheet = workbook.AddSheet("Data");
        var labels = workbook.AddSheet("Labels");
        labels.SetCell(new CellAddress(labels.Id, 1, 2), new TextValue("Current X"));
        labels.SetCell(new CellAddress(labels.Id, 1, 3), new TextValue("Current Y"));
        static string Title(string cell) => $"""
            <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
              <c:tx><c:strRef><c:f>Labels!{cell}</c:f></c:strRef></c:tx>
            </c:title>
            """;
        var chart = new ChartModel
        {
            DataRange = GridRange.Parse("A1:A2", sheet.Id),
            XAxisTitle = "Old X", YAxisTitle = "Old Y", SecondaryAxisTitle = "Old secondary",
            XAxisTitleVerbatimXml = Title("$B$1"), YAxisTitleVerbatimXml = Title("$C$1"),
            SecondaryAxisTitleVerbatimXml = Title("$B$1")
        };
        var projection = LiveChartTitleResolver.Apply(workbook, chart, sheet.Id);
        Assert.Equal("Current X", projection.XAxisTitle);
        Assert.Equal("Current Y", projection.YAxisTitle);
        Assert.Equal("Current X", projection.SecondaryAxisTitle);
        Assert.Equal("Old X", chart.XAxisTitle);
        labels.SetCell(new CellAddress(labels.Id, 1, 2), new TextValue("Edited X"));
        Assert.Equal("Edited X", LiveChartTitleResolver.Apply(workbook, chart, sheet.Id).XAxisTitle);
    }
}
