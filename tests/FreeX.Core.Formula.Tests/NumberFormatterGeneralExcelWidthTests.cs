using FreeX.Core.Formula;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Formula.Tests;

/// <summary>
/// General number display by column width, from Excel 365 (Range.Text) in a 40-wide column, an
/// 8.43 column showing 8 characters and a 6-wide column showing 6. Width arguments are the
/// formatter's character estimate, which gets a 3-character General bonus.
/// </summary>
public class NumberFormatterGeneralExcelWidthTests
{
    [Theory]
    [InlineData(123456789012d, "1.23457E+11", "1.23E+11", "1E+11")]
    [InlineData(100000000000000d, "1E+14", "1E+14", "1E+14")]
    [InlineData(0.000012345, "0.000012345", "1.23E-05", "1E-05")]
    [InlineData(0.0000123456789, "1.23457E-05", "1.23E-05", "1E-05")]
    [InlineData(1234567.891, "1234567.891", "1234568", "1E+06")]
    [InlineData(1d / 3, "0.333333333", "0.333333", "0.3333")]
    [InlineData(12345678901d, "12345678901", "1.23E+10", "1E+10")]
    [InlineData(-0.000012345, "-0.000012345", "-1.2E-05", "-1E-05")]
    [InlineData(1.234E-10, "1.234E-10", "1.23E-10", "1E-10")]
    [InlineData(99999999999.5, "1E+11", "1E+11", "1E+11")]
    [InlineData(1234.5678901234, "1234.56789", "1234.568", "1234.6")]
    [InlineData(2d / 3 * 1000000, "666666.6667", "666666.7", "666667")]
    public void MatchesExcel(double value, string wide, string eightCharacters, string sixCharacters)
    {
        NumberFormatter.Format(new NumberValue(value), "General", 37).Should().Be(wide);
        NumberFormatter.Format(new NumberValue(value), "General", 5).Should().Be(eightCharacters);
        NumberFormatter.Format(new NumberValue(value), "General", 3).Should().Be(sixCharacters);
    }
}
