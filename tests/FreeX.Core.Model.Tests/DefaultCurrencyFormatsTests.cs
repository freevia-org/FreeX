using System.Globalization;
using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class DefaultCurrencyFormatsTests
{
    [Theory]
    [InlineData("en-US", "$")]
    [InlineData("en-GB", "£")]
    [InlineData("de-DE", "€")]
    public void DefaultsUseTheCultureCurrencySymbol(string cultureName, string symbol)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);

        DefaultCurrencyFormats.Accounting(culture: culture)
            .Should().Be($"_({symbol}* #,##0.00_);_({symbol}* (#,##0.00);_({symbol}* \"-\"??_);_(@_)");
        DefaultCurrencyFormats.Accounting(0, culture)
            .Should().Be($"_({symbol}* #,##0_);_({symbol}* (#,##0);_({symbol}* \"-\"_);_(@_)");
        DefaultCurrencyFormats.Currency(culture).Should().Be($"{symbol}#,##0.00");
        DefaultCurrencyFormats.CurrencyShortcut(culture).Should().Be($"{symbol}#,##0.00_);[Red]({symbol}#,##0.00)");
    }

    [Fact]
    public void MultiCharacterCurrencySymbolsAreQuotedAsLiteralText()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("en-US").Clone();
        culture.NumberFormat.CurrencySymbol = "CHF";

        DefaultCurrencyFormats.Currency(culture).Should().Be("\"CHF\"#,##0.00");
        DefaultCurrencyFormats.Accounting(culture: culture).Should().Contain("_(\"CHF\"* ");
    }
}
