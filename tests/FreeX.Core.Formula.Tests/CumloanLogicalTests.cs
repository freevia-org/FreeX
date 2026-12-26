namespace FreeX.Core.Formula.Tests;

public partial class PhaseCFinancialTests
{
    [Theory]
    [InlineData("CUMIPMT(TRUE,5,10000,1,5,0)")]
    [InlineData("CUMIPMT(0.05,TRUE,10000,1,1,0)")]
    [InlineData("CUMIPMT(0.05,5,TRUE,1,5,0)")]
    [InlineData("CUMIPMT(0.05,5,10000,TRUE,5,0)")]
    [InlineData("CUMIPMT(0.05,5,10000,1,TRUE,0)")]
    [InlineData("CUMPRINC(TRUE,5,10000,1,5,0)")]
    [InlineData("CUMPRINC(0.05,TRUE,10000,1,1,0)")]
    [InlineData("CUMPRINC(0.05,5,TRUE,1,5,0)")]
    [InlineData("CUMPRINC(0.05,5,10000,TRUE,5,0)")]
    [InlineData("CUMPRINC(0.05,5,10000,1,TRUE,0)")]
    public void Cumloan_LogicalArgument_ReturnsValueError(string formula)
        => Assert.Equal("#VALUE!", CalcError(formula));
}
