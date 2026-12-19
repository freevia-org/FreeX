using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class RtlPrintGridTests
{
    [Fact]
    public void PageSetupPdf_RtlMergedBordersUsePhysicalCellEdges()
    {
        var workbook = new Workbook { Name = "Print.xlsx" };
        var sheet = workbook.AddSheet("Sheet1");
        sheet.IsRightToLeft = true;
        var anchor = new CellAddress(sheet.Id, 1, 1);
        sheet.SetCell(anchor, new TextValue("Merged"));
        sheet.AddMergedRegion(new GridRange(anchor, new CellAddress(sheet.Id, 1, 2)));
        sheet.SetStyleOnly(1, 1, workbook.RegisterStyle(new CellStyle
        {
            BorderLeft = new CellBorder(BorderStyle.Thin, new CellColor(220, 0, 0)),
            BorderRight = new CellBorder(BorderStyle.Thin, new CellColor(0, 0, 220))
        }));
        sheet.SetStyleOnly(1, 2, workbook.RegisterStyle(new CellStyle
        {
            BorderLeft = new CellBorder(BorderStyle.Thin, new CellColor(0, 220, 0)),
            BorderRight = new CellBorder(BorderStyle.Thin, new CellColor(220, 220, 0))
        }));
        var printPlan = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook,
            new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet, WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0));
        var plan = PortablePdfExportPlanner.CreatePlan(printPlan, workbook);
        var lines = WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, plan).Pages.Single().Ops.OfType<PdfLine>()
            .Where(line => line.X1 == line.X2 && (line.Color.R == 220 || line.Color.G == 220 || line.Color.B == 220)).ToArray();
        lines.Should().HaveCount(2);
        var left = lines.Min(line => line.X1);
        var right = lines.Max(line => line.X1);
        lines.Should().Contain(line => line.X1 == left && line.Color.R == 0 && line.Color.G == 220);
        lines.Should().Contain(line => line.X1 == right && line.Color.B == 220);
    }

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
