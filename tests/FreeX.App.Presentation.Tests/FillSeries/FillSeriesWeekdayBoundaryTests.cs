using FluentAssertions;
using FreeX.App.Presentation.FillSeries;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.FillSeries;

public sealed class FillSeriesWeekdayBoundaryTests
{
    [Fact]
    public void WeekdaysStopAtTheMaximumDate()
    {
        var edits = Fill(new DateTime(9999, 12, 30), 1, uses1904: false);
        edits.Select(edit => ((DateTimeValue)edit.NewCell.Value).ToDateTime())
            .Should().Equal(new DateTime(9999, 12, 31));
    }

    [Fact]
    public void ReverseWeekdaysStopAtTheMinimumRepresentableDate()
    {
        var edits = Fill(new DateTime(1, 1, 2), -1, uses1904: true);
        edits.Select(edit => ((DateTimeValue)edit.NewCell.Value).Value)
            .Should().Equal((DateTime.MinValue - new DateTime(1904, 1, 1)).TotalDays);
    }

    [Fact]
    public void ReverseWeekdaysStopAtTheOleAutomationDateBoundary()
    {
        var edits = Fill(new DateTime(100, 1, 3), -1, uses1904: false);
        edits.Select(edit => ((DateTimeValue)edit.NewCell.Value).ToDateTime())
            .Should().Equal(new DateTime(100, 1, 1));
    }

    [Theory]
    [InlineData(2_147_483_648d)]
    [InlineData(-2_147_483_648d)]
    [InlineData(1e100)]
    [InlineData(-1e100)]
    public void HugeWeekdayStepsStopWithoutOverflowOrLongIteration(double step)
    {
        Fill(new DateTime(2026, 6, 6), step, uses1904: false).Should().BeEmpty();
    }

    [Theory]
    [InlineData(-12)]
    [InlineData(-5)]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(12)]
    public void WeekdaysMatchDayByDayCountingFromEveryDayOfTheWeek(int step)
    {
        for (var day = 0; day < 7; day++)
        {
            var seed = new DateTime(2026, 6, 1, 12, 30, 0).AddDays(day);
            var expected = seed;
            for (var remaining = Math.Abs(step); remaining > 0;)
            {
                expected = expected.AddDays(Math.Sign(step));
                if (expected.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
                    remaining--;
            }

            var edits = Fill(seed, step, uses1904: false);
            ((DateTimeValue)edits[0].NewCell.Value).ToDateTime().Should().Be(expected);
        }
    }

    private static List<(CellAddress Address, Cell NewCell)> Fill(DateTime seed, double step, bool uses1904)
    {
        var sheet = new Sheet(SheetId.New(), "Sheet");
        var range = GridRange.Parse("A1:A4", sheet.Id);
        var value = uses1904
            ? new DateTimeValue((seed - new DateTime(1904, 1, 1)).TotalDays)
            : DateTimeValue.FromDateTime(seed);
        sheet.SetCell(range.Start, value);
        return FillSeriesPlanner.BuildDateSeriesEdits(
            sheet, range, step, FillSeriesDirection.Columns, FillSeriesDateUnit.Weekday,
            uses1904DateSystem: uses1904);
    }
}
