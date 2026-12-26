using FluentAssertions;
using Free.Shared.Pdf;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class PdfCenterAcrossSelectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PdfCentersAcrossTheStyledSpan(bool pageSetup)
    {
        double TextX(bool across)
        {
            var workbook = new Workbook("Center");
            var sheet = workbook.AddSheet("Sheet1");
            var style = workbook.RegisterStyle(new CellStyle
            {
                HorizontalAlignment = across ? HorizontalAlignment.CenterAcrossSelection : HorizontalAlignment.Center
            });
            for (uint col = 1; col <= 3; col++)
            {
                sheet.ColumnWidths[col] = 15;
                var cell = Cell.FromValue(col == (across ? 1u : 2u) ? new TextValue("Across") : BlankValue.Instance);
                cell.StyleId = style;
                sheet.SetCell(new CellAddress(sheet.Id, 1, col), cell);
            }
            sheet.PrintArea = GridRange.Parse("A1:C1", sheet.Id);
            var intent = new WorkbookExportPrintIntent(WorkbookExportPrintScope.ActiveSheet,
                WorkbookExportPrintOutputKind.Pdf, ActiveSheetIndex: 0);
            var export = WorkbookExportPrintPlanner.CreatePlanFromPageSetup(workbook, intent);
            var plan = PortablePdfExportPlanner.CreatePlan(export);
            plan.IsReady.Should().BeTrue();
            var doc = pageSetup
                ? WorkbookPdfContentBuilder.BuildWithPageSetup(workbook, plan)
                : WorkbookPdfContentBuilder.Build(workbook, plan, new PortablePdfDocumentOptions());
            return doc.Pages[0].Ops.OfType<PdfText>().Single(t => t.Text == "Across").X;
        }

        TextX(true).Should().BeApproximately(TextX(false), 0.1);
    }
}
