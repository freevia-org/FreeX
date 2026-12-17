using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class RoundingDecimalOverflowTests
{
    private readonly FormulaEvaluator _eval = new();
    private readonly Sheet _sheet = new(SheetId.New(), "S");

    [Theory]
    [InlineData("=ROUNDUP(1E28,1)", 1e28)]
    [InlineData("=ROUNDUP(-1E28,1)", -1e28)]
    [InlineData("=ROUNDDOWN(1E28,1)", 1e28)]
    [InlineData("=ROUNDDOWN(-1E28,1)", -1e28)]
    [InlineData("=TRUNC(1E28,1)", 1e28)]
    [InlineData("=TRUNC(-1E28,1)", -1e28)]
    [InlineData("=ROUNDUP(7E28,-28)", 7e28)]
    [InlineData("=ROUNDUP(7.1E28,-28)", 8e28)]
    [InlineData("=ROUNDUP(-7.1E28,-28)", -8e28)]
    [InlineData("=ROUND(7.5E28,-28)", 8e28)]
    [InlineData("=ROUND(-7.5E28,-28)", -8e28)]
    [InlineData("=ROUNDDOWN(7.5E28,-28)", 7e28)]
    [InlineData("=TRUNC(-7.5E28,-28)", -7e28)]
    [InlineData("=ROUNDUP(1E100,-99)", 1e100)]
    [InlineData("=ROUNDDOWN(-1.25E100,-99)", -1.2e100)]
    [InlineData("=TRUNC(1.25E100,-99)", 1.2e100)]
    public void LargeFiniteInputsRemainFinite(string formula, double expected)
    {
        var result = _eval.Evaluate(formula, _sheet).Should().BeOfType<NumberValue>().Subject;
        result.Value.Should().BeApproximately(expected, Math.Abs(expected) * 1e-14);
    }

    [Theory]
    [InlineData("=ROUNDUP(1.01,1)", 1.1)]
    [InlineData("=ROUNDUP(-1.01,1)", -1.1)]
    [InlineData("=ROUNDDOWN(1.29,1)", 1.2)]
    [InlineData("=TRUNC(-1.29,1)", -1.2)]
    public void OrdinaryDecimalRoundingRemainsUnchanged(string formula, double expected)
    {
        _eval.Evaluate(formula, _sheet).Should().Be(new NumberValue(expected));
    }
}
