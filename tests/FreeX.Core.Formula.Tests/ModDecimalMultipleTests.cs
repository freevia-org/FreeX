using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class ModDecimalMultipleTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=MOD(0.3,0.1)", 0)]
    [InlineData("=MOD(-0.3,0.1)", 0)]
    [InlineData("=MOD(0.3,-0.1)", 0)]
    [InlineData("=MOD(-0.3,-0.1)", 0)]
    [InlineData("=MOD(0.35,0.1)", 0.05)]
    [InlineData("=MOD(-0.35,0.1)", 0.05)]
    [InlineData("=MOD(0.35,-0.1)", -0.05)]
    [InlineData("=MOD(-0.35,-0.1)", -0.05)]
    public void DecimalOperands_UseExcelMultiplePrecision(string formula, double expected)
    {
        var sheet = new Sheet(SheetId.New(), "S");
        _eval.Evaluate(formula, sheet).Should().Be(new NumberValue(expected));
    }
}
