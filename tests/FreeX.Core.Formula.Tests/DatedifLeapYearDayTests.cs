using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class DatedifLeapYearDayTests
{
    [Theory]
    [InlineData(2025, 1, 1, 307)]
    [InlineData(2025, 2, 28, 365)]
    [InlineData(2025, 3, 1, 0)]
    [InlineData(2025, 3, 15, 14)]
    [InlineData(2025, 3, 28, 27)]
    [InlineData(2025, 3, 29, 29)]
    [InlineData(2025, 3, 30, 30)]
    [InlineData(2025, 4, 1, 32)]
    [InlineData(2025, 4, 29, 60)]
    [InlineData(2026, 2, 28, 365)]
    [InlineData(2026, 3, 15, 14)]
    [InlineData(2028, 2, 28, 365)]
    [InlineData(2028, 2, 29, 0)]
    [InlineData(2028, 3, 1, 1)]
    [InlineData(2028, 3, 28, 28)]
    public void LeapDayStart_MatchesExcelAcrossFebruaryAndMarch(int year, int month, int day, int expected)
    {
        foreach (bool uses1904DateSystem in new[] { false, true })
        {
            var workbook = new Workbook { Uses1904DateSystem = uses1904DateSystem };
            var sheet = workbook.AddSheet("S");
            var formula = $"=DATEDIF(DATE(2024,2,29),DATE({year},{month},{day}),\"YD\")";
            new FormulaEvaluator().Evaluate(formula, sheet, workbook).Should().Be(new NumberValue(expected));
        }
    }
}
