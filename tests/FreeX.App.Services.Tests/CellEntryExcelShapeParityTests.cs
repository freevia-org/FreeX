using System.Globalization;
using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Typed-entry results (value, inferred number format, displayed text) recorded from real Excel
/// (en-US) for date, time, number and error shapes.
/// </summary>
public sealed class CellEntryExcelShapeParityTests
{
    private static Cell Enter(string typed, out Workbook workbook)
    {
        workbook = new Workbook("Book1");
        var sheet = workbook.AddSheet("Sheet1");
        return CellEntryParser.CreateCell(typed, new CellAddress(sheet.Id, 1, 1), useR1C1ReferenceStyle: false, workbook);
    }

    [Theory]
    [InlineData("1/2/2020", 43832d, "m/d/yyyy", "1/2/2020")]
    [InlineData("2020-01-05", 43835d, "m/d/yyyy", "1/5/2020")]
    [InlineData("5 Jan 2020", 43835d, "d-mmm-yy", "5-Jan-20")]
    [InlineData("January 5, 2020", 43835d, "d-mmm-yy", "5-Jan-20")]
    [InlineData("3/2020", 43891d, "mmm-yy", "Mar-20")]
    [InlineData("Mar 2020", 43891d, "mmm-yy", "Mar-20")]
    [InlineData("1/32", 11689d, "mmm-yy", "Jan-32")]
    [InlineData("Feb 30", 10990d, "mmm-yy", "Feb-30")]
    [InlineData("2/29/1900", 60d, "m/d/yyyy", "2/29/1900")]
    [InlineData("1/2/2020 13:00", 43832.541666666664, "m/d/yyyy h:mm", null)]
    [InlineData("2020-01-05 10:30", 43835.4375, "m/d/yyyy h:mm", null)]
    [InlineData("12:30", 0.5208333333333334, "h:mm", "12:30")]
    [InlineData("12:30:45", 0.5213541666666667, "h:mm:ss", "12:30:45")]
    [InlineData("12:30 PM", 0.5208333333333334, "h:mm AM/PM", "12:30 PM")]
    [InlineData("10 PM", 0.9166666666666666, "h:mm AM/PM", "10:00 PM")]
    [InlineData("1:30:15 PM", 0.5626736111111111, "h:mm:ss AM/PM", null)]
    [InlineData("25:00", 1.0416666666666667, "[h]:mm:ss", "25:00:00")]
    [InlineData("100:30", 4.1875, "[h]:mm:ss", "100:30:00")]
    [InlineData("1:30:15.5", 0.06267939814814814, "mm:ss.0", "30:15.5")]
    [InlineData("$5", 5d, "$#,##0_);[Red]($#,##0)", "$5 ")]
    [InlineData("-$5", -5d, "$#,##0_);[Red]($#,##0)", "($5)")]
    [InlineData("$1,234.50", 1234.5, "$#,##0.00_);[Red]($#,##0.00)", null)]
    public void TypedDateAndTimeShapes_MatchExcelValueFormatAndText(string typed, double value, string format, string? text)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var cell = Enter(typed, out var workbook);

        var actual = cell.Value switch
        {
            NumberValue n => n.Value,
            DateTimeValue d => d.Value,
            _ => double.NaN,
        };
        actual.Should().BeApproximately(value, 1e-9);
        var numberFormat = workbook.GetStyle(cell.StyleId).NumberFormat;
        numberFormat.Should().Be(format);
        if (text is not null)
            NumberFormatter.Format(cell.Value, numberFormat).Should().Be(text);
    }

    [Theory]
    [InlineData("1,23")]
    [InlineData("1,2,3")]
    [InlineData("13/2")]
    [InlineData("5pm")]
    [InlineData("2020-01-05T10:30")]
    [InlineData("1/1/1899")]
    public void TypedShapesExcelKeepsAsText(string typed)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        Enter(typed, out _).Value.Should().Be(new TextValue(typed));
    }

    [Theory]
    [InlineData("#N/A")]
    [InlineData("#DIV/0!")]
    public void TypedErrorLiteralsBecomeErrorValues(string typed)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        Enter(typed, out _).Value.Should().Be(new ErrorValue(typed));
    }

    [Theory]
    [InlineData("12345678901234567890", 1.23456789012345E+19)]
    [InlineData("1.234567890123456", 1.23456789012345)]
    [InlineData("0.9999999999999999", 0.999999999999999)]
    [InlineData("0.1234567890123456789", 0.123456789012345)]
    [InlineData("-0", 0d)]
    public void TypedNumbersKeepFifteenSignificantDigitsTruncated(string typed, double expected)
    {
        using var cultureScope = TestCultureScope.CurrentCulture("en-US");
        var value = ((NumberValue)Enter(typed, out _).Value).Value;
        value.Should().Be(expected);
        double.IsNegative(value).Should().BeFalse();
    }
}
