using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class RoundSmallMagnitudeTests
{
    private readonly FormulaEvaluator _evaluator = new();
    private readonly Sheet _sheet = new(SheetId.New(), "Sheet1");

    [Theory]
    [InlineData("=ROUND(1.234E-16,17)", 1.2E-16)]
    [InlineData("=ROUND(-1.25E-16,17)", -1.3E-16)]
    [InlineData("=ROUNDDOWN(-1.234E-16,17)", -1.2E-16)]
    [InlineData("=TRUNC(1.234E-16,17)", 1.2E-16)]
    [InlineData("=ROUNDUP(-1.234E-16,17)", -1.3E-16)]
    [InlineData("=ROUND(1.234E-20,17)", 0)]
    [InlineData("=ROUNDUP(1.234E-20,17)", 1E-17)]
    [InlineData("=ROUND(123.456,17)", 123.456)]
    public void RoundsAtTheRequestedDecimalPlace(string formula, double expected) =>
        _evaluator.Evaluate(formula, _sheet).Should().Be(new NumberValue(expected));
}
