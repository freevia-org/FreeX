using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public partial class PhaseCFinancialTests
{
    [Theory]
    [InlineData("DB(100,10,0.5,0.1)", 99)]
    [InlineData("DB(100,10,0.5,0.5,6)", 49.5)]
    [InlineData("DB(100,10,0.9,0.9)", 92.3)]
    public void Db_SubyearLifeAndFractionalFirstPeriod_MatchesExcel(string formula, double expected)
        => Calc(formula).Should().BeApproximately(expected, 1e-10);

    [Theory]
    [InlineData("DB(100,10,0,0.1)")]
    [InlineData("DB(100,10,0.5,0)")]
    [InlineData("DB(100,10,0.5,0.5,0.5)")]
    public void Db_SubyearLifeInvalidArguments_ReturnNum(string formula)
        => CalcError(formula).Should().Be("#NUM!");
}
