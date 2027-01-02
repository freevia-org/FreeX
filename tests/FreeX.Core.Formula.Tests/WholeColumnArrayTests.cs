using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Element-wise work on a whole column or row, such as A:A="" or A:A+1, keeps the reference's
/// size: the cells past the sheet's used range are not held, and their computed value is kept
/// once (RangeValue.OmittedCellValue). SUMPRODUCT, TRANSPOSE, ROWS, COLUMNS and INDEX go by it.
/// Expected values are Excel 365's, with 2 in A1, "x" in B2, 4 in A3 and 5 in B3.
/// </summary>
public sealed class WholeColumnArrayTests
{
    private static readonly FormulaEvaluator Evaluator = new();

    private static (Workbook Workbook, Sheet Sheet) Data()
    {
        var workbook = new Workbook("t");
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(2));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new TextValue("x"));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(4));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 2), new NumberValue(5));
        return (workbook, sheet);
    }

    [Theory]
    [InlineData("=SUMPRODUCT(--(A:A=\"\"))", 1048574)]
    [InlineData("=SUMPRODUCT(--(A:A<>\"\"))", 2)]
    [InlineData("=SUMPRODUCT((A:A=\"\")*1)", 1048574)]
    [InlineData("=SUMPRODUCT(--(A:A=\"\"),--(B:B=\"\"))", 1048573)]
    [InlineData("=SUMPRODUCT(A:A,B:B)", 20)]
    [InlineData("=SUMPRODUCT(--(INDIRECT(\"A:A\")=\"\"))", 1048574)]
    [InlineData("=SUMPRODUCT(--(1:1=\"\"))", 16383)]
    [InlineData("=ROWS(TRANSPOSE(A:A))", 1)]
    [InlineData("=COLUMNS(TRANSPOSE(A:A))", 1048576)]
    [InlineData("=ROWS(TRANSPOSE(A:B))", 2)]
    [InlineData("=COLUMNS(TRANSPOSE(1:1))", 1)]
    [InlineData("=ROWS(A:A+1)", 1048576)]
    [InlineData("=ROWS(--(A:A=\"\"))", 1048576)]
    [InlineData("=INDEX(--(A:A=\"\"),1000)", 1)]
    [InlineData("=INDEX(A:A+1,1000)", 1)]
    [InlineData("=SUM(A:A*2)", 12)]
    public void WholeColumnArrays_MatchExcel(string formula, double expected)
    {
        var (workbook, sheet) = Data();
        Evaluator.Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected), formula);
    }

    [Fact]
    public void TheCellsPastTheUsedRange_CountOnce_InSumproduct()
    {
        // 1/(blank+1) is 1 for each of the 1,048,573 cells past A3: Excel gives 1048574.5333...
        var (workbook, sheet) = Data();
        var value = Evaluator.Evaluate("=SUMPRODUCT(1/(A:A+1))", sheet, workbook).Should().BeOfType<NumberValue>().Subject;
        value.Value.Should().BeApproximately(1048573 + 1.0 / 3 + 1 + 1.0 / 5, 1e-6);
    }

    [Fact]
    public void AnErrorInTheCellsPastTheUsedRange_IsSumproductsResult()
    {
        // C1:C3 are held and not 0; 1/blank past them is #DIV/0!.
        var (workbook, sheet) = Data();
        for (uint row = 1; row <= 3; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(1));
        Evaluator.Evaluate("=SUMPRODUCT(1/C:C)", sheet, workbook).Should().Be(ErrorValue.DivByZero);
    }

    [Fact]
    public void AWholeColumnArray_HoldsOnlyTheUsedRows()
    {
        var (workbook, sheet) = Data();
        var range = Evaluator.Evaluate("=A:A+1", sheet, workbook).Should().BeOfType<RangeValue>().Subject;
        range.RowCount.Should().Be(3);
        range.ReferenceRowCount.Should().Be(1048576);
        range.OmittedCellValue.Should().Be(new NumberValue(1));
    }
}
