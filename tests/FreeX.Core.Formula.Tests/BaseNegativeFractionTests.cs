using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class BaseNegativeFractionTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=BASE(-0.5,2)")]
    [InlineData("=BASE(-0.01,36)")]
    [InlineData("=BASE(10,2,-0.5)")]
    [InlineData("=BASE(10,2,-0.01)")]
    public void NegativeFractionBeforeTruncation_ReturnsNum(string formula)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("=BASE(0.5,2)", "0")]
    [InlineData("=BASE(10.9,2.9,4.9)", "1010")]
    [InlineData("=BASE(10,2,0.5)", "1010")]
    [InlineData("=BASE(10,2,5.9)", "01010")]
    public void NonnegativeFractions_TruncateNormally(string formula, string expected)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(new TextValue(expected));
    }

    private static Sheet MakeSheet() => new Sheet(SheetId.New(), "S");
}
