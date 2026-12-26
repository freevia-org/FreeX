using Free.Shared.Pdf;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class PdfChartMultilineAxisTitleTests
{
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
