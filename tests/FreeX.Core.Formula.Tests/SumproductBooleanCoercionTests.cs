using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// SUMPRODUCT and logical entries. Measured against Excel 16.0.20625 through COM: SUMPRODUCT treats a logical array
/// entry as a non-numeric 0 -- SUMPRODUCT(A1:A6=1) is 0 and SUMPRODUCT({1,TRUE,3},{1,1,1}) is 4 -- exactly like text.
/// The counting/summing idiom needs the double negation or a multiplication that turns the logicals into numbers
/// first: SUMPRODUCT(--(A1:A3=1)) and SUMPRODUCT((A1:A3=1)*B1:B3). (An earlier round of this file pinned the opposite,
/// 1/0 coercion, without an Excel measurement.)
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

    // (1) The exact failure scenario from the finding: a boolean array term
    // must multiply as 1/0, not 0.
    [Fact]
    public void Sumproduct_BooleanArrayTerm_IsZeroLikeText()
    {
        var sheet = MakeSheet(
            (1, 1, new NumberValue(1)), (1, 2, new BoolValue(true)),
            (2, 1, new NumberValue(2)), (2, 2, new BoolValue(false)),
            (3, 1, new NumberValue(3)), (3, 2, new BoolValue(true)));

        // The logical entries are non-numeric, so every product has a 0 factor.
        _eval.Evaluate("=SUMPRODUCT(A1:A3,B1:B3)", sheet).Should().Be(new NumberValue(0));
        // Coerced to numbers first, they count as 1/0.
        _eval.Evaluate("=SUMPRODUCT(A1:A3,--B1:B3)", sheet).Should().Be(new NumberValue(4));
    }

    // (2) A lone boolean array (the SUMPRODUCT((range=criteria)) counting idiom)
    // must sum TRUE as 1.
    [Fact]
    public void Sumproduct_SingleBooleanArray_IsZeroUnlessCoerced()
    {
        var sheet = MakeSheet(
            (1, 1, new BoolValue(true)),
            (2, 1, new BoolValue(false)),
            (3, 1, new BoolValue(true)));

        _eval.Evaluate("=SUMPRODUCT(A1:A3)", sheet).Should().Be(new NumberValue(0));
        _eval.Evaluate("=SUMPRODUCT(--A1:A3)", sheet).Should().Be(new NumberValue(2));
    }

    // (3) The classic COUNTIF-via-SUMPRODUCT idiom: (A1:A3=1)*1 must still count
    // correctly (comparison array is multiplied by literal 1, not booleans
    // directly — this is the sibling no-regression case that already worked).
    [Fact]
    public void Sumproduct_ComparisonTimesOneIdiom_StillCounts()
    {
        var sheet = MakeSheet(
            (1, 1, new NumberValue(1)),
            (2, 1, new NumberValue(2)),
            (3, 1, new NumberValue(1)));

        _eval.Evaluate("=SUMPRODUCT((A1:A3=1)*1)", sheet).Should().Be(new NumberValue(2));
    }

    // (4) Non-numeric text within an array term still coerces to 0 (Excel's
    // SUMPRODUCT treats text as 0, just like logical entries).
    [Fact]
    public void Sumproduct_TextArrayTerm_CoercesToZero()
    {
        var sheet = MakeSheet(
            (1, 1, new NumberValue(1)), (1, 2, new TextValue("x")),
            (2, 1, new NumberValue(2)), (2, 2, new NumberValue(5)),
            (3, 1, new NumberValue(3)), (3, 2, new TextValue("y")));

        // 1*0 + 2*5 + 3*0 = 10
        _eval.Evaluate("=SUMPRODUCT(A1:A3,B1:B3)", sheet).Should().Be(new NumberValue(10));
    }
}
