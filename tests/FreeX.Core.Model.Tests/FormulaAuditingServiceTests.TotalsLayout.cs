using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed partial class FormulaAuditingServiceTests
{
    [Fact]
    public void FindBackgroundErrorIndicators_DoesNotFlagAClassicTotalsTable()
    {
        // Row labels in A, a header row, per-row totals in F and a totals row in 7: Excel shows no
        // error indicators. FreeX flagged every total as omitting the label beside it, and F7 as
        // inconsistent with the per-row totals above it.
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        void Set(uint row, uint col, ScalarValue value) => sheet.SetCell(new CellAddress(sheet.Id, row, col), value);
        string[] header = ["Region", "Q1", "Q2", "Q3", "Q4", "Total"];
        for (uint col = 1; col <= 6; col++)
            Set(1, col, new TextValue(header[col - 1]));
        for (uint row = 2; row <= 6; row++)
        {
            Set(row, 1, new TextValue("Region " + row));
            for (uint col = 2; col <= 5; col++)
                Set(row, col, new NumberValue(row * 10 + col));
            sheet.SetCell(new CellAddress(sheet.Id, row, 6), Cell.FromFormula($"SUM(B{row}:E{row})"));
        }

        Set(7, 1, new TextValue("Total"));
        foreach (var column in "BCDEF")
        {
            var col = (uint)(column - 'A' + 1);
            sheet.SetCell(new CellAddress(sheet.Id, 7, col), Cell.FromFormula($"SUM({column}2:{column}6)"));
        }

        FormulaAuditingService.FindBackgroundErrorIndicators(wb, sheet.Id).Should().BeEmpty();
    }

    [Fact]
    public void FindBackgroundErrorIndicators_StillFlagsANumberLeftOutOfASum()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(20));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(30));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), Cell.FromFormula("SUM(A2:A3)"));

        FormulaAuditingService.FindBackgroundErrorIndicators(wb, sheet.Id)
            .Should().ContainKey(new CellAddress(sheet.Id, 4, 1));
    }
}
