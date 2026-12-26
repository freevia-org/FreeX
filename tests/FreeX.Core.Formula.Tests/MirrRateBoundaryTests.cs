using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class MirrRateBoundaryTests
{
    [Theory]
    [InlineData("=MIRR({-100,-10},-1,0.1)")]
    [InlineData("=MIRR({121,-100},-1,0.1)")]
    [InlineData("=MIRR({-100,121,-1},-1,0.1)")]
    [InlineData("=MIRR({-100,121},0.1,-1)")]
    [InlineData("=MIRR({-100,-10},0.1,-1)")]
    [InlineData("=MIRR({-100,0},0.1,-1)")]
    [InlineData("=MIRR({100,121},0.1,-1)")]
    public void MinusOneRate_DividesByZeroWhenRequired(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.DivByZero);
    }

    [Theory]
    [InlineData("=MIRR({-100,121},-1,0.1)", 0.21)]
    [InlineData("=MIRR({-100,0},-1,0.1)", -1)]
    [InlineData("=MIRR({-100,121},-1,0)", 0.21)]
    public void MinusOneFinanceRate_DoesNotDividePeriodZero(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook)
            .Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(expected, 1e-10);
    }
}
