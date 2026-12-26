namespace FreeX.Core.Formula.Tests;

public partial class PhaseCFinancialTests
{
    [Theory]
    [InlineData("IPMT(-1,1,5,10000)")]
    [InlineData("IPMT(-1,2,5,10000,0,1)")]
    [InlineData("IPMT(-2,1.5,5,10000,0,1)")]
    [InlineData("PPMT(-1,1,5,10000,0,1)")]
    [InlineData("PPMT(-2,2,5,10000)")]
    public void LoanBreakdown_InvalidRate_ReturnsNum(string formula)
        => Assert.Equal("#NUM!", CalcError(formula));

    [Theory]
    [InlineData("IPMT(-1,1,5,10000,0,1)")]
    [InlineData("IPMT(-2,1,5,10000,0,1)")]
    public void Ipmt_InvalidRateFirstAnnuityDue_ReturnsZero(string formula)
        => Assert.Equal(0, Calc(formula));
}
