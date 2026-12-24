using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class CorrelationScaleTests
{
    [Theory]
    [InlineData("=CORREL({1E100,2E100,3E100},{1E100,3E100,2E100})", 0.5)]
    [InlineData("=CORREL({1E-100,2E-100,3E-100},{1E-100,3E-100,2E-100})", 0.5)]
    [InlineData("=CORREL({1E150,2E150,3E150},{1E-150,3E-150,2E-150})", 0.5)]
    [InlineData("=RSQ({1E100,2E100,3E100},{1E100,3E100,2E100})", 0.25)]
    public void Correlation_DoesNotMultiplyVarianceSumsBeforeTakingRoots(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook)
            .Should().BeOfType<NumberValue>().Which.Value.Should().BeApproximately(expected, 1e-12);
    }

    [Fact]
    public void Correlation_OverflowingVarianceReturnsNum()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate("=CORREL({1E155,2E155,3E155},{1,2,3})", sheet, workbook)
            .Should().Be(ErrorValue.Num);
    }
}
