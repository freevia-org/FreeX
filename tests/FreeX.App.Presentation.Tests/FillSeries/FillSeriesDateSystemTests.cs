using System.Globalization;
using FluentAssertions;
using FreeX.App.Presentation.FillSeries;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.FillSeries;

public sealed class FillSeriesDateSystemTests
{
    [Theory]
    [InlineData(FillSeriesDateUnit.Month, "2024-01-31", "2024-02-29", "2024-03-31")]
    [InlineData(FillSeriesDateUnit.Year, "2024-02-29", "2025-02-28", "2026-02-28")]
    [InlineData(FillSeriesDateUnit.Weekday, "1904-01-01", "1904-01-04", "1904-01-05")]
    public void BuildSeriesEdits_Uses1904CalendarForDateAndNumericSeeds(
        FillSeriesDateUnit unit, string seed, string first, string second)
    {
        var epoch = new DateTime(1904, 1, 1);
        double Serial(string date) =>
            (DateTime.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture) - epoch).TotalDays;
        var sheet = new Sheet(SheetId.New(), "Sheet");
        var range = GridRange.Parse("A1:B3", sheet.Id);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new DateTimeValue(Serial(seed)));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 2), new NumberValue(Serial(seed)));

        var edits = FillSeriesPlanner.BuildSeriesEdits(sheet, range,
            new FillSeriesOptions(1, FillSeriesDirection.Columns, FillSeriesType.Date, unit),
            uses1904DateSystem: true).ToDictionary(edit => edit.Address, edit => edit.NewCell.Value);

        edits[new CellAddress(sheet.Id, 2, 1)].Should().Be(new DateTimeValue(Serial(first)));
        edits[new CellAddress(sheet.Id, 3, 1)].Should().Be(new DateTimeValue(Serial(second)));
        edits[new CellAddress(sheet.Id, 2, 2)].Should().Be(new NumberValue(Serial(first)));
        edits[new CellAddress(sheet.Id, 3, 2)].Should().Be(new NumberValue(Serial(second)));
    }

    [Fact]
    public void BuildDateSeriesEdits_Default1900CalendarRemainsUnchanged()
    {
        var sheet = new Sheet(SheetId.New(), "Sheet");
        var range = GridRange.Parse("A1:A2", sheet.Id);
        sheet.SetCell(range.Start, DateTimeValue.FromDateTime(new DateTime(2024, 1, 31)));
        var edits = FillSeriesPlanner.BuildDateSeriesEdits(sheet, range, 1,
            FillSeriesDirection.Columns, FillSeriesDateUnit.Month);
        edits.Single().NewCell.Value.Should().Be(DateTimeValue.FromDateTime(new DateTime(2024, 2, 29)));
    }
}
