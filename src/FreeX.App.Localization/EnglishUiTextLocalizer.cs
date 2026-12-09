using System.Globalization;

namespace FreeX.App.Localization;

/// <summary>
/// Translates a piece of neutral-English UI text (a ribbon group header, button label, menu item or
/// tooltip authored in the shared declarative ribbon definition) by finding the catalog entries whose
/// neutral value is exactly that text and returning the current UI culture's translation.
/// </summary>
/// <remarks>
/// The declarative ribbon (FreeX.Ribbon.Definitions) is authored in English and shared by the WPF and
/// Avalonia hosts; only its tab headers carried resource keys, so every group, button and menu stayed
/// English in every language although the catalog already translates them (MainWindow_Text_*,
/// MainWindow_Content_*, ...). Matching by neutral value reuses those translations without giving
/// each of ~900 definition strings its own key. When several keys share the English text, keys of
/// the ribbon's own families win, and a key that is actually translated for the current culture wins
/// over one that only falls back to English.
/// </remarks>
public static class EnglishUiTextLocalizer
{
    private static readonly string[] PreferredKeyPrefixes =
    [
        "MainWindow_Text_",
        "MainWindow_Content_",
        "MainWindow_Header_",
        "MainWindow_TooltipTitle_",
        "MainWindow_TooltipDescription_",
        "MainWindow_",
    ];

    private static readonly Lazy<IReadOnlyDictionary<string, string[]>> KeysByNeutralText = new(BuildIndex);

    public static string Localize(string englishText)
    {
        if (string.IsNullOrWhiteSpace(englishText) ||
            !KeysByNeutralText.Value.TryGetValue(englishText, out var keys))
        {
            return englishText;
        }

        if (Loc.IsPseudoLocalizationCulture(CultureInfo.CurrentUICulture.Name))
            return Loc.Get(keys[0]);

        foreach (var key in keys)
        {
            var localized = Loc.Get(key);
            if (!string.IsNullOrEmpty(localized) && !string.Equals(localized, englishText, StringComparison.Ordinal))
                return localized;
        }

        return englishText;
    }

    private static IReadOnlyDictionary<string, string[]> BuildIndex() =>
        Loc.GetNeutralResourceKeys()
            .Select(key => (Key: key, Text: Loc.GetNeutral(key)))
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Text))
            .GroupBy(entry => entry.Text, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => group
                    .Select(entry => entry.Key)
                    .OrderBy(KeyRank)
                    .ThenBy(key => key, StringComparer.Ordinal)
                    .ToArray(),
                StringComparer.Ordinal);

    private static int KeyRank(string key)
    {
        for (var i = 0; i < PreferredKeyPrefixes.Length; i++)
        {
            if (key.StartsWith(PreferredKeyPrefixes[i], StringComparison.Ordinal))
                return i;
        }

        return PreferredKeyPrefixes.Length;
    }
}
