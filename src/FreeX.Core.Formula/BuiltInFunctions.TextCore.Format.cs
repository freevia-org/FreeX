using System.Globalization;
using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // Inline number, date/time, fixed, and currency text formatting.

    private static ScalarValue TextFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[1] is ErrorValue formatError) return formatError;
        var uses1904DateSystem = ctx.Uses1904DateSystem;
        return MapBinaryMathArgs(args[0], args[1], (value, formatValue) => TextScalarWithFormat(value, formatValue, uses1904DateSystem));
    }

    private static ScalarValue TextScalarWithFormat(ScalarValue value, ScalarValue formatValue, bool uses1904DateSystem)
    {
        if (value is ErrorValue valueError) return valueError;
        if (formatValue is ErrorValue formatError) return formatError;
        return TextFormatValue(value, ToText(formatValue), uses1904DateSystem);
    }

    private static RangeValue MapTextFuncRange(RangeValue range, string fmt, bool uses1904DateSystem)
    {
        var cells = new ScalarValue[range.RowCount, range.ColCount];
        for (int r = 0; r < range.RowCount; r++)
            for (int c = 0; c < range.ColCount; c++)
            {
                var value = range.Cells[r, c];
                cells[r, c] = value is ErrorValue e ? e : TextFormatValue(value, fmt, uses1904DateSystem);
            }

        return new RangeValue(cells);
    }

    private static ScalarValue TextFormatValue(ScalarValue val, string fmt, bool uses1904DateSystem = false)
    {
        // A blank is the number 0 (Excel: TEXT(Z99,"0") is "0", TEXT(Z99,"0;-0;""zero""") is "zero").
        if (val is BlankValue)
            val = new NumberValue(0);
        // Numbers and dates format through the same Excel number-format engine the grid uses, so TEXT() and
        // cell display stay consistent — including the '?' digit placeholder, grouping, and scaling that a
        // naive .NET ToString renders as literal characters. A TextValue also goes through the engine: Excel
        // applies the format's text section ('@' placeholder plus any literal/escaped text) to a text input
        // (e.g. TEXT("A1","\"SKU \"@") = "SKU A1"); a purely numeric format with no '@' leaves the text
        // unchanged, which NumberFormatter.Format already implements (see FormatTextWithColor).
        // TEXT(number, "") yields "" in Excel (an empty format string has no sections to render);
        // text input is returned unchanged by an empty format, which the engine already does.
        if (fmt.Length == 0 &&
            (val is NumberValue or DateTimeValue ||
             (val is TextValue numericText && ExcelTextNumberParser.TryParse(numericText.Value, out _, uses1904DateSystem))))
            return TextResult("");
        // Numeric-looking text is formatted as the number it reads as (TEXT("5","0.00") is "5.00",
        // TEXT("2020-01-15","mmm d") is "Jan 15") unless the format only talks about text (an '@' section).
        if (val is TextValue numericLooking && fmt.Length > 0 && !fmt.Contains('@') &&
            ExcelTextNumberParser.TryParse(numericLooking.Value, out var parsedNumber, uses1904DateSystem))
        {
            var numericFormat = NumberFormatter.FormatWithColor(new NumberValue(parsedNumber), fmt, uses1904DateSystem);
            return numericFormat.IsInvalidCondition ? ErrorValue.Value : TextResult(numericFormat.Text);
        }
        // Excel formats a logical through the format's text section, as the text TRUE/FALSE
        // (TEXT(TRUE,";;;\"hi\"") = "hi", TEXT(TRUE,"-@-") = "-TRUE-"); a numeric-only format leaves it as is.
        if (val is BoolValue logical)
            return TextFormatValue(new TextValue(logical.Value ? "TRUE" : "FALSE"), fmt, uses1904DateSystem);
        // TEXT(x,"General") uses Excel's 11-character General rendering, with no column to widen into:
        // TEXT(1E+11,"General") = "1E+11", TEXT(1.2345678912,"General") = "1.234567891".
        if (val is NumberValue generalNumber && fmt.Trim().Equals("General", StringComparison.OrdinalIgnoreCase))
            return TextResult(NumberFormatter.FormatTextFunctionGeneral(generalNumber.Value));
        if (val is NumberValue or DateTimeValue or TextValue)
        {
            var result = NumberFormatter.FormatWithColor(val, fmt, uses1904DateSystem);
            if (result.IsInvalidCondition)
                return ErrorValue.Value;
            var formatted = result.Text;
            // Measured against Excel: a date/time format applied to a number outside the date range is #VALUE!
            // (TEXT(-1,"yyyy-mm-dd")), where a cell would merely display ####.
            if (val is NumberValue && formatted.Length > 0 && formatted.All(static c => c == '#') &&
                fmt.IndexOfAny(['y', 'Y', 'd', 'D', 'h', 'H', 's', 'S']) >= 0)
                return ErrorValue.Value;
            return TextResult(formatted);
        }

        return TextResult(ToText(val));
    }

    private static ScalarValue Fixed(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args.Count > 1 && args[1] is ErrorValue e1) return e1;
        if (args.Count > 2 && args[2] is ErrorValue e2) return e2;
        var decimalsArg = args.Count > 1 ? args[1] : new NumberValue(2);
        var noCommasArg = args.Count > 2 ? args[2] : BlankValue.Instance;
        return MapTernaryTextArgs(args[0], decimalsArg, noCommasArg, FixedScalarWithArgs);
    }

    private static ScalarValue FixedScalarWithArgs(ScalarValue value, ScalarValue decimalsValue, ScalarValue noCommasValue)
    {
        if (noCommasValue is ErrorValue noCommasError) return noCommasError;
        bool noCommas = noCommasValue is not BlankValue && ToBool(noCommasValue);
        return FixedScalarWithDecimals(value, decimalsValue, noCommas);
    }

    private static ScalarValue FixedScalarWithDecimals(ScalarValue value, ScalarValue decimalsValue, bool noCommas)
    {
        if (value is ErrorValue valueError) return valueError;
        if (decimalsValue is ErrorValue decimalsError) return decimalsError;
        int dec = 2;
        if (decimalsValue is not BlankValue)
        {
            double rawDec = ToNumber(decimalsValue);
            if (!double.IsFinite(rawDec) || rawDec > int.MaxValue || rawDec < int.MinValue) return ErrorValue.Num;
            dec = (int)rawDec;
        }
        else
        {
            // BlankValue decimals arg: Excel treats a blank cell reference as 0 for numeric coercion.
            // This matches =FIXED(n,) and =FIXED(n, blank_cell) → 0 decimal places.
            // The omitted-arg case is handled upstream via new NumberValue(2) default in Fixed().
            dec = 0;
        }
        return FixedScalar(value, dec, noCommas);
    }

    private static ScalarValue FixedScalar(ScalarValue value, int dec, bool noCommas)
    {
        double n = ToNumber(value);
        if (dec > 127) return ErrorValue.Value; // Excel caps FIXED at 127 decimals
        if (n == 0d) n = 0d; // never -0.00
        return TextResult(FormatRoundedNumber(n, dec, useCommas: !noCommas));
    }

    private static ScalarValue Dollar(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e0) return e0;
        if (args.Count > 1 && args[1] is ErrorValue e1) return e1;
        var decimalsArg = args.Count > 1 ? args[1] : new NumberValue(2);
        return MapBinaryMathArgs(args[0], decimalsArg, DollarScalarWithDecimals);
    }

    private static ScalarValue DollarScalarWithDecimals(ScalarValue value, ScalarValue decimalsValue)
    {
        if (value is ErrorValue valueError) return valueError;
        if (decimalsValue is ErrorValue decimalsError) return decimalsError;
        int dec = 2;
        if (decimalsValue is BlankValue)
        {
            dec = 0;
        }
        else
        {
            double rawDec = ToNumber(decimalsValue);
            if (!double.IsFinite(rawDec) || rawDec > int.MaxValue || rawDec < int.MinValue) return ErrorValue.Num;
            dec = (int)rawDec;
        }
        return DollarScalar(value, dec);
    }

    private static ScalarValue DollarScalar(ScalarValue value, int dec)
    {
        if (dec > 127) return ErrorValue.Value;
        double n = ToNumber(value);
        var numberText = FormatRoundedNumber(Math.Abs(n), dec, useCommas: true);
        var culture = ExcelCulture.Current;
        var currencySymbol = culture.NumberFormat.CurrencySymbol;
        var formatted = ApplyCurrencyPositivePattern(
            currencySymbol, numberText, culture.NumberFormat.CurrencyPositivePattern);
        return TextResult(n < 0 && (dec >= 0 || numberText != "0") ? "(" + formatted + ")" : formatted);
    }

    // DOLLAR() must place the currency symbol per the current culture's CurrencyPositivePattern
    // (0="$n", 1="n$", 2="$ n", 3="n $") instead of always prepending it -- e.g. fr-FR/de-DE (both
    // pattern 3) show the symbol after the amount with a separating space ("1 234,57 €"), not
    // "€1 234,57". A negative amount reuses this same locale-aware layout, wrapped in the accounting
    // parentheses Excel's DOLLAR always uses for negatives (regardless of the OS's own
    // CurrencyNegativePattern, which -- unlike the positive pattern -- DOLLAR does not follow).
    private static string ApplyCurrencyPositivePattern(string symbol, string number, int pattern) => pattern switch
    {
        1 => number + symbol,
        2 => symbol + " " + number,
        3 => number + " " + symbol,
        _ => symbol + number, // 0 ("$n"), and the fallback for any unrecognized pattern index
    };

    private static string FormatRoundedNumber(double value, int decimals, bool useCommas)
    {
        if (!double.IsFinite(value)) throw new FormulaEvalException("#NUM!", "Invalid number");
        if (decimals > 32767) throw new FormulaEvalException("#VALUE!", "Formatted text exceeds Excel cell text limit");

        double rounded = decimals <= 15 ? RoundWithExcelDigits(value, decimals) : value;
        int displayDecimals = Math.Clamp(decimals, 0, 99); // .NET "N"/"F" format supports 0-99 only
        string format = (useCommas ? "N" : "F") + displayDecimals;
        var culture = ExcelCulture.Current;
        string text = rounded.ToString(format, culture);

        // A tiny negative input that rounds to zero at the requested precision (e.g.
        // FIXED(-0.001,2)) re-acquires IEEE double negative zero when RoundWithExcelDigits'
        // decimal result is cast back to double, and .NET's "F"/"N" formats render that with a
        // leading sign. Excel never displays a bare negative sign on a value that rounds to zero
        // -- same class of guard as NumberFormatter's IsNegativeZeroRepresentation/IsAllZeroText
        // (NumberFormatter.cs:807/826). Callers that already pass a non-negative value (e.g.
        // DOLLAR's Math.Abs'd input) can never hit `value < 0`, so this only strips an
        // auto-generated sign, never an author/caller-intended one.
        if (value < 0)
        {
            string negativeSign = culture.NumberFormat.NegativeSign;
            if (text.StartsWith(negativeSign, StringComparison.Ordinal))
            {
                string magnitudeText = text[negativeSign.Length..];
                bool hasNonZeroDigit = false;
                foreach (char c in magnitudeText)
                {
                    if (char.IsDigit(c) && c != '0') { hasNonZeroDigit = true; break; }
                }
                if (!hasNonZeroDigit) text = magnitudeText;
            }
        }

        // Excel honors the full requested decimal count even past .NET's 99-digit "N"/"F" cap
        // (e.g. FIXED(1,100) shows "1." followed by 100 zeros). The value has no further
        // significant digits beyond what RoundWithExcelDigits/the "F99" text already produced
        // for decimals this large, so pad with trailing zeros instead of silently truncating.
        if (decimals > 99)
            text += new string('0', decimals - 99);
        return text;
    }

}
