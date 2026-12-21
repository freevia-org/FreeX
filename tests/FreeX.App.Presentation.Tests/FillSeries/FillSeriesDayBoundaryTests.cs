using FluentAssertions;
using FreeX.App.Presentation.FillSeries;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.FillSeries;

public sealed class FillSeriesDayBoundaryTests
{
    [Theory]
    [InlineData(false, 2958465d)]
    [InlineData(true, 2957003d)]
    public void DayFillPreservesFractionalDaysOnTheLastCalendarDay(bool uses1904, double lastDay)
    {
        var sheet = new Sheet(SheetId.New(), "Sheet");
        var range = GridRange.Parse("A1:A4", sheet.Id);
        sheet.SetCell(range.Start, new DateTimeValue(lastDay - 0.25));

        var edits = FillSeriesPlanner.BuildDateSeriesEdits(sheet, range, 0.5,
            FillSeriesDirection.Columns, FillSeriesDateUnit.Day, uses1904DateSystem: uses1904);

        edits.Select(edit => edit.NewCell.Value).Should()
            .Equal(new DateTimeValue(lastDay + 0.25), new DateTimeValue(lastDay + 0.75));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DayFillStopsAtRepresentableCalendarLimitsAndReseedsOtherLines(bool uses1904, bool reverse)
    {
        var sheet = new Sheet(SheetId.New(), "Sheet");
        var range = GridRange.Parse("A1:B4", sheet.Id);
        var seed = reverse
            ? uses1904 ? DateTime.MinValue.AddDays(1) : new DateTime(100, 1, 2)
            : new DateTime(9999, 12, 30);
        var ordinary = new DateTime(2026, 6, 15);
        DateTimeValue Serial(DateTime date) => uses1904
            ? new DateTimeValue((date - new DateTime(1904, 1, 1)).TotalDays)
            : DateTimeValue.FromDateTime(date);

        sheet.SetCell(range.Start, Serial(seed));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), Serial(ordinary));
        var step = reverse ? -1 : 1;
        var edits = FillSeriesPlanner.BuildDateSeriesEdits(sheet, range, step,
            FillSeriesDirection.Columns, FillSeriesDateUnit.Day, uses1904DateSystem: uses1904);

        edits.Where(edit => edit.Address.Col == 1).Select(edit => edit.NewCell.Value)
            .Should().Equal(Serial(seed.AddDays(step)));
        edits.Where(edit => edit.Address.Col == 2).Select(edit => edit.NewCell.Value)
            .Should().Equal(Serial(ordinary.AddDays(step)), Serial(ordinary.AddDays(2 * step)), Serial(ordinary.AddDays(3 * step)));
    }
}
