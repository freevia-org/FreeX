using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class SettlementDateSystemTests
{
    [Theory]
    [InlineData("DISC(DATE(2025,1,31),DATE(2025,2,28),90,100,{0})")]
    [InlineData("INTRATE(DATE(2025,1,31),DATE(2025,2,28),90,100,{0})")]
    [InlineData("RECEIVED(DATE(2025,1,31),DATE(2025,2,28),90,0.1,{0})")]
    [InlineData("ACCRINTM(DATE(2025,1,31),DATE(2025,2,28),0.05,1000,{0})")]
    [InlineData("ACCRINT(DATE(2024,1,31),DATE(2024,7,31),DATE(2025,2,28),0.05,1000,2,{0},TRUE)")]
    [InlineData("ACCRINT(DATE(2024,1,31),DATE(2024,7,31),DATE(2025,2,28),0.05,1000,2,{0},FALSE)")]
    public void SettlementFunctions_UseWorkbookDateSystem(string template)
    {
        var evaluator = new FormulaEvaluator();
        var workbook1900 = new Workbook();
        var sheet1900 = workbook1900.AddSheet("S");
        var workbook1904 = new Workbook { Uses1904DateSystem = true };
        var sheet1904 = workbook1904.AddSheet("S");

        for (var basis = 0; basis <= 4; basis++)
        {
            var formula = "=" + string.Format(System.Globalization.CultureInfo.InvariantCulture, template, basis);
            var expected = evaluator.Evaluate(formula, sheet1900, workbook1900).Should().BeOfType<NumberValue>().Subject.Value;
            var actual = evaluator.Evaluate(formula, sheet1904, workbook1904).Should().BeOfType<NumberValue>().Subject.Value;
            actual.Should().BeApproximately(expected, 1e-10, formula);
        }
    }
}
