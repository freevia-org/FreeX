using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

public sealed class FixedDollarPrecisionTests
{
    [Theory]
    [InlineData(100)]
    [InlineData(127)]
    public void HighPrecision_PreservesAllRequestedDecimalPlaces(int decimals)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        var evaluator = new FormulaEvaluator();
        evaluator.Evaluate($"=FIXED(1,{decimals},TRUE)", sheet, workbook)
            .Should().Be(new TextValue("1." + new string('0', decimals)));
        evaluator.Evaluate($"=DOLLAR(1,{decimals})", sheet, workbook)
            .Should().Be(new TextValue("$1." + new string('0', decimals)));
    }

    [Theory]
    [InlineData("=FIXED(1,128,TRUE)")]
    [InlineData("=DOLLAR(1,128)")]
    public void BeyondExcelPrecisionLimit_ReturnsValueError(string formula)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(ErrorValue.Value);
    }
}
