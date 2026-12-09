using System.Globalization;

namespace FreeX.Core.Model;

/// <summary>
/// Excel-style default names for new workbooks and worksheets ("Book1", "Sheet1"), localized
/// for the UI language the way Microsoft Excel does it (e.g. German "Mappe1"/"Tabelle1",
/// French "Classeur1"/"Feuil1"). Names of workbooks and sheets read from files are never
/// changed; only names FreeX invents for new workbooks and worksheets use these prefixes.
/// </summary>
public static class DefaultDocumentNames
{
    /// <summary>The English (and invariant) workbook name prefix.</summary>
    public const string EnglishWorkbookPrefix = "Book";

    /// <summary>The English (and invariant) worksheet name prefix.</summary>
    public const string EnglishSheetPrefix = "Sheet";

    private static readonly Dictionary<string, (string Workbook, string Sheet)> PrefixesByCulture =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["bg"] = ("Книга", "Лист"),
            ["cs"] = ("Sešit", "List"),
            ["da"] = ("Mappe", "Ark"),
            ["de"] = ("Mappe", "Tabelle"),
            ["el"] = ("Βιβλίο", "Φύλλο"),
            ["es"] = ("Libro", "Hoja"),
            ["et"] = ("Töövihik", "Leht"),
            ["fi"] = ("Kirja", "Taul"),
            ["fr"] = ("Classeur", "Feuil"),
            ["ga"] = ("Leabhar", "Bileog"),
            ["hr"] = ("Knjiga", "List"),
            ["hu"] = ("Munkafüzet", "Munka"),
            ["it"] = ("Cartel", "Foglio"),
            ["lt"] = ("Knyga", "Lapas"),
            ["lv"] = ("Grāmata", "Lapa"),
            ["nb"] = ("Bok", "Ark"),
            ["nn"] = ("Bok", "Ark"),
            ["no"] = ("Bok", "Ark"),
            ["nl"] = ("Map", "Blad"),
            ["pl"] = ("Zeszyt", "Arkusz"),
            ["pt"] = ("Livro", "Folha"),
            ["pt-BR"] = ("Pasta", "Planilha"),
            ["ro"] = ("Registru", "Foaie"),
            ["sk"] = ("Zošit", "Hárok"),
            ["sl"] = ("Zvezek", "List"),
            ["sr"] = ("Knjiga", "List"),
            ["sr-Cyrl"] = ("Књига", "Лист"),
            ["sr-Latn"] = ("Knjiga", "List"),
            ["sv"] = ("Bok", "Blad"),
            ["tr"] = ("Kitap", "Sayfa"),
            ["uk"] = ("Книга", "Аркуш"),
        };

    /// <summary>The workbook name prefix for the current UI culture (e.g. "Book", "Mappe").</summary>
    public static string WorkbookPrefix => GetPrefixes(CultureInfo.CurrentUICulture).Workbook;

    /// <summary>The worksheet name prefix for the current UI culture (e.g. "Sheet", "Tabelle").</summary>
    public static string SheetPrefix => GetPrefixes(CultureInfo.CurrentUICulture).Sheet;

    /// <summary>The default name of the <paramref name="number"/>th new workbook (e.g. "Book1").</summary>
    public static string Workbook(int number) => WorkbookPrefix + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>The default name of the <paramref name="number"/>th new worksheet (e.g. "Sheet1").</summary>
    public static string Sheet(int number) => SheetPrefix + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The first default worksheet name ("Sheet1", "Sheet2", …, localized) that <paramref name="isAvailable"/>
    /// accepts, matching Excel, which picks the lowest unused number rather than the sheet count.
    /// </summary>
    public static string FirstAvailableSheetName(Func<string, bool> isAvailable)
    {
        ArgumentNullException.ThrowIfNull(isAvailable);

        var prefix = SheetPrefix;
        for (var index = 1; index <= 10_000; index++)
        {
            var name = prefix + index.ToString(CultureInfo.InvariantCulture);
            if (isAvailable(name))
                return name;
        }

        return $"{prefix}{Guid.NewGuid():N}"[..31];
    }

    /// <summary>
    /// True when <paramref name="name"/> is a default worksheet name ("Sheet" + digits) in English
    /// or in the current UI language.
    /// </summary>
    public static bool IsDefaultSheetName(string name) =>
        HasPrefixAndNumber(name, EnglishSheetPrefix) || HasPrefixAndNumber(name, SheetPrefix);

    /// <summary>The workbook and worksheet prefixes Excel uses for <paramref name="culture"/>.</summary>
    public static (string Workbook, string Sheet) GetPrefixes(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);

        // Walk "sr-Cyrl-RS" -> "sr-Cyrl" -> "sr" and "pt-PT" -> "pt"; the invariant culture ends the walk.
        for (var current = culture; !string.IsNullOrEmpty(current.Name); current = current.Parent)
        {
            if (PrefixesByCulture.TryGetValue(current.Name, out var prefixes))
                return prefixes;
        }

        return (EnglishWorkbookPrefix, EnglishSheetPrefix);
    }

    private static bool HasPrefixAndNumber(string name, string prefix)
    {
        if (name is null || name.Length <= prefix.Length ||
            !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (var c in name.AsSpan(prefix.Length))
        {
            if (c < '0' || c > '9')
                return false;
        }

        return true;
    }
}
