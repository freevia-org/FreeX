using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public partial class PhaseCFinancialTests
{
    [Theory]
    [InlineData("DB(100,10,0.5,1,1)", 83.263125)]
    [InlineData("DB(100,10,0.5,1,6)", 24.9975)]
    [InlineData("DB(100,10,0.5,1.5,6)", 24.9975)]
    [InlineData("DB(100,10,0.5,0.5,6)", 49.5)]
    public void Db_SubyearLifePartialYear_MatchesExcel(string formula, double expected)
        => Calc(formula).Should().BeApproximately(expected, 1e-10);
}
