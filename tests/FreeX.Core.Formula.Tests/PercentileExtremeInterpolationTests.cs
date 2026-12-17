using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class PercentileExtremeInterpolationTests
{
    private readonly FormulaEvaluator _eval = new();
    private readonly Sheet _sheet = new(SheetId.New(), "S");

    [Theory]
    [InlineData("=PERCENTILE.INC({-9E307,9E307},0)", -9e307)]
    [InlineData("=PERCENTILE.INC({-9E307,9E307},1)", 9e307)]
    [InlineData("=PERCENTILE.INC({-9E307,9E307},0.25)", -4.5e307)]
    [InlineData("=PERCENTILE.INC({-9E307,9E307},0.5)", 0)]
    [InlineData("=PERCENTILE.EXC({-9E307,0,9E307},0.25)", -9e307)]
    [InlineData("=PERCENTILE.EXC({-9E307,0,9E307},0.75)", 9e307)]
    [InlineData("=PERCENTILE.EXC({-9E307,9E307},0.5)", 0)]
    [InlineData("=QUARTILE.INC({-9E307,9E307},0)", -9e307)]
    [InlineData("=QUARTILE.INC({-9E307,9E307},1)", -4.5e307)]
    [InlineData("=QUARTILE.EXC({-9E307,0,9E307},1)", -9e307)]
    [InlineData("=QUARTILE.EXC({-9E307,0,9E307},3)", 9e307)]
    [InlineData("=QUARTILE.EXC({-9E307,9E307},2)", 0)]
    public void ExtremeEndpointsAndInterpolationRemainFinite(string formula, double expected)
    {
        var result = _eval.Evaluate(formula, _sheet).Should().BeOfType<NumberValue>().Subject;
        result.Value.Should().BeApproximately(expected, Math.Max(1, Math.Abs(expected) * 1e-14));
    }

    [Theory]
    [InlineData("=PERCENTILE.INC({1,3,5,7},0.25)", 2.5)]
    [InlineData("=PERCENTILE.EXC({1,3,5,7},0.4)", 3)]
    [InlineData("=QUARTILE.INC({1,3,5,7},1)", 2.5)]
    [InlineData("=QUARTILE.EXC({1,3,5,7},1)", 1.5)]
    public void OrdinaryInterpolationRemainsUnchanged(string formula, double expected)
    {
        var result = _eval.Evaluate(formula, _sheet).Should().BeOfType<NumberValue>().Subject;
        result.Value.Should().BeApproximately(expected, 1e-12);
    }

    [Theory]
    [InlineData("=PERCENTRANK.INC({-9E307,9E307},0)")]
    [InlineData("=PERCENTRANK.EXC({-9E307,9E307},0)")]
    public void PercentRankInterpolatesAcrossAnOverflowingInterval(string formula)
    {
        var result = _eval.Evaluate(formula, _sheet).Should().BeOfType<NumberValue>().Subject;
        result.Value.Should().BeApproximately(0.5, 1e-12);
    }
}
