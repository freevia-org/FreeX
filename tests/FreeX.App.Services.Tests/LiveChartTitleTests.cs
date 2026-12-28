using Free.Shared.Pdf;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class LiveChartTitleTests
{
    [Fact]
    public void LinkedTitleUsesCurrentCellInPdfWithoutChangingSavedChart()
    {
        var workbook = new Workbook("Linked title");
        var sheet = workbook.AddSheet("Data");
        var labels = workbook.AddSheet("Labels");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        labels.SetCell(new CellAddress(labels.Id, 1, 1), new TextValue("Current title"));
        var chart = new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false, Width = 400, Height = 240,
            Title = "Cached title", TitleFormula = "'Labels'!$A$1",
            TitleVerbatimXml = """
                <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                         xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                  <c:tx><c:strRef><c:f>'Labels'!$A$1</c:f></c:strRef></c:tx>
                  <c:txPr><a:bodyPr/><a:lstStyle/><a:p><a:pPr><a:defRPr b="0" i="1">
                    <a:solidFill><a:srgbClr val="D21428"/></a:solidFill>
                  </a:defRPr></a:pPr><a:endParaRPr/></a:p></c:txPr>
                </c:title>
                """
        };
        sheet.Charts.Add(chart);
        Assert.Equal("Current title", LiveChartTitleResolver.Apply(workbook, chart, sheet.Id).Title);
        labels.SetCell(new CellAddress(labels.Id, 1, 1), new TextValue("Edited title"));
        var print = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0));
        var pages = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(print, workbook)).Pages;
        var rendered = Assert.Single(pages.SelectMany(page => Flatten(page.Ops)).OfType<PdfText>(),
            text => text.Text == "Edited title");
        Assert.Equal(PdfFontFace.Italic, rendered.Face);
        Assert.Equal(new PdfColor(210, 20, 40), rendered.Color);
        Assert.Equal("Cached title", chart.Title);
        Assert.Equal("'Labels'!$A$1", chart.TitleFormula);

        labels.SetCell(new CellAddress(labels.Id, 1, 1), BlankValue.Instance);
        Assert.Equal("", LiveChartTitleResolver.Apply(workbook, chart, sheet.Id).Title);
        chart.TitleFormula = "'Missing'!$A$1";
        Assert.Same(chart, LiveChartTitleResolver.Apply(workbook, chart, sheet.Id));
    }

    private static IEnumerable<PdfDrawOp> Flatten(IEnumerable<PdfDrawOp> ops)
    {
        foreach (var op in ops)
        {
            yield return op;
            var children = op switch
            {
                PdfClipGroup clip => clip.Ops,
                PdfRotationGroup rotation => rotation.Ops,
                PdfOpacityGroup opacity => opacity.Ops,
                _ => null
            };
            if (children is not null)
                foreach (var child in Flatten(children))
                    yield return child;
        }
    }
}
