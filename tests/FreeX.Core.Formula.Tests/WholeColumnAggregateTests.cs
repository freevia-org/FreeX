using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Aggregates, IF and functions that take values (ISBLANK, LEN, ABS, TEXT, ...) over an array
/// computed from a whole column keep the cells past the sheet's used range
/// (RangeValue.OmittedCellValue). Expected values are Excel 365's, with 2 in A1, "x" in B2,
/// 4 in A3, 5 in B3 and 1 in C1:C3.
/// </summary>
public sealed class WholeColumnAggregateTests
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
        for (uint row = 1; row <= 3; row++)
            sheet.SetCell(new CellAddress(sheet.Id, row, 3), new NumberValue(1));
        return (workbook, sheet);
    }

    [Theory]
    [InlineData("=SUM(--(A:A=\"\"))", 1048574)]
    [InlineData("=SUM((A:A+1))", 1048582)]
    [InlineData("=COUNT(A:A+1)", 1048576)]
    [InlineData("=COUNTA(A:A+1)", 1048576)]
    [InlineData("=MIN(A:A+1)", 1)]
    [InlineData("=PRODUCT(A:A+1)", 15)]
    [InlineData("=COUNT(1/C:C)", 3)]
    [InlineData("=SUM(--(A:C=\"\"))", 3145721)]
    [InlineData("=SUM(--(1:1=\"\"))", 16382)]
    [InlineData("=SUMPRODUCT(--ISBLANK(A:A))", 1048574)]
    [InlineData("=SUMPRODUCT(--ISNUMBER(A:A))", 2)]
    [InlineData("=SUMPRODUCT(LEN(A:A))", 2)]
    [InlineData("=SUM(LEN(A:A&\"x\"))", 1048578)]
    [InlineData("=SUMPRODUCT(--(LEN(B:B)=0))", 1048574)]
    [InlineData("=SUMPRODUCT(ABS(A:A-1))", 1048578)]
    [InlineData("=ROWS(ISBLANK(A:A))", 1048576)]
    [InlineData("=SUM(--NOT(ISBLANK(A:A)))", 2)]
    [InlineData("=SUMPRODUCT(--(TEXT(A:A,\"0\")=\"0\"))", 1048574)]
    [InlineData("=SUM(IF(A:A>1,A:A,10))", 10485746)]
    [InlineData("=SUM(IF(A:A=\"\",B:B,1))", 2)]
    [InlineData("=SUMPRODUCT(IF(ISBLANK(A:A),1,0))", 1048574)]
    [InlineData("=SUM(IF(A:A,1,2))", 2097150)]
    [InlineData("=COUNTBLANK(A:A)", 1048574)]
    [InlineData("=SUM(A:A)", 6)]
    [InlineData("=COUNT(A:A+A1:A10)", 10)]
    [InlineData("=ROWS(A:A+A1:A10)", 1048576)]
    [InlineData("=ROWS(A:A+B1:B5)", 1048576)]
    [InlineData("=SUM(IF(A:A=\"\",1,A1:A10))", 1048580)]
    [InlineData("=SUM(A:A+{1})", 1048582)]
    [InlineData("=MAX(A:A*1)", 4)]
    [InlineData("=PRODUCT(A:A*0+1)", 1)]
    [InlineData("=SUMSQ(A:A+1)", 1048608)]
    [InlineData("=MEDIAN(A:A*1)", 0)]
    [InlineData("=MEDIAN(A:A+5)", 5)]
    [InlineData("=MODE(A:A+1)", 1)]
    [InlineData("=GCD(A:A+6)", 2)]
    [InlineData("=LCM(A:A+1)", 15)]
    [InlineData("=SUM(N(+A:A))", 6)]
    [InlineData("=SUMPRODUCT(--(N(+A:A)=0))", 1048574)]
    [InlineData("=SUMPRODUCT(N(A:A))", 2)]
    [InlineData("=COUNTA(A:A=\"\")", 1048576)]
    [InlineData("=COUNTA(IF(A:A=\"\",\"\",1))", 1048576)]
    [InlineData("=MATCH(TRUE,A:A=\"\",0)", 2)]
    [InlineData("=MATCH(1,A:A+1,0)", 2)]
    [InlineData("=ROWS(FILTER(A:A,A:A<>\"\"))", 2)]
    [InlineData("=SUM(FILTER(A:A,A:A<>\"\"))", 6)]
    [InlineData("=ROWS(IF(A:A=\"\",1))", 1048576)]
    [InlineData("=COUNT(IF(A:A=\"\",1))", 1048574)]
    [InlineData("=SUM(IFERROR(1/C:C,0))", 3)]
    [InlineData("=ROWS(IFERROR(1/A:A,7))", 1048576)]
    [InlineData("=SUM(IFERROR(1/A:A,7))", 7340018.75)]
    [InlineData("=SUM(--(A:A&\"\"=\"\"))", 1048574)]
    [InlineData("=MAX(IF(A:A=\"\",ROW(A:A)))", 1048576)]
    [InlineData("=SUMPRODUCT((A:A=\"\")*ROW(A:A))", 549756338172)]
    public void WholeColumnArrays_MatchExcel(string formula, double expected)
    {
        var (workbook, sheet) = Data();
        Evaluator.Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected), formula);
    }

    [Theory]
    [InlineData("=AVERAGE(A:A+1)", 1.0000057220458984)]
    [InlineData("=AVERAGE(IF(A:A=\"\",1,0))", 0.9999980926513672)]
    public void Averages_CountEveryCellOfTheColumn(string formula, double expected)
    {
        var (workbook, sheet) = Data();
        var value = Evaluator.Evaluate(formula, sheet, workbook).Should().BeOfType<NumberValue>().Subject;
        value.Value.Should().BeApproximately(expected, 1e-12, formula);
    }

    [Theory]
    [InlineData("=STDEV(A:A*1)", 0.0043673186025519)]
    [InlineData("=STDEV.P(A:A+1)", 0.00436731652005162)]
    [InlineData("=VAR(A:A*1)", 1.90734717761959E-05)]
    [InlineData("=VAR.P(A:A+C:C)", 3.33785274051479E-05)]
    public void Variances_CountEveryCellOfTheColumn(string formula, double expected)
    {
        var (workbook, sheet) = Data();
        var value = Evaluator.Evaluate(formula, sheet, workbook).Should().BeOfType<NumberValue>().Subject;
        value.Value.Should().BeApproximately(expected, Math.Abs(expected) * 1e-9, formula);
    }

    [Theory]
    [InlineData("=SUM(A:A+A1:A10)")]
    [InlineData("=SUM(A:A+A1:A2)")]
    [InlineData("=SUM(IF(A:A=\"\",A1:A10))")]
    public void ABoundedArrayEndingBeforeTheColumnEnds_IsNaPastItsEnd(string formula)
    {
        var (workbook, sheet) = Data();
        Evaluator.Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.NA, formula);
    }

    [Theory]
    [InlineData("=SUM(A:A*1)")]
    [InlineData("=SUM(IF(A:A>2,1,0))")]
    [InlineData("=AVERAGE(A:A*1)")]
    [InlineData("=COUNTA(A:A*1)")]
    [InlineData("=STDEV(A:A*1)")]
    [InlineData("=MEDIAN(A:A*1)")]
    [InlineData("=PRODUCT(A:A*0+1)")]
    public void TheCellsPastTheUsedRange_AreNotListedOneByOne(string formula)
    {
        // About a million cells past A3: an aggregate takes them as one run of a value. Listing
        // them took about 40 MB a call.
        var (workbook, sheet) = Data();
        Evaluator.Evaluate(formula, sheet, workbook);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Evaluator.Evaluate(formula, sheet, workbook);
        (GC.GetAllocatedBytesForCurrentThread() - before).Should().BeLessThan(1_000_000, formula);
    }

    [Theory]
    [InlineData("=GEOMEAN(A:E+1)")]
    [InlineData("=HARMEAN(A:E+1)")]
    [InlineData("=AVEDEV(A:E*1)")]
    [InlineData("=SKEW(A:E*1)")]
    [InlineData("=KURT(A:E*1)")]
    [InlineData("=CONCAT(A:E&\"\")")]
    public void AnAggregateWithoutARunPath_IsAnErrorPastFourWholeColumns(string formula)
    {
        // Five whole columns: more cells past the used range than such an aggregate lists; a
        // number from the used cells alone would be wrong.
        var (workbook, sheet) = Data();
        Evaluator.Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Ref, formula);
    }

    [Fact]
    public void FilterOfAWholeColumn_KeepsOnlyTheUsedRows()
    {
        // As on main: FILTER's result has no size past the used range yet, so it doesn't claim
        // rows it can't pass on to SORT, TAKE or a spill.
        var (workbook, sheet) = Data();
        Evaluator.Evaluate("=FILTER(C:C+1,C:C=\"\")", sheet, workbook).Should().Be(ErrorValue.Calc);
    }

    [Fact]
    public void AnErrorPastTheUsedRange_IsSumsResult()
    {
        var (workbook, sheet) = Data();
        Evaluator.Evaluate("=SUM(1/C:C)", sheet, workbook).Should().Be(ErrorValue.DivByZero);
    }

    [Fact]
    public void IndexIntoALiftedWholeColumn_GivesTheValueForABlankCell()
    {
        var (workbook, sheet) = Data();
        Evaluator.Evaluate("=INDEX(ISBLANK(A:A),1000)", sheet, workbook).Should().Be(new BoolValue(true));
    }

    [Theory]
    [InlineData("=TEXT(Z99,\"0\")", "0")]
    [InlineData("=TEXT(Z99,\"@\")", "0")]
    [InlineData("=TEXT(Z99,\"General\")", "0")]
    [InlineData("=TEXT(Z99,\"0;-0;\"\"zero\"\"\")", "zero")]
    [InlineData("=TEXT(,\"0\")", "0")]
    [InlineData("=TEXT(Z99,\"\")", "")]
    public void TextOfABlank_FormatsTheNumberZero(string formula, string expected)
    {
        var (workbook, sheet) = Data();
        Evaluator.Evaluate(formula, sheet, workbook).Should().Be(new TextValue(expected), formula);
    }
}
