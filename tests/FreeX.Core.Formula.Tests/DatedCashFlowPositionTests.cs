using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class DatedCashFlowPositionTests
{
    [Fact]
    public void BlankCashFlow_IsZeroForXirrButInvalidForXnpv()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new NumberValue(-100)));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), Cell.FromValue(new NumberValue(121)));
        foreach (var (row, date) in new[] { (1u, 45000d), (2u, 45182d), (3u, 45365d) })
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), Cell.FromValue(new NumberValue(date)));
        var evaluator = new FormulaEvaluator();
        var result = evaluator.Evaluate("=XIRR(A1:A3,B1:B3)", sheet, workbook);
        result.Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(0.21, 1e-6);
        evaluator.Evaluate("=XNPV(0.1,A1:A3,B1:B3)", sheet, workbook).Should().Be(ErrorValue.Num);
    }

    [Fact]
    public void MissingDateForNonzeroFlow_ReturnsNum()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(new NumberValue(-100)));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), Cell.FromValue(new NumberValue(10)));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), Cell.FromValue(new NumberValue(121)));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), Cell.FromValue(new NumberValue(45000)));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), Cell.FromValue(new NumberValue(45365)));
        new FormulaEvaluator().Evaluate("=XIRR(A1:A3,B1:B3)", sheet, workbook).Should().Be(ErrorValue.Num);
    }
}
