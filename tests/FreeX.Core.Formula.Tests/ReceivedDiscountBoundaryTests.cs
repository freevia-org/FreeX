namespace FreeX.Core.Formula.Tests;

public partial class PhaseCFinancialTests
{
    [Theory]
    [InlineData("RECEIVED(45000,45365,1000,1,3)")]
    [InlineData("RECEIVED(45000,45365,1000,1.1,3)")]
    [InlineData("RECEIVED(45000,45730,1000,0.6,3)")]
    public void Received_NonpositiveDiscountDenominator_ReturnsNum(string formula)
        => Assert.Equal("#NUM!", CalcError(formula));

    [Fact]
    public void Received_SmallPositiveDiscountDenominator_RemainsFinite()
        => Assert.True(Calc("RECEIVED(45000,45365,1000,0.999999999999999,3)") > 1e17);

    [Fact]
    public void Received_PositiveDiscountDenominator_ReturnsAmount()
        => Assert.Equal(2000, Calc("RECEIVED(45000,45365,1000,0.5,3)"));
}
