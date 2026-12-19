using System.Globalization;
using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class NumberFormatter
{
    // Calibrated against Excel's canonical default-column-width example: at the real default
    // column width (8.43 units / 64px), ViewportService's generic average-character estimate
    // (EstimateCharacterWidth) yields 8, but Excel's General format actually displays up to 11
    // characters there (e.g. "0.333333333" for 1/3). See FormatNumberGeneral for the full
    // rationale.
    private const int GeneralFormatDigitBudgetBonus = 3;

    private static string FormatGeneral(ScalarValue value, bool uses1904DateSystem = false, int? targetWidthCharacters = null) => value switch
    {
        NumberValue n => FormatNumberGeneral(n.Value, targetWidthCharacters),
        DateTimeValue d => FormatGeneralDateTime(d.Value, uses1904DateSystem),
        TextValue t => StripLeadingForceTextApostrophe(t.Value),
        BoolValue b => b.Value ? "TRUE" : "FALSE",
        ErrorValue e => e.Code,
        BlankValue => "",
        _ => ""
    };

    /// <summary>
    /// Excel's "force text" entry gesture (typing a leading apostrophe, e.g. <c>'5</c>) is kept
    /// as part of the cell's literal text value so the formula bar can still show it, but the
    /// apostrophe itself is solely an edit-time marker -- the grid cell always renders the text
    /// with that single leading apostrophe stripped.
    /// </summary>
    private static string StripLeadingForceTextApostrophe(string text) =>
        text.Length > 0 && text[0] == '\'' ? text[1..] : text;

    private static string FormatGeneralDateTime(double value, bool uses1904DateSystem = false)
    {
        try
        {
            var dt = uses1904DateSystem
                ? ExcelDateSystem.SerialToDate(value, uses1904DateSystem)
                : DateTime.FromOADate(value);
            return dt.ToString("d", CultureInfo.InvariantCulture);
        }
        catch { return FormatNumberGeneral(value); }
    }

    private static string FormatNumberGeneral(double value, int? targetWidthCharacters = null)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return value.ToString(CultureInfo.InvariantCulture);

        // Excel never displays negative zero. -0.0 passes the truncation/magnitude checks
        // below unchanged, but (unlike the (long) cast used when no width is known) the
        // width-aware G-format loop calls .ToString() directly on the raw double and would
        // otherwise print .NET's own "-0" for the sign bit.
        if (value == 0)
            value = 0.0;

        if (targetWidthCharacters is not int width)
        {
            // No column-width context (e.g. formula-bar/text-coercion callers) -- keep the
            // original unconstrained General rendering: the full integer up to double's
            // ~15-digit precision ceiling, else a fixed 10-significant-digit decimal.
            if (value == Math.Truncate(value) && Math.Abs(value) < 1e15)
                return ((long)value).ToString(CultureInfo.InvariantCulture);
            return value.ToString("G10", CultureInfo.InvariantCulture);
        }

        // Column-width-aware General format: Excel fits as many significant digits (up to its
        // 15-digit double-precision ceiling) as the column can display, and falls back to
        // scientific notation once the fixed-point form no longer fits -- e.g. 10^14 shows as
        // the full 15-digit integer in a wide-enough column, but as "1E+14" at the default
        // column width. .NET's "G" format specifier already picks fixed-point vs. scientific
        // the same way (fixed when the value's exponent is within [-5, precision), else
        // scientific) and trims insignificant trailing zeros, so trying decreasing precisions
        // and keeping the first one that fits the available character budget reproduces
        // Excel's behavior (e.g. a budget of 11 yields "0.333333333" for 1/3, matching Excel's
        // canonical example).
        //
        // `width` itself is the caller's *generic* average-character estimate for the column's
        // pixel width (ViewportService.EstimateCharacterWidth, calibrated for things like
        // auto-fit text sizing). General-format numbers pack tighter than that generic estimate
        // assumes -- digits, the decimal point, sign, and the "E+" exponent marker are all
        // narrower than an average character -- so Excel displays noticeably more of them than
        // the raw character estimate suggests. Excel's own canonical example pins the ratio: at
        // the real default column width (8.43 units / 64px), the generic estimate is 8
        // characters, but Excel actually shows up to 11. Apply that calibrated bonus before
        // fitting so the real default-width path reproduces Excel's digit budget instead of the
        // generic (and too-narrow) text-sizing estimate.
        // Excel shows at most 11 characters (the sign not counted), whatever the column width,
        // and in a narrower column as many as fit. Of the plain decimal and the scientific form
        // that fit, it shows the one keeping more significant digits, the decimal on a tie:
        // 0.000012345 but 1.23457E-05 for 0.0000123456789, 1.23457E+11 for 123456789012.
        var digitBudget = Math.Min(width + GeneralFormatDigitBudgetBonus, GeneralFormatMaxCharacters + (value < 0 ? 1 : 0));
        var fixedText = TryFormatGeneralFixed(value, digitBudget);
        var scientificText = TryFormatGeneralScientific(value, digitBudget);
        if (fixedText is not null && (scientificText is null || SignificantDigits(fixedText) >= SignificantDigits(scientificText)))
            return fixedText;
        if (scientificText is not null)
            return scientificText;
        return new string('#', Math.Max(width, 1));
    }

    private const int GeneralFormatMaxCharacters = 11;

    private static string? TryFormatGeneralFixed(double value, int budget)
    {
        for (var decimals = 15; decimals >= 0; decimals--)
        {
            var rounded = Math.Round(value, decimals, MidpointRounding.AwayFromZero);
            if (rounded == 0 && value != 0)
                return null;
            var text = rounded.ToString(decimals == 0 ? "0" : "0." + new string('#', decimals), CultureInfo.InvariantCulture);
            if (text.Length <= budget)
                return text;
        }

        return null;
    }

    private static string? TryFormatGeneralScientific(double value, int budget)
    {
        if (value == 0)
            return null;

        var sign = value < 0 ? "-" : "";
        var magnitude = Math.Abs(value);
        for (var decimals = 14; decimals >= 0; decimals--)
        {
            var exponent = (int)Math.Floor(Math.Log10(magnitude));
            var mantissa = Math.Round(magnitude / Math.Pow(10, exponent), decimals, MidpointRounding.AwayFromZero);
            if (mantissa >= 10)
            {
                exponent++;
                mantissa = Math.Round(magnitude / Math.Pow(10, exponent), decimals, MidpointRounding.AwayFromZero);
            }

            var text = sign + mantissa.ToString(decimals == 0 ? "0" : "0." + new string('#', decimals), CultureInfo.InvariantCulture) +
                (exponent < 0 ? "E-" : "E+") + Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture);
            if (text.Length <= budget)
                return text;
        }

        return null;
    }

    private static int SignificantDigits(string text)
    {
        var mantissa = text.Split('E')[0];
        var digits = mantissa.Where(char.IsDigit).SkipWhile(ch => ch == '0').ToArray();
        var count = digits.Length;
        while (count > 0 && digits[count - 1] == '0')
            count--;
        return count;
    }

    /// <summary>
    /// Excel's General rendering for TEXT(x,"General"): at most 11 characters (the sign is not
    /// counted). Numbers from 1E-9 up to (but not reaching) 1E+11 are written out in decimals,
    /// rounded to fit; anything outside that span uses scientific notation with up to five
    /// decimals ("1.12346E+11", "1E-10").
    /// </summary>
    public static string FormatTextFunctionGeneral(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return value.ToString(CultureInfo.InvariantCulture);
        if (value == 0)
            return "0";

        const int Budget = 11;
        var sign = value < 0 ? "-" : "";
        var magnitude = Math.Abs(value);
        var exponent = (int)Math.Floor(Math.Log10(magnitude));
        if (exponent is < 11 and > -10)
        {
            var decimals = exponent >= 0 ? Math.Max(0, Budget - (exponent + 1) - 1) : Budget - 2;
            var rounded = Math.Round(magnitude, Math.Min(decimals, 15), MidpointRounding.AwayFromZero);
            var text = rounded.ToString("0." + new string('#', Math.Min(decimals, 15)), CultureInfo.InvariantCulture);
            if (text.Length <= Budget && rounded != 0)
                return sign + text;
        }

        var mantissaExponent = exponent;
        var mantissa = Math.Round(magnitude / Math.Pow(10, mantissaExponent), 5, MidpointRounding.AwayFromZero);
        if (mantissa >= 10)
        {
            mantissaExponent++;
            mantissa = Math.Round(magnitude / Math.Pow(10, mantissaExponent), 5, MidpointRounding.AwayFromZero);
        }

        var exponentText = Math.Abs(mantissaExponent).ToString("00", CultureInfo.InvariantCulture);
        return sign + mantissa.ToString("0.#####", CultureInfo.InvariantCulture) +
            (mantissaExponent < 0 ? "E-" : "E+") + exponentText;
    }
}
