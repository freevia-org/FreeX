using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Cases from Apache POI's FormulaEvalTestData workbooks whose expected values are Excel's own
/// cached results.
/// </summary>
public class PoiFormulaEvalParityTests
{
    private readonly FormulaEvaluator _eval = new();

    private static (Workbook Workbook, Sheet Sheet) MakeSheet(params (uint Row, uint Col, ScalarValue Value)[] cells)
    {
        var workbook = new Workbook("T");
        var sheet = workbook.AddSheet("S");
        foreach (var (row, col, value) in cells)
            sheet.SetCell(new CellAddress(sheet.Id, row, col), Cell.FromValue(value));
        return (workbook, sheet);
    }

    private ScalarValue Eval(string formula, (Workbook Workbook, Sheet Sheet) target) =>
        _eval.Evaluate(formula, target.Sheet, target.Workbook);

    [Fact]
    public void SumXFunctions_PairDifferentShapesWithTheSameCount()
    {
        // A1:A3 = 1,2,3 and C1:E1 = 4,5,6: pairs (1,4),(2,5),(3,6).
        var target = MakeSheet(
            (1, 1, new NumberValue(1)), (2, 1, new NumberValue(2)), (3, 1, new NumberValue(3)),
            (1, 3, new NumberValue(4)), (1, 4, new NumberValue(5)), (1, 5, new NumberValue(6)));

        Eval("=SUMX2MY2(A1:A3,C1:E1)", target).Should().Be(new NumberValue(14 - 77));
        Eval("=SUMX2PY2(A1:A3,C1:E1)", target).Should().Be(new NumberValue(14 + 77));
        Eval("=SUMXMY2(A1:A3,C1:E1)", target).Should().Be(new NumberValue(27));
        Eval("=SUMXMY2(A1:A3,C1:D1)", target).Should().Be(ErrorValue.NA);
    }

    [Fact]
    public void SumXFunctions_WithNoNumericPair_AreDivByZero()
    {
        var target = MakeSheet((1, 1, new TextValue("x")), (1, 2, new NumberValue(1)));

        Eval("=SUMXMY2(A1:A2,B1:B2)", target).Should().Be(ErrorValue.DivByZero);
        Eval("=SUMX2PY2(C1:C3,D1:D3)", target).Should().Be(ErrorValue.DivByZero);
    }

    [Theory]
    [InlineData("=LARGE(TRUE,1)", 1d)]
    [InlineData("=LARGE(\"2.3\",1)", 2.3d)]
    [InlineData("=SMALL(FALSE,1)", 0d)]
    public void SelectionFunctions_CoerceDirectScalarArguments(string formula, double expected) =>
        Eval(formula, MakeSheet()).Should().Be(new NumberValue(expected));

    [Fact]
    public void SelectionFunctions_RejectNonNumericLiteralText() =>
        Eval("=LARGE(\"abc\",1)", MakeSheet()).Should().Be(ErrorValue.Value);

    [Fact]
    public void SelectionFunctions_IgnoreReferencedLogicals() =>
        Eval("=LARGE(A1,1)", MakeSheet((1, 1, new BoolValue(true)))).Should().Be(ErrorValue.Num);

    [Fact]
    public void RangeOperator_AcceptsParenthesizedEndpoints()
    {
        var target = MakeSheet(
            (7, 9, new NumberValue(1)), (7, 10, new NumberValue(2)),
            (8, 9, new NumberValue(4)), (8, 10, new NumberValue(8)),
            (72, 2, new TextValue("RangeEval")));

        Eval("=SUM(J7:(I8))", target).Should().Be(new NumberValue(15));
        Eval("=SUM((I7):J8)", target).Should().Be(new NumberValue(15));
        Eval("=INDEX((B72):B78,1)", target).Should().Be(new TextValue("RangeEval"));
    }
}
