using FluentAssertions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// Cases whose expected text is Excel's own cached TEXT() result in Apache POI's Excel-saved
/// DateFormatTests.xlsx (serials 19278.607951388887 = 1952-10-11 14:35:27 and
/// 37653.1702084375 = 2003-02-01 04:05:06.01).
/// </summary>
public class NumberFormatterExcelSavedCaseTests
{
    private const double Oct1952 = 19278.607951388887;
    private const double Feb2003 = 37653.1702084375;

    [Theory]
    [InlineData("d-m-y", Feb2003, "1-2-03")]
    [InlineData("D-M-Y", Oct1952, "11-10-52")]
    [InlineData("D-M-Y", Feb2003, "1-2-03")]
    [InlineData("DDD-MMM-YYY", Oct1952, "Sat-Oct-1952")]
    [InlineData("DDD-MMM-YYY", Feb2003, "Sat-Feb-2003")]
    [InlineData("d-m-y h:m:s", Feb2003, "1-2-03 4:5:6")]
    [InlineData("yyyyy", Feb2003, "2003")]
    public void YearRuns_ShowTwoOrFourDigits(string format, double serial, string expected) =>
        NumberFormatter.Format(new NumberValue(serial), format).Should().Be(expected);

    [Theory]
    [InlineData("hh:mm:ss a/p", Oct1952, "02:35:27 p")]
    [InlineData("hh:mm:ss a/p", Feb2003, "04:05:06 a")]
    [InlineData("H:M:S.00 a/p", Feb2003, "4:5:6.01 a")]
    [InlineData("d \\d\\a\\y\\s h a/p", Oct1952, "11 days 2 p")]
    [InlineData("hh:mm A/P", Oct1952, "02:35 P")]
    public void AmPmLetter_KeepsTheFormatsCase(string format, double serial, string expected) =>
        NumberFormatter.Format(new NumberValue(serial), format).Should().Be(expected);
}
