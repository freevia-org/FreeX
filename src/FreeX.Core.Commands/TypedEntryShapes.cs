using System.Globalization;
using System.Text.RegularExpressions;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Excel's typed-entry shape recognition shared by typed cell entry and external-text paste: which
/// literals become errors, which time and month-name shapes become date/time serials, and which
/// number format Excel attaches to each date/time shape (probed against real Excel, en-US).
/// </summary>
public static partial class TypedEntryShapes
{
    /// <summary>Excel's currency format for a typed "$5" in an en-US workbook.</summary>
    public const string CurrencyFormat = "$#,##0_);[Red]($#,##0)";
    public const string CurrencyFormatWithDecimals = "$#,##0.00_);[Red]($#,##0.00)";

    private static readonly string[] ErrorLiterals =
        ["#N/A", "#DIV/0!", "#VALUE!", "#REF!", "#NAME?", "#NUM!", "#NULL!"];

    public static bool TryParseErrorLiteral(string text, out ErrorValue error)
    {
        foreach (var literal in ErrorLiterals)
        {
            if (string.Equals(text, literal, StringComparison.OrdinalIgnoreCase))
            {
                error = new ErrorValue(literal);
                return true;
            }
        }

        error = null!;
        return false;
    }

    /// <summary>Excel's grouped-number rule: a first group of 1-3 digits, then groups of exactly three.</summary>
    public static bool HasValidGrouping(string text, string groupSeparator)
    {
        if (string.IsNullOrEmpty(groupSeparator) || groupSeparator.Length != 1 || char.IsWhiteSpace(groupSeparator[0]))
            return true;

        if (!text.Contains(groupSeparator, StringComparison.Ordinal))
            return true;

        var start = 0;
        while (start < text.Length && !char.IsAsciiDigit(text[start]))
            start++;
        var end = start;
        while (end < text.Length && (char.IsAsciiDigit(text[end]) || text[end] == groupSeparator[0]))
            end++;

        var integerPart = text[start..end];
        if (!integerPart.Contains(groupSeparator[0]))
            return true;

        var groups = integerPart.Split(groupSeparator[0]);
        if (groups[0].Length is < 1 or > 3)
            return false;

        for (var i = 1; i < groups.Length; i++)
        {
            if (groups[i].Length != 3)
                return false;
        }

        return true;
    }

    /// <summary>
    /// Excel keeps only the first 15 significant digits of a typed number and zeroes (truncates, not
    /// rounds) the rest.
    /// </summary>
    public static double TruncateTypedDigits(string numericText, double parsed)
    {
        var decimalSeparator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
        var mantissa = numericText;
        var explicitExponent = 0;
        var eIndex = numericText.IndexOfAny(['e', 'E']);
        if (eIndex >= 0)
        {
            mantissa = numericText[..eIndex];
            if (!int.TryParse(numericText[(eIndex + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out explicitExponent))
                return parsed;
        }

        var digits = new System.Text.StringBuilder();
        var integerDigits = -1;
        var leadingZeros = 0;
        foreach (var ch in mantissa)
        {
            if (decimalSeparator.Length == 1 && ch == decimalSeparator[0])
            {
                integerDigits = digits.Length + leadingZeros;
                continue;
            }

            if (!char.IsAsciiDigit(ch))
                continue;
            if (digits.Length == 0 && ch == '0')
            {
                leadingZeros++;
                continue;
            }

            digits.Append(ch);
        }

        if (digits.Length <= 15)
            return parsed;

        if (integerDigits < 0)
            integerDigits = digits.Length + leadingZeros;

        var exponent = integerDigits - leadingZeros - 1 + explicitExponent;
        var text = (parsed < 0 ? "-" : "") + digits[0] + "." + digits.ToString(1, 14) + "E" + exponent.ToString(CultureInfo.InvariantCulture);
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ? result : parsed;
    }

    [GeneratedRegex(@"^(\d{1,4}):(\d{1,2})(?::(\d{1,2})(?:\.(\d+))?)?(?:\s*([AaPp][Mm]))?$")]
    private static partial Regex TimeRegex();

    [GeneratedRegex(@"^(\d{1,2})\s+([AaPp][Mm])$")]
    private static partial Regex HourMeridiemRegex();

    /// <summary>Time-of-day entry: h:mm, h:mm:ss, AM/PM forms, hours of 24 or more, fractional seconds.</summary>
    public static bool TryParseTime(string text, out double value, out string format)
    {
        value = 0;
        format = "h:mm";
        var trimmed = text.Trim();

        var hourMeridiem = HourMeridiemRegex().Match(trimmed);
        if (hourMeridiem.Success)
        {
            var hour = int.Parse(hourMeridiem.Groups[1].Value, CultureInfo.InvariantCulture);
            if (hour is < 1 or > 12)
                return false;
            value = To24Hour(hour, hourMeridiem.Groups[2].Value) / 24d;
            format = "h:mm AM/PM";
            return true;
        }

        var match = TimeRegex().Match(trimmed);
        if (!match.Success)
            return false;

        var h = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var m = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        var hasSeconds = match.Groups[3].Success;
        var s = hasSeconds ? int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
        var fraction = match.Groups[4].Success
            ? double.Parse("0." + match.Groups[4].Value, CultureInfo.InvariantCulture)
            : 0d;
        var meridiem = match.Groups[5].Success ? match.Groups[5].Value : null;

        if (m > 59 || s > 59)
            return false;

        if (meridiem is not null)
        {
            if (h is < 1 or > 12)
                return false;
            h = To24Hour(h, meridiem);
        }
        else if (h > 9999)
        {
            return false;
        }

        value = (h * 3600d + m * 60d + s + fraction) / 86400d;
        if (fraction > 0)
            format = "mm:ss.0";
        else if (meridiem is not null)
            format = hasSeconds ? "h:mm:ss AM/PM" : "h:mm AM/PM";
        else if (h >= 24)
            format = "[h]:mm:ss";
        else
            format = hasSeconds ? "h:mm:ss" : "h:mm";

        return true;
    }

    private static int To24Hour(int hour12, string meridiem)
    {
        var pm = meridiem.StartsWith('P') || meridiem.StartsWith('p');
        var hour = hour12 % 12;
        return pm ? hour + 12 : hour;
    }

    /// <summary>
    /// True when the culture orders a short date month-first (en-US), the only case where the
    /// "m/d/yyyy"-style formats Excel attaches are rendered by FreeX the same way.
    /// </summary>
    public static bool UsesMonthFirstDates() =>
        CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern.StartsWith("M/", StringComparison.Ordinal);

    [GeneratedRegex(@"^([A-Za-z\.]{3,})[\s\-/,\.]*(\d{1,4})$")]
    private static partial Regex MonthThenNumberRegex();

    [GeneratedRegex(@"^(\d{1,2})[\s\-/\.]*([A-Za-z\.]{3,})$")]
    private static partial Regex DayThenMonthRegex();

    [GeneratedRegex(@"^(\d{1,2})/(\d{1,2})$")]
    private static partial Regex SlashPairRegex();

    /// <summary>Month-name shapes and the month/year fallback of a slash pair whose day is impossible.</summary>
    public static bool TryParseMonthShape(string text, out double serial, out string format)
    {
        serial = 0;
        format = "d-mmm";
        var trimmed = text.Trim();
        var today = DateTime.Today;

        var monthFirst = MonthThenNumberRegex().Match(trimmed);
        if (monthFirst.Success && TryMonth(monthFirst.Groups[1].Value, out var month))
        {
            var number = int.Parse(monthFirst.Groups[2].Value, CultureInfo.InvariantCulture);
            var digits = monthFirst.Groups[2].Value.Length;
            if (digits <= 2 && number >= 1 && number <= DateTime.DaysInMonth(today.Year, month))
                return Build(today.Year, month, number, "d-mmm", out serial, out format);

            if (digits <= 2 && number is >= 0 and <= 99)
                return Build(TwoDigitYear(number), month, 1, "mmm-yy", out serial, out format);

            if (digits == 4 && number >= 1900)
                return Build(number, month, 1, "mmm-yy", out serial, out format);

            return false;
        }

        var dayFirst = DayThenMonthRegex().Match(trimmed);
        if (dayFirst.Success && TryMonth(dayFirst.Groups[2].Value, out month))
        {
            var day = int.Parse(dayFirst.Groups[1].Value, CultureInfo.InvariantCulture);
            if (day >= 1 && day <= DateTime.DaysInMonth(today.Year, month))
                return Build(today.Year, month, day, "d-mmm", out serial, out format);
        }

        if (UsesMonthFirstDates())
        {
            var pair = SlashPairRegex().Match(trimmed);
            if (pair.Success)
            {
                var m = int.Parse(pair.Groups[1].Value, CultureInfo.InvariantCulture);
                var n = int.Parse(pair.Groups[2].Value, CultureInfo.InvariantCulture);
                if (m is >= 1 and <= 12 && n > DateTime.DaysInMonth(today.Year, m))
                    return Build(TwoDigitYear(n), m, 1, "mmm-yy", out serial, out format);
            }
        }

        return false;
    }

    private static int TwoDigitYear(int value) => value > ExcelTwoDigitYearWindow.Max % 100 ? 1900 + value : 2000 + value;

    private static bool Build(int year, int month, int day, string fmt, out double serial, out string format)
    {
        format = fmt;
        try
        {
            serial = DateTimeValue.FromDateTime(new DateTime(year, month, day)).Value;
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            serial = 0;
            return false;
        }
    }

    private static bool TryMonth(string token, out int month)
    {
        token = token.TrimEnd('.');
        foreach (var culture in new[] { CultureInfo.CurrentCulture, CultureInfo.InvariantCulture })
        {
            var info = culture.DateTimeFormat;
            for (var i = 0; i < 12; i++)
            {
                if (string.Equals(token, info.MonthNames[i], StringComparison.CurrentCultureIgnoreCase) ||
                    string.Equals(token, info.AbbreviatedMonthNames[i], StringComparison.CurrentCultureIgnoreCase))
                {
                    month = i + 1;
                    return true;
                }
            }
        }

        month = 0;
        return false;
    }

    /// <summary>The number format Excel attaches to a date-shaped entry that was parsed to a date.</summary>
    public static string? InferDateFormat(string text)
    {
        if (!UsesMonthFirstDates())
            return null;

        var trimmed = text.Trim();
        if (trimmed.Contains(':'))
            return "m/d/yyyy h:mm";

        var hasMonthName = Regex.IsMatch(trimmed, @"[A-Za-z]{3,}");
        var numbers = Regex.Matches(trimmed, @"\d+");
        if (hasMonthName)
        {
            return numbers.Count >= 2 ? "d-mmm-yy" : numbers.Count == 1 && numbers[0].Value.Length >= 3 ? "mmm-yy" : "d-mmm";
        }

        if (numbers.Count >= 3)
            return "m/d/yyyy";

        if (numbers.Count == 2)
            return numbers.Any(n => n.Value.Length >= 3) ? "mmm-yy" : "d-mmm";

        return null;
    }

    [GeneratedRegex(@"^[+-]?\d+\s+\d+/\d+$")]
    private static partial Regex MixedFractionRegex();

    /// <summary>
    /// The number format Excel attaches when a General cell receives <paramref name="text"/> typed
    /// or pasted and it becomes <paramref name="value"/>: percent, currency, grouping, scientific,
    /// fraction, time and date shapes (null when the cell stays General).
    /// </summary>
    public static string? InferNumberFormat(string text, ScalarValue value)
    {
        if (value is not (NumberValue or DateTimeValue))
            return null;

        var trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed[0] == (char)39)
            return null;

        if (TryParseTime(trimmed, out _, out var timeFormat))
            return timeFormat;

        if (TryParseMonthShape(trimmed, out _, out var monthFormat))
            return UsesMonthFirstDates() ? monthFormat : null;

        if (value is DateTimeValue)
            return InferDateFormat(trimmed);

        var culture = CultureInfo.CurrentCulture.NumberFormat;
        var decimals = trimmed.Contains(culture.NumberDecimalSeparator, StringComparison.Ordinal) &&
            Regex.IsMatch(trimmed, Regex.Escape(culture.NumberDecimalSeparator) + @"\d");

        if (trimmed.EndsWith('%'))
            return decimals ? "0.00%" : "0%";

        if (trimmed.Contains('$'))
            return decimals ? CurrencyFormatWithDecimals : CurrencyFormat;

        if (MixedFractionRegex().IsMatch(trimmed))
            return "# ?/?";

        if (trimmed.Contains('E', StringComparison.OrdinalIgnoreCase))
            return "0.00E+00";

        if (!string.IsNullOrEmpty(culture.NumberGroupSeparator) &&
            trimmed.Contains(culture.NumberGroupSeparator, StringComparison.Ordinal))
        {
            return decimals ? "#,##0.00" : "#,##0";
        }

        return null;
    }

    /// <summary>Mixed-number entry such as "1 1/2" (a whole part, a space, then n/d): 1.5.</summary>
    public static bool TryParseMixedFraction(string text, out double value)
    {
        value = default;
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2)
            return false;

        var slashIndex = parts[1].IndexOf('/');
        if (slashIndex <= 0 || slashIndex == parts[1].Length - 1)
            return false;

        if (!long.TryParse(parts[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var whole) ||
            !long.TryParse(parts[1].AsSpan(0, slashIndex), NumberStyles.None, CultureInfo.InvariantCulture, out var numerator) ||
            !long.TryParse(parts[1].AsSpan(slashIndex + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var denominator) ||
            denominator == 0)
        {
            return false;
        }

        var fraction = (double)numerator / denominator;
        value = whole < 0 ? whole - fraction : whole + fraction;
        return true;
    }
}
