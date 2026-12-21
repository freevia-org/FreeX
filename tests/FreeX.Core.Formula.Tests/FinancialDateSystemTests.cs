using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class FinancialDateSystemTests
{
    [Theory]
    [InlineData(false, "0", "1", false)]
    [InlineData(false, "0.5", "1.5", false)]
    [InlineData(false, "-1", "0", false)]
    [InlineData(false, "1", "2", true)]
    [InlineData(true, "0", "1", false)]
    [InlineData(true, "0.5", "1.5", false)]
    [InlineData(true, "-1", "0", false)]
    [InlineData(true, "1", "2", true)]
    public void Xnpv_AnchorSerialBoundaryMatchesExcel(bool uses1904, string first, string second, bool valid)
    {
        // Excel 16.0 rejects a zero anchor in both date systems, including a fractional serial truncated to zero.
        var workbook = new Workbook { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("S");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(-100));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(110));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(double.Parse(first, System.Globalization.CultureInfo.InvariantCulture)));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 2), new NumberValue(double.Parse(second, System.Globalization.CultureInfo.InvariantCulture)));
        var evaluator = new FormulaEvaluator();
        var results = new[]
        {
            evaluator.Evaluate($"=XNPV(0.1,{{-100,110}},{{{first},{second}}})", sheet, workbook),
            evaluator.Evaluate("=XNPV(0.1,A1:A2,B1:B2)", sheet, workbook)
        };
        foreach (var result in results)
        {
            if (valid)
                result.Should().BeOfType<NumberValue>().Subject.Value.Should().BeApproximately(-100 + 110 / Math.Pow(1.1, 1.0 / 365), 1e-10);
            else
                result.Should().Be(ErrorValue.Num);
        }
    }

    [Theory]
    [InlineData("=ODDFPRICE(DATE(2100,3,15),DATE(2102,7,31),DATE(2099,12,15),DATE(2100,7,31),0.05,0.06,100,2,1)")]
    [InlineData("=ODDFYIELD(DATE(2100,3,15),DATE(2102,7,31),DATE(2099,12,15),DATE(2100,7,31),0.05,95,100,2,1)")]
    [InlineData("=ODDLPRICE(DATE(2100,3,15),DATE(2100,7,31),DATE(2099,12,15),0.05,0.06,100,2,1)")]
    [InlineData("=ODDLYIELD(DATE(2100,3,15),DATE(2100,7,31),DATE(2099,12,15),0.05,95,100,2,1)")]
    [InlineData("=ODDFPRICE(DATE(1904,3,15),DATE(1906,7,31),DATE(1904,1,15),DATE(1904,7,31),0.05,0.06,100,2,1)")]
    [InlineData("=ODDFYIELD(DATE(1904,3,15),DATE(1906,7,31),DATE(1904,1,15),DATE(1904,7,31),0.05,95,100,2,1)")]
    [InlineData("=ODDLPRICE(DATE(1904,3,15),DATE(1904,7,31),DATE(1904,1,15),0.05,0.06,100,2,1)")]
    [InlineData("=ODDLYIELD(DATE(1904,3,15),DATE(1904,7,31),DATE(1904,1,15),0.05,95,100,2,1)")]
    public void OddCoupons_UseWorkbookDateSystem(string formula) => AssertSameAcrossDateSystems(formula);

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
