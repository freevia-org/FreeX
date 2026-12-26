using System.Globalization;
using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class AutofillDateSystemTests
{
    [Theory]
    [InlineData("2024-01-31", "2024-02-29", "2024-03-31", "2024-04-30")]
    [InlineData("2024-01-31", "2024-04-30", "2024-07-31", "2024-10-31")]
    [InlineData("2024-02-29", "2025-02-28", "2026-02-28", "2027-02-28")]
    public void FillDown_Continues1904CalendarMonthAndYearSeries(string first, string second, string third, string fourth)
    {
        var workbook = new Workbook("test") { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("Sheet");
        var epoch = new DateTime(1904, 1, 1);
        DateTimeValue Value(string date) =>
            new((DateTime.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture) - epoch).TotalDays + 0.5);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), Value(first));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), Value(second));
        var command = new AutofillCommand(sheet.Id, GridRange.Parse("A1:A2", sheet.Id), GridRange.Parse("A3:A4", sheet.Id));
        var context = new TestCommandContext(workbook);

        var outcome = command.Apply(context);
        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        sheet.GetValue(3, 1).Should().Be(Value(third));
        sheet.GetValue(4, 1).Should().Be(Value(fourth));
        command.Revert(context);
        sheet.GetValue(3, 1).Should().BeOfType<BlankValue>();
    }

    [Fact]
    public void FillUp_Continues1904MonthEndsFromTheFirstSeed()
    {
        var workbook = new Workbook("test") { Uses1904DateSystem = true };
        var sheet = workbook.AddSheet("Sheet");
        var epoch = new DateTime(1904, 1, 1);
        DateTimeValue Value(int year, int month, int day) => new((new DateTime(year, month, day) - epoch).TotalDays);
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), Value(2024, 1, 31));
        sheet.SetCell(new CellAddress(sheet.Id, 4, 1), Value(2024, 2, 29));
        var outcome = new AutofillCommand(sheet.Id, GridRange.Parse("A3:A4", sheet.Id), GridRange.Parse("A1:A2", sheet.Id))
            .Apply(new TestCommandContext(workbook));
        outcome.Success.Should().BeTrue(outcome.ErrorMessage);
        sheet.GetValue(1, 1).Should().Be(Value(2023, 11, 30));
        sheet.GetValue(2, 1).Should().Be(Value(2023, 12, 31));
    }
}
