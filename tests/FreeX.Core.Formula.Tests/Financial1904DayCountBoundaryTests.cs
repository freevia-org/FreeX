using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class Financial1904DayCountBoundaryTests
{
    // Measured in Excel 16.0 build 20625 using numeric serials in a 1904 workbook.
    [Theory]
    [InlineData("DISC(2955541,2955542,95,100,0)")]
    [InlineData("DISC(2955541,2955542,95,100,1)")]
    [InlineData("DISC(2955541,2955542,95,100,4)")]
    [InlineData("INTRATE(2955541,2955542,95,100,0)")]
    [InlineData("INTRATE(2955541,2955542,95,100,1)")]
    [InlineData("INTRATE(2955541,2955542,95,100,4)")]
    [InlineData("RECEIVED(2955541,2955542,100,0.05,0)")]
    [InlineData("RECEIVED(2955541,2955542,100,0.05,1)")]
    [InlineData("RECEIVED(2955541,2955542,100,0.05,4)")]
    public void CalendarBases_RejectDatesPastExcel1904Boundary(string formula)
    {
        Evaluate(formula, uses1904: true).Should().Be(ErrorValue.Num);
    }

    [Theory]
    [InlineData("DISC(2955539,2955541,95,100,1)", 9.125)]
    [InlineData("DISC(2955539,2955541.9,95,100,1)", 9.125)]
    [InlineData("INTRATE(2955539,2955541,95,100,1)", 9.60526315789474)]
    [InlineData("RECEIVED(2955539,2955541,100,0.05,1)", 100.02740476843)]
    [InlineData("DISC(2955541,2955542,95,100,2)", 18)]
    [InlineData("DISC(2955541,2955542,95,100,3)", 18.25)]
    [InlineData("INTRATE(2955541,2955542,95,100,2)", 360.0 / 19)]
    [InlineData("INTRATE(2955541,2955542,95,100,3)", 365.0 / 19)]
    [InlineData("RECEIVED(2955541,2955542,100,0.05,2)", 100 / (1 - 0.05 / 360))]
    [InlineData("RECEIVED(2955541,2955542,100,0.05,3)", 100 / (1 - 0.05 / 365))]
    public void CalendarBoundaryAndActualDayBases_MatchExcel(string formula, double expected)
    {
        Evaluate(formula, uses1904: true).Should().BeOfType<NumberValue>()
            .Subject.Value.Should().BeApproximately(expected, 1e-10);
    }

    [Theory]
    [InlineData("DISC(2955541,2955542,95,100,1)", 18.25)]
    [InlineData("DISC(2956640,2957004,95,100,1)", 0.0501373626373627)]
    public void Date1900System_IsUnaffected(string formula, double expected)
    {
        Evaluate(formula, uses1904: false).Should().BeOfType<NumberValue>()
            .Subject.Value.Should().BeApproximately(expected, 1e-10);
    }

    private static ScalarValue Evaluate(string formula, bool uses1904)
    {
        var workbook = new Workbook { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("S");
        return new FormulaEvaluator().Evaluate("=" + formula, sheet, workbook);
    }
}
