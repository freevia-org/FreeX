using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

public sealed class DatedifPhantomLeapYearTests
{
    [Theory]
    [InlineData(false, 59, 60, 1)]
    [InlineData(false, 60, 60, 0)]
    [InlineData(false, 60, 61, 1)]
    [InlineData(false, 60, 367, 307)]
    [InlineData(false, 59, 61, 2)]
    [InlineData(false, 0, 60, 60)]
    [InlineData(false, 60, 425, 365)]
    [InlineData(false, 60, 426, 0)]
    [InlineData(true, 59, 60, 1)]
    [InlineData(true, 60, 61, 1)]
    public void YearDayUsesExcelSerialForThePhantomLeapDay(bool date1904, int start, int end, int expected)
    {
        var workbook = new Workbook { Uses1904DateSystem = date1904 };
        var sheet = workbook.AddSheet("S");
        new FormulaEvaluator().Evaluate($"=DATEDIF({start},{end},\"YD\")", sheet, workbook)
            .Should().Be(new NumberValue(expected));
    }
}
