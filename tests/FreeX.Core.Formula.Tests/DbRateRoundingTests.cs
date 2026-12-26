using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class DbRateRoundingTests
{
    [Theory]
    [InlineData("=DB(1,0.9375,1,1)", 0.063)]
    [InlineData("=DB(1,1.0625,1,1)", -0.063)]
    [InlineData("=DB(1000,937.5,1,1)", 63)]
    [InlineData("=DB(1000,1062.5,1,1)", -63)]
    public void RateMidpointsRoundAwayFromZero(string formula, double expected)
    {
        var result = new FormulaEvaluator().Evaluate(formula, new Sheet(SheetId.New(), "S"));

        result.Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(expected, 1e-12);
    }
}
