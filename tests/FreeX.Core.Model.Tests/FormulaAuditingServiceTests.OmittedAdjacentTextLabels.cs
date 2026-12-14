using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

// Excel only treats neighbouring numbers as omitted values: a typical report with a text header
// above each column total and a text label left of each row total shows no green triangles.
public sealed partial class FormulaAuditingServiceTests
{
    [Fact]
    public void FindFormulaErrorIssues_DoesNotFlagTotalsNextToTextLabelsAndHeaders()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        string[] headers = ["Region", "Q1", "Q2", "Q3", "Q4", "Total"];
        for (uint col = 1; col <= 6; col++)
            sheet.SetCell(new CellAddress(sheet.Id, 4, col), new TextValue(headers[col - 1]));

        for (uint row = 5; row <= 8; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), new TextValue("Region " + row));
            for (uint col = 2; col <= 5; col++)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), new NumberValue(row * 10 + col));
            sheet.SetCell(new CellAddress(sheet.Id, row, 6), Cell.FromFormula($"SUM(B{row}:E{row})"));
        }

        sheet.SetCell(new CellAddress(sheet.Id, 9, 1), new TextValue("Total"));
        for (uint col = 2; col <= 6; col++)
        {
            var letter = CellAddress.NumberToColumnName(col);
            sheet.SetCell(new CellAddress(sheet.Id, 9, col), Cell.FromFormula($"SUM({letter}5:{letter}8)"));
        }

        FormulaAuditingService.FindFormulaErrorIssues(wb, sheet.Id)
            .Should().NotContain(i => i.ErrorCode == FormulaAuditingService.FormulaOmitsAdjacentCellsErrorCode);
        FormulaAuditingService.FindBackgroundErrorIndicators(wb, sheet.Id).Values
            .Should().NotContain(FormulaAuditingService.FormulaOmitsAdjacentCellsErrorCode);
    }

    [Fact]
    public void FindFormulaErrorIssues_StillFlagsOmittedNumberNextToTextHeader()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new TextValue("Q1"));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(20));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 2), new NumberValue(30));
        sheet.SetCell(new CellAddress(sheet.Id, 5, 2), Cell.FromFormula("SUM(B3:B4)"));

        FormulaAuditingService.FindFormulaErrorIssues(wb, sheet.Id)
            .Should().ContainSingle(i => i.ErrorCode == FormulaAuditingService.FormulaOmitsAdjacentCellsErrorCode)
            .Which.Cell.Should().Be("B5");
    }
}
