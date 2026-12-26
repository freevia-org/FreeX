using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Theory]
    [InlineData("=PERCENTRANK.EXC(A1,1)")]
    [InlineData("=PERCENTRANK.EXC(A1:A1,1)")]
    [InlineData("=PERCENTRANK.EXC(1,1)")]
    public void PercentRankExc_MatchingSingletonReturnsOne(string formula)
    {
        var sheet = MakeSheet((1, 1, new NumberValue(1)));
        _eval.Evaluate(formula, sheet).Should().Be(new NumberValue(1));
        _eval.Evaluate("=PERCENTRANK.EXC(A1,2)", sheet).Should().Be(ErrorValue.NA);
    }

    [Theory]
    [InlineData("=PERCENTRANK.INC(A1:A3,2,309)")]
    [InlineData("=PERCENTRANK.EXC(A1:A3,2,309)")]
    [InlineData("=PERCENTRANK.INC(A1:A3,2,1E10)")]
    public void PercentRank_OverflowingSignificanceFactorReturnsDivisionError(string formula)
    {
        var sheet = MakeSheet((1, 1, new NumberValue(1)), (2, 1, new NumberValue(2)), (3, 1, new NumberValue(3)));
        _eval.Evaluate(formula, sheet).Should().Be(ErrorValue.DivByZero);
    }
}
