using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class DatedCashFlowPositionTests
{
    [Theory]
    [InlineData("#N/A", "#DIV/0!", "#N/A")]
    [InlineData("#DIV/0!", "blank", "#DIV/0!")]
    [InlineData("blank", "#N/A", "#N/A")]
    [InlineData("blank", "number", "#NUM!")]
    [InlineData("text", "#N/A", "#N/A")]
    public void Xnpv_PropagatesErrorsInPairOrder(string value, string date, string expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        void Set(uint row, uint col, string input)
        {
            ScalarValue cell = input switch
            {
                "#N/A" => ErrorValue.NA,
                "#DIV/0!" => ErrorValue.DivByZero,
                "number" => new NumberValue(45182),
                "text" => new TextValue("text"),
                _ => BlankValue.Instance
            };
            if (cell is not BlankValue)
                sheet.SetCell(new CellAddress(sheet.Id, row, col), Cell.FromValue(cell));
        }
        Set(1, 1, "number");
        Set(1, 2, "number");
        Set(2, 1, value);
        Set(2, 2, date);
        Set(3, 1, "number");
        Set(3, 2, "number");
        new FormulaEvaluator().Evaluate("=XNPV(0.1,A1:A3,B1:B3)", sheet, workbook)
            .Should().Be(new ErrorValue(expected));
    }

    [Fact]
    public void Xnpv_ValidatesAnchorDateBeforeValue()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Cell.FromValue(ErrorValue.DivByZero));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), Cell.FromValue(ErrorValue.NA));
        new FormulaEvaluator().Evaluate("=XNPV(0.1,A1:A2,B1:B2)", sheet, workbook).Should().Be(ErrorValue.NA);
    }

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
