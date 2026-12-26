using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Theory]
    [InlineData("=INDEX(MINVERSE({1,0;0,1E-15}),2,2)", 1E15)]
    [InlineData("=INDEX(MINVERSE({1E-15,0;0,1}),1,1)", 1E15)]
    [InlineData("=INDEX(MINVERSE({1,0;0,1E-300}),2,2)", 1E300)]
    public void Minverse_NonzeroSmallPivotsRemainInvertible(string formula, double expected)
    {
        var result = _eval.Evaluate(formula, MakeSheet()).Should().BeOfType<NumberValue>().Subject;
        (result.Value / expected).Should().BeApproximately(1, 1E-12);
    }

    [Fact]
    public void Minverse_ExactZeroPivotStillReturnsNum()
    {
        _eval.Evaluate("=MINVERSE({1,2;2,4})", MakeSheet()).Should().Be(ErrorValue.Num);
    }
}
