namespace FreeX.Core.Formula.Tests;

public partial class PhaseCFinancialTests
{
    [Theory]
    [InlineData("DOLLARDE(TRUE,16)")]
    [InlineData("DOLLARDE(1.02,TRUE)")]
    [InlineData("DOLLARDE(1.02,FALSE)")]
    [InlineData("DOLLARFR(TRUE,16)")]
    [InlineData("DOLLARFR(1.125,TRUE)")]
    [InlineData("DOLLARFR(1.125,FALSE)")]
    public void DollarConversions_LogicalArgument_ReturnsValueError(string formula)
        => Assert.Equal("#VALUE!", CalcError(formula));
}
