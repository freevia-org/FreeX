using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class NperSmallPaymentTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=NPER(0,-1E-12,1E-10)", 100d)]
    [InlineData("=NPER(0,-1E-12,1)", 1e12)]
    [InlineData("=NPER(0,-1E-15,1E-15)", 1d)]
    [InlineData("=NPER(0,1E-11,0,1)", -1e11)]
    public void ZeroRateWithSmallNonzeroPayment_MatchesExcel(string formula, double expected)
    {
        var result = _eval.Evaluate(formula, MakeSheet()).Should().BeOfType<NumberValue>().Subject;
        result.Value.Should().BeApproximately(expected, Math.Abs(expected) * 1e-14);
    }

    [Fact]
    public void ZeroRateAndZeroPayment_RemainsDivByZero()
    {
        _eval.Evaluate("=NPER(0,0,1)", MakeSheet()).Should().Be(ErrorValue.DivByZero);
    }

    private static Sheet MakeSheet() => new Sheet(SheetId.New(), "S");
}
