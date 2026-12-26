using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class PercentRankEmptyDatasetTests
{
    private readonly FormulaEvaluator _evaluator = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Data");

    [Theory]
    [InlineData("=PERCENTRANK.INC(A1:A3,0)")]
    [InlineData("=PERCENTRANK.EXC(A1:A3,0)")]
    [InlineData("=PERCENTRANK(A1:A3,0)")]
    public void EmptyNumericDatasetReturnsNum(string formula)
    {
        _sheet.SetCell(new CellAddress(_sheet.Id, 2, 1), new TextValue("text"));
        _sheet.SetCell(new CellAddress(_sheet.Id, 3, 1), new BoolValue(true));

        Assert.Equal(ErrorValue.Num, _evaluator.Evaluate(formula, _sheet));
    }

    [Theory]
    [InlineData("=PERCENTRANK.INC(A1:A3,0)")]
    [InlineData("=PERCENTRANK.EXC(A1:A3,0)")]
    public void ValueOutsideNonemptyDatasetStillReturnsNa(string formula)
    {
        _sheet.SetCell(new CellAddress(_sheet.Id, 2, 1), new NumberValue(1));
        Assert.Equal(ErrorValue.NA, _evaluator.Evaluate(formula, _sheet));
    }
}
