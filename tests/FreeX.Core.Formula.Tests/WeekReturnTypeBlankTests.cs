using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class WeekReturnTypeBlankTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=WEEKDAY(45000)", 4)]
    [InlineData("=WEEKDAY(45000,1)", 4)]
    [InlineData("=WEEKNUM(45000)", 11)]
    [InlineData("=WEEKNUM(45000,)", 11)]
    [InlineData("=WEEKNUM(45000,1)", 11)]
    public void DefaultOrExplicitValidReturnType_MatchesExcel(string formula, double expected)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(new NumberValue(expected));
    }

    [Theory]
    [InlineData("=WEEKDAY(45000,)")]
    [InlineData("=WEEKDAY(45000,B1)")]
    [InlineData("=WEEKDAY(45000,0)")]
    [InlineData("=WEEKNUM(45000,B1)")]
    [InlineData("=WEEKNUM(45000,0)")]
    public void BlankReferenceOrInvalidReturnType_ReturnsNum(string formula)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(ErrorValue.Num);
    }

    private static Sheet MakeSheet() => new Sheet(SheetId.New(), "S");
}
