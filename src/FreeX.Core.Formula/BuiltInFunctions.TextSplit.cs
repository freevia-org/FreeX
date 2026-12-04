using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    private static ScalarValue Textbefore(IReadOnlyList<ScalarValue> args, IEvalContext ctx) =>
        TextBeforeAfter(args, before: true);

    private static ScalarValue Textafter(IReadOnlyList<ScalarValue> args, IEvalContext ctx) =>
        TextBeforeAfter(args, before: false);

    private static ScalarValue TextBeforeAfter(IReadOnlyList<ScalarValue> args, bool before)
    {
        if (args[0] is ErrorValue textError) return textError;

        // Array text / instance_num / match_mode / match_end / if_not_found arguments lift element by element and
        // broadcast like any scalar function (the delimiter argument is the exception: an array there means several
        // alternative delimiters).
        bool lifts = false;
        for (int i = 0; i < args.Count; i++)
            lifts |= i != 1 && args[i] is RangeValue;
        if (lifts)
        {
            var positions = new List<int> { 0 };
            for (int i = 2; i < args.Count; i++) positions.Add(i);
            return MapScalarArgsKeepingErrors(positions.Select(i => args[i]).ToList(), scalars =>
            {
                var call = new ScalarValue[args.Count];
                for (int i = 0; i < args.Count; i++) call[i] = args[i];
                for (int k = 0; k < positions.Count; k++) call[positions[k]] = scalars[k];
                return TextBeforeAfter(call, before);
            });
        }

        if (!TryTextBeforeAfterOptions(args, out var options, out var optionsError))
            return optionsError;

        if (args[0] is RangeValue textRange)
        {
            var cells = new ScalarValue[textRange.RowCount, textRange.ColCount];
            for (int r = 0; r < textRange.RowCount; r++)
                for (int c = 0; c < textRange.ColCount; c++)
                    cells[r, c] = TextBeforeAfterScalar(textRange.Cells[r, c], options, before);

            return new RangeValue(cells);
        }

        return TextBeforeAfterScalar(args[0], options, before);
    }

    private static bool TryTextBeforeAfterOptions(
        IReadOnlyList<ScalarValue> args,
        out TextExtractOptions options,
        out ScalarValue error)
    {
        options = default;
        error = ErrorValue.Value;

        if (!TryCollectTextDelimiters(args[1], allowBlankArgument: false, out var delimiters, out error))
            return false;
        if (delimiters.Count == 0) return false;

        if (!TryGetOptionalInteger(args, 2, defaultValue: 1, out int instanceNum, out error))
            return false;
        if (instanceNum == 0)
        {
            error = ErrorValue.Value;
            return false;
        }

        if (!TryGetOptionalMode(args, 3, defaultValue: 0, out int matchMode, out error))
            return false;
        if (matchMode is not (0 or 1))
        {
            error = ErrorValue.Value;
            return false;
        }

        if (!TryGetOptionalMode(args, 4, defaultValue: 0, out int matchEndMode, out error))
            return false;
        if (matchEndMode is not (0 or 1))
        {
            error = ErrorValue.Value;
            return false;
        }

        var ifNotFound = args.Count > 5 ? SingleValueOrErrorAsValue(args[5], out error) : ErrorValue.NA;
        if (ifNotFound is null) return false;

        options = new TextExtractOptions(
            delimiters,
            instanceNum,
            matchMode == 1 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal,
            matchEndMode == 1,
            ifNotFound);
        return true;
    }

    private static ScalarValue TextBeforeAfterScalar(ScalarValue value, TextExtractOptions options, bool before)
    {
        if (value is ErrorValue e) return e;

        var text = ToText(value);
        if (text.Length == 0)
            return options.Delimiters.Any(delimiter => delimiter.Length == 0) ? TextResult("") : options.IfNotFound;

        var textLength = text.Length;
        // Use long arithmetic here: Math.Abs(int) throws OverflowException for int.MinValue
        // (its positive counterpart isn't representable as an int), which would otherwise be
        // swallowed by the generic OverflowException handler and surface as #NUM! instead of
        // the #VALUE! every other instance_num domain violation in this function returns.
        if (Math.Abs((long)options.InstanceNum) > textLength) return ErrorValue.Value;

        if (options.Delimiters.Any(delimiter => delimiter.Length == 0))
        {
            if (before)
                return TextResult(options.InstanceNum > 0 ? "" : text);

            return TextResult(options.InstanceNum > 0 ? text : "");
        }

        var match = FindDelimiterOccurrence(text, options);
        if (match is null)
            return options.IfNotFound;

        return before
            ? TextResult(text[..match.Value.Index])
            : TextResult(text[(match.Value.Index + match.Value.Length)..]);
    }

    private static TextDelimiterMatch? FindDelimiterOccurrence(string text, TextExtractOptions options)
    {
        if (options.InstanceNum > 0)
        {
            var matches = FindAllDelimiterMatches(text, options.Delimiters, options.Comparison);
            if (options.MatchEnd)
                matches.Add(new TextDelimiterMatch(text.Length, 0));
            return matches.Count >= options.InstanceNum ? matches[options.InstanceNum - 1] : null;
        }

        // Negative instance_num counts from the end of the text; candidate matches may overlap
        // (TEXTBEFORE("aaa","aa",-1) is "a"), and match_end then stands in for a delimiter at the START of the text.
        var fromEnd = -options.InstanceNum;
        int endExclusive = text.Length;
        for (var found = 0; found < fromEnd; found++)
        {
            TextDelimiterMatch? best = null;
            if (endExclusive > 0)
            {
                foreach (var delimiter in options.Delimiters)
                {
                    if (delimiter.Length == 0 || delimiter.Length > endExclusive) continue;
                    var index = text.LastIndexOf(delimiter, endExclusive - 1, endExclusive, options.Comparison);
                    if (index < 0) continue;
                    if (best is null || index > best.Value.Index ||
                        (index == best.Value.Index && delimiter.Length > best.Value.Length))
                        best = new TextDelimiterMatch(index, delimiter.Length);
                }
            }

            if (best is null)
                return options.MatchEnd && found == fromEnd - 1 ? new TextDelimiterMatch(0, 0) : null;
            if (found == fromEnd - 1)
                return best;
            endExclusive = best.Value.Index + best.Value.Length - 1;
        }

        return null;
    }

    private static ScalarValue Textsplit(IReadOnlyList<ScalarValue> args, IEvalContext ctx)
    {
        // An array text / ignore_empty / match_mode argument is lifted element by element and each element's split
        // contributes only its first value (measured: TEXTSPLIT(B1:B2,"a") is one value per cell of B1:B2).
        if (args[0] is RangeValue || (args.Count > 3 && args[3] is RangeValue) || (args.Count > 4 && args[4] is RangeValue))
        {
            var liftArgs = new List<ScalarValue> { args[0], args[3 < args.Count ? 3 : 0], args[4 < args.Count ? 4 : 0] };
            if (args.Count <= 3) liftArgs[1] = new BoolValue(false);
            if (args.Count <= 4) liftArgs[2] = new NumberValue(0);
            return MapScalarArgs(liftArgs, scalars =>
            {
                var call = new List<ScalarValue>(args);
                if (call.Count < 3) call.Add(TextSplitOmittedDelimiterArgumentValue.Instance);
                while (call.Count < 5) call.Add(BlankValue.Instance);
                call[0] = scalars[0];
                call[3] = scalars[1];
                call[4] = scalars[2];
                var one = Textsplit(call, ctx);
                return one is RangeValue split ? split.Cells[0, 0] : one;
            });
        }

        var textValue = SingleValueOrErrorAsValue(args[0], out var textError);
        if (textValue is null) return textError;
        if (textValue is ErrorValue textValueError) return textValueError;

        if (!TryCollectTextDelimiters(args[1], allowBlankArgument: true, out var colDelimiters, out var error))
            return error;
        if (!TryCollectTextDelimiters(args.Count > 2 ? args[2] : TextSplitOmittedDelimiterArgumentValue.Instance, allowBlankArgument: true, out var rowDelimiters, out error))
            return error;
        // A delimiter named on both axes splits columns (measured: TEXTSPLIT("a,b",",",",") is one row of two).
        rowDelimiters = rowDelimiters.Where(row => !colDelimiters.Contains(row, StringComparer.Ordinal)).ToList();
        if (colDelimiters.Count == 0 && rowDelimiters.Count == 0)
            return ErrorValue.Value;
        if (colDelimiters.Any(d => d.Length == 0) || rowDelimiters.Any(d => d.Length == 0))
            return ErrorValue.Value;

        if (!TryGetOptionalBoolean(args, 3, defaultValue: false, out bool ignoreEmpty, out error))
            return error;
        if (!TryGetOptionalMode(args, 4, defaultValue: 0, out int matchMode, out error))
            return error;
        if (matchMode is not (0 or 1))
            return ErrorValue.Value;

        // pad_with defaults to #N/A only when the argument slot itself was genuinely omitted
        // (the TextSplitOmittedPadArgumentValue sentinel substituted by FormulaEvaluator.Functions.cs
        // for a truly-omitted trailing argument). An explicit argument that merely evaluates to
        // blank -- e.g. a reference to an empty cell -- is not that sentinel and must pad with its
        // real (blank) value instead of falling back to #N/A.
        var padWith = args.Count > 5 && args[5] is not TextSplitOmittedPadArgumentValue
            ? SingleValueOrErrorAsValue(args[5], out error)
            : ErrorValue.NA;
        if (padWith is null) return error;

        var comparison = matchMode == 1 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var text = ToText(textValue);
        // Nothing to split: Excel answers #VALUE! for empty text (with or without ignore_empty).
        if (text.Length == 0) return ErrorValue.Value;
        var rowTexts = rowDelimiters.Count == 0
            ? [text]
            : SplitByAnyDelimiter(text, rowDelimiters, comparison, ignoreEmpty);

        var splitRows = new List<List<string>>(rowTexts.Count);
        var maxCols = 0;
        foreach (var rowText in rowTexts)
        {
            var cols = colDelimiters.Count == 0
                ? [rowText]
                : SplitByAnyDelimiter(rowText, colDelimiters, comparison, ignoreEmpty);
            splitRows.Add(cols);
            maxCols = Math.Max(maxCols, cols.Count);
        }

        if (splitRows.Count == 0 || maxCols == 0)
            return ErrorValue.Calc;

        var cells = new ScalarValue[splitRows.Count, maxCols];
        for (int r = 0; r < splitRows.Count; r++)
            for (int c = 0; c < maxCols; c++)
                cells[r, c] = c < splitRows[r].Count ? TextResult(splitRows[r][c]) : padWith;

        return new RangeValue(cells);
    }

    private static List<string> SplitByAnyDelimiter(
        string text,
        IReadOnlyList<string> delimiters,
        StringComparison comparison,
        bool ignoreEmpty)
    {
        var result = new List<string>();
        var pos = 0;
        while (pos <= text.Length)
        {
            var match = FindNextDelimiter(text, delimiters, comparison, pos);
            var end = match?.Index ?? text.Length;
            var token = text[pos..end];
            if (!ignoreEmpty || token.Length > 0)
                result.Add(token);

            if (match is null) break;
            pos = match.Value.Index + match.Value.Length;
        }

        return result;
    }

    private static List<TextDelimiterMatch> FindAllDelimiterMatches(
        string text,
        IReadOnlyList<string> delimiters,
        StringComparison comparison)
    {
        var matches = new List<TextDelimiterMatch>();
        var pos = 0;
        while (pos <= text.Length)
        {
            var match = FindNextDelimiter(text, delimiters, comparison, pos);
            if (match is null) break;

            matches.Add(match.Value);
            pos = match.Value.Index + Math.Max(1, match.Value.Length);
        }

        return matches;
    }

    private static TextDelimiterMatch? FindNextDelimiter(
        string text,
        IReadOnlyList<string> delimiters,
        StringComparison comparison,
        int start)
    {
        TextDelimiterMatch? best = null;
        foreach (var delimiter in delimiters)
        {
            var index = text.IndexOf(delimiter, start, comparison);
            if (index < 0) continue;

            if (best is null ||
                index < best.Value.Index ||
                (index == best.Value.Index && delimiter.Length > best.Value.Length))
            {
                best = new TextDelimiterMatch(index, delimiter.Length);
            }
        }

        return best;
    }

    private static bool TryCollectTextDelimiters(
        ScalarValue value,
        bool allowBlankArgument,
        out List<string> delimiters,
        out ScalarValue error)
    {
        delimiters = [];
        error = ErrorValue.Value;

        // TEXTSPLIT's col_delimiter/row_delimiter (the only callers that pass allowBlankArgument:
        // true) must distinguish a genuinely-omitted argument slot -- the TextSplitOmittedDelimiterArgumentValue
        // sentinel FormulaEvaluator.Functions.cs substitutes for an OmittedArgumentNode (e.g. the
        // double-comma in TEXTSPLIT(A1,,";")), which means "don't split on that axis" -- from an
        // explicit argument that merely evaluates to BlankValue (e.g. a reference to an empty cell),
        // which Excel coerces to an empty-string delimiter and must fall through to the normal
        // ToText(value) path below so the caller's Any(d => d.Length == 0) check rejects it with
        // #VALUE!, exactly like a literal ="" delimiter already does.
        if (value is TextSplitOmittedDelimiterArgumentValue && allowBlankArgument)
            return true;
        if (value is ErrorValue directError)
        {
            error = directError;
            return false;
        }

        if (value is RangeValue range)
        {
            foreach (var cell in range.Flatten())
            {
                if (cell is ErrorValue cellError)
                {
                    error = cellError;
                    return false;
                }

                delimiters.Add(ToText(cell));
            }

            return true;
        }

        delimiters.Add(ToText(value));
        return true;
    }

    private static bool TryGetOptionalInteger(
        IReadOnlyList<ScalarValue> args,
        int index,
        int defaultValue,
        out int value,
        out ScalarValue error)
    {
        value = defaultValue;
        error = ErrorValue.Value;
        // R102: this is only ever called for TEXTBEFORE/TEXTAFTER's instance_num (index 2), which
        // FormulaEvaluator.Functions.cs's argument-expansion loop DELIBERATELY keeps substituting the
        // OmittedOptionalOrdinalArgumentValue sentinel for (see that file's long comment) -- unlike
        // its FIND/SEARCH/LEFT/RIGHT/SUBSTITUTE siblings, instance_num is a MIDDLE optional argument
        // (match_mode/match_end/if_not_found follow it), so a blank instance_num used purely to skip
        // past it and reach one of those later arguments must still default to 1, not error. A
        // genuinely-omitted argument slot (args.Count <= index) or that sentinel both fall back to
        // defaultValue; an argument that evaluates to blank via an actual reference to an empty cell
        // (not a bare comma) is NOT covered by the sentinel and instead falls through to the normal
        // ToNumber conversion below, coercing to 0 like any other blank-cell numeric coercion.
        if (args.Count <= index || args[index] is OmittedOptionalOrdinalArgumentValue) return true;
        if (!TryGetScalarControlArgument(args[index], out var scalar, out error)) return false;

        var number = ToNumber(scalar);
        if (!double.IsFinite(number) || number > int.MaxValue || number < int.MinValue)
            return false;

        value = (int)number;
        return true;
    }

    private static bool TryGetOptionalMode(
        IReadOnlyList<ScalarValue> args,
        int index,
        int defaultValue,
        out int value,
        out ScalarValue error)
    {
        value = defaultValue;
        error = ErrorValue.Value;
        if (args.Count <= index || args[index] is BlankValue) return true;
        if (!TryGetScalarControlArgument(args[index], out var scalar, out error)) return false;

        var number = ToNumber(scalar);
        if (!double.IsFinite(number) || number > int.MaxValue || number < int.MinValue)
            return false;

        value = (int)number;
        return true;
    }

    private static bool TryGetOptionalBoolean(
        IReadOnlyList<ScalarValue> args,
        int index,
        bool defaultValue,
        out bool value,
        out ScalarValue error)
    {
        value = defaultValue;
        error = ErrorValue.Value;
        if (args.Count <= index || args[index] is BlankValue) return true;
        if (!TryGetScalarControlArgument(args[index], out var scalar, out error)) return false;

        value = ToBool(scalar);
        return true;
    }

    private static ScalarValue? SingleValueOrErrorAsValue(ScalarValue value, out ScalarValue error)
    {
        error = ErrorValue.Value;
        if (value is RangeValue range)
        {
            if (range.RowCount != 1 || range.ColCount != 1)
                return null;

            return range.Cells[0, 0];
        }

        return value;
    }

    private readonly record struct TextExtractOptions(
        IReadOnlyList<string> Delimiters,
        int InstanceNum,
        StringComparison Comparison,
        bool MatchEnd,
        ScalarValue IfNotFound);

    private readonly record struct TextDelimiterMatch(int Index, int Length);
}
