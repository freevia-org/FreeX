using System.Globalization;
using Free.Shared.Localization;
using FreeX.App.Localization;
using Xunit;

namespace FreeX.App.Localization.Tests;

/// <summary>
/// "System default" on macOS must follow the user's preferred-language order (as native Mac apps
/// do), not the Region setting .NET derives CurrentUICulture from.
/// </summary>
public sealed class PreferredSystemLanguageTests
{
    private static readonly string[] Shipped =
    [
        "en-US", "en-GB", "de-AT", "de-CH", "de-DE", "fr-CA", "fr-FR", "pt-BR", "pt-PT",
        "sr-Cyrl-RS", "sr-Latn-RS", "nb-NO", "es-ES", "es-MX", AppLanguageCatalogCore.PseudoLocalizationCultureName
    ];

    [Theory]
    [InlineData(new[] { "en-DE", "de-DE" }, "en-US")]      // English first, German region: English UI
    [InlineData(new[] { "en-GB", "de-DE" }, "en-GB")]
    [InlineData(new[] { "de-US", "en-US" }, "de-DE")]      // German first, US region
    [InlineData(new[] { "de" }, "de-DE")]
    [InlineData(new[] { "de-CH" }, "de-CH")]
    [InlineData(new[] { "de-LI" }, "de-DE")]
    [InlineData(new[] { "ja-JP", "fr-CA" }, "fr-CA")]      // first unshipped language is skipped
    [InlineData(new[] { "fr-BE" }, "fr-FR")]
    [InlineData(new[] { "pt" }, "pt-BR")]
    [InlineData(new[] { "pt-PT" }, "pt-PT")]
    [InlineData(new[] { "sr-Latn-ME" }, "sr-Latn-RS")]
    [InlineData(new[] { "sr" }, "sr-Cyrl-RS")]
    [InlineData(new[] { "sr-RS" }, "sr-Cyrl-RS")]
    [InlineData(new[] { "sr-Latn" }, "sr-Latn-RS")]
    [InlineData(new[] { "es-419" }, "es-ES")]
    [InlineData(new[] { "en_US" }, "en-US")]
    [InlineData(new[] { "not a tag", "nb-NO" }, "nb-NO")]
    public void SelectsFirstShippedPreferredLanguage(string[] preferred, string expected) =>
        Assert.Equal(expected, AppLanguageCatalogCore.SelectPreferredCultureName(preferred, Shipped));

    [Fact]
    public void NoShippedPreferredLanguage_ReturnsNull() =>
        Assert.Null(AppLanguageCatalogCore.SelectPreferredCultureName(["ja-JP", "ko-KR"], Shipped));

    [Fact]
    public void ResolvePreferredSystemCulture_EmptyListKeepsFallback()
    {
        var fallback = CultureInfo.GetCultureInfo("de-DE");
        Assert.Same(fallback, AppLanguageCatalog.ResolvePreferredSystemCulture([], Shipped, fallback));
    }

    [Fact]
    public void ResolvePreferredSystemCulture_UnshippedLanguagesUseDevelopmentLanguage() =>
        Assert.Equal(
            "en-US",
            AppLanguageCatalog.ResolvePreferredSystemCulture(["ja-JP"], Shipped, CultureInfo.GetCultureInfo("de-DE")).Name);

    [Fact]
    public void ResolvePreferredSystemCulture_FollowsPreferredOrderOverRegion() =>
        Assert.Equal(
            "en-US",
            AppLanguageCatalog.ResolvePreferredSystemCulture(["en-DE", "de-DE"], Shipped, CultureInfo.GetCultureInfo("de-DE")).Name);
}
