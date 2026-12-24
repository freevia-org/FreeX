using FreeX.Core.Formula;
using FreeX.Core.Model;
using System.Globalization;

namespace FreeX.Core.Commands;

internal static class AdvancedFilterPlanBuilder
{
    public static Dictionary<string, uint> BuildHeaderMap(Sheet sheet, GridRange range)
    {
        var headers = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        for (var col = range.Start.Col; col <= range.End.Col; col++)
        {
            var text = FilterValueFormatter.ToText(sheet.GetValue(range.Start.Row, col));
            if (text.Length > 0 && !headers.ContainsKey(text))
                headers[text] = col;
        }

        return headers;
    }

    public static (List<List<ICriteriaCheck>> Rows, string? Error) BuildCriteriaRows(
        Sheet sheet,
        GridRange criteriaRange,
        Dictionary<string, uint> headers,
        GridRange listRange)
    {
        // Excel's "computed criteria" convention anchors a criteria formula's relative-reference
        // shift on the list range's own first data row (listRange.Start.Row + 1), NOT on the
        // criteria formula's own physical row -- the authored formula is expected to reference
        // that first data row directly, and every candidate list row is evaluated by shifting
        // relative references from there, independent of where the criteria cell itself sits in
        // its (usually disjoint) criteria region. Mirrors
        // BuiltInFunctions.Database.TryEvaluateComputedCriterion's D-function fix.
        var firstListDataRow = listRange.Start.Row + 1;
        var result = new List<List<ICriteriaCheck>>();
        // A criteria range holding only its header row has no condition at all, and Excel then keeps
        // every list row (verified via COM) rather than reporting an error.
        if (criteriaRange.Start.Row >= criteriaRange.End.Row)
        {
            result.Add([]);
            return (result, null);
        }

        // A blank header cell is Excel's convention for a computed/formula criteria column
        // ("Using computed criteria" in Advanced Filter): it has no field of its own (ListCol
        // is null), and each of its criteria-row cells is matched by re-evaluating that cell's
        // formula against the candidate list row instead of comparing a single column's value.
        var criteriaColumns = new List<(uint CriteriaCol, uint? ListCol)>();
        for (var col = criteriaRange.Start.Col; col <= criteriaRange.End.Col; col++)
        {
            var headerText = FilterValueFormatter.ToText(sheet.GetValue(criteriaRange.Start.Row, col));
            if (string.IsNullOrWhiteSpace(headerText))
            {
                criteriaColumns.Add((col, null));
                continue;
            }
            // A header that is not one of the list's field names is a "computed criteria" label (Excel,
            // verified via COM): its formula cells are evaluated per row, and a plain value under it
            // matches no row at all (never an error).
            if (!headers.TryGetValue(headerText, out var listCol))
            {
                criteriaColumns.Add((col, null));
                continue;
            }

            criteriaColumns.Add((col, listCol));
        }

        for (var row = criteriaRange.Start.Row + 1; row <= criteriaRange.End.Row; row++)
        {
            List<ICriteriaCheck>? criteriaRow = null;
            foreach (var (criteriaCol, listCol) in criteriaColumns)
            {
                if (listCol is { } column)
                {
                    var criteriaText = FilterValueFormatter.ToText(sheet.GetValue(row, criteriaCol));
                    if (criteriaText.Length == 0)
                        continue;

                    criteriaRow ??= new List<ICriteriaCheck>();
                    criteriaRow.Add(new ColumnCriteriaCheck(column, CreateCriterion(criteriaText)));
                    continue;
                }

                // Computed criteria column: only a formula cell contributes a condition; a
                // blank or plain-value cell under a blank header has no field to compare
                // against and is ignored, same as an empty criteria cell in a mapped column.
                var cell = sheet.GetCell(row, criteriaCol);
                if (cell?.FormulaText is not { Length: > 0 } formulaText)
                {
                    // A plain value under a label that is not a list field can never match a row.
                    if (!string.IsNullOrWhiteSpace(FilterValueFormatter.ToText(sheet.GetValue(criteriaRange.Start.Row, criteriaCol))) &&
                        FilterValueFormatter.ToText(sheet.GetValue(row, criteriaCol)).Length > 0)
                    {
                        criteriaRow ??= new List<ICriteriaCheck>();
                        criteriaRow.Add(new NeverMatchCriteriaCheck());
                    }

                    continue;
                }

                criteriaRow ??= new List<ICriteriaCheck>();
                criteriaRow.Add(new ComputedCriteriaCheck(sheet, formulaText, firstListDataRow, criteriaCol));
            }

            // An entirely empty criteria row matches every list row (Excel, verified via COM), which
            // also makes the whole filter match everything when it is OR-ed with other rows.
            result.Add(criteriaRow ?? []);
        }

        return (result, null);
    }

    public static List<uint> MatchingRows(
        Sheet sheet,
        GridRange listRange,
        IReadOnlyList<List<ICriteriaCheck>> criteriaRows,
        bool uniqueRecordsOnly = false,
        IReadOnlyList<uint>? uniqueColumns = null)
    {
        var result = new List<uint>(GetRowResultCapacity(listRange));
        var seen = uniqueRecordsOnly ? new UniqueRowSet(sheet, listRange, uniqueColumns) : null;

        for (var row = listRange.Start.Row + 1; row <= listRange.End.Row; row++)
        {
            if (!MatchesAnyCriteriaRow(sheet, row, criteriaRows))
                continue;

            if (seen is null || seen.Add(row))
                result.Add(row);
        }

        return result;
    }

    public static List<uint> UniqueRows(Sheet sheet, GridRange listRange, IReadOnlyList<uint> rows)
    {
        var result = new List<uint>(rows.Count);
        var seen = new UniqueRowSet(sheet, listRange);
        foreach (var row in rows)
        {
            if (seen.Add(row))
                result.Add(row);
        }

        return result;
    }

    private static int GetRowResultCapacity(GridRange listRange)
    {
        var rowCount = listRange.RowCount > 0 ? listRange.RowCount - 1 : 0;
        return rowCount > 4096 ? 4096 : (int)rowCount;
    }

    private static bool MatchesAnyCriteriaRow(
        Sheet sheet,
        uint row,
        IReadOnlyList<List<ICriteriaCheck>> criteriaRows)
    {
        foreach (var criteriaRow in criteriaRows)
        {
            var matches = true;
            foreach (var check in criteriaRow)
            {
                if (!check.Matches(sheet, row))
                {
                    matches = false;
                    break;
                }
            }

            if (matches)
                return true;
        }

        return false;
    }

    /// <summary>One condition within a criteria row, matched against a candidate list row.</summary>
    internal interface ICriteriaCheck
    {
        bool Matches(Sheet listSheet, uint row);
    }

    internal sealed class NeverMatchCriteriaCheck : ICriteriaCheck
    {
        public bool Matches(Sheet listSheet, uint row) => false;
    }

    /// <summary>A plain field criterion: compares a single list column's value at the row.</summary>
    internal sealed class ColumnCriteriaCheck(uint Col, IFilterCriterion Criterion) : ICriteriaCheck
    {
        public bool Matches(Sheet listSheet, uint row) => Criterion.Matches(listSheet.GetValue(row, Col));
    }

    /// <summary>
    /// A computed/formula criterion (blank criteria header). Per Excel's computed-criteria
    /// convention, the formula is evaluated as if it were anchored at the list range's own first
    /// data row (<paramref name="AnchorRow"/>, same column as the authored criteria cell) --
    /// NOT the criteria cell's own (usually disjoint) row -- and matching a candidate list row
    /// re-evaluates it with relative references shifted from that anchor down to the candidate
    /// row, mirroring how conditional-format and data-validation formulas already shift an
    /// authored formula to another cell (<see cref="FormulaEvaluator.ShiftFormulaForCell"/>), and
    /// matching <see cref="BuiltInFunctions"/>'s D-function computed-criteria evaluation.
    /// </summary>
    internal sealed class ComputedCriteriaCheck(Sheet FormulaSheet, string FormulaText, uint AnchorRow, uint FormulaCol)
        : ICriteriaCheck
    {
        public bool Matches(Sheet listSheet, uint row) =>
            ComputedCriteriaEvaluator.Evaluate(FormulaSheet, FormulaText, AnchorRow, FormulaCol, row, workbook: null);
    }

    // R116-commands-advancedfilter-criteria-engine-1: a plain (non-computed) Advanced Filter
    // column criterion must be compiled by the SAME criteria engine COUNTIF/SUMIF/*IFS/DSUM all
    // share (BuiltInFunctions.CompileCriteria, textPrefixMatch: true so a bare unquoted text
    // criterion means "begins with", matching DSUM's own DbRowMatchesCriteriaRow) -- NOT
    // FilterInputParser/FilterCriterionInputParser, which is a mini-language built for the
    // AutoFilter custom-filter dialog's free-text box (its own "contains:"/"begins:"/"date>="
    // prefixes are not Excel syntax at all, and its operator-prefix branches only ever accept a
    // numeric right-hand side, silently rejecting "<>France", a bare "<>", or ">Denver"). Using
    // that parser here made every such text-valued operator criterion fall through to this
    // method's old generic tail, which had no operator awareness left and matched it as a
    // literal "begins with the operator characters themselves" prefix -- excluding every row.
    // CompileCriteria's TrySplitCriteriaComparison/MatchesTextComparison already implement
    // Excel's real Advanced Filter semantics: "<>text" (not-equal), bare "<>" (non-blank, mirrors
    // Excel's own "field is not blank" convention), and ">text"/"<=text" (lexicographic text
    // ordering), in addition to numeric/date/bool/wildcard criteria.
    private static IFilterCriterion CreateCriterion(string criteriaText) =>
        new CriteriaMatcherFilterCriterion(BuiltInFunctions.CompileCriteria(new TextValue(criteriaText), textPrefixMatch: true));

    /// <summary>Adapts the shared <see cref="BuiltInFunctions.CriteriaMatcher"/> engine to the
    /// Advanced Filter plan's own <see cref="IFilterCriterion"/> interface.</summary>
    private sealed class CriteriaMatcherFilterCriterion(BuiltInFunctions.CriteriaMatcher Matcher) : IFilterCriterion
    {
        public bool Matches(ScalarValue value) => Matcher.Matches(value);
    }

    private sealed class UniqueRowSet
    {
        private readonly HashSet<UniqueRowKey> _seen;

        public UniqueRowSet(Sheet sheet, GridRange listRange, IReadOnlyList<uint>? columns = null)
        {
            _seen = new HashSet<UniqueRowKey>(
                GetRowResultCapacity(listRange),
                new RowKeyComparer(sheet, columns ?? Enumerable.Range((int)listRange.Start.Col,
                    (int)listRange.ColCount).Select(col => (uint)col).ToArray()));
        }

        public bool Add(uint row)
        {
            return _seen.Add(new UniqueRowKey(row));
        }
    }

    private readonly record struct UniqueRowKey(uint Row);

    private sealed class RowKeyComparer(Sheet sheet, IReadOnlyList<uint> columns) : IEqualityComparer<UniqueRowKey>
    {
        private const int FnvOffsetBasis = unchecked((int)2166136261);
        private const int FnvPrime = 16777619;

        public bool Equals(UniqueRowKey left, UniqueRowKey right)
        {
            if (left.Row == right.Row)
                return true;

            foreach (var col in columns)
            {
                if (!FormattedTextEquals(sheet.GetValue(left.Row, col), sheet.GetValue(right.Row, col)))
                    return false;
            }

            return true;
        }

        public int GetHashCode(UniqueRowKey key)
        {
            var hash = FnvOffsetBasis;
            for (var index = 0; index < columns.Count; index++)
            {
                if (index != 0)
                    AddChar(ref hash, '\u001f');

                AddValueTextHash(ref hash, sheet.GetValue(key.Row, columns[index]));
            }

            return hash;
        }

        private static bool FormattedTextEquals(ScalarValue left, ScalarValue right)
        {
            Span<char> leftBuffer = stackalloc char[32];
            Span<char> rightBuffer = stackalloc char[32];
            var leftText = GetFormattedText(left, leftBuffer, out _);
            var rightText = GetFormattedText(right, rightBuffer, out _);
            return leftText.SequenceEqual(rightText);
        }

        private static void AddValueTextHash(ref int hash, ScalarValue value)
        {
            Span<char> buffer = stackalloc char[32];
            var text = GetFormattedText(value, buffer, out _);
            foreach (var ch in text)
                AddChar(ref hash, ch);
        }

        private static ReadOnlySpan<char> GetFormattedText(
            ScalarValue value,
            Span<char> buffer,
            out string? fallback)
        {
            fallback = null;
            switch (value)
            {
                case TextValue text:
                    return text.Value.AsSpan();
                case NumberValue number:
                    if (number.Value.TryFormat(buffer, out var numberChars, provider: CultureInfo.InvariantCulture))
                        return buffer[..numberChars];

                    fallback = number.Value.ToString(CultureInfo.InvariantCulture);
                    return fallback.AsSpan();
                case BoolValue boolean:
                    return boolean.Value ? "TRUE".AsSpan() : "FALSE".AsSpan();
                case DateTimeValue dateTime:
                    // TryToDateTime, not ToDateTime: an out-of-range serial must not crash
                    // Advanced Filter's "Unique records only" dedup hashing. Fall back to the raw
                    // serial text, matching FilterValueFormatter.ToText's established fallback.
                    if (!dateTime.TryToDateTime(out var date))
                    {
                        fallback = dateTime.Value.ToString(CultureInfo.InvariantCulture);
                        return fallback.AsSpan();
                    }

                    if (date.TryFormat(buffer, out var dateChars, "yyyy-MM-dd", CultureInfo.InvariantCulture))
                        return buffer[..dateChars];

                    fallback = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                    return fallback.AsSpan();
                case ErrorValue error:
                    return error.Code.AsSpan();
                default:
                    return [];
            }
        }

        private static void AddChar(ref int hash, char ch)
        {
            unchecked
            {
                hash = (hash ^ ch) * FnvPrime;
            }
        }
    }
}
