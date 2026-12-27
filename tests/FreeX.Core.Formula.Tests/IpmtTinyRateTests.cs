using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public partial class PhaseCFinancialTests
{
    [Theory]
    [InlineData("IPMT(1E-15,1,5,10000)", -1e-11)]
    [InlineData("IPMT(1E-15,2,5,10000)", -8e-12)]
    [InlineData("IPMT(-1E-15,2,5,10000)", 8e-12)]
    [InlineData("IPMT(1E-20,2,5,10000,0,1)", -8e-17)]
    public void Ipmt_TinyNonzeroRate_PreservesInterest(string formula, double expected)
        => Calc(formula).Should().BeApproximately(expected, Math.Abs(expected) * 1e-12);

    [Fact]
    public void Ipmt_TinyRateAnnuityDueFirstPayment_HasNoInterest()
        => Calc("IPMT(1E-20,1,5,10000,0,1)").Should().Be(0);
}
