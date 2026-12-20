using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class LargeDirectRankTests
{
    private readonly FormulaEvaluator _evaluator = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Data");

    public LargeDirectRankTests()
    {
        _sheet.SetCell(new CellAddress(_sheet.Id, 1, 1), new NumberValue(10));
        _sheet.SetCell(new CellAddress(_sheet.Id, 2, 1), new NumberValue(20));
        _sheet.SetCell(new CellAddress(_sheet.Id, 3, 1), new NumberValue(30));
    }

    [Theory]
    [InlineData("=LARGE(A1:A3,1.9)", "=LARGE({10,20,30},1.9)", 20)]
    [InlineData("=LARGE(A1:A3,2.1)", "=LARGE({10,20,30},2.1)", 10)]
    [InlineData("=LARGE(A1:A3,1)", "=LARGE({10,20,30},1)", 30)]
    public void DirectRangeRoundsFractionalRankUpLikeArray(string direct, string array, double expected)
    {
        var result = new NumberValue(expected);
        Assert.Equal(result, _evaluator.Evaluate(array, _sheet));
        Assert.Equal(result, _evaluator.Evaluate(direct, _sheet));
    }

    [Theory]
    [InlineData("=LARGE(A1:A3,0)")]
    [InlineData("=LARGE(A1:A3,3.1)")]
    [InlineData("=LARGE(A1:A3,1E20)")]
    public void RankOutsideAvailableNumbersReturnsNum(string formula) =>
        Assert.Equal(ErrorValue.Num, _evaluator.Evaluate(formula, _sheet));
}
