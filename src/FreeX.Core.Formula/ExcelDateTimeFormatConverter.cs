using System.Globalization;

namespace FreeX.Core.Formula;

internal static class ExcelDateTimeFormatConverter
{
    public static string PrepareFormat(string excelFormat, DateTime dateTime, DateTimeFormatInfo dateTimeFormat)
    {
        var result = new System.Text.StringBuilder();
        string monthName = dateTimeFormat.MonthNames[dateTime.Month - 1];
        if (string.IsNullOrEmpty(monthName))
            monthName = dateTime.ToString("MMMM", dateTimeFormat);

        // Emitted as a double-quoted literal: ToNetDateFormat copies "..." verbatim, whereas a
        // single-quoted initial was re-scanned token-by-token and 'D'/'S' (December/September)
        // were mistaken for the d / s date-time tokens.
        string initial = monthName[..1].Replace("\"", "", StringComparison.Ordinal);
        for (int i = 0; i < excelFormat.Length;)
        {
            if (excelFormat[i] == '"')
            {
                int end = excelFormat.IndexOf('"', i + 1);
                if (end < 0) end = excelFormat.Length - 1;
                result.Append(excelFormat[i..(end + 1)]);
                i = end + 1;
                continue;
            }

            if (excelFormat[i] == '\\' && i + 1 < excelFormat.Length)
            {
                result.Append(excelFormat, i, 2);
                i += 2;
                continue;
            }

            if (i + 5 <= excelFormat.Length &&
                string.Compare(excelFormat, i, "mmmmm", 0, 5, StringComparison.OrdinalIgnoreCase) == 0)
            {
                result.Append('"');
                result.Append(initial);
                result.Append('"');
                i += 5;
                continue;
            }

            result.Append(excelFormat[i++]);
        }

        return result.ToString();
    }

    public static string ToNetDateFormat(string excelFmt)
    {
        bool hasAmPm =
            excelFmt.IndexOf("AM/PM", StringComparison.OrdinalIgnoreCase) >= 0 ||
            excelFmt.IndexOf("A/P", StringComparison.OrdinalIgnoreCase) >= 0;
        string hourToken2 = hasAmPm ? "hh" : "HH";
        string hourToken1 = hasAmPm ? "h" : "H";

        var sb = new System.Text.StringBuilder();
        int i = 0;
        while (i < excelFmt.Length)
        {
            char c = excelFmt[i];
            if (c == '"')
            {
                int end = excelFmt.IndexOf('"', i + 1);
                if (end < 0) end = excelFmt.Length - 1;
                sb.Append(excelFmt[i..(end + 1)]);
                i = end + 1;
                continue;
            }
            if (c == '\\' && i + 1 < excelFmt.Length)
            {
                sb.Append('\'');
                if (excelFmt[i + 1] == '\'')
                    sb.Append("''");
                else
                    sb.Append(excelFmt[i + 1]);
                sb.Append('\'');
                i += 2;
                continue;
            }

            if (TryConsumeFractionalSeconds(excelFmt, i, sb, out int ni) ||
                TryConsume(excelFmt, i, "AM/PM", "tt", sb, out ni) ||
                TryConsume(excelFmt, i, "am/pm", "tt", sb, out ni) ||
                TryConsumeCase(excelFmt, i, "A/P", "t", sb, out ni) ||
                // .NET only prints an upper-case A/P; Excel keeps the case written in the format.
                TryConsumeCase(excelFmt, i, "a/p", LowerAmPmMarkerLiteral, sb, out ni) ||
                TryConsume(excelFmt, i, "A/P", "t", sb, out ni) ||
                // aaaa/aaa are locale day-of-week tokens (e.g. some non-English Excel
                // builds) equivalent to dddd/ddd. Checked after the AM/PM and A/P tokens
                // above so those (which require a literal slash) always win first; a bare
                // run of 'a' characters with no slash can only be the weekday token.
                TryConsume(excelFmt, i, "aaaa", "dddd", sb, out ni) ||
                TryConsume(excelFmt, i, "aaa", "ddd", sb, out ni) ||
                TryConsumeYear(excelFmt, i, sb, out ni) ||
                TryConsume(excelFmt, i, "mmmm", "MMMM", sb, out ni) ||
                TryConsume(excelFmt, i, "mmm", "MMM", sb, out ni) ||
                TryConsumeMonthOrMinute(excelFmt, i, "mm", sb, out ni) ||
                TryConsumeMonthOrMinute(excelFmt, i, "m", sb, out ni) ||
                TryConsume(excelFmt, i, "dddd", "dddd", sb, out ni) ||
                TryConsume(excelFmt, i, "ddd", "ddd", sb, out ni) ||
                TryConsume(excelFmt, i, "dd", "dd", sb, out ni) ||
                TryConsume(excelFmt, i, "d", "d", sb, out ni) ||
                TryConsume(excelFmt, i, "hh", hourToken2, sb, out ni) ||
                TryConsume(excelFmt, i, "h", hourToken1, sb, out ni) ||
                TryConsume(excelFmt, i, "ss", "ss", sb, out ni) ||
                TryConsume(excelFmt, i, "s", "s", sb, out ni))
            {
                i = ni;
            }
            else
            {
                sb.Append(c);
                i++;
            }
        }

        // A one-character custom pattern is read by .NET as a STANDARD format ("d" short date, "m" month-day,
        // "y" year-month, "s" sortable ...): the %-prefix forces custom-pattern interpretation so TEXT(date,"d") is
        // the day number.
        return sb.Length == 1 ? "%" + sb : sb.ToString();
    }

    private static bool TryConsumeFractionalSeconds(
        string src,
        int pos,
        System.Text.StringBuilder sb,
        out int newPos)
    {
        if (pos < 1 || src[pos] != '.' || !IsTimeToken(src[pos - 1]))
        {
            newPos = pos;
            return false;
        }

        int end = pos + 1;
        while (end < src.Length && src[end] == '0')
            end++;

        if (end == pos + 1)
        {
            newPos = pos;
            return false;
        }

        sb.Append('.');
        sb.Append('f', end - pos - 1);
        newPos = end;
        return true;
    }

    /// <summary>A private-use character that <see cref="ApplyLowerAmPm"/> turns into "a" or "p".</summary>
    public const char LowerAmPmMarker = '\uE0A1';

    private const string LowerAmPmMarkerLiteral = "'\uE0A1'";

    /// <summary>Replaces the lower-case a/p marker left by <see cref="ToNetDateFormat"/>.</summary>
    public static string ApplyLowerAmPm(string text, DateTime dateTime) =>
        text.IndexOf(LowerAmPmMarker) < 0
            ? text
            : text.Replace(LowerAmPmMarker, dateTime.Hour < 12 ? 'a' : 'p');

    // Excel reads any run of y/Y as a year: one or two letters show two digits, three or more
    // show four ("y" -> 03, "yyy" -> 2003; Apache POI's Excel-saved DateFormatTests).
    private static bool TryConsumeYear(string src, int pos, System.Text.StringBuilder sb, out int newPos)
    {
        int end = pos;
        while (end < src.Length && src[end] is 'y' or 'Y')
            end++;
        if (end == pos)
        {
            newPos = pos;
            return false;
        }

        sb.Append(end - pos <= 2 ? "yy" : "yyyy");
        newPos = end;
        return true;
    }

    private static bool TryConsumeCase(string src, int pos, string token, string replacement,
        System.Text.StringBuilder sb, out int newPos)
    {
        if (pos + token.Length <= src.Length &&
            string.CompareOrdinal(src, pos, token, 0, token.Length) == 0)
        {
            sb.Append(replacement);
            newPos = pos + token.Length;
            return true;
        }
        newPos = pos;
        return false;
    }

    private static bool TryConsume(string src, int pos, string token, string replacement,
        System.Text.StringBuilder sb, out int newPos)
    {
        if (pos + token.Length <= src.Length &&
            string.Compare(src, pos, token, 0, token.Length, StringComparison.OrdinalIgnoreCase) == 0)
        {
            sb.Append(replacement);
            newPos = pos + token.Length;
            return true;
        }
        newPos = pos;
        return false;
    }

    private static bool TryConsumeMonthOrMinute(
        string src,
        int pos,
        string token,
        System.Text.StringBuilder sb,
        out int newPos)
    {
        if (pos + token.Length > src.Length ||
            string.Compare(src, pos, token, 0, token.Length, StringComparison.OrdinalIgnoreCase) != 0)
        {
            newPos = pos;
            return false;
        }

        bool isMinute = IsAdjacentToTimeToken(src, pos, token.Length);
        sb.Append(isMinute
            ? token.Length == 2 ? "mm" : "m"
            : token.Length == 2 ? "MM" : "M");
        newPos = pos + token.Length;
        return true;
    }

    private static bool IsAdjacentToTimeToken(string format, int tokenStart, int tokenLength)
    {
        int before = PreviousFormatTokenIndex(format, tokenStart - 1);
        if (before >= 0 && IsTimeToken(format[before]))
            return true;

        int after = NextFormatTokenIndex(format, tokenStart + tokenLength);
        return after >= 0 && IsTimeToken(format[after]);
    }

    private static int PreviousFormatTokenIndex(string format, int index)
    {
        for (int i = index; i >= 0; i--)
        {
            char c = format[i];
            if (char.IsWhiteSpace(c) || c is ':' or '/' or '-' or ',')
                continue;
            if (c == '"')
            {
                int open = format.LastIndexOf('"', i - 1);
                if (open >= 0)
                {
                    i = open;
                    continue;
                }
            }
            if (c == ']')
            {
                int open = format.LastIndexOf('[', i - 1);
                if (open >= 0)
                {
                    i = open;
                    continue;
                }
            }
            return i;
        }

        return -1;
    }

    private static int NextFormatTokenIndex(string format, int index)
    {
        for (int i = index; i < format.Length; i++)
        {
            char c = format[i];
            if (char.IsWhiteSpace(c) || c is ':' or '/' or '-' or ',')
                continue;
            if (c == '"')
            {
                int close = format.IndexOf('"', i + 1);
                if (close >= 0)
                {
                    i = close;
                    continue;
                }
            }
            if (c == '[')
            {
                int close = format.IndexOf(']', i + 1);
                if (close >= 0)
                {
                    i = close;
                    continue;
                }
            }
            return i;
        }

        return -1;
    }

    private static bool IsTimeToken(char c)
        => c is 'h' or 'H' or 's' or 'S';
}
