using FluentAssertions;
using FreeX.App.Presentation.FillSeries;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.FillSeries;

public sealed class FillSeriesInvalidDateSeedTests
{
    [Theory]
    [InlineData(FillSeriesDateUnit.Day, false)]
    [InlineData(FillSeriesDateUnit.Weekday, false)]
    [InlineData(FillSeriesDateUnit.Month, false)]
    [InlineData(FillSeriesDateUnit.Year, false)]
    [InlineData(FillSeriesDateUnit.Day, true)]
    [InlineData(FillSeriesDateUnit.Weekday, true)]
    [InlineData(FillSeriesDateUnit.Month, true)]
    [InlineData(FillSeriesDateUnit.Year, true)]
    public void InvalidDateSeedLeavesItsLineUntouchedAndOtherLinesStillFill(FillSeriesDateUnit unit, bool uses1904)
    {
        foreach (var invalid in new[] { double.NaN, double.PositiveInfinity, 1e100, -1e100 })
        {
            var sheet = new Sheet(SheetId.New(), "Sheet");
            var range = GridRange.Parse("A1:C3", sheet.Id);
            sheet.SetCell(range.Start, DateTimeValue.FromDateTime(new DateTime(2026, 6, 1)));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new DateTimeValue(invalid));
            sheet.SetCell(new CellAddress(sheet.Id, 1, 3), DateTimeValue.FromDateTime(new DateTime(2026, 7, 1)));

            var edits = FillSeriesPlanner.BuildDateSeriesEdits(sheet, range, 1,
                FillSeriesDirection.Columns, unit, uses1904DateSystem: uses1904);

            edits.Select(edit => edit.Address.Col).Should().Equal(1u, 1u, 3u, 3u);
        }
    }
}
