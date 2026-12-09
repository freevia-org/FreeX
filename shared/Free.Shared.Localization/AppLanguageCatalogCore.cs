using System.Globalization;

namespace Free.Shared.Localization;

public sealed class AppLanguageCatalogDefinition
{
    public AppLanguageCatalogDefinition(
        string satelliteAssemblyName,
        string sharedSatelliteAssemblyName,
        Func<string, string> getText,
        Func<string, string> getNeutralText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(satelliteAssemblyName);
        ArgumentException.ThrowIfNullOrWhiteSpace(sharedSatelliteAssemblyName);
        ArgumentNullException.ThrowIfNull(getText);
        ArgumentNullException.ThrowIfNull(getNeutralText);

        SatelliteAssemblyName = satelliteAssemblyName;
        SharedSatelliteAssemblyName = sharedSatelliteAssemblyName;
        GetText = getText;
        GetNeutralText = getNeutralText;
    }

    public string SatelliteAssemblyName { get; }

    public string SharedSatelliteAssemblyName { get; }

    public Func<string, string> GetText { get; }

    public Func<string, string> GetNeutralText { get; }
}

public static class AppLanguageCatalogCore
{
    public const string SystemDefaultCultureName = "";
    public const string EnglishUnitedStatesCultureName = "en-US";
    public const string PseudoLocalizationCultureName = LocalizedTextCatalog.PseudoLocalizationCultureName;

    public static IReadOnlyList<TOption> GetAvailableLanguages<TOption>(
        string resourceProbeDirectory,
        AppLanguageCatalogDefinition definition,
        Func<string, string, TOption> createOption) =>
        CreateOptions(
            EnumerateSatelliteCultureNames(resourceProbeDirectory, definition),
            definition,
            createOption);

    public static IReadOnlyList<TOption> CreateOptions<TOption>(
        IEnumerable<string> satelliteCultureNames,
        AppLanguageCatalogDefinition definition,
        Func<string, string, TOption> createOption)
    {
        ArgumentNullException.ThrowIfNull(satelliteCultureNames);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(createOption);

        var seenCultureNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            EnglishUnitedStatesCultureName,
            PseudoLocalizationCultureName
        };

        var options = new List<TOption>
        {
            createOption(SystemDefaultCultureName, definition.GetText("Options_AppLanguageSystemDefault")),
            createOption(EnglishUnitedStatesCultureName, definition.GetText("Options_AppLanguageEnglishUnitedStates")),
            createOption(
                PseudoLocalizationCultureName,
                PseudoLocalization.Expand(definition.GetNeutralText("Options_AppLanguageEnglishUnitedStates")))
        };

        var satelliteOptions = satelliteCultureNames
            .Select(NormalizeCultureName)
            .Where(cultureName => !string.IsNullOrWhiteSpace(cultureName))
            .Where(seenCultureNames.Add)
            .Select(cultureName => CultureInfo.GetCultureInfo(cultureName))
            .OrderBy(culture => culture.NativeName, StringComparer.CurrentCultureIgnoreCase)
            .Select(culture => createOption(culture.Name, culture.NativeName));

        options.AddRange(satelliteOptions);
        return options;
    }

    public static string NormalizeCultureName(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName))
            return SystemDefaultCultureName;

        try
        {
            var trimmedCultureName = cultureName.Trim();
            if (LocalizedTextCatalog.IsPseudoLocalizationCulture(trimmedCultureName))
                return PseudoLocalizationCultureName;

            var culture = CultureInfo.GetCultureInfo(trimmedCultureName);
            return string.Equals(trimmedCultureName, culture.Name, StringComparison.OrdinalIgnoreCase)
                ? culture.Name
                : SystemDefaultCultureName;
        }
        catch (CultureNotFoundException)
        {
            return SystemDefaultCultureName;
        }
    }

    public static CultureInfo ResolveCulture(string? cultureName, CultureInfo fallbackCulture)
    {
        ArgumentNullException.ThrowIfNull(fallbackCulture);

        var normalizedCultureName = NormalizeCultureName(cultureName);
        return string.IsNullOrEmpty(normalizedCultureName)
            ? fallbackCulture
            : CultureInfo.GetCultureInfo(normalizedCultureName);
    }

    /// <summary>
    /// Picks the UI language for "System default" from the operating system's ordered list of
    /// preferred languages, the way a native macOS app does: the first preferred language this
    /// build ships wins, even when a lower-ranked language matches the region exactly. .NET on
    /// macOS instead derives <see cref="CultureInfo.CurrentUICulture"/> from the Region setting
    /// (AppleLocale), so a Mac set to English with a German region showed a German UI.
    /// </summary>
    /// <param name="preferredLanguageTags">BCP-47 tags, most preferred first (e.g. "en-DE", "de").</param>
    /// <param name="availableCultureNames">Culture names this build ships, including en-US.</param>
    /// <returns>The chosen culture name, or null when no preferred language is shipped.</returns>
    public static string? SelectPreferredCultureName(
        IEnumerable<string> preferredLanguageTags,
        IEnumerable<string> availableCultureNames)
    {
        ArgumentNullException.ThrowIfNull(preferredLanguageTags);
        ArgumentNullException.ThrowIfNull(availableCultureNames);

        var available = availableCultureNames
            .Select(NormalizeCultureName)
            .Where(name => name.Length > 0 && !LocalizedTextCatalog.IsPseudoLocalizationCulture(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(CultureInfo.GetCultureInfo)
            .ToList();
        if (available.Count == 0)
            return null;

        foreach (var tag in preferredLanguageTags)
        {
            if (TryGetCulture(tag) is not { } preferred)
                continue;

            if (SelectForPreferred(preferred, available) is { } match)
                return match.Name;
        }

        return null;
    }

    private static CultureInfo? SelectForPreferred(CultureInfo preferred, IReadOnlyList<CultureInfo> available)
    {
        // 1. Exact match ("de-AT" ships as de-AT).
        var exact = available.FirstOrDefault(c => string.Equals(c.Name, preferred.Name, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
            return exact;

        // 2. Walk the preferred tag's parents ("sr-Latn-ME" -> "sr-Latn" -> "sr"); at each level take
        // the shipped culture under that parent, preferring the region the tag names, then the
        // language's default specific culture ("de" -> de-DE, "pt" -> pt-BR, "sr" -> sr-Cyrl-RS).
        for (var level = preferred; !string.IsNullOrEmpty(level.Name); level = level.Parent)
        {
            var candidates = available.Where(c => IsUnder(c, level)).ToList();
            if (candidates.Count == 0)
                continue;

            var region = TryGetRegionName(preferred);
            var sameRegion = region is null
                ? null
                : candidates.FirstOrDefault(c => string.Equals(TryGetRegionName(c), region, StringComparison.OrdinalIgnoreCase));
            if (sameRegion is not null)
                return sameRegion;

            var specificDefault = TryCreateSpecificCultureName(level);
            return candidates.FirstOrDefault(c => string.Equals(c.Name, specificDefault, StringComparison.OrdinalIgnoreCase))
                ?? candidates.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).First();
        }

        return null;
    }

    private static bool IsUnder(CultureInfo culture, CultureInfo ancestor)
    {
        for (var current = culture; !string.IsNullOrEmpty(current.Name); current = current.Parent)
        {
            if (string.Equals(current.Name, ancestor.Name, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static CultureInfo? TryGetCulture(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return null;

        try
        {
            // Apple writes "zh-Hans-CN" style tags, but older lists can carry "en_US".
            var normalized = tag.Trim().Replace('_', '-');

            // Apple lists Serbian (Cyrillic) as plain "sr" ("sr-RS" with a region) and Serbian
            // (Latin) as "sr-Latn"; ICU's default script for "sr" is Latin, so make it explicit.
            var parts = normalized.Split('-');
            if (string.Equals(parts[0], "sr", StringComparison.OrdinalIgnoreCase) &&
                !parts.Skip(1).Any(part => part.Length == 4))
            {
                normalized = string.Join('-', new[] { parts[0], "Cyrl" }.Concat(parts.Skip(1)));
            }

            var culture = CultureInfo.GetCultureInfo(normalized);
            return string.IsNullOrEmpty(culture.Name) ? null : culture;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    private static string? TryGetRegionName(CultureInfo culture)
    {
        if (culture.IsNeutralCulture)
            return null;

        try
        {
            return new RegionInfo(culture.Name).TwoLetterISORegionName;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static string? TryCreateSpecificCultureName(CultureInfo culture)
    {
        try
        {
            return CultureInfo.CreateSpecificCulture(culture.Name).Name;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public static bool IsPseudoLocalizationCulture(string? cultureName) =>
        LocalizedTextCatalog.IsPseudoLocalizationCulture(NormalizeCultureName(cultureName));

    private static IEnumerable<string> EnumerateSatelliteCultureNames(
        string baseDirectory,
        AppLanguageCatalogDefinition definition)
    {
        var appCultures = SatelliteCultureCatalog.GetPackagedCultureNames(
            baseDirectory,
            definition.SatelliteAssemblyName);
        var sharedCultures = SatelliteCultureCatalog.GetPackagedCultureNames(
            baseDirectory,
            definition.SharedSatelliteAssemblyName);

        return appCultures.Intersect(sharedCultures, StringComparer.OrdinalIgnoreCase);
    }
}
