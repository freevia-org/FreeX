using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Excel treats logical entries in SUMPRODUCT arrays as zero. Arithmetic
/// operators, including double unary, explicitly convert them to numbers.
/// </summary>
public class SumproductBooleanCoercionTests
{
    private readonly FormulaEvaluator _eval = new();

    private static Sheet MakeSheet(params (int row, int col, ScalarValue val)[] cells)
    {
        var sheet = new Sheet(SheetId.New(), "S");
        foreach (var (r, c, v) in cells)
            sheet.SetCell(new CellAddress(sheet.Id, (uint)r, (uint)c), v);
        return sheet;
    }

    [Fact]
    public void Sumproduct_LogicalRangeEntries_AreZero()
    {
        var sheet = MakeSheet(
            (1, 1, new NumberValue(1)), (1, 2, new BoolValue(true)),
            (2, 1, new NumberValue(2)), (2, 2, new BoolValue(false)),
            (3, 1, new NumberValue(3)), (3, 2, new BoolValue(true)));

        _eval.Evaluate("=SUMPRODUCT(A1:A3,B1:B3)", sheet).Should().Be(new NumberValue(0));
        _eval.Evaluate("=SUMPRODUCT(B1:B3)", sheet).Should().Be(new NumberValue(0));
        _eval.Evaluate("=SUMPRODUCT(A1:A3,--B1:B3)", sheet).Should().Be(new NumberValue(4));
    }

    [Fact]
    public void Sumproduct_LogicalArrayConstants_AreZeroUntilCoerced()
    {
        var sheet = MakeSheet();

        _eval.Evaluate("=SUMPRODUCT({1,2,3},{TRUE,FALSE,TRUE})", sheet).Should().Be(new NumberValue(0));
        _eval.Evaluate("=SUMPRODUCT({1,2,3},--{TRUE,FALSE,TRUE})", sheet).Should().Be(new NumberValue(4));
    }

    [Fact]
    public void Sumproduct_DirectLogicalScalar_IsZeroUntilCoerced()
    {
        _eval.Evaluate("=SUMPRODUCT(TRUE,2)", MakeSheet()).Should().Be(new NumberValue(0));
        _eval.Evaluate("=SUMPRODUCT(--TRUE,2)", MakeSheet()).Should().Be(new NumberValue(2));
    }

    [Fact]
    public void Sumproduct_ComparisonArrays_RequireNumericCoercion()
    {
        var sheet = MakeSheet(
            (1, 1, new NumberValue(1)), (1, 2, new NumberValue(10)),
            (2, 1, new NumberValue(2)), (2, 2, new NumberValue(20)),
            (3, 1, new NumberValue(1)), (3, 2, new NumberValue(30)));

        _eval.Evaluate("=SUMPRODUCT((A1:A3=1),B1:B3)", sheet).Should().Be(new NumberValue(0));
        _eval.Evaluate("=SUMPRODUCT(--(A1:A3=1),B1:B3)", sheet).Should().Be(new NumberValue(40));
        _eval.Evaluate("=SUMPRODUCT((A1:A3=1)*B1:B3)", sheet).Should().Be(new NumberValue(40));
    }

    [Fact]
    public void Sumproduct_TextEntries_AreZeroAndErrorsStillPropagate()
    {
        var sheet = MakeSheet(
            (1, 1, new NumberValue(1)), (1, 2, new TextValue("x")),
            (2, 1, new NumberValue(2)), (2, 2, new NumberValue(5)),
            (3, 1, new NumberValue(3)), (3, 2, new TextValue("y")));

        _eval.Evaluate("=SUMPRODUCT(A1:A3,B1:B3)", sheet).Should().Be(new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), ErrorValue.NA);
        _eval.Evaluate("=SUMPRODUCT(A1:A3,B1:B3)", sheet).Should().Be(ErrorValue.NA);
    }
}
