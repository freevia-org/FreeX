namespace FreeX.Core.Formula.Tests;

public partial class PhaseCFinancialTests
{
    // Excel rejects logical arguments for both rate-conversion functions.
    [Theory]
    [InlineData("EFFECT(TRUE,12)")]
    [InlineData("EFFECT(0.05,TRUE)")]
    [InlineData("NOMINAL(TRUE,12)")]
    [InlineData("NOMINAL(0.05,FALSE)")]
    public void RateConversions_LogicalArguments_ReturnValueError(string formula)
        => Assert.Equal("#VALUE!", CalcError(formula));
}
