using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class ConstantDistributionTests
{
    [Theory]
    [InlineData("=SKEW({0.1,0.1,0.1})")]
    [InlineData("=SKEW.P({0.1,0.1,0.1})")]
    [InlineData("=KURT({0.1,0.1,0.1,0.1,0.1,0.1,0.1})")]
    [InlineData("=SKEW({-0.1,-0.1,-0.1})")]
    public void ConstantData_HasZeroStandardDeviation(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.DivByZero);
    }

    [Theory]
    [InlineData("=SKEW({1,2,3})", 0)]
    [InlineData("=SKEW.P({1,2,3})", 0)]
    [InlineData("=KURT({1,2,3,4})", -1.2)]
    public void NonconstantData_StillComputes(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook)
            .Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(expected, 1e-12);
    }
}
