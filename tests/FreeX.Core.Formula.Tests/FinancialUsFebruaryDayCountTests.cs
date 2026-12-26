namespace FreeX.Core.Formula.Tests;

public partial class PhaseCFinancialTests
{
    // Excel's US basis treats a February month-end start as day 30.
    [Theory]
    [InlineData("PRICEDISC(DATE(2024,2,29),DATE(2024,3,31),0.1,100,0)", 100 * (1 - 0.1 * 31 / 360))]
    [InlineData("DISC(DATE(2024,2,29),DATE(2024,3,31),90,100,0)", 36.0 / 31)]
    [InlineData("INTRATE(DATE(2024,2,29),DATE(2024,3,31),90,100,0)", 40.0 / 31)]
    [InlineData("RECEIVED(DATE(2024,2,29),DATE(2024,3,31),90,0.1,0)", 90 / (1 - 0.1 * 31 / 360))]
    public void FinancialUsBasis_FebruaryMonthEnd_MatchesExcel(string formula, double expected)
        => Assert.Equal(expected, Calc(formula), 10);
}
