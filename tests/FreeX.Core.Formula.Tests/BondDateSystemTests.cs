using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class BondDateSystemTests
{
    [Theory]
    [InlineData("PRICE(DATE(2025,1,31),DATE(2025,8,31),0.05,0.06,100,2,{0})")]
    [InlineData("YIELD(DATE(2025,1,31),DATE(2025,8,31),0.05,95,100,2,{0})")]
    [InlineData("PRICEDISC(DATE(2025,1,31),DATE(2025,2,28),0.1,100,{0})")]
    [InlineData("YIELDDISC(DATE(2025,1,31),DATE(2025,2,28),90,100,{0})")]
    [InlineData("PRICEMAT(DATE(2025,1,31),DATE(2025,2,28),DATE(2024,1,31),0.05,0.06,{0})")]
    [InlineData("YIELDMAT(DATE(2025,1,31),DATE(2025,2,28),DATE(2024,1,31),0.05,95,{0})")]
    [InlineData("DURATION(DATE(2025,1,31),DATE(2025,8,31),0.05,0.06,2,{0})")]
    [InlineData("MDURATION(DATE(2025,1,31),DATE(2025,8,31),0.05,0.06,2,{0})")]
    public void BondFunctions_UseWorkbookDateSystem(string template)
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
