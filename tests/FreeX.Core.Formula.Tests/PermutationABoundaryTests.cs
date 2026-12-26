using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class PermutationABoundaryTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=PERMUTATIONA(2147483647,0)")]
    [InlineData("=PERMUTATIONA(2147483647,1)")]
    [InlineData("=PERMUTATIONA(2147483648,1)")]
    [InlineData("=PERMUTATIONA(0,2147483647)")]
    [InlineData("=PERMUTATIONA(1,2147483647)")]
    [InlineData("=PERMUTATIONA(2,2147483648)")]
    public void EitherArgumentAtInt32Limit_ReturnsNum(string formula)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("=PERMUTATIONA(1,2147483646)", 1d)]
    [InlineData("=PERMUTATIONA(0,2147483646)", 0d)]
    [InlineData("=PERMUTATIONA(2147483646,0)", 1d)]
    [InlineData("=PERMUTATIONA(2147483646,1)", 2147483646d)]
    [InlineData("=PERMUTATIONA(2147483646.9,1)", 2147483646d)]
    [InlineData("=PERMUTATIONA(2,3)", 8d)]
    public void TruncatedArgumentsBelowLimit_RemainValid(string formula, double expected)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(new NumberValue(expected));
    }

    private static Sheet MakeSheet() => new Sheet(SheetId.New(), "S");
}
