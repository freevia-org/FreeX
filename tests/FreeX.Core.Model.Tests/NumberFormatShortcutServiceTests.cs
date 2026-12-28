using System.Globalization;
using FreeX.Core.Commands;
using FluentAssertions;

namespace FreeX.Core.Model.Tests;

public sealed class NumberFormatShortcutServiceTests
{
    [Theory]
    [InlineData(NumberFormatShortcut.General, "General")]
    [InlineData(NumberFormatShortcut.Number, "#,##0.00")]
    [InlineData(NumberFormatShortcut.Currency, "$#,##0.00_);[Red]($#,##0.00)")]
    [InlineData(NumberFormatShortcut.Percentage, "0%")]
    [InlineData(NumberFormatShortcut.Date, "d-mmm-yy")]
    [InlineData(NumberFormatShortcut.Time, "h:mm AM/PM")]
    [InlineData(NumberFormatShortcut.Scientific, "0.00E+00")]
    public void GetFormat_ReturnsExcelCompatibleFormatCode(NumberFormatShortcut shortcut, string expected)
    {
        NumberFormatShortcutService.GetFormat(shortcut, CultureInfo.GetCultureInfo("en-US")).Should().Be(expected);
    }

    [Fact]
    public void CurrencyShortcut_UsesTheSelectedCultureSymbol()
    {
        NumberFormatShortcutService.GetFormat(NumberFormatShortcut.Currency, CultureInfo.GetCultureInfo("en-GB"))
            .Should().Be("£#,##0.00_);[Red](£#,##0.00)");
    }
}
