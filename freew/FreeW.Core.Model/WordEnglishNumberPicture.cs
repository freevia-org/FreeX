using System.Globalization;

namespace FreeW.Core.Model;

internal static class WordEnglishNumberPicture
{
    private static readonly string[] Small =
        ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine",
         "ten", "eleven", "twelve", "thirteen", "fourteen", "fifteen", "sixteen",
         "seventeen", "eighteen", "nineteen"];
    private static readonly string[] Tens =
        ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    public static bool TryFormat(int value, string? picture, out string text)
    {
        text = string.Empty;
        if (picture is null) return false;
        if (picture.Equals("Ordinal", StringComparison.OrdinalIgnoreCase))
        {
            var n = Math.Abs((long)value);
            var suffix = n % 100 is >= 11 and <= 13 ? "th" : (n % 10) switch
            {
                1 => "st", 2 => "nd", 3 => "rd", _ => "th"
            };
            if (picture == picture.ToUpperInvariant()) suffix = suffix.ToUpperInvariant();
            text = value.ToString(CultureInfo.InvariantCulture) + suffix;
            return true;
        }
        var ordinal = picture.Equals("OrdText", StringComparison.OrdinalIgnoreCase);
        if (!ordinal && !picture.Equals("CardText", StringComparison.OrdinalIgnoreCase))
            return false;

        text = (value < 0 ? "minus " : "") + Cardinal(Math.Abs((long)value));
        if (ordinal)
        {
            var split = Math.Max(text.LastIndexOf(' '), text.LastIndexOf('-')) + 1;
            var last = text[split..];
            var ending = last switch
            {
                "one" => "first", "two" => "second", "three" => "third",
                "five" => "fifth", "eight" => "eighth", "nine" => "ninth",
                "twelve" => "twelfth", _ when last.EndsWith('y') => last[..^1] + "ieth",
                _ => last + "th"
            };
            text = text[..split] + ending;
        }
        if (picture == picture.ToUpperInvariant()) text = text.ToUpperInvariant();
        else if (char.IsUpper(picture[0])) text = char.ToUpperInvariant(text[0]) + text[1..];
        return true;
    }

    private static string Cardinal(long value)
    {
        if (value < 20) return Small[(int)value];
        if (value < 100)
            return Tens[value / 10] + (value % 10 == 0 ? "" : "-" + Small[value % 10]);
        foreach (var (scale, name) in new[] { (1_000_000_000L, "billion"), (1_000_000L, "million"), (1000L, "thousand"), (100L, "hundred") })
            if (value >= scale)
                return Cardinal(value / scale) + " " + name
                    + (value % scale == 0 ? "" : " " + Cardinal(value % scale));
        throw new ArgumentOutOfRangeException(nameof(value));
    }
}
