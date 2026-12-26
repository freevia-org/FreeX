using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public partial class FunctionLibraryTests
{
    [Theory]
    [InlineData("=MDETERM({1,0;0,1E-301})", 1E-301)]
    [InlineData("=MDETERM({1E-301,0;0,1})", 1E-301)]
    [InlineData("=MDETERM({1,0;0,1E-307})", 1E-307)]
    public void Mdeterm_SmallNonzeroPivotsDoNotMeanSingular(string formula, double expected)
    {
        var result = _eval.Evaluate(formula, MakeSheet()).Should().BeOfType<NumberValue>().Subject;
        (result.Value / expected).Should().BeApproximately(1, 1E-12);
    }

    [Fact]
    public void Mdeterm_ExactZeroPivotReturnsZero()
    {
        _eval.Evaluate("=MDETERM({1,2;2,4})", MakeSheet()).Should().Be(new NumberValue(0));
    }
}
