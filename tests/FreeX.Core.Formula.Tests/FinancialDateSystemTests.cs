using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class FinancialDateSystemTests
{
    [Theory]
    [InlineData("=TBILLPRICE(DATE(2023,3,1),DATE(2024,3,1),0.05)")]
    [InlineData("=TBILLYIELD(DATE(2023,3,1),DATE(2024,3,1),95)")]
    [InlineData("=TBILLEQ(DATE(2023,3,1),DATE(2024,3,1),0.05)")]
    [InlineData("=TBILLPRICE(DATE(2025,1,31),DATE(2025,2,28),0.05)")]
    [InlineData("=TBILLYIELD(DATE(2025,1,31),DATE(2025,2,28),95)")]
    [InlineData("=TBILLEQ(DATE(2025,1,31),DATE(2025,2,28),0.05)")]
    public void TreasuryBills_UseWorkbookDateSystem(string formula) => AssertSameAcrossDateSystems(formula);

    [Theory]
    [InlineData("AMORLINC")]
    [InlineData("AMORDEGRC")]
    public void DateBasedDepreciation_UsesWorkbookDateSystem(string function)
    {
        foreach (var basis in new[] { 0, 1, 3, 4 })
        foreach (var period in new[] { 0, 1, 2 })
            AssertSameAcrossDateSystems($"={function}(10000,DATE(2025,1,31),DATE(2025,2,28),0,{period},0.1,{basis})");
    }

    [Fact]
    public void TreasuryPrice_HandlesLeapYearAtCalendarYearBoundary()
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        var result = new FormulaEvaluator().Evaluate("=TBILLPRICE(DATE(2023,3,1),DATE(2024,3,1),0.05)", sheet, workbook);
        result.Should().BeOfType<NumberValue>().Subject.Value.Should().BeApproximately(100 * (1 - 0.05 * 366 / 360), 1e-10);
    }

    [Theory]
    [InlineData("AMORLINC")]
    [InlineData("AMORDEGRC")]
    public void Depreciation_RejectsActual360In1904Workbooks(string function)
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate($"={function}(10000,DATE(2025,1,31),DATE(2025,2,28),0,0,0.1,2)", sheet, workbook)
            .Should().Be(ErrorValue.Num);
    }

    private static void AssertSameAcrossDateSystems(string formula)
    {
        var evaluator = new FormulaEvaluator();
        var workbook1900 = new Workbook();
        var sheet1900 = workbook1900.AddSheet("S");
        var workbook1904 = new Workbook { Uses1904DateSystem = true };
        var sheet1904 = workbook1904.AddSheet("S");
        var expected = evaluator.Evaluate(formula, sheet1900, workbook1900).Should().BeOfType<NumberValue>().Subject.Value;
        var actual = evaluator.Evaluate(formula, sheet1904, workbook1904).Should().BeOfType<NumberValue>().Subject.Value;
        actual.Should().BeApproximately(expected, 1e-10, formula);
    }
}
