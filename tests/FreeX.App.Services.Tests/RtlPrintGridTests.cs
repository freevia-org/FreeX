using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class RtlPrintGridTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PageSetupPdf_UsesSheetColumnDirectionAndHeadingGutter(bool rightToLeft)
    {
        var workbook = new Workbook { Name = "Print.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.IsRightToLeft = rightToLeft;
        sheet.PrintHeadings = true;
        sheet.PrintGridlines = true;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("First"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Second"));
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        printPlan.IsReady.Should().BeTrue();
        var plan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        var ops = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, plan).Pages.Single().Ops;
        var text = ops.OfType<PdfText>().ToArray();
        (text.Single(t => t.Text == "First").X > text.Single(t => t.Text == "Second").X).Should().Be(rightToLeft);
        (text.Single(t => t.Text == "A").X > text.Single(t => t.Text == "B").X).Should().Be(rightToLeft);
        (text.Single(t => t.Text == "1").X > text.Single(t => t.Text == "A").X).Should().Be(rightToLeft);
    }
}
