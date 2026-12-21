using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class AutofillIndependentDateLinesTests
{
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    [InlineData(false, true, true)]
    public void Fill_ContinuesEachDateLineWithItsOwnUnit(bool vertical, bool reverse, bool monthlySecond)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet");
        CellAddress Address(uint line, uint position) => vertical
            ? new CellAddress(sheet.Id, position, line)
            : new CellAddress(sheet.Id, line, position);
        static DateTimeValue Date(int year, int month, int day) => DateTimeValue.FromDateTime(new DateTime(year, month, day));

        uint monthlyLine = monthlySecond ? 2u : 1u;
        uint dailyLine = monthlySecond ? 1u : 2u;
        uint seedStart = reverse ? 3u : 1u;
        sheet.SetCell(Address(monthlyLine, seedStart), Date(2025, 1, 31));
        sheet.SetCell(Address(monthlyLine, seedStart + 1), Date(2025, 2, 28));
        sheet.SetCell(Address(dailyLine, seedStart), Date(2025, 1, 1));
        sheet.SetCell(Address(dailyLine, seedStart + 1), Date(2025, 1, 2));

        var source = new GridRange(Address(1, seedStart), Address(2, seedStart + 1));
        uint targetStart = reverse ? 1u : 3u;
        var destination = new GridRange(Address(1, targetStart), Address(2, targetStart + 1));
        var command = new AutofillCommand(sheet.Id, source, destination);
        var context = new TestCommandContext(workbook);
        var outcome = command.Apply(context);
        outcome.Success.Should().BeTrue(outcome.ErrorMessage);

        sheet.GetValue(Address(monthlyLine, targetStart)).Should().Be(reverse ? Date(2024, 11, 30) : Date(2025, 3, 31));
        sheet.GetValue(Address(monthlyLine, targetStart + 1)).Should().Be(reverse ? Date(2024, 12, 31) : Date(2025, 4, 30));
        sheet.GetValue(Address(dailyLine, targetStart)).Should().Be(reverse ? Date(2024, 12, 30) : Date(2025, 1, 3));
        sheet.GetValue(Address(dailyLine, targetStart + 1)).Should().Be(reverse ? Date(2024, 12, 31) : Date(2025, 1, 4));

        command.Revert(context);
        sheet.GetValue(Address(monthlyLine, targetStart)).Should().BeOfType<BlankValue>();
        sheet.GetValue(Address(dailyLine, targetStart)).Should().BeOfType<BlankValue>();
    }
}
