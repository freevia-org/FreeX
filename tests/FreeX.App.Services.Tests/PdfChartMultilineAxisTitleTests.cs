using Free.Shared.Pdf;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class PdfChartMultilineAxisTitleTests
{
    [Fact]
    public void PdfDrawsMajorGridlinesAtAuthoredWidth()
    {
        double Width(double thickness)
        {
            var workbook = new Workbook("Gridlines");
            var sheet = workbook.AddSheet("Data");
            sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
            sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
            sheet.Charts.Add(new ChartModel
            {
                Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
                FirstRowIsHeader = false, FirstColIsCategories = false, Width = 400, Height = 240,
                ShowYAxisMajorGridlines = true, YAxisGridlineThickness = thickness,
                YAxisMajorGridlineColor = new CellColor(210, 0, 210),
            });
            var print = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
                new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0));
            var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(print, workbook))
                .Pages.SelectMany(page => page.Ops).ToArray();
            return Flatten(ops).OfType<PdfLine>().First(line => line.Color == new PdfColor(210, 0, 210)).LineWidth;
        }

        Assert.Equal(8, Width(2) / Width(0.25), 6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PdfDrawsAxisTitleLinesInOneRotationGroup(bool vertical)
    {
        var workbook = new Workbook("Axis titles");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false, Width = 400, Height = 240,
            XAxisTitle = vertical ? null : "First\n\nLast",
            YAxisTitle = vertical ? "First\n\nLast" : null
        });
        var print = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0));
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(print, workbook))
            .Pages.SelectMany(page => page.Ops).ToArray();
        var group = Assert.Single(Flatten(ops).OfType<PdfRotationGroup>(),
            rotation => rotation.Ops.OfType<PdfText>().Any(text => text.Text == "First"));
        var first = Assert.Single(group.Ops.OfType<PdfText>(), text => text.Text == "First");
        var last = Assert.Single(group.Ops.OfType<PdfText>(), text => text.Text == "Last");
        Assert.True(first.Y - last.Y > first.FontSize);
        Assert.True(last.X > first.X);
        Assert.Equal(vertical ? -90 : 0, group.RotationDegrees);
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PdfDrawsRichAxisTitleRunsWithFormattingAndRotation(bool vertical)
    {
        const string xml = """
            <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                     xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:tx><c:rich><a:p>
                <a:r><a:rPr b="1" sz="1200"><a:solidFill><a:srgbClr val="D21428"><a:alpha val="25000"/></a:srgbClr></a:solidFill></a:rPr><a:t>Net </a:t></a:r>
                <a:r><a:rPr i="1" u="sng" sz="1400"/><a:t>revenue</a:t></a:r>
              </a:p></c:rich></c:tx>
            </c:title>
            """;
        var workbook = new Workbook("Axis titles");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false, Width = 400, Height = 240,
            XAxisTitle = vertical ? null : "Net revenue", XAxisTitleVerbatimXml = vertical ? null : xml,
            YAxisTitle = vertical ? "Net revenue" : null, YAxisTitleVerbatimXml = vertical ? xml : null
        });
        var print = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0));
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(print, workbook))
            .Pages.SelectMany(page => page.Ops).ToArray();
        var group = Assert.Single(Flatten(ops).OfType<PdfRotationGroup>(),
            rotation => Flatten(rotation.Ops).OfType<PdfText>().Any(text => text.Text == "Net "));
        var first = Assert.Single(Flatten(group.Ops).OfType<PdfText>(), text => text.Text == "Net ");
        var second = Assert.Single(Flatten(group.Ops).OfType<PdfText>(), text => text.Text == "revenue");
        Assert.Equal(PdfFontFace.Bold, first.Face);
        Assert.Equal(new PdfColor(210, 20, 40), first.Color);
        Assert.Contains(Flatten(group.Ops).OfType<PdfOpacityGroup>(), opacity =>
            opacity.Opacity == .25 && opacity.Ops.Contains(first));
        Assert.Equal(PdfFontFace.Italic, second.Face);
        Assert.True(second.X > first.X);
        Assert.True(second.FontSize > first.FontSize);
        Assert.Contains(group.Ops, op => op is PdfLine);
        Assert.Equal(vertical ? -90 : 0, group.RotationDegrees);
    }


    [Fact]
    public void PdfDrawsRichChartTitleRuns()
    {
        var workbook = new Workbook("Rich title");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false, Width = 400, Height = 240,
            Title = "Net revenue", TitleVerbatimXml = """
                <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                         xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                  <c:tx><c:rich><a:p>
                    <a:r><a:rPr b="1" sz="1200"><a:solidFill><a:srgbClr val="D21428"><a:alpha val="50000"/></a:srgbClr></a:solidFill></a:rPr><a:t>Net </a:t></a:r>
                    <a:r><a:rPr b="0" i="1" sz="1600"/><a:t>revenue</a:t></a:r>
                  </a:p></c:rich></c:tx>
                </c:title>
                """
        });
        var print = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0));
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(print, workbook))
            .Pages.SelectMany(page => page.Ops).ToArray();
        var texts = Flatten(ops).OfType<PdfText>().ToArray();
        var first = Assert.Single(texts, text => text.Text == "Net ");
        var second = Assert.Single(texts, text => text.Text == "revenue");
        Assert.Equal(PdfFontFace.Bold, first.Face);
        Assert.Equal(new PdfColor(210, 20, 40), first.Color);
        Assert.Contains(Flatten(ops).OfType<PdfOpacityGroup>(), group =>
            group.Opacity == .5 && group.Ops.Contains(first));
        Assert.Equal(PdfFontFace.Italic, second.Face);
        Assert.True(second.X > first.X);
        Assert.True(second.FontSize > first.FontSize);
    }

    [Fact]
    public void PdfPreservesRichTitleStylesAcrossBlankAndWhitespaceLines()
    {
        var workbook = new Workbook("Rich title lines");
        var sheet = workbook.AddSheet("Data");
        sheet.PrintArea = GridRange.Parse("A1:H20", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        sheet.Charts.Add(new ChartModel
        {
            Type = ChartType.Column, DataRange = GridRange.Parse("A1:A1", sheet.Id),
            FirstRowIsHeader = false, FirstColIsCategories = false, Width = 400, Height = 240,
            Title = "  First  \n  \n  Last  ", TitleVerbatimXml = """
                <c:title xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                         xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
                  <c:tx><c:rich><a:p>
                    <a:r><a:rPr b="1"/><a:t>  First  </a:t></a:r><a:br/>
                    <a:r><a:t>  </a:t></a:r><a:br/>
                    <a:r><a:rPr b="0" i="1"/><a:t>  Last  </a:t></a:r>
                  </a:p></c:rich></c:tx>
                </c:title>
                """
        });
        var print = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, 0));
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, PortablePdfExportPlanner.CreatePlan(print, workbook))
            .Pages.SelectMany(page => page.Ops).ToArray();
        var texts = Flatten(ops).OfType<PdfText>().ToArray();
        var first = Assert.Single(texts, text => text.Text == "First");
        var last = Assert.Single(texts, text => text.Text == "Last");
        Assert.Equal(PdfFontFace.Bold, first.Face);
        Assert.Equal(PdfFontFace.Italic, last.Face);
        Assert.True(first.Y - last.Y > first.FontSize);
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
