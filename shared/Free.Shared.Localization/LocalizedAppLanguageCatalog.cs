using System.Globalization;

namespace Free.Shared.Localization;

public abstract class LocalizedAppLanguageCatalog<TCatalog>
    where TCatalog : class
{
    public const string SystemDefaultCultureName = AppLanguageCatalogCore.SystemDefaultCultureName;
    public const string EnglishUnitedStatesCultureName = AppLanguageCatalogCore.EnglishUnitedStatesCultureName;
    public const string PseudoLocalizationCultureName = AppLanguageCatalogCore.PseudoLocalizationCultureName;

    protected LocalizedAppLanguageCatalog()
    {
    }

    public static IReadOnlyList<AppLanguageOption> GetAvailableLanguages() =>
        GetAvailableLanguages(AppContext.BaseDirectory);

    public static IReadOnlyList<AppLanguageOption> GetAvailableLanguages(string resourceProbeDirectory) =>
        AppLanguageCatalogCore.GetAvailableLanguages(
            resourceProbeDirectory,
            LocalizedResourceCatalog<TCatalog>.LanguageDefinition,
            static (cultureName, displayName) => new AppLanguageOption(cultureName, displayName));

    public static IReadOnlyList<AppLanguageOption> CreateOptions(IEnumerable<string> satelliteCultureNames) =>
        AppLanguageCatalogCore.CreateOptions(
            satelliteCultureNames,
            LocalizedResourceCatalog<TCatalog>.LanguageDefinition,
            static (cultureName, displayName) => new AppLanguageOption(cultureName, displayName));

    public static string NormalizeCultureName(string? cultureName) =>
        AppLanguageCatalogCore.NormalizeCultureName(cultureName);

    public static CultureInfo ResolveCulture(string? cultureName, CultureInfo fallbackCulture) =>
        AppLanguageCatalogCore.ResolveCulture(cultureName, fallbackCulture);

    /// <summary>
    /// The UI culture "System default" stands for, given the OS's ordered preferred languages (empty
    /// where the OS gives no such list, which keeps <paramref name="fallbackCulture"/>). When the OS
    /// lists languages but none ships, the app's development language (en-US) is used, as macOS does.
    /// </summary>
    public static CultureInfo ResolvePreferredSystemCulture(
        IReadOnlyList<string> preferredLanguageTags,
        CultureInfo fallbackCulture) =>
        ResolvePreferredSystemCulture(
            preferredLanguageTags,
            GetAvailableLanguages().Select(option => option.CultureName),
            fallbackCulture);

    public static CultureInfo ResolvePreferredSystemCulture(
        IReadOnlyList<string> preferredLanguageTags,
        IEnumerable<string> availableCultureNames,
        CultureInfo fallbackCulture)
    {
        ArgumentNullException.ThrowIfNull(preferredLanguageTags);
        ArgumentNullException.ThrowIfNull(fallbackCulture);
        if (preferredLanguageTags.Count == 0)
            return fallbackCulture;

        var selected = AppLanguageCatalogCore.SelectPreferredCultureName(preferredLanguageTags, availableCultureNames);
        return CultureInfo.GetCultureInfo(selected ?? EnglishUnitedStatesCultureName);
    }

    public static bool IsPseudoLocalizationCulture(string? cultureName) =>
        AppLanguageCatalogCore.IsPseudoLocalizationCulture(cultureName);
}
