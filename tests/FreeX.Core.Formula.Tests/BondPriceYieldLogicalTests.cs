namespace FreeX.Core.Formula.Tests;

public partial class PhaseCFinancialTests
{
    [Theory]
    [InlineData("PRICE(TRUE,45365,0.05,0.04,100,2,0)")]
    [InlineData("PRICE(45000,45365,TRUE,0.04,100,2,0)")]
    [InlineData("PRICE(45000,45365,0.05,TRUE,100,2,0)")]
    [InlineData("PRICE(45000,45365,0.05,0.04,TRUE,2,0)")]
    [InlineData("PRICE(45000,45365,0.05,0.04,100,TRUE,0)")]
    [InlineData("PRICE(45000,45365,0.05,0.04,100,2,TRUE)")]
    [InlineData("YIELD(45000,45365,0.05,100,100,TRUE,0)")]
    [InlineData("YIELD(45000,45365,0.05,TRUE,100,2,0)")]
    public void BondPriceYield_LogicalArgument_ReturnsValueError(string formula)
        => Assert.Equal("#VALUE!", CalcError(formula));
}
