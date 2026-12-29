using System.Text.RegularExpressions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // Case, whitespace, repetition, value, and cleaning text functions.

    private static readonly Regex MultiSpaceRegex = new(@" {2,}", RegexOptions.Compiled);

    private static ScalarValue Trim(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue range) return MapUnaryTextRange(range, TrimText);
        return TrimText(args[0]);
    }

    private static ScalarValue Upper(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue range) return MapUnaryTextRange(range, UpperText);
        return UpperText(args[0]);
    }

    private static ScalarValue Lower(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue range) return MapUnaryTextRange(range, LowerText);
        return LowerText(args[0]);
    }

    private static ScalarValue Proper(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue range) return MapUnaryTextRange(range, ProperText);
        return ProperText(args[0]);
    }

    private static ScalarValue TrimText(ScalarValue value)
    {
        var text = MultiSpaceRegex.Replace(ToText(value).Trim(' '), " ");
        return TextResult(text);
    }

    private static ScalarValue UpperText(ScalarValue value) =>
        TextResult(ApplyExcelUpperCase(ToText(value)));

    // Excel's casing is a simple 1:1 per-character mapping (verified through COM): UPPER("ß") stays ß (no "SS"
    // expansion), ſ and µ are left alone, dotless ı becomes I; LOWER maps İ to i and gives a Greek capital sigma that
    // ends a word its final form ς.
    private static string ApplyExcelUpperCase(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (var ch in text)
        {
            sb.Append(ch switch
            {
                'ſ' or 'µ' => ch,
                'ı' => 'I',
                _ => char.ToUpperInvariant(ch)
            });
        }

        return sb.ToString();
    }

    private static string ApplyExcelLowerCase(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == 'İ') sb.Append('i');
            else if (ch == 'Σ') sb.Append(HasFollowingLetterOrMark(text, i) ? 'σ' : 'ς');
            else sb.Append(char.ToLowerInvariant(ch));
        }

        return sb.ToString();
    }

    private static ScalarValue LowerText(ScalarValue value) =>
        TextResult(ApplyExcelLowerCase(ToText(value)));

    // Excel also uses medial sigma before a combining mark (e.g. U+0300 or U+0301).
    // A punctuation character such as a full stop still produces final sigma.
    private static bool HasFollowingLetterOrMark(string text, int index)
    {
        if (index + 1 >= text.Length) return false;
        var next = text[index + 1];
        return char.IsLetter(next) || char.GetUnicodeCategory(next) is
            System.Globalization.UnicodeCategory.NonSpacingMark or
            System.Globalization.UnicodeCategory.SpacingCombiningMark or
            System.Globalization.UnicodeCategory.EnclosingMark;
    }

    private static ScalarValue ProperText(ScalarValue value)
    {
        var text = ToText(value);
        if (text.Length == 0) return new TextValue("");
        var sb = new System.Text.StringBuilder(text.Length);
        bool capitaliseNext = true;
        for (int i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (char.IsWhiteSpace(ch) || !char.IsLetter(ch)) { capitaliseNext = true; sb.Append(ch); }
            else if (capitaliseNext) { sb.Append(ch == 'İ' ? 'I' : ApplyExcelUpperCase(ch.ToString())[0]); capitaliseNext = false; }
            else if (ch == 'Σ') sb.Append(HasFollowingLetterOrMark(text, i) ? 'σ' : 'ς');
            else sb.Append(char.ToLowerInvariant(ch));
        }
        return TextResult(sb.ToString());
    }

    private static ScalarValue Rept(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[1] is ErrorValue repeatError) return repeatError;
        return MapBinaryMathArgs(args[0], args[1], ReptScalarWithTimes);
    }

    private static ScalarValue ReptScalarWithTimes(ScalarValue value, ScalarValue timesValue)
    {
        if (value is ErrorValue valueError) return valueError;
        if (timesValue is ErrorValue timesError) return timesError;
        var timesD = ToNumber(timesValue);
        if (!double.IsFinite(timesD) || timesD < 0 || timesD > int.MaxValue) return ErrorValue.Value;
        int times = (int)timesD;
        return ReptText(ToText(value), times);
    }

    private static ScalarValue ReptText(string text, int times)
    {
        var outputCharacterCount = (long)text.Length * times;
        if (outputCharacterCount > 32767) return ErrorValue.Value;
        if (outputCharacterCount == 0) return new TextValue("");

        var outputLength = (long)text.Length * times;
        var repeated = string.Create((int)outputLength, (text, times), static (span, state) =>
        {
            var source = state.text.AsSpan();
            for (var i = 0; i < state.times; i++)
            {
                source.CopyTo(span);
                span = span[source.Length..];
            }
        });
        return new TextValue(repeated);
    }

    private static ScalarValue ValueFunc(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        bool uses1904 = ctx.Uses1904DateSystem;
        if (args[0] is RangeValue range) return MapUnaryTextRange(range, v => ValueScalar(v, uses1904));
        return ValueScalar(args[0], uses1904);
    }

    /// <summary>
    /// r576: VALUE() is a TERMINAL coercion -- its result goes straight into a cell with no
    /// function left to domain-check it, so it must not emit a non-finite number.
    /// VALUE("NaN") returned NaN, violating the invariant r562 disproved and r563/r569 defended
    /// at the other writers.
    ///
    /// <para>The guard belongs HERE and not in ExcelTextNumberParser. Guarding the shared parser
    /// broke 64 tests: this engine deliberately lets coercion yield a non-finite and has each
    /// FUNCTION report the domain error, so PHI("1E309") is #NUM! rather than #VALUE!.</para>
    ///
    /// <para>Excel 16.0 (en-US) returns #VALUE! for both VALUE("NaN") and VALUE("1E309"). The
    /// finite-result guard therefore matches Excel while keeping terminal text coercion from
    /// writing NaN or Infinity into a cell. Function-specific coercion remains unchanged.</para>
    /// </summary>
    private static ScalarValue ValueScalar(ScalarValue value, bool uses1904DateSystem = false)
    {
        if (value is NumberValue nv) return nv;
        // No Trim here: Excel's VALUE only ignores the ASCII space, so a tab/NBSP is #VALUE!; the
        // culture-specific parser trims however its own grammar requires.
        var text = ToText(value);
        if (ExcelTextNumberParser.TryParse(text, out var d, uses1904DateSystem) && double.IsFinite(d))
            return new NumberValue(d);
        return ErrorValue.Value;
    }

    private static ScalarValue Clean(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        if (args[0] is ErrorValue e) return e;
        if (args[0] is RangeValue range) return MapUnaryTextRange(range, CleanText);
        return CleanText(args[0]);
    }

    private static ScalarValue CleanText(ScalarValue value)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in ToText(value))
            if (c >= 32) sb.Append(c);
        return TextResult(sb.ToString());
    }

}
