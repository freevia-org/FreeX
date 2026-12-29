using FreeX.App.Presentation;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Excel's formula bar, and so its Find and Replace, shows a date in the regional short date and
/// long time. A day-first or "."-separated region must round-trip as dates, not as numbers or
/// month-first dates.
/// </summary>
public sealed class RegionalDateReplaceAndFormulaBarTests
{
    [Theory]
    [InlineData("en-US", "1/2/2024 14:30", "1/2/2024 2:30:00 PM")]
    [InlineData("en-US", "12:30", "12:30:00 PM")]
    [InlineData("en-US", "1/2/2024", "1/2/2024")]
    [InlineData("de-DE", "02.01.2024 14:30", "02.01.2024 14:30:00")]
    [InlineData("de-DE", "02.01.2024", "02.01.2024")]
    [InlineData("en-GB", "02/01/2024 14:30", "02/01/2024 14:30:00")]
    public void TheFormulaBarShowsATypedDateInTheRegionalFormat(string cultureName, string typed, string expected)
    {
        using var culture = TestCultureScope.CurrentCulture(cultureName);
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var a1 = CellAddress.Parse("A1", sheet.Id);
        session.SelectCell(a1);
        session.CommitCellText(typed).Success.Should().BeTrue();

        var text = SpreadsheetDisplayFormatter.FormatFormulaBarText(sheet.GetCell(a1), a1, false, sheet, session.Workbook);

        text.Should().Be(expected);
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-GB")]
    [InlineData("en-US")]
    public void EditingADateTimeInTheFormulaBarKeepsItsTime(string cultureName)
    {
        using var culture = TestCultureScope.CurrentCulture(cultureName);
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var a1 = CellAddress.Parse("A1", sheet.Id);
        sheet.SetCell(a1, Cell.FromValue(new DateTimeValue(45293.6041666667)));

        var text = SpreadsheetDisplayFormatter.FormatFormulaBarText(sheet.GetCell(a1), a1, false, sheet, session.Workbook);
        session.SelectCell(a1);
        session.CommitCellText(text).Success.Should().BeTrue();

        sheet.GetValue(a1).Should().BeOfType<DateTimeValue>().Which.Value.Should().BeApproximately(45293.6041666667, 1e-6);
    }

    [Theory]
    [InlineData("de-DE", "02.01.2024", "2024", "2025", 45659)]
    [InlineData("de-DE", "02.01.2024", "02.01.", "03.01.", 45294)]
    [InlineData("de-DE", "02.01.2024 14:30", "14:30", "08:15", 45293.34375)]
    [InlineData("en-GB", "02/01/2024", "02/01", "03/01", 45294)]
    public void ReplaceAllSearchesAndRewritesDatesInTheRegionalFormat(
        string cultureName, string typed, string find, string replace, double expectedSerial)
    {
        using var culture = TestCultureScope.CurrentCulture(cultureName);
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        var a1 = CellAddress.Parse("A1", sheet.Id);
        session.SelectCell(a1);
        session.CommitCellText(typed).Success.Should().BeTrue();

        session.ReplaceAllValues(find, replace, new FindOptions(FindWithin.Sheet, sheet.Id, LookIn: FindLookIn.Formulas))
            .ReplacedCount.Should().Be(1);

        sheet.GetValue(a1).Should().BeOfType<DateTimeValue>().Which.Value.Should().BeApproximately(expectedSerial, 1e-6);
    }

    // ICU (Linux, macOS) formats en-US times with a narrow no-break space before AM/PM. The
    // formula bar and Find and Replace show Excel's plain space, so replaced or edited text still
    // reads back as a date.
    [Fact]
    public void ANarrowNoBreakSpaceBeforeAmPmIsShownAsAPlainSpace()
    {
        var original = System.Globalization.CultureInfo.CurrentCulture;
        var icuStyle = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.GetCultureInfo("en-US").Clone();
        icuStyle.DateTimeFormat.LongTimePattern = "h:mm:ss\u202Ftt";
        System.Globalization.CultureInfo.CurrentCulture = icuStyle;
        try
        {
            using var session = new WorkbookSessionFactory().CreateNew(240, 320);
            var sheet = session.ActiveSheet;
            var a1 = CellAddress.Parse("A1", sheet.Id);
            sheet.SetCell(a1, Cell.FromValue(new DateTimeValue(45293.6041666667)));

            SpreadsheetDisplayFormatter.FormatFormulaBarText(sheet.GetCell(a1), a1, false, sheet, session.Workbook)
                .Should().Be("1/2/2024 2:30:00 PM");

            session.ReplaceAllValues("1/2/2024", "1/3/2024", new FindOptions(FindWithin.Sheet, sheet.Id, LookIn: FindLookIn.Formulas))
                .ReplacedCount.Should().Be(1);
            sheet.GetValue(a1).Should().BeOfType<DateTimeValue>().Which.Value.Should().BeApproximately(45294.6041666667, 1e-6);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = original;
        }
    }
}
