using FluentAssertions;

namespace FreeX.App.Services.Tests;

/// <summary>
/// Excel keeps a number typed in a formula in its own form: =MAX({-1.5,2E3,TRUE}) is stored and
/// shown as =MAX({-1.5,2000,TRUE}). References, names and text are left alone.
/// </summary>
public sealed class FormulaEntryNumberFormTests
{
    [Theory]
    [InlineData("MAX({-1.5,2E3,TRUE})", "MAX({-1.5,2000,TRUE})")]
    [InlineData("A1*1.50+.5", "A1*1.5+0.5")]
    [InlineData("007+1e2", "7+100")]
    [InlineData("1E+20*2", "1E+20*2")]
    [InlineData("SUM(1:3)+LOG10(A1)", "SUM(1:3)+LOG10(A1)")]
    [InlineData("\"2E3\"&Sheet1!B2&$C$10", "\"2E3\"&Sheet1!B2&$C$10")]
    [InlineData("Table1[2E3]+50%", "Table1[2E3]+50%")]
    public void TypedNumbers_TakeExcelsForm(string typed, string expected)
    {
        FormulaEntryNormalizer.NormalizeCasing(typed).Should().Be(expected);
    }
}
