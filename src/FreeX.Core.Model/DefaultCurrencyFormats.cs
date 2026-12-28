using System.Globalization;

namespace FreeX.Core.Model;

/// <summary>Number formats for the user's default currency, independent of explicit symbol choices.</summary>
public static class DefaultCurrencyFormats
{
    public static string Accounting(int decimals = 2, CultureInfo? culture = null)
    {
        var symbol = FormatSymbol(culture ?? CultureInfo.CurrentCulture);
        var fraction = DecimalPart(decimals);
        var zero = "\"-\"" + new string('?', decimals);
        return $"_({symbol}* #,##0{fraction}_);_({symbol}* (#,##0{fraction});_({symbol}* {zero}_);_(@_)";
    }

    public static string Currency(CultureInfo? culture = null) =>
        $"{FormatSymbol(culture ?? CultureInfo.CurrentCulture)}#,##0.00";

    public static string CurrencyShortcut(CultureInfo? culture = null)
    {
        var symbol = FormatSymbol(culture ?? CultureInfo.CurrentCulture);
        return $"{symbol}#,##0.00_);[Red]({symbol}#,##0.00)";
    }

    private static string DecimalPart(int decimals)
    {
        if (decimals is < 0 or > 30)
            throw new ArgumentOutOfRangeException(nameof(decimals));
        return decimals == 0 ? "" : "." + new string('0', decimals);
    }

    private static string FormatSymbol(CultureInfo culture)
    {
        var symbol = culture.NumberFormat.CurrencySymbol;
        if (symbol.Length == 1 && (symbol == "$" || char.GetUnicodeCategory(symbol[0]) == UnicodeCategory.CurrencySymbol))
            return symbol;

        // Multi-character symbols are literal text in Excel's number-format grammar.
        return "\"" + symbol.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
    }
}
