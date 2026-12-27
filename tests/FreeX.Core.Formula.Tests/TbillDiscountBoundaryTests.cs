namespace FreeX.Core.Formula.Tests;

public partial class PhaseCFinancialTests
{
    [Theory]
    [InlineData("TBILLEQ(45000,45030,1)", 365.0 / 330)]
    [InlineData("TBILLEQ(45000,45030,12)", 0)]
    [InlineData("TBILLPRICE(45000,45030,12)", 0)]
    [InlineData("TBILLPRICE(45000,45030,1.1)", 100 * (1 - 1.1 * 30 / 360))]
    public void Tbill_ZeroOrHighDiscount_MatchesExcel(string formula, double expected)
        => Assert.Equal(expected, Calc(formula), 10);

    [Theory]
    [InlineData("TBILLEQ(45000,45030,13)")]
    [InlineData("TBILLPRICE(45000,45030,13)")]
    [InlineData("TBILLEQ(45000,45365,1)")]
    public void Tbill_NegativePrice_ReturnsNum(string formula)
        => Assert.Equal("#NUM!", CalcError(formula));
}
