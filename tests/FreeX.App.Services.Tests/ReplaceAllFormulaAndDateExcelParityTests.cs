using FreeX.Core.Commands;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Replace All against results recorded from Excel through COM (Range.Replace, which always looks
/// in formulas).
/// </summary>
public sealed class ReplaceAllFormulaAndDateExcelParityTests
{
    [Theory]
    [InlineData("=SUM(1,2)", "(", "")]
    [InlineData("=NA()", "(", "")]
    [InlineData("=1+2", "+", "+*")]
    [InlineData("=SUM(1,2)", "1", "(")]
    [InlineData("=B1", "1", "(")]
    [InlineData("=SUM(1,2)", "=", "==")]
    [InlineData("=IF(A2=\"apple\",1,2)", "a*", "Z")]
    public void AReplacementThatWouldBreakAFormulaLeavesItAlone(string formula, string find, string replace)
    {
        using var culture = TestCultureScope.CurrentCulture("en-US");
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        Type(session, sheet, "A1", formula);
        Type(session, sheet, "A2", "apple 1(");

        session.ReplaceAllValues(find, replace, new FindOptions(FindWithin.Sheet, sheet.Id, LookIn: FindLookIn.Formulas));

        sheet.GetCell(CellAddress.Parse("A1", sheet.Id))!.FormulaText.Should().Be(formula[1..]);
    }

    [Fact]
    public void AValidFormulaReplacementStillGoesThrough()
    {
        using var culture = TestCultureScope.CurrentCulture("en-US");
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        Type(session, sheet, "A1", "=SUM(1,2)");
        Type(session, sheet, "A2", "=A1+1");

        session.ReplaceAllValues("1", "9", new FindOptions(FindWithin.Sheet, sheet.Id, LookIn: FindLookIn.Formulas));

        sheet.GetCell(CellAddress.Parse("A1", sheet.Id))!.FormulaText.Should().Be("SUM(9,2)");
        sheet.GetCell(CellAddress.Parse("A2", sheet.Id))!.FormulaText.Should().Be("A9+9");
    }

    [Theory]
    [InlineData("1/2/2024", "2", "two", "1/two/two0two4")]
    [InlineData("1/2/2024", "2024", "abc", "1/2/abc")]
    [InlineData("1/2/2024", "/", "-", "1-2-2024")]
    public void ATypedDateIsSearchedAsItShowsInTheFormulaBar(string date, string find, string replace, string expectedText)
    {
        using var culture = TestCultureScope.CurrentCulture("en-US");
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        Type(session, sheet, "A1", date);

        session.ReplaceAllValues(find, replace, new FindOptions(FindWithin.Sheet, sheet.Id, LookIn: FindLookIn.Formulas));

        var value = sheet.GetValue(CellAddress.Parse("A1", sheet.Id));
        if (expectedText == "1-2-2024")
            value.Should().BeOfType<DateTimeValue>().Which.Value.Should().Be(45293);
        else
            value.Should().Be(new TextValue(expectedText));
    }

    [Theory]
    [InlineData("3/15/2023 14:30", "PM", "AM", 45000.104166666664)]
    [InlineData("12:30", "PM", "AM", 0.020833333333333332)]
    [InlineData("1/2/2024", "2024", "2025", 45659)]
    public void ATypedDateOrTimeStaysADateAfterTheReplacement(string date, string find, string replace, double expectedSerial)
    {
        using var culture = TestCultureScope.CurrentCulture("en-US");
        using var session = new WorkbookSessionFactory().CreateNew(240, 320);
        var sheet = session.ActiveSheet;
        Type(session, sheet, "A1", date);

        session.ReplaceAllValues(find, replace, new FindOptions(FindWithin.Sheet, sheet.Id, LookIn: FindLookIn.Formulas))
            .ReplacedCount.Should().Be(1);

        sheet.GetValue(CellAddress.Parse("A1", sheet.Id)).Should().BeOfType<DateTimeValue>()
            .Which.Value.Should().BeApproximately(expectedSerial, 1e-9);
    }

    private static void Type(WorkbookSession session, Sheet sheet, string cell, string text)
    {
        session.SelectCell(CellAddress.Parse(cell, sheet.Id));
        session.CommitCellText(text).Success.Should().BeTrue();
    }
}
