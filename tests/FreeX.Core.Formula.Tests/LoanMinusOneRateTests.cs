using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class LoanMinusOneRateTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=PV(-1,0,-100,20)")]
    [InlineData("=FV(-1,0,-100,20)")]
    [InlineData("=PV(-1,0,0,0)")]
    [InlineData("=FV(-1,0,0,0)")]
    public void MinusOneRateAndZeroPeriods_ReturnsNum(string formula)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("=PV(-1,5,-100,20)")]
    [InlineData("=PV(-1,-0.5,-100,20)")]
    [InlineData("=PV(-1,0.5,-100,20)")]
    [InlineData("=FV(-1,-0.5,-100,20)")]
    [InlineData("=FV(-1,-5,-100,20)")]
    public void MinusOneRateSingularPeriods_ReturnsDivByZero(string formula)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(ErrorValue.DivByZero);
    }

    [Theory]
    [InlineData("=FV(-1,5,-100,20)", 100d)]
    [InlineData("=FV(-1,5,-100,20,1)", 0d)]
    [InlineData("=FV(-1,0.5,-100,20)", 100d)]
    [InlineData("=PV(-2,0,-100,20)", -20d)]
    [InlineData("=FV(-2,0,-100,20)", -20d)]
    public void OtherMinusOneRateCasesAndNeighboringRate_RemainValid(string formula, double expected)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(new NumberValue(expected));
    }

    private static Sheet MakeSheet() => new Sheet(SheetId.New(), "S");
}
