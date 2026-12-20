using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Corrections Excel applies to what is typed into a cell: missing closing parentheses at the end
/// of a formula are added, function names and cell references are upper-cased, and a number typed
/// with grouping, decimals, a percent sign, a currency sign or an exponent keeps that look through
/// an inferred number format.
/// </summary>
public sealed class CellEntryExcelEntryCorrectionsTests
{
    private static readonly CellAddress Anchor = new(SheetId.New(), 2, 2);

    [Theory]
    [InlineData("=SUM(A1:A3", "SUM(A1:A3)")]
    [InlineData("=IF(A1>0,SUM(B1:B2", "IF(A1>0,SUM(B1:B2))")]
    [InlineData("=(1+2", "(1+2)")]
    public void CreateCell_ClosesParenthesesMissingAtTheEnd(string typed, string expected)
    {
        CellEntryParser.CreateCell(typed, Anchor, useR1C1ReferenceStyle: false)
            .FormulaText.Should().Be(expected);
    }

    [Theory]
    [InlineData("=sum(a1:b2)", "SUM(A1:B2)")]
    [InlineData("=vlookup(a1,$b$1:$c$9,2,false)", "VLOOKUP(A1,$B$1:$C$9,2,FALSE)")]
    [InlineData("=stdev.p(a1:a5)", "STDEV.P(A1:A5)")]
    [InlineData("=Sheet2!a1+1", "Sheet2!A1+1")]
    [InlineData("='my sheet'!b3", "'my sheet'!B3")]
    [InlineData("=concat(\"abc\",a1)", "CONCAT(\"abc\",A1)")]
    [InlineData("=sum( a1 , a2 )", "SUM( A1 , A2 )")]
    [InlineData("=Table1[Amount]*2", "Table1[Amount]*2")]
    public void CreateCell_UpperCasesFunctionsAndReferencesButKeepsLiteralsAndSpacing(string typed, string expected)
    {
        CellEntryParser.CreateCell(typed, Anchor, useR1C1ReferenceStyle: false)
            .FormulaText.Should().Be(expected);
    }

    [Theory]
    [InlineData("1,234", 1234d, "#,##0")]
    [InlineData("1,234.5", 1234.5d, "#,##0.00")]
    [InlineData("10%", 0.1d, "0%")]
    [InlineData("10.5%", 0.105d, "0.00%")]
    [InlineData("$5", 5d, "$#,##0_);[Red]($#,##0)")]
    [InlineData("$5.50", 5.5d, "$#,##0.00_);[Red]($#,##0.00)")]
    [InlineData("€5", 5d, "[$€-2] #,##0;[Red]-[$€-2] #,##0")]
    [InlineData("€5.50", 5.5d, "[$€-2] #,##0.00;[Red]-[$€-2] #,##0.00")]
    [InlineData("-€1,234", -1234d, "[$€-2] #,##0;[Red]-[$€-2] #,##0")]
    [InlineData("1E3", 1000d, "0.00E+00")]
    public void CreateCell_InfersTheNumberFormatExcelUsesForTheTypedShape(string typed, double value, string format)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);

        var cell = CellEntryParser.CreateCell(typed, address, useR1C1ReferenceStyle: false, workbook);

        cell.Value.Should().Be(new NumberValue(value));
        workbook.GetStyle(cell.StyleId).NumberFormat.Should().Be(format);
    }

    // Values and formats taken from desktop Excel (en-US) via COM.
    [Theory]
    [InlineData("15:30", 0.6458333333333334, "h:mm")]
    [InlineData("3:45 PM", 0.65625, "h:mm AM/PM")]
    [InlineData("3 PM", 0.625, "h:mm AM/PM")]
    [InlineData("12:30:45", 0.5213541666666667, "h:mm:ss")]
    [InlineData("3:45:30 PM", 0.6565972222222223, "h:mm:ss AM/PM")]
    [InlineData("24:30", 1.0208333333333333, "[h]:mm:ss")]
    [InlineData("100:00", 4.166666666666667, "[h]:mm:ss")]
    [InlineData("10:", 0.4166666666666667, "h:mm")]
    [InlineData("13:00:00.5", 0.5416724537037037, "mm:ss.0")]
    public void CreateCell_InfersExcelTimeFormatFromTheTypedShape(string typed, double serial, string format)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);

        var cell = CellEntryParser.CreateCell(typed, address, useR1C1ReferenceStyle: false, workbook);

        cell.Value.Should().BeOfType<DateTimeValue>().Which.Value.Should().BeApproximately(serial, 1e-9);
        workbook.GetStyle(cell.StyleId).NumberFormat.Should().Be(format);
    }

    [Theory]
    [InlineData("4-Jul", 7, 4, "d-mmm")]
    [InlineData("Jul 4", 7, 4, "d-mmm")]
    [InlineData("May 5", 5, 5, "d-mmm")]
    [InlineData("3/4", 3, 4, "d-mmm")]
    public void CreateCell_TypedDateWithoutAYearUsesTheCurrentYearAndDayMonthFormat(string typed, int month, int day, string format)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);

        var cell = CellEntryParser.CreateCell(typed, address, useR1C1ReferenceStyle: false, workbook);

        cell.Value.Should().Be(DateTimeValue.FromDateTime(new DateTime(DateTime.Today.Year, month, day)));
        workbook.GetStyle(cell.StyleId).NumberFormat.Should().Be(format);
    }

    [Theory]
    [InlineData("Dec 2026")]
    [InlineData("December 2026")]
    [InlineData("2026 Dec")]
    [InlineData("Dec-2026")]
    [InlineData("12/2026")]
    [InlineData("2026/12")]
    [InlineData("2026-12")]
    public void CreateCell_TypedMonthAndYearIsTheFirstOfTheMonthShownAsMonthYear(string typed)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);

        var cell = CellEntryParser.CreateCell(typed, address, useR1C1ReferenceStyle: false, workbook);

        cell.Value.Should().Be(DateTimeValue.FromDateTime(new DateTime(2026, 12, 1)));
        workbook.GetStyle(cell.StyleId).NumberFormat.Should().Be("mmm-yy");
    }

    [Theory]
    [InlineData("Dec 26", "d-mmm")]
    [InlineData("Dec-26", "d-mmm")]
    [InlineData("December 26", "d-mmm")]
    [InlineData("1-Dec-2026", "d-mmm-yy")]
    public void CreateCell_TypedMonthWithATwoDigitNumberStaysADayOfTheCurrentYear(string typed, string format)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);

        var cell = CellEntryParser.CreateCell(typed, address, useR1C1ReferenceStyle: false, workbook);

        cell.Value.Should().BeOfType<DateTimeValue>();
        workbook.GetStyle(cell.StyleId).NumberFormat.Should().Be(format);
    }

    [Theory]
    [InlineData("4-Jul-2026", "d-mmm-yy")]
    public void CreateCell_TypedDateWithAYearKeepsExcelsFormat(string typed, string format)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 1, 1);

        var cell = CellEntryParser.CreateCell(typed, address, useR1C1ReferenceStyle: false, workbook);

        cell.Value.Should().BeOfType<DateTimeValue>();
        workbook.GetStyle(cell.StyleId).NumberFormat.Should().Be(format);
    }

    [Fact]
    public void CreateCell_AltEnterLineBreakIsStoredAsLfAndTurnsOnWrapText()
    {
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var address = new CellAddress(sheet.Id, 2, 6);

        var cell = CellEntryParser.CreateCell("line1\r\nline2", address, useR1C1ReferenceStyle: false, workbook);

        cell.Value.Should().Be(new TextValue("line1\nline2"));
        workbook.GetStyle(cell.StyleId).WrapText.Should().BeTrue();
    }

    [Theory]
    [InlineData("Item-5")]
    [InlineData("A1")]
    [InlineData("Q1")]
    [InlineData("5-Item")]
    public void CreateCell_TextNextToANumberIsNotADate(string typed)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        CellEntryParser.CreateCell(typed, new CellAddress(SheetId.New(), 1, 1), useR1C1ReferenceStyle: false)
            .Value.Should().Be(new TextValue(typed));
    }

    [Theory]
    [InlineData("1234")]
    [InlineData("12.5")]
    public void CreateCell_LeavesAPlainNumberGeneral(string typed)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");

        var cell = CellEntryParser.CreateCell(typed, new CellAddress(sheet.Id, 1, 1), useR1C1ReferenceStyle: false, workbook);

        workbook.GetStyle(cell.StyleId).NumberFormat.Should().Be("General");
    }

    [Theory]
    [InlineData("12", 0.12d)]
    [InlineData("150", 1.5d)]
    [InlineData("-3", -0.03d)]
    [InlineData("0.5", 0.005d)]
    [InlineData("25%", 0.25d)]
    public void CreateCell_ReadsANumberTypedIntoAPercentCellAsAPercent(string typed, double expected)
    {
        // Excel automatic percent entry: every plain number is read as a percent (checked in Excel).
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        var style = workbook.GetStyle(StyleId.Default).Clone();
        style.NumberFormat = "0%";
        var formatted = Cell.FromValue(BlankValue.Instance);
        formatted.StyleId = workbook.RegisterStyle(style);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), formatted);

        var cell = CellEntryParser.CreateCell(typed, new CellAddress(sheet.Id, 1, 1), useR1C1ReferenceStyle: false, workbook);

        ((NumberValue)cell.Value).Value.Should().BeApproximately(expected, 1e-12);
    }

    // Desktop Excel (en-US) keeps these as text: the separators are not between groups of three.
    [Theory]
    [InlineData("1,2,3")]
    [InlineData("12,34")]
    [InlineData("1,234,56")]
    public void CreateCell_KeepsMisgroupedNumbersAsText(string typed)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");

        CellEntryParser.CreateCell(typed, Anchor, useR1C1ReferenceStyle: false)
            .Value.Should().Be(new TextValue(typed));
    }

    [Theory]
    [InlineData("1,234", 1234d)]
    [InlineData("12,345,678.5", 12345678.5d)]
    [InlineData("(1,000)", -1000d)]
    [InlineData("1234,567", 1234567d)]
    [InlineData("1,234,5678", 12345678d)]
    [InlineData("-1,000", -1000d)]
    public void CreateCell_ReadsWellGroupedNumbers(string typed, double expected)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");

        CellEntryParser.CreateCell(typed, Anchor, useR1C1ReferenceStyle: false)
            .Value.Should().Be(new NumberValue(expected));
    }
}
