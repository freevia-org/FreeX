using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class ModQuotientLimitTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=MOD(1125900000000,1)")]
    [InlineData("=MOD(-1125900000000,1)")]
    [InlineData("=MOD(1125900000000,-1)")]
    [InlineData("=MOD(1,2^-41)")]
    [InlineData("=MOD(1E20,3)")]
    [InlineData("=MOD(1E300,1E-300)")]
    public void QuotientAtOrAboveExcelLimit_ReturnsNum(string formula)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("=MOD(1125899999999.5,1)", 0.5)]
    [InlineData("=MOD(-1125899999999.5,1)", 0.5)]
    [InlineData("=MOD(2^40,1)", 0)]
    [InlineData("=MOD(0,1E-300)", 0)]
    [InlineData("=MOD(1E-300,1E-300)", 0)]
    public void QuotientBelowExcelLimit_RemainsValid(string formula, double expected)
    {
        _eval.Evaluate(formula, MakeSheet()).Should().Be(new NumberValue(expected));
    }

    private static Sheet MakeSheet() => new Sheet(SheetId.New(), "S");
}
