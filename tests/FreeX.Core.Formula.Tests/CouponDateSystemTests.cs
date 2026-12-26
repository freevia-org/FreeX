using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class CouponDateSystemTests
{
    [Theory]
    [InlineData("COUPPCD", true)]
    [InlineData("COUPNCD", true)]
    [InlineData("COUPNUM", false)]
    [InlineData("COUPDAYBS", false)]
    [InlineData("COUPDAYS", false)]
    [InlineData("COUPDAYSNC", false)]
    public void MonthEndSchedules_AgreeAcrossDateSystems(string function, bool returnsDate)
    {
        var evaluator = new FormulaEvaluator();
        var workbook1900 = new Workbook();
        var sheet1900 = workbook1900.AddSheet("S");
        var workbook1904 = new Workbook { Uses1904DateSystem = true };
        var sheet1904 = workbook1904.AddSheet("S");

        foreach (var basis in new[] { 0, 1, 2, 3, 4 })
        foreach (var frequency in new[] { 1, 2, 4 })
        {
            var formula = $"={function}(DATE(2024,2,29),DATE(2025,8,31),{frequency},{basis})";
            var result1900 = evaluator.Evaluate(formula, sheet1900, workbook1900).Should().BeOfType<NumberValue>().Subject.Value;
            var result1904 = evaluator.Evaluate(formula, sheet1904, workbook1904).Should().BeOfType<NumberValue>().Subject.Value;
            result1904.Should().Be(result1900 - (returnsDate ? 1462 : 0), formula);
        }
    }

    [Theory]
    [InlineData("COUPPCD", "DATE(2025,2,28)", true)]
    [InlineData("COUPNCD", "DATE(2025,8,31)", true)]
    [InlineData("COUPNUM", "1", false)]
    [InlineData("COUPDAYBS", null, false)]
    [InlineData("COUPDAYS", null, false)]
    [InlineData("COUPDAYSNC", null, false)]
    public void CouponFunctions_UseWorkbookDateSystem(string function, string? expectedFormula, bool returnsDate)
    {
        var evaluator = new FormulaEvaluator();
        var workbook1900 = new Workbook();
        var sheet1900 = workbook1900.AddSheet("S");
        var workbook1904 = new Workbook { Uses1904DateSystem = true };
        var sheet1904 = workbook1904.AddSheet("S");
        var formula = $"={function}(DATE(2025,4,1),DATE(2025,8,31),2,0)";
        var result1900 = evaluator.Evaluate(formula, sheet1900, workbook1900).Should().BeOfType<NumberValue>().Subject.Value;
        var result1904 = evaluator.Evaluate(formula, sheet1904, workbook1904).Should().BeOfType<NumberValue>().Subject.Value;

        if (expectedFormula is not null)
        {
            var expected1900 = evaluator.Evaluate($"={expectedFormula}", sheet1900, workbook1900).Should().BeOfType<NumberValue>().Subject.Value;
            var expected1904 = evaluator.Evaluate($"={expectedFormula}", sheet1904, workbook1904).Should().BeOfType<NumberValue>().Subject.Value;
            result1900.Should().Be(expected1900);
            result1904.Should().Be(expected1904);
        }
        else
        {
            result1904.Should().Be(result1900);
        }

        if (returnsDate) (result1900 - result1904).Should().Be(1462);
    }
}
