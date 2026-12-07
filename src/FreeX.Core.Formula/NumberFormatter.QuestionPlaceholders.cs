using System.Globalization;

namespace FreeX.Core.Formula;

public static partial class NumberFormatter
{
    private static bool HasActiveQuestionPlaceholder(string format)
    {
        bool inQuote = false;
        for (int i = 0; i < format.Length; i++)
        {
            char c = format[i];
            if (c == '"')
            {
                inQuote = !inQuote;
                continue;
            }

            if (!inQuote && c == '\\' && i + 1 < format.Length)
            {
                i++;
                continue;
            }

            if (!inQuote && c == '?')
                return true;
        }

        return false;
    }

    private static bool ShouldRenderQuestionOnlyFormat(string prefix, string suffix) =>
        string.IsNullOrWhiteSpace(prefix) && string.IsNullOrWhiteSpace(suffix);

    private static string FormatQuestionPlaceholderNumber(
        double value,
        string format,
        NumberFormatInfo numberFormat)
    {
        var zeroFormat = ReplaceActiveQuestionPlaceholders(format, '0');
        var hashFormat = ReplaceActiveQuestionPlaceholders(format, '#');
        string zeroText;
        string hashText;
        try
        {
            zeroText = value.ToString(zeroFormat, numberFormat);
            hashText = value.ToString(hashFormat, numberFormat);
        }
        catch
        {
            return value.ToString(numberFormat);
        }

        var decimalSeparator = numberFormat.NumberDecimalSeparator;
        var zeroParts = SplitFormattedNumber(zeroText, decimalSeparator);
        var hashParts = SplitFormattedNumber(hashText, decimalSeparator);
        var formatParts = SplitFormatNumber(format);

        var integer = ApplyQuestionIntegerSpacing(zeroParts.Integer, hashParts.Integer, formatParts.Integer);
        if (!formatParts.HasDecimal)
            return integer;

        var decimals = ApplyQuestionDecimalSpacing(zeroParts.Decimal, hashParts.Decimal, formatParts.Decimal);
        return integer + decimalSeparator + decimals;
    }

    private static string ReplaceActiveQuestionPlaceholders(string format, char replacement)
    {
        var result = new System.Text.StringBuilder(format.Length);
        bool inQuote = false;
        for (int i = 0; i < format.Length; i++)
        {
            char c = format[i];
            if (c == '"')
            {
                inQuote = !inQuote;
                result.Append(c);
                continue;
            }

            if (!inQuote && c == '\\' && i + 1 < format.Length)
            {
                result.Append(c);
                result.Append(format[++i]);
                continue;
            }

            result.Append(!inQuote && c == '?' ? replacement : c);
        }

        return result.ToString();
    }

    private static (string Integer, string Decimal) SplitFormattedNumber(string text, string decimalSeparator)
    {
        var index = text.IndexOf(decimalSeparator, StringComparison.Ordinal);
        return index < 0
            ? (text, "")
            : (text[..index], text[(index + decimalSeparator.Length)..]);
    }

    private static (string Integer, string Decimal, bool HasDecimal) SplitFormatNumber(string format)
    {
        var index = format.IndexOf('.');
        return index < 0
            ? (format, "", false)
            : (format[..index], format[(index + 1)..], true);
    }

    private static string ApplyQuestionIntegerSpacing(string zeroInteger, string hashInteger, string integerFormat)
    {
        // A negative value's rendered text carries a leading '-' (e.g. "-05"), which is not a
        // digit position and has no counterpart in integerFormat. If left in place it shifts
        // every digit's index right by one, desyncing the textIndex-vs-missingCount comparison
        // below (missingCount is a pure digit-count difference, computed after the sign -- which
        // is identical in both zeroInteger/hashInteger for the same value -- cancels out) so the
        // leading-zero-turned-space substitution silently never fires for negative values. Strip
        // the sign from both operands up front and reattach it to the result, so the rest of this
        // method only ever walks the digit sequence, exactly as it does for positive values.
        var sign = "";
        if (zeroInteger.Length > 0 && zeroInteger[0] == '-')
        {
            sign = "-";
            zeroInteger = zeroInteger[1..];
        }

        if (hashInteger.Length > 0 && hashInteger[0] == '-')
            hashInteger = hashInteger[1..];

        if (zeroInteger.Length <= hashInteger.Length)
            return sign + zeroInteger;

        var chars = zeroInteger.ToCharArray();
        var missingCount = zeroInteger.Length - hashInteger.Length;
        var formatIndex = integerFormat.Length - 1;
        for (var textIndex = zeroInteger.Length - 1; textIndex >= 0; textIndex--)
        {
            // Group-separator characters (e.g. the ',' inserted by .NET's own thousands
            // grouping) have no corresponding placeholder in integerFormat -- NextIntegerFormatChar
            // already skips literal ',' and '\' on the format side, so the text side must skip
            // its own non-digit characters too, or the two walks desync.
            if (!char.IsDigit(chars[textIndex]))
                continue;

            var formatChar = NextIntegerFormatChar(integerFormat, ref formatIndex);
            if (formatChar is null)
                break;

            if (textIndex < missingCount && formatChar == '?' && chars[textIndex] == '0')
                chars[textIndex] = ' ';
        }

        // A thousands separator inside the blanked leading positions is blank too: Excel shows
        // 1234567 in "?,?????????" as "    1,234,567", not " ,  1,234,567".
        for (var i = 0; i < chars.Length && !char.IsDigit(chars[i]); i++)
        {
            if (chars[i] != ' ')
                chars[i] = ' ';
        }

        return sign + new string(chars);
    }

    private static char? NextIntegerFormatChar(string integerFormat, ref int index)
    {
        while (index >= 0)
        {
            var c = integerFormat[index--];
            if (c is ',' or '\\')
                continue;

            return c;
        }

        return null;
    }

    private static string ApplyQuestionDecimalSpacing(string zeroDecimal, string hashDecimal, string decimalFormat)
    {
        if (zeroDecimal.Length == 0)
            return zeroDecimal;

        var chars = zeroDecimal.ToCharArray();
        var formatIndex = 0;
        for (var textIndex = 0; textIndex < chars.Length && formatIndex < decimalFormat.Length; textIndex++)
        {
            var formatChar = decimalFormat[formatIndex++];
            if (formatChar == '\\' && formatIndex < decimalFormat.Length)
                formatChar = decimalFormat[formatIndex++];

            if (formatChar == '?' && textIndex >= hashDecimal.Length && chars[textIndex] == '0')
                chars[textIndex] = ' ';
        }

        return new string(chars);
    }
}
