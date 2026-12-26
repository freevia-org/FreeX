using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public partial class PhaseCFinancialTests
{
    [Theory]
    [InlineData("CUMIPMT(1E-20,5,10000,1,1,0)")]
    [InlineData("CUMIPMT(1E-20,5,10000,1,5,0)")]
    [InlineData("CUMIPMT(1E-20,5,10000,1,5,1)")]
    public void Cumloan_RoundedGrowthBase_InterestMatchesExcel(string formula)
        => Calc(formula).Should().Be(0);

    [Theory]
    [InlineData("CUMPRINC(1E-20,5,10000,1,5,0)", -10000)]
    [InlineData("CUMPRINC(1E-20,5,10000,2,3,1)", -4000)]
    public void Cumloan_RoundedGrowthBase_PrincipalMatchesExcel(string formula, double expected)
        => Calc(formula).Should().Be(expected);
}
