using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class ModernApproximateLookupParityTests
{
    private readonly FormulaEvaluator _evaluator = new();

    private static Sheet MakeSheet()
    {
        var sheet = new Sheet(SheetId.New(), "S");
        ScalarValue[] values =
        [
            new NumberValue(1), ErrorValue.DivByZero, ErrorValue.NA,
            new NumberValue(3), new TextValue("a"), new BoolValue(true)
        ];
        for (uint row = 1; row <= values.Length; row++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, row, 1), values[row - 1]);
            sheet.SetCell(new CellAddress(sheet.Id, row, 2), new NumberValue(row * 10));
        }
        return sheet;
    }

    // Results checked in Excel 16.0. Test both direct and wrapped ranges.
    [Theory]
    [InlineData("=XMATCH(2,A1:A6,1,1)", 4)]
    [InlineData("=XMATCH(2,IF(TRUE,A1:A6),1,1)", 4)]
    [InlineData("=XMATCH(2,A1:A6,1,-1)", 4)]
    [InlineData("=XMATCH(4,A1:A6,1,1)", 5)]
    [InlineData("=XMATCH(4,IF(TRUE,A1:A6),1,-1)", 5)]
    [InlineData("=XMATCH(4,A1:A6,-1,1)", 4)]
    [InlineData("=XMATCH(FALSE,A1:A6,-1,1)", 5)]
    [InlineData("=XLOOKUP(4,A1:A6,B1:B6,\"NF\",1,1)", 50)]
    [InlineData("=XLOOKUP(2,IF(TRUE,A1:A6),IF(TRUE,B1:B6),\"NF\",1,-1)", 40)]
    public void ApproximateLookupSkipsErrorsAndUsesCrossTypeOrdering(string formula, double expected) =>
        _evaluator.Evaluate(formula, MakeSheet()).Should().Be(new NumberValue(expected));
}
