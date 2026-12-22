using System.Text.RegularExpressions;
using FreeX.Core.Model;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    internal static bool MatchExactValue(ScalarValue candidate, ScalarValue lookupValue)
    {
        if (lookupValue is TextValue pattern && candidate is TextValue text)
            return WildcardMatch(text.Value, pattern.Value, ignoreCase: true);

        // Excel: a text "" lookup value never matches a truly blank cell (VLOOKUP/HLOOKUP/MATCH/XMATCH/XLOOKUP
        // all give #N/A / not-found), while it does match a cell holding "" text (handled above).
        return ScalarEqualsExactLookup(candidate, lookupValue);
    }

    /// <summary>
    /// Non-wildcard exact equality for XMATCH/XLOOKUP match_mode 0: same as <see cref="ScalarEquals"/> except a
    /// text "" lookup value never matches a truly blank candidate cell (verified against Excel).
    /// </summary>
    internal static bool ScalarEqualsExactLookup(ScalarValue candidate, ScalarValue lookupValue)
    {
        if (lookupValue is TextValue { Value.Length: 0 } && candidate is BlankValue)
            return false;

        return ScalarEquals(candidate, lookupValue);
    }

    /// <summary>
    /// Exact-match test for the legacy MATCH/VLOOKUP/HLOOKUP: a blank lookup_value is
    /// coerced to 0, so it never matches a blank candidate cell (Excel returns #N/A),
    /// unlike XLOOKUP/XMATCH where blank matches blank.
    /// </summary>
    internal static bool MatchExactLegacyLookup(ScalarValue candidate, ScalarValue lookupValue)
    {
        if (lookupValue is BlankValue && candidate is BlankValue)
            return false;

        return MatchExactValue(candidate, lookupValue);
    }

    /// <summary>
    /// Test a cell value against an Excel criteria string or value.
    /// Supports: number (exact), text (exact, case-insensitive),
    /// operator strings ">5", ">=5", "<5", "<=5", "<>5", "=text",
    /// and simple wildcard strings using * and ?.
    /// </summary>
    /// <param name="textPrefixMatch">
    /// When true, a bare (non-wildcard, non-numeric, non-operator) text criterion matches
    /// any cell whose text BEGINS WITH the criterion (case-insensitive), per Excel's
    /// documented database/Advanced-Filter criteria-range behavior (e.g. "Dav" matches
    /// "Davolio"). When false (the default, used by COUNTIF/SUMIF/etc. via
    /// <see cref="CompileCriteria"/>), a bare text criterion requires exact equality —
    /// only an explicit "=text" criterion forces exact match either way.
    /// </param>
    private static bool MatchesCriteria(ScalarValue cellValue, ScalarValue criteria, bool textPrefixMatch = false)
    {
        var matcher = CompileCriteria(criteria, textPrefixMatch);
        return matcher.Matches(cellValue);
    }

    internal static CriteriaMatcher CompileCriteria(ScalarValue criteria, bool textPrefixMatch = false) =>
        CriteriaMatcher.Create(criteria, textPrefixMatch);

    /// <summary>
    /// COUNTIF/SUMIF-family criteria compiler: an error-valued criterion (including a criterion built
    /// with a concatenation that propagated an error, e.g. ">="&amp;DATE(...) -> #VALUE!) does not
    /// propagate. Excel treats it as "match cells holding that same error" (verified against Excel).
    /// </summary>
    internal static CriteriaMatcher CompileCriteriaAllowingErrors(ScalarValue criteria)
    {
        if (criteria is ErrorValue error)
            return CriteriaMatcher.ForError(error);

        // Conditional aggregations interpret a quoted Excel error token as an error
        // criterion. A cell containing the same characters as text does not match.
        if (criteria is TextValue text)
        {
            var token = text.Value;
            var op = CriteriaComparisonOp.Equal;
            if (TrySplitCriteriaComparison(token, out var parsedOp, out var rhs))
            {
                op = parsedOp;
                token = rhs;
            }

            if (op is CriteriaComparisonOp.Equal or CriteriaComparisonOp.NotEqual &&
                IsExcelCriteriaErrorToken(token))
                return CriteriaMatcher.ForErrorToken(token, op == CriteriaComparisonOp.NotEqual);
        }

        return CriteriaMatcher.Create(criteria);
    }

    private static bool IsExcelCriteriaErrorToken(string token) =>
        token.Length is >= 4 and <= 7 && token[0] == '#' &&
        token.ToUpperInvariant() is "#NULL!" or "#DIV/0!" or "#VALUE!" or "#REF!" or "#NAME?" or "#NUM!" or "#N/A";

    private enum CriteriaMatcherKind : byte
    {
        AlwaysFalse,
        NumberEquals,
        BoolEquals,
        TextEquals,
        TextBeginsWith,
        NumericOrTextEquals,
        WildcardText,
        NumericComparison,
        TextComparison,
        WildcardComparison,
        ErrorEquals,
        ErrorNotEquals,
        BoolComparison
    }

    private enum CriteriaComparisonOp : byte
    {
        None,
        GreaterThan,
        GreaterThanOrEqual,
        LessThan,
        LessThanOrEqual,
        Equal,
        NotEqual
    }

    internal readonly struct CriteriaMatcher
    {
        private readonly CriteriaMatcherKind _kind;
        private readonly CriteriaComparisonOp _op;
        private readonly string _text;
        private readonly double _number;
        private readonly bool _bool;

        private CriteriaMatcher(CriteriaMatcherKind kind, CriteriaComparisonOp op = CriteriaComparisonOp.None, string? text = null, double number = 0, bool boolean = false)
        {
            _kind = kind;
            _op = op;
            _text = text ?? string.Empty;
            _number = number;
            _bool = boolean;
        }

        public static CriteriaMatcher ForError(ErrorValue error) =>
            new(CriteriaMatcherKind.ErrorEquals, text: error.Code);

        public static CriteriaMatcher ForErrorToken(string code, bool negate) =>
            new(negate ? CriteriaMatcherKind.ErrorNotEquals : CriteriaMatcherKind.ErrorEquals, text: code);

        public static CriteriaMatcher Create(ScalarValue criteria, bool textPrefixMatch = false)
        {
            // Excel: a criteria that comes from an empty cell (BlankValue) matches cells equal to 0,
            // NOT blank cells. This is distinct from the empty string "" (TextValue) which matches blanks.
            if (criteria is BlankValue)
                return new CriteriaMatcher(CriteriaMatcherKind.NumberEquals, number: 0);

            // Round the criterion to 15 significant digits up front, matching CompareValues
            // in FormulaEvaluator.Operators.cs (the worksheet = operator). Without this, a
            // criteria value coming from a cell reference whose own raw double result differs
            // from its displayed/typed text only in the 16th+ significant digit (e.g. STDEV.S/
            // VAR results) would fail to match cells that the '=' operator treats as equal.
            if (criteria is NumberValue cn)
                return new CriteriaMatcher(CriteriaMatcherKind.NumberEquals, number: FormulaEvaluator.RoundTo15SignificantDigits(cn.Value));

            if (criteria is DateTimeValue cdt)
                return new CriteriaMatcher(CriteriaMatcherKind.NumberEquals, number: FormulaEvaluator.RoundTo15SignificantDigits(cdt.Value));

            if (criteria is BoolValue cb)
                return new CriteriaMatcher(CriteriaMatcherKind.BoolEquals, boolean: cb.Value);

            // An error-valued criteria cell (e.g. a database-criteria-range cell whose formula
            // evaluates to #REF!/#N/A/etc.) must propagate that error rather than silently being
            // treated as "never matches" — mirrors how SUMIF/SUMIFS/MAXIFS etc. explicitly check
            // `criteria is ErrorValue` and return it before ever reaching CompileCriteria. Those
            // call sites already guard against ErrorValue before calling here, so this only fires
            // for paths (like the DB functions' criteria-table cells) that don't pre-filter errors;
            // the thrown exception is converted back to the matching ErrorValue by the generic
            // built-in-function dispatch (see FormulaEvaluator.Functions.cs catch (FormulaEvalException)).
            if (criteria is ErrorValue ce)
                throw new FormulaEvalException(ce.Code, $"Criteria evaluated to error {ce.Code}");

            if (criteria is not TextValue ct)
                return new CriteriaMatcher(CriteriaMatcherKind.AlwaysFalse);

            var crit = ct.Value;
            // "TRUE"/"FALSE" criteria name the logical values, with or without an operator:
            // COUNTIF(r,"<>TRUE") skips TRUE cells, "<TRUE" counts FALSE cells, and "TRUE" does not
            // match the text "TRUE" (Excel-saved POI 51498.xls and countifExamples.xls).
            if (TryParseLogicalCriteria(crit, out var logicalOp, out var logicalValue))
            {
                return logicalOp == CriteriaComparisonOp.None
                    ? new CriteriaMatcher(CriteriaMatcherKind.BoolEquals, boolean: logicalValue)
                    : new CriteriaMatcher(CriteriaMatcherKind.BoolComparison, logicalOp, boolean: logicalValue);
            }

            if (TrySplitCriteriaComparison(crit, out var op, out var rhs))
            {
                if (TryParseCriteriaNumber(rhs, out var rhsNum))
                    return new CriteriaMatcher(CriteriaMatcherKind.NumericComparison, op, number: FormulaEvaluator.RoundTo15SignificantDigits(rhsNum));

                return IsWildcardCriteria(rhs) && op is CriteriaComparisonOp.Equal or CriteriaComparisonOp.NotEqual
                    ? new CriteriaMatcher(CriteriaMatcherKind.WildcardComparison, op, rhs)
                    : new CriteriaMatcher(CriteriaMatcherKind.TextComparison, op, rhs);
            }

            if (IsWildcardCriteria(crit))
            {
                // Database / Advanced Filter criteria are implicit "begins with" matches even when
                // the pattern holds wildcards (Excel, verified via COM: "*e" matches "Cherry" and
                // "?pple" matches "Apple Pie"), so the pattern gets an implicit trailing "*".
                return new CriteriaMatcher(CriteriaMatcherKind.WildcardText, text: textPrefixMatch ? crit + "*" : crit);
            }

            if (TryParseCriteriaNumber(crit, out var numericCriteria))
                return new CriteriaMatcher(CriteriaMatcherKind.NumericOrTextEquals, text: crit, number: FormulaEvaluator.RoundTo15SignificantDigits(numericCriteria));

            return textPrefixMatch
                ? new CriteriaMatcher(CriteriaMatcherKind.TextBeginsWith, text: crit)
                : new CriteriaMatcher(CriteriaMatcherKind.TextEquals, text: crit);
        }

        public bool Matches(ScalarValue cellValue) => _kind switch
        {
            CriteriaMatcherKind.ErrorEquals =>
                cellValue is ErrorValue cellError && string.Equals(cellError.Code, _text, StringComparison.OrdinalIgnoreCase),
            CriteriaMatcherKind.ErrorNotEquals =>
                cellValue is not ErrorValue cellError || !string.Equals(cellError.Code, _text, StringComparison.OrdinalIgnoreCase),

            CriteriaMatcherKind.NumberEquals =>
                TryEqualityCellNumber(cellValue, out double cellNumber) && FormulaEvaluator.RoundTo15SignificantDigits(cellNumber) == _number,

            CriteriaMatcherKind.BoolEquals =>
                cellValue is BoolValue cvb && cvb.Value == _bool,

            CriteriaMatcherKind.TextEquals =>
                string.Equals(CriteriaComparableText(cellValue), _text, StringComparison.OrdinalIgnoreCase),

            CriteriaMatcherKind.TextBeginsWith =>
                CriteriaComparableText(cellValue).StartsWith(_text, StringComparison.OrdinalIgnoreCase),

            CriteriaMatcherKind.NumericOrTextEquals =>
                TryEqualityCellNumber(cellValue, out double comparableNumber)
                    ? FormulaEvaluator.RoundTo15SignificantDigits(comparableNumber) == _number
                    : string.Equals(CriteriaComparableText(cellValue), _text, StringComparison.OrdinalIgnoreCase),

            CriteriaMatcherKind.WildcardText =>
                cellValue is TextValue tv && WildcardMatch(tv.Value, _text, ignoreCase: true),

            CriteriaMatcherKind.NumericComparison =>
                MatchesNumericComparison(cellValue),

            CriteriaMatcherKind.TextComparison =>
                MatchesTextComparison(cellValue),

            CriteriaMatcherKind.WildcardComparison =>
                MatchesWildcardComparison(cellValue),

            CriteriaMatcherKind.BoolComparison =>
                MatchesBoolComparison(cellValue),

            _ => false
        };

        private bool MatchesNumericComparison(ScalarValue cellValue)
        {
            // Excel's conditional aggregations treat a physical blank as distinct from
            // a numeric criterion: it matches numeric "<>" but not equality or ordering.
            // Text, booleans and errors are likewise unequal to a numeric criterion.
            // An equality ("=5") criterion also matches a text cell that reads as the same number
            // (Excel, verified via COM: COUNTIF over the text "5" matches 5, "5" and "=5" but never
            // ">=5" or "<>5").
            bool numeric = _op == CriteriaComparisonOp.Equal
                ? TryEqualityCellNumber(cellValue, out double value)
                : TryCellNumber(cellValue, out value);
            if (!numeric)
            {
                return _op == CriteriaComparisonOp.NotEqual;
            }
            // Round the cell's numeric value to 15 significant digits before comparing,
            // matching CompareValues in FormulaEvaluator.Operators.cs (the worksheet
            // comparison operators) and this matcher's own criterion, which was rounded
            // at construction time above.
            value = FormulaEvaluator.RoundTo15SignificantDigits(value);
            return _op switch
            {
                CriteriaComparisonOp.GreaterThan => value > _number,
                CriteriaComparisonOp.GreaterThanOrEqual => value >= _number,
                CriteriaComparisonOp.LessThan => value < _number,
                CriteriaComparisonOp.LessThanOrEqual => value <= _number,
                CriteriaComparisonOp.Equal => value == _number,
                CriteriaComparisonOp.NotEqual => value != _number,
                _ => false
            };
        }

        private bool MatchesTextComparison(ScalarValue cellValue)
        {
            // Excel's bare "=" and "<>" distinguish a physical blank from a
            // formula returning empty text. The plain "" criterion matches both.
            if (_text.Length == 0 && _op is CriteriaComparisonOp.Equal or CriteriaComparisonOp.NotEqual)
                return _op == CriteriaComparisonOp.Equal ? cellValue is BlankValue : cellValue is not BlankValue;

            // Excel rule: ordering ("<", "<=", ">", ">=") against a text-valued criterion is only
            // ever satisfied by an actual text cell — a number, boolean, date, or blank cell never
            // compares as greater/less than a text threshold (ordering across types is undefined,
            // mirroring MatchesNumericComparison's cross-type exclusion for numeric criteria).
            if (cellValue is not TextValue tv)
            {
                return _op switch
                {
                    CriteriaComparisonOp.NotEqual => true,
                    _ => false
                };
            }

            int cmp = string.Compare(tv.Value, _text, StringComparison.OrdinalIgnoreCase);
            return _op switch
            {
                CriteriaComparisonOp.GreaterThan => cmp > 0,
                CriteriaComparisonOp.GreaterThanOrEqual => cmp >= 0,
                CriteriaComparisonOp.LessThan => cmp < 0,
                CriteriaComparisonOp.LessThanOrEqual => cmp <= 0,
                CriteriaComparisonOp.Equal => cmp == 0,
                CriteriaComparisonOp.NotEqual => cmp != 0,
                _ => false
            };
        }

        private bool MatchesBoolComparison(ScalarValue cellValue)
        {
            if (cellValue is not BoolValue logical)
                return _op == CriteriaComparisonOp.NotEqual;

            int cmp = logical.Value.CompareTo(_bool);
            return _op switch
            {
                CriteriaComparisonOp.GreaterThan => cmp > 0,
                CriteriaComparisonOp.GreaterThanOrEqual => cmp >= 0,
                CriteriaComparisonOp.LessThan => cmp < 0,
                CriteriaComparisonOp.LessThanOrEqual => cmp <= 0,
                CriteriaComparisonOp.Equal => cmp == 0,
                CriteriaComparisonOp.NotEqual => cmp != 0,
                _ => false
            };
        }

        private bool MatchesWildcardComparison(ScalarValue cellValue)
        {
            bool matches = cellValue is TextValue textValue && WildcardMatch(textValue.Value, _text, ignoreCase: true);
            return _op == CriteriaComparisonOp.Equal ? matches : !matches;
        }
    }

    private static bool TryParseLogicalCriteria(string criteria, out CriteriaComparisonOp op, out bool value)
    {
        var rhs = criteria;
        op = CriteriaComparisonOp.None;
        if (TrySplitCriteriaComparison(criteria, out var splitOp, out var splitRhs))
        {
            op = splitOp;
            rhs = splitRhs;
        }

        if (string.Equals(rhs, "TRUE", StringComparison.OrdinalIgnoreCase))
        {
            value = true;
            return true;
        }

        if (string.Equals(rhs, "FALSE", StringComparison.OrdinalIgnoreCase))
        {
            value = false;
            return true;
        }

        value = false;
        return false;
    }

    private static bool TrySplitCriteriaComparison(string criteria, out CriteriaComparisonOp op, out string rhs)
    {
        if (criteria.StartsWith(">=", StringComparison.Ordinal))
        {
            op = CriteriaComparisonOp.GreaterThanOrEqual;
            rhs = criteria[2..];
            return true;
        }

        if (criteria.StartsWith("<=", StringComparison.Ordinal))
        {
            op = CriteriaComparisonOp.LessThanOrEqual;
            rhs = criteria[2..];
            return true;
        }

        if (criteria.StartsWith("<>", StringComparison.Ordinal))
        {
            op = CriteriaComparisonOp.NotEqual;
            rhs = criteria[2..];
            return true;
        }

        if (criteria.StartsWith(">", StringComparison.Ordinal))
        {
            op = CriteriaComparisonOp.GreaterThan;
            rhs = criteria[1..];
            return true;
        }

        if (criteria.StartsWith("<", StringComparison.Ordinal))
        {
            op = CriteriaComparisonOp.LessThan;
            rhs = criteria[1..];
            return true;
        }

        if (criteria.StartsWith("=", StringComparison.Ordinal))
        {
            op = CriteriaComparisonOp.Equal;
            rhs = criteria[1..];
            return true;
        }

        op = CriteriaComparisonOp.None;
        rhs = string.Empty;
        return false;
    }

    private static bool TryEqualityCellNumber(ScalarValue value, out double number)
    {
        if (TryCellNumber(value, out number)) return true;
        return value is TextValue text && ExcelTextNumberParser.TryParse(text.Value, out number);
    }

    private static bool TryParseCriteriaNumber(string text, out double number) =>
        ExcelTextNumberParser.TryParse(text, out number);

    private static string CriteriaComparableText(ScalarValue value) => value switch
    {
        TextValue text => text.Value,
        BoolValue boolean => boolean.Value ? "TRUE" : "FALSE",
        ErrorValue error => error.Code,
        _ when TryCellNumber(value, out double numericValue) => numericValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => ""
    };

    private static bool IsWildcardCriteria(string criteria)
    {
        for (int i = 0; i < criteria.Length; i++)
        {
            char ch = criteria[i];
            if (ch is '*' or '?' or '~') return true;
        }

        return false;
    }

    /// <summary>Simple Excel-style wildcard match (* = any chars, ? = any single char).</summary>
    internal static bool WildcardMatch(string text, string pattern, bool ignoreCase)
    {
        var regex = FormulaWildcardHelper.GetOrCreateRegex(pattern, ignoreCase);
        try
        {
            return regex.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
