namespace FreeX.Core.Formula.Tests;

public partial class PhaseCFinancialTests
{
    [Theory]
    [InlineData("NPER(1E-20,-100,1000)")]
    [InlineData("NPER(-1E-20,-100,1000)")]
    [InlineData("NPER(1E-20,0,0,0)")]
    [InlineData("NPER(1E-20,1E-30,1000,1000)")]
    public void Nper_RoundedGrowthBase_ReturnsDivisionError(string formula)
        => Assert.Equal("#DIV/0!", CalcError(formula));
}
