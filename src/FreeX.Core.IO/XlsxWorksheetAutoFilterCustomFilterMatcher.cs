using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

internal static class XlsxWorksheetAutoFilterCustomFilterMatcher
{
    public static bool TryCreate(
        WorksheetAutoFilterColumnModel column,
        out Func<ScalarValue, bool>? matcher)
    {
        matcher = null;
        if (column.CustomFilters.Count == 0 ||
            column.CustomFilters.Any(filter => filter.Value is null || !IsSupportedOperator(filter.Operator)))
        {
            return false;
        }

        var filters = new List<Func<ScalarValue, bool>>(column.CustomFilters.Count);
        foreach (var filter in column.CustomFilters)
        {
            if (!TryCreateSingle(filter.Operator, filter.Value!, out var predicate))
                return false;
            filters.Add(predicate);
        }

        matcher = value => column.CustomFiltersAnd
            ? filters.All(filter => filter(value))
            : filters.Any(filter => filter(value));
        return true;
    }

    public static bool TryCreate(
        StructuredTableFilterColumnModel column,
        out Func<ScalarValue, bool>? matcher)
    {
        matcher = null;
        if (column.CustomFilters.Any(filter => filter.NativeAttributes?.Count > 0) ||
            column.CustomFiltersAndRaw is not (null or "0" or "1" or "true" or "false"))
            return false;

        var worksheetColumn = new WorksheetAutoFilterColumnModel(0, [])
        {
            CustomFilters = column.CustomFilters
                .Select(filter => new WorksheetAutoFilterCustomFilterModel(filter.Operator, filter.Value))
                .ToArray(),
            CustomFiltersAnd = column.CustomFiltersAnd
        };
        return TryCreate(worksheetColumn, out matcher);
    }

    private static bool IsSupportedOperator(string? op) => op is null or "" or "equal" or "notEqual" or
        "greaterThan" or "greaterThanOrEqual" or "lessThan" or "lessThanOrEqual";

    private static bool TryCreateSingle(
        string? op,
        string pattern,
        out Func<ScalarValue, bool> predicate)
    {
        predicate = null!;
        if (op == "equal")
            op = null;
        var isNotEqual = string.Equals(op, "notEqual", StringComparison.OrdinalIgnoreCase);
        if (op is not null and not "" and not "notEqual" &&
            op is not ("greaterThan" or "greaterThanOrEqual" or "lessThan" or "lessThanOrEqual"))
        {
            return false;
        }

        // r577: IsFinite -- pattern is a customFilters/@val read out of the file, and
        // NumberStyles.Float accepts "NaN"/"Infinity" and an overflowing magnitude. A NaN threshold
        // makes every ordering Compare false (the filter hides every row) and makes notEqual true
        // for every row. This is the IO-side twin of PersistedCustomFilterCriterion.Matches in
        // FreeX.Core.Commands, fixed in the same round: two implementations of one rule, so the
        // defect had to be fixed in both. Falling back to the wildcard/text matcher is what an
        // unparseable pattern already does.
        var hasNumericThreshold = double.TryParse(
            pattern,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var threshold) && double.IsFinite(threshold);
        var textMatcher = CreateWildcardMatcher(pattern);
        predicate = value =>
        {
            if (hasNumericThreshold)
            {
                var numeric = value switch
                {
                    NumberValue number => number.Value,
                    DateTimeValue date when date.TryToDateTime(out _) => date.Value,
                    _ => (double?)null
                };
                if (numeric is { } numericValue)
                    return Compare(numericValue, threshold, op);
            }

            if (op is not null and not "" and not "notEqual")
                return false;

            var matched = textMatcher.IsMatch(XlsxFilterValueTextFormatter.ToFilterText(value));
            return isNotEqual ? !matched : matched;
        };
        return true;
    }

    private static bool Compare(double actual, double threshold, string? op) => op switch
    {
        "greaterThan" => actual > threshold,
        "greaterThanOrEqual" => actual >= threshold,
        "lessThan" => actual < threshold,
        "lessThanOrEqual" => actual <= threshold,
        "notEqual" => Math.Abs(actual - threshold) >= double.Epsilon,
        _ => Math.Abs(actual - threshold) < double.Epsilon
    };

    private static Regex CreateWildcardMatcher(string pattern)
    {
        // Match the same whole-cell and newline semantics as the interactive AutoFilter.
        // In particular, $ also matches before a final newline, which is not the end of a cell.
        var regex = new StringBuilder(pattern.Length + 4).Append(@"\A");
        for (var i = 0; i < pattern.Length; i++)
        {
            var character = pattern[i];
            if (character == '~' && i + 1 < pattern.Length && pattern[i + 1] is '*' or '?' or '~')
                regex.Append(Regex.Escape(pattern[++i].ToString()));
            else if (character == '*')
                regex.Append(".*");
            else if (character == '?')
                regex.Append('.');
            else
                regex.Append(Regex.Escape(character.ToString()));
        }

        regex.Append(@"\z");
        return new Regex(
            regex.ToString(),
            RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    }
}
