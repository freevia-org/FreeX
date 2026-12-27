using FreeX.Core.Formula;
using FreeX.Core.Model;
using Xunit;

namespace FreeX.Core.Formula.Tests;

public sealed class ForecastEtsDateSystemTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MonthlyMonthEnds_UseWorkbookEpoch(bool uses1904DateSystem)
    {
        var workbook = new Workbook { Uses1904DateSystem = uses1904DateSystem };
        var sheet = workbook.AddSheet("S");
        var evaluator = new FormulaEvaluator();
        for (int month = 1; month <= 4; month++)
        {
            var date = new DateTime(2024, month, DateTime.DaysInMonth(2024, month));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)month, 1),
                new NumberValue(ExcelDateSystem.DateToSerial(date, uses1904DateSystem)));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)month, 2), new NumberValue(10 * month));
        }

        double Evaluate(string formula) =>
            Assert.IsType<NumberValue>(evaluator.Evaluate(formula, sheet, workbook)).Value;

        Assert.Equal(50, Evaluate("=FORECAST.ETS(DATE(2024,5,31),B1:B4,A1:A4,0)"), 6);
        Assert.Equal(1, Evaluate("=FORECAST.ETS.STAT(B1:B4,A1:A4,8,0)"), 6);
        Assert.Equal(0, Evaluate("=FORECAST.ETS.SEASONALITY(B1:B4,A1:A4)"), 6);
        Assert.True(Evaluate("=FORECAST.ETS.CONFINT(DATE(2024,5,31),B1:B4,A1:A4,0.95,0)") >= 0);
    }

    [Fact]
    public void MonthGrid_CanStartAtThe1904Epoch()
    {
        var workbook = new Workbook { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("S");
        var evaluator = new FormulaEvaluator();
        for (int month = 1; month <= 4; month++)
        {
            sheet.SetCell(new CellAddress(sheet.Id, (uint)month, 1),
                new NumberValue(ExcelDateSystem.DateToSerial(new DateTime(1904, month, 1), true)));
            sheet.SetCell(new CellAddress(sheet.Id, (uint)month, 2), new NumberValue(10 * month));
        }

        var result = Assert.IsType<NumberValue>(evaluator.Evaluate(
            "=FORECAST.ETS(DATE(1904,5,1),B1:B4,A1:A4,0)", sheet, workbook));
        Assert.Equal(50, result.Value, 6);
    }
}
