using FluentAssertions;
using FreeX.App.Presentation.TextToColumns;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.TextToColumns;

public sealed class TextToColumnsDateTimeSourceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShiftedGeneralDatePreservesTheOriginalSerialAndPreviewTime(bool uses1904)
    {
        using var culture = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("test") { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("Sheet");
        var range = GridRange.Parse("A1:A1", sheet.Id);
        var date = new DateTime(2026, 6, 15, 12, 30, 0);
        var serial = (date - (uses1904 ? new DateTime(1904, 1, 1) : new DateTime(1899, 12, 30))).TotalDays;
        sheet.SetCell(range.Start, new DateTimeValue(serial));

        TextToColumnsApplyPlanner.ReadSourceTexts(sheet, range, uses1904)
            .Should().Equal("2026-06-15 12:30:00");
        var options = new TextToColumnsDialogResult(TextToColumnsDelimiterKind.Comma, ",",
            Destination: new CellAddress(sheet.Id, 1, 2));
        TextToColumnsApplyPlanner.BuildSheetPlans(workbook, [sheet.Id], range, options)
            .Single().Edits.Single().NewCell.Value.Should().Be(new DateTimeValue(serial));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShiftedDateRespectsTextAndDateColumnFormats(bool uses1904)
    {
        using var culture = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("test") { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("Sheet");
        var range = GridRange.Parse("A1:A1", sheet.Id);
        var date = new DateTime(2026, 6, 15, 12, 30, 0);
        var serial = (date - (uses1904 ? new DateTime(1904, 1, 1) : new DateTime(1899, 12, 30))).TotalDays;
        sheet.SetCell(range.Start, new DateTimeValue(serial));

        object Output(TextToColumnsColumnFormat format)
        {
            var options = new TextToColumnsDialogResult(TextToColumnsDelimiterKind.Comma, ",",
                Destination: new CellAddress(sheet.Id, 1, 2), ColumnFormats: [format]);
            return TextToColumnsApplyPlanner.BuildSheetPlans(workbook, [sheet.Id], range, options)
                .Single().Edits.Single().NewCell.Value;
        }

        Output(TextToColumnsColumnFormat.Text).Should().Be(new TextValue("2026-06-15 12:30:00"));
        Output(TextToColumnsColumnFormat.DateYMD).Should().Be(new DateTimeValue(serial));
        var skip = new TextToColumnsDialogResult(TextToColumnsDelimiterKind.Comma, ",",
            Destination: new CellAddress(sheet.Id, 1, 2), ColumnFormats: [TextToColumnsColumnFormat.Skip]);
        TextToColumnsApplyPlanner.BuildSheetPlans(workbook, [sheet.Id], range, skip).Single().Edits.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ShiftedTimeOnlyGeneralPreservesItsFraction(bool uses1904)
    {
        using var culture = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("test") { Uses1904DateSystem = uses1904 };
        var sheet = workbook.AddSheet("Sheet");
        var range = GridRange.Parse("A1:A1", sheet.Id);
        var serial = 0.123456789012345;
        sheet.SetCell(range.Start, new DateTimeValue(serial));
        var options = new TextToColumnsDialogResult(TextToColumnsDelimiterKind.Comma, ",",
            Destination: new CellAddress(sheet.Id, 1, 2));

        TextToColumnsApplyPlanner.BuildSheetPlans(workbook, [sheet.Id], range, options)
            .Single().Edits.Single().NewCell.Value.Should().Be(new DateTimeValue(serial));
    }
}
