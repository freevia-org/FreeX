using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class VdbFractionalFirstPeriodTests
{
    private readonly FormulaEvaluator _eval = new();

    [Theory]
    [InlineData("=VDB(1000,100,5,0.25,0.75)", 180d)]
    [InlineData("=VDB(1000,100,5,0.5,1)", 160d)]
    [InlineData("=VDB(1000,100,5,0.25,1)", 270d)]
    [InlineData("=VDB(1000,100,5,0.25,0.75,1)", 95d)]
    [InlineData("=VDB(1000,100,5,0.25,0.75,0)", 90d)]
    [InlineData("=VDB(1000,900,5,0.25,0.75,2)", 37.5d)]
    [InlineData("=VDB(1000,100,2,0.25,0.75,2)", 337.5d)]
    [InlineData("=VDB(1000,100,5,0.25,0.75,10)", 337.5d)]
    public void SwitchingFractionWithinFirstPeriod_MatchesExcel(string formula, double expected)
    {
        var result = _eval.Evaluate(formula, MakeSheet()).Should().BeOfType<NumberValue>().Subject;
        result.Value.Should().BeApproximately(expected, 1e-10);
    }

    [Theory]
    [InlineData("=VDB(1000,100,5,0.25,0.75,2,TRUE)", 200d)]
    [InlineData("=VDB(1000,100,5,0,0.75)", 300d)]
    [InlineData("=VDB(1000,100,5,0.5,0.5)", 0d)]
    public void OtherFirstPeriodCases_RemainValid(string formula, double expected)
    {
        var result = _eval.Evaluate(formula, MakeSheet()).Should().BeOfType<NumberValue>().Subject;
        result.Value.Should().BeApproximately(expected, 1e-10);
    }

    private static Sheet MakeSheet() => new Sheet(SheetId.New(), "S");
}
