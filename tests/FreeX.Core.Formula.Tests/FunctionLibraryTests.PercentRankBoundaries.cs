using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Theory]
    [InlineData("=QUARTILE(A1:A2,-0.5)")]
    [InlineData("=QUARTILE.INC(TRANSPOSE(A1:A2),5)")]
    [InlineData("=QUARTILE.EXC(TRANSPOSE(A1:A2),0)")]
    public void Quartile_SampleErrorPrecedesOutOfDomainSelector(string formula)
    {
        // Excel 16.0.20527 coerces the selector first, then reads sample errors,
        // then checks the selector domain.
        var sheet = MakeSheet((1, 1, new NumberValue(1)), (2, 1, ErrorValue.NA));
        _eval.Evaluate(formula, sheet).Should().Be(ErrorValue.NA);
        _eval.Evaluate("=QUARTILE.INC(TRANSPOSE(A1:A2),\"invalid\")", sheet).Should().Be(ErrorValue.Value);
        _eval.Evaluate("=QUARTILE.EXC(TRANSPOSE(A1:A2),\"invalid\")", sheet).Should().Be(ErrorValue.Value);
    }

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
    [InlineData("=PERCENTRANK.EXC(A1,1,0)")]
    [InlineData("=PERCENTRANK.EXC(A1:A1,1,-1)")]
    [InlineData("=PERCENTRANK.EXC(1,1,B1)")]
    public void PercentRankExc_MatchingSingletonIgnoresInvalidSignificance(string formula)
    {
        // Excel 16.0.20527.20088 returns 1 for a matching singleton before
        // validating significance. A non-singleton still rejects zero.
        var sheet = MakeSheet((1, 1, new NumberValue(1)), (2, 1, new NumberValue(2)));
        _eval.Evaluate(formula, sheet).Should().Be(new NumberValue(1));
        _eval.Evaluate("=PERCENTRANK.EXC(A1:A2,1,0)", sheet).Should().Be(ErrorValue.Num);
        _eval.Evaluate("=PERCENTRANK.EXC(A1,2,0)", sheet).Should().Be(ErrorValue.Num);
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
