using System.Globalization;
using FluentAssertions;
using FreeX.App.Services;

namespace FreeX.App.Services.Tests;

public sealed class HomeNumberFormatDefaultCultureTests
{
    [Theory]
    [InlineData("Currency", "£#,##0.00")]
    [InlineData("Accounting", "_(£* #,##0.00_);_(£* (#,##0.00);_(£* \"-\"??_);_(@_)")]
    [InlineData("Number", "0.00")]
    public void DefaultOptionsUseTheSelectedCultureOnlyForCurrencyFormats(string label, string expected)
    {
        var option = HomeNumberFormatDropdownPlanner.Options.Single(item => item.Label == label);
        HomeNumberFormatDropdownPlanner.ResolveDefaultOptionCode(option, CultureInfo.GetCultureInfo("en-GB"))
            .Should().Be(expected);
    }

    [Fact]
    public void ExplicitAccountingSymbolsKeepTheirExistingCodes()
    {
        HomeNumberFormatDropdownPlanner.ResolveAccountingNumberFormatCode("£")
            .Should().Be(HomeNumberFormatDropdownPlanner.AccountingSymbolOptions.Single(option => option.Symbol == "£").NumberFormatCode);
    }
}
