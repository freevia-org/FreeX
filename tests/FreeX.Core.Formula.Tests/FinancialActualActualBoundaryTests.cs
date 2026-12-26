using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class FinancialActualActualBoundaryTests
{
    // Excel 16.0 build 20625 evaluates these dates in the final supported year.
    // A year-segment calculation must not attempt to construct 10000-01-01.
    [Theory]
    [InlineData("DISC(DATE(9999,1,1),DATE(9999,12,31),95,100,1)", 0.0501373626373627)]
    [InlineData("INTRATE(DATE(9999,1,1),DATE(9999,12,31),95,100,1)", 0.0527761711972238)]
    [InlineData("RECEIVED(DATE(9999,1,1),DATE(9999,12,31),100,0.05,1)", 105.247981545559)]
    [InlineData("DISC(DATE(9998,12,31),DATE(9999,12,31),95,100,1)", 0.05)]
    [InlineData("DISC(DATE(9999,12,30),DATE(9999,12,31),95,100,1)", 18.25)]
    public void ActualActualFinancialDates_InFinalYear(string formula, double expected)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("S");
        var result = new FormulaEvaluator().Evaluate("=" + formula, sheet, workbook);
        result.Should().BeOfType<NumberValue>().Subject.Value.Should().BeApproximately(expected, 1e-10);
    }
}
