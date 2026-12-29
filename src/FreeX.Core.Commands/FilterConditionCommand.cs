using FreeX.Core.Model;
using FreeX.Core.Formula;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FreeX.Core.Commands;

/// <summary>
/// Excel stores a date as a number, so numeric AutoFilter statistics and comparisons treat a date
/// cell as its serial (Above Average / Top 10 / "greater than 45040" all include date columns).
/// </summary>
internal static class FilterNumeric
{
    public static bool TryGet(ScalarValue value, out double number)
    {
        switch (value)
        {
            case NumberValue n:
                number = n.Value;
                return true;
            case DateTimeValue d:
                number = d.Value;
                return true;
            default:
                number = 0;
                return false;
        }
    }
}

public interface IFilterCriterion
{
    bool Matches(ScalarValue value);
}

/// <summary>
/// Translates Excel-style wildcard patterns (? = any single character, * = any run of
/// characters, ~ escapes a following ?, *, or ~ as a literal) into anchored/unanchored
/// regex matches, matching the semantics used by AutoFilter custom filters and
/// Advanced Filter criteria.
/// </summary>
internal static class FilterWildcard
{
    public static bool IsMatch(string text, string pattern, bool anchorStart, bool anchorEnd)
    {
        var regexPattern = ToRegexPattern(pattern, anchorStart, anchorEnd);
        // Excel wildcards include line breaks, and an exact match must consume the entire cell.
        return Regex.IsMatch(text, regexPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    }

    public static bool ContainsWildcardCharacter(string text) =>
        text.IndexOfAny(['*', '?', '~']) >= 0;

    private static string ToRegexPattern(string pattern, bool anchorStart, bool anchorEnd)
    {
        var builder = new StringBuilder(pattern.Length + 4);
        if (anchorStart)
            builder.Append(@"\A");

        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '~' && i + 1 < pattern.Length && pattern[i + 1] is '*' or '?' or '~')
            {
                builder.Append(Regex.Escape(pattern[++i].ToString()));
            }
            else if (c == '*')
            {
                builder.Append(".*");
            }
            else if (c == '?')
            {
                builder.Append('.');
            }
            else
            {
                builder.Append(Regex.Escape(c.ToString()));
            }
        }

        if (anchorEnd)
            builder.Append(@"\z");

        return builder.ToString();
    }
}

public sealed record CompositeFilterCriterion(
    IFilterCriterion First,
    IFilterCriterion Second,
    bool UseAnd) : IFilterCriterion
{
    public bool Matches(ScalarValue value) =>
        UseAnd
            ? First.Matches(value) && Second.Matches(value)
            : First.Matches(value) || Second.Matches(value);
}

public sealed record BlankFilterCriterion : IFilterCriterion
{
    public bool Matches(ScalarValue value) => value is BlankValue;
}

public sealed record NonBlankFilterCriterion : IFilterCriterion
{
    public bool Matches(ScalarValue value) => value is not BlankValue;
}

public sealed record TextContainsFilterCriterion(string Text) : IFilterCriterion
{
    public bool Matches(ScalarValue value)
    {
        var text = FilterValueFormatter.ToText(value);
        return FilterWildcard.IsMatch(text, Text, anchorStart: false, anchorEnd: false);
    }
}

public sealed record TextDoesNotContainFilterCriterion(string Text) : IFilterCriterion
{
    public bool Matches(ScalarValue value)
    {
        var text = FilterValueFormatter.ToText(value);
        return !FilterWildcard.IsMatch(text, Text, anchorStart: false, anchorEnd: false);
    }
}

public sealed record TextBeginsWithFilterCriterion(string Text) : IFilterCriterion
{
    public bool Matches(ScalarValue value)
    {
        var text = FilterValueFormatter.ToText(value);
        return FilterWildcard.IsMatch(text, Text, anchorStart: true, anchorEnd: false);
    }
}

public sealed record TextEndsWithFilterCriterion(string Text) : IFilterCriterion
{
    public bool Matches(ScalarValue value)
    {
        var text = FilterValueFormatter.ToText(value);
        return FilterWildcard.IsMatch(text, Text, anchorStart: false, anchorEnd: true);
    }
}

public sealed record TextEqualsFilterCriterion(string Text) : IFilterCriterion
{
    public bool Matches(ScalarValue value)
    {
        var text = FilterValueFormatter.ToText(value);
        return FilterWildcard.IsMatch(text, Text, anchorStart: true, anchorEnd: true);
    }
}

public sealed record TextNotEqualsFilterCriterion(string Text) : IFilterCriterion
{
    public bool Matches(ScalarValue value)
    {
        var text = FilterValueFormatter.ToText(value);
        return !FilterWildcard.IsMatch(text, Text, anchorStart: true, anchorEnd: true);
    }
}

public sealed record NumberGreaterThanFilterCriterion(double Threshold) : IFilterCriterion
{
    public bool Matches(ScalarValue value) => FilterNumeric.TryGet(value, out var n) && n > Threshold;
}

public sealed record NumberGreaterThanOrEqualFilterCriterion(double Threshold) : IFilterCriterion
{
    public bool Matches(ScalarValue value) => FilterNumeric.TryGet(value, out var n) && n >= Threshold;
}

public sealed record NumberLessThanFilterCriterion(double Threshold) : IFilterCriterion
{
    public bool Matches(ScalarValue value) => FilterNumeric.TryGet(value, out var n) && n < Threshold;
}

public sealed record NumberLessThanOrEqualFilterCriterion(double Threshold) : IFilterCriterion
{
    public bool Matches(ScalarValue value) => FilterNumeric.TryGet(value, out var n) && n <= Threshold;
}

public sealed record NumberEqualsFilterCriterion(double Expected) : IFilterCriterion
{
    public bool Matches(ScalarValue value) =>
        FilterNumeric.TryGet(value, out var n) && Math.Abs(n - Expected) < double.Epsilon;
}

public sealed record NumberNotEqualsFilterCriterion(double Expected) : IFilterCriterion
{
    // Excel semantics: "does not equal" hides only values that ARE the matching number.
    // Text, blanks, booleans, and errors are a different type than the expected number,
    // so they are never "equal" to it and must stay visible (matching NumberEquals' inverse).
    public bool Matches(ScalarValue value) =>
        !(FilterNumeric.TryGet(value, out var n) && Math.Abs(n - Expected) < double.Epsilon);
}

public sealed record NumberBetweenFilterCriterion(double Minimum, double Maximum) : IFilterCriterion
{
    public bool Matches(ScalarValue value) =>
        FilterNumeric.TryGet(value, out var n) && n >= Minimum && n <= Maximum;
}

public sealed record DateEqualsFilterCriterion(DateOnly Expected) : IFilterCriterion
{
    // TryToDateTime, not ToDateTime: an out-of-range serial (negative, or beyond
    // DateTime.MaxValue -- reachable from a loaded file, date autofill extrapolation, or
    // Paste Special arithmetic on a date) must not crash the whole filter apply. Excel treats
    // such an unconvertible value as simply not matching the target date.
    public bool Matches(ScalarValue value) =>
        value is DateTimeValue date && date.TryToDateTime(out var dt) && DateOnly.FromDateTime(dt) == Expected;
}

public sealed record DateNotEqualsFilterCriterion(DateOnly Expected) : IFilterCriterion
{
    // Excel semantics: "does not equal" hides only values that ARE the matching date.
    // Non-date values (text/blank/bool/error) AND dates whose serial can't be converted are a
    // different "type" than the expected date, so they are never "equal" to it and must stay
    // visible (matching DateEquals' inverse) -- see TryToDateTime note on DateEqualsFilterCriterion.
    public bool Matches(ScalarValue value) =>
        !(value is DateTimeValue date && date.TryToDateTime(out var dt) && DateOnly.FromDateTime(dt) == Expected);
}

public sealed record DateAfterFilterCriterion(DateOnly Threshold) : IFilterCriterion
{
    // See TryToDateTime note on DateEqualsFilterCriterion.
    public bool Matches(ScalarValue value) =>
        value is DateTimeValue date && date.TryToDateTime(out var dt) && DateOnly.FromDateTime(dt) > Threshold;
}

public sealed record DateOnOrAfterFilterCriterion(DateOnly Threshold) : IFilterCriterion
{
    // See TryToDateTime note on DateEqualsFilterCriterion.
    public bool Matches(ScalarValue value) =>
        value is DateTimeValue date && date.TryToDateTime(out var dt) && DateOnly.FromDateTime(dt) >= Threshold;
}

public sealed record DateBeforeFilterCriterion(DateOnly Threshold) : IFilterCriterion
{
    // See TryToDateTime note on DateEqualsFilterCriterion.
    public bool Matches(ScalarValue value) =>
        value is DateTimeValue date && date.TryToDateTime(out var dt) && DateOnly.FromDateTime(dt) < Threshold;
}

public sealed record DateOnOrBeforeFilterCriterion(DateOnly Threshold) : IFilterCriterion
{
    // See TryToDateTime note on DateEqualsFilterCriterion.
    public bool Matches(ScalarValue value) =>
        value is DateTimeValue date && date.TryToDateTime(out var dt) && DateOnly.FromDateTime(dt) <= Threshold;
}

public sealed record DateBetweenFilterCriterion(DateOnly Start, DateOnly End) : IFilterCriterion
{
    // See TryToDateTime note on DateEqualsFilterCriterion.
    public bool Matches(ScalarValue value)
    {
        if (value is not DateTimeValue date || !date.TryToDateTime(out var dt))
            return false;

        var current = DateOnly.FromDateTime(dt);
        return current >= Start && current <= End;
    }
}

/// <summary>Reapplies an imported Excel date-group checklist, including any ordinary values and blanks.</summary>
public sealed record DateGroupFilterCriterion(
    IReadOnlyList<WorksheetAutoFilterDateGroupItemModel> Groups,
    IReadOnlyList<string> Values,
    bool IncludeBlank) : IFilterCriterion
{
    public bool Matches(ScalarValue value) =>
        MatchesValueList(value) || MatchesDate(value);

    internal bool MatchesValueList(ScalarValue value)
    {
        var text = FilterValueFormatter.ToText(value);
        return (IncludeBlank && text.Length == 0) || Values.Contains(text, StringComparer.OrdinalIgnoreCase);
    }

    internal bool MatchesDate(ScalarValue value)
    {
        if (value is not DateTimeValue date || !date.TryToDateTime(out var dt))
            return false;

        return Groups.Any(group =>
            group.Year == dt.Year && (group.DateTimeGrouping switch
            {
                "year" => true,
                "month" => group.Month == dt.Month,
                "day" => group.Month == dt.Month && group.Day == dt.Day,
                "hour" => group.Month == dt.Month && group.Day == dt.Day && group.Hour == dt.Hour,
                "minute" => group.Month == dt.Month && group.Day == dt.Day && group.Hour == dt.Hour &&
                    group.Minute == dt.Minute,
                "second" => group.Month == dt.Month && group.Day == dt.Day && group.Hour == dt.Hour &&
                    group.Minute == dt.Minute && group.Second == dt.Second,
                _ => false
            }));
    }
}

/// <summary>
/// A date AutoFilter preset whose interval is resolved when the filter is applied. Keeping the
/// preset token (rather than the dates produced on selection day) lets Reapply Filter follow the
/// calendar, as Excel's dynamic date filters do.
/// </summary>
public sealed record DynamicDateFilterCriterion(string Type) : IFilterCriterion
{
    public bool Matches(ScalarValue value) => Matches(value, DateOnly.FromDateTime(DateTime.Today));

    public bool Matches(ScalarValue value, DateOnly today)
    {
        if (value is not DateTimeValue date || !date.TryToDateTime(out var dateTime))
            return false;

        var target = DateOnly.FromDateTime(dateTime);
        return TryGetRange(Type, today, out var start, out var end) && target >= start && target <= end;
    }

    public IFilterCriterion Resolve(DateOnly today)
    {
        if (!TryGetRange(Type, today, out var start, out var end))
            throw new InvalidOperationException($"Unsupported dynamic date filter type '{Type}'.");
        return new DateBetweenFilterCriterion(start, end);
    }

    public static bool IsSupportedType(string? type) => DynamicDateFilterRange.IsSupportedType(type);

    public static string? NormalizeType(string? type) => DynamicDateFilterRange.NormalizeType(type);

    public static bool TryGetRange(string? type, DateOnly today, out DateOnly start, out DateOnly end) =>
        DynamicDateFilterRange.TryGetRange(type, today, out start, out end);
}

public sealed class FilterConditionCommand : IWorkbookCommand, IRowColumnLayoutCommand
{
    private readonly SheetId _sheetId;
    private readonly GridRange _range;
    private readonly uint _filterColOffset;
    private readonly IFilterCriterion _criterion;
    private FilterUndoSnapshot _undoSnapshot;
    // R38-commands-autofilter-advanced-2-2: keep the worksheet AutoFilter's <customFilters>
    // filterColumn model in sync with the interactively-applied custom criterion (AND/OR, wildcard,
    // comparison, date-bound), so it round-trips through XlsxWorksheetAutoFilterXmlMapper instead of
    // being silently dropped on save, matching the sibling FilterCommand/TopBottomFilterCommand/
    // AverageFilterCommand which already keep this in sync for their own criterion kinds.
    private List<WorksheetAutoFilterColumnModel>? _previousAutoFilterColumns;
    // R106-commands-autofilter-table-sync-1: WorksheetAutoFilterColumnSync above is a no-op whenever
    // _range is a structured table's own Range -- keep the TABLE's own FilterColumns model in sync
    // too (mirrors FilterCommand.ApplyToStructuredTableIfMatched for the value-list case, finding
    // H18), otherwise a Custom Filter applied from a Table's header dropdown hides/shows rows live
    // but is silently dropped from the table's <autoFilter> XML on save/reload.
    private StructuredTableFilterColumnSnapshot? _tableFilterSnapshot;

    public string Label => "Apply Filter";

    public FilterConditionCommand(SheetId sheetId, GridRange range, uint filterColOffset, IFilterCriterion criterion)
    {
        _sheetId = sheetId;
        _range = range;
        _filterColOffset = filterColOffset;
        _criterion = criterion;
    }

    public CommandOutcome Apply(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        if (CommandGuards.RejectInvalidFilterRange(_sheetId, _range, _filterColOffset) is { } invalidRange)
            return invalidRange;
        if (CommandGuards.RejectIfProtectedWithoutPermission(sheet, SheetProtectionPermission.UseAutoFilter) is { } protectedOutcome)
            return protectedOutcome;

        _undoSnapshot.Capture(sheet);

        var filterCol = _range.Start.Col + _filterColOffset;
        FilterHiddenRowUpdater.RemoveValueFilterForReplacement(sheet, filterCol, _range);
        var effectiveDate = DateOnly.FromDateTime(DateTime.Today);

        // Dynamic date presets use Excel's <dynamicFilter> token for both worksheet AutoFilters and
        // structured tables. The XLSX adapter has typed table metadata support, so persisting the
        // preset keeps it live across save/reopen instead of freezing its current date bounds.
        var isWorksheetAutoFilter = AutoFilterRangeResolver.TryGetWorksheetAutoFilterRange(sheet, out var worksheetRange) &&
            worksheetRange == _range;
        var isStructuredTableRange = sheet.StructuredTables.Any(table => table.Range == _range);
        var dateGroups = _criterion as DateGroupFilterCriterion;
        var persistsDateGroups = dateGroups is not null && (isWorksheetAutoFilter || isStructuredTableRange);
        // Reapplying an imported rule must retain its native filter attributes.
        var existingDateGroups = isWorksheetAutoFilter
            ? sheet.AutoFilter?.FilterColumns.FirstOrDefault(column => column.ColumnId == _filterColOffset)
            : null;
        var existingTableDateGroups = isStructuredTableRange
            ? sheet.StructuredTables.First(table => table.Range == _range).FilterColumns
                .FirstOrDefault(column => column.ColumnId == _filterColOffset)
            : null;
        var dateGroupsUnchanged = dateGroups is not null &&
            (existingDateGroups is not null && existingDateGroups.DateGroups.SequenceEqual(dateGroups.Groups) &&
             existingDateGroups.Values.SequenceEqual(dateGroups.Values) && existingDateGroups.IncludeBlank == dateGroups.IncludeBlank ||
             existingTableDateGroups is not null && existingTableDateGroups.DateGroups.SequenceEqual(dateGroups.Groups) &&
             existingTableDateGroups.Values.SequenceEqual(dateGroups.Values) && existingTableDateGroups.IncludeBlank == dateGroups.IncludeBlank);
        var dynamicDate = _criterion as DynamicDateFilterCriterion;
        var persistsDynamicDate = dynamicDate is not null && (isWorksheetAutoFilter || isStructuredTableRange);
        var dynamicFilter = persistsDynamicDate
            ? new WorksheetAutoFilterDynamicFilterModel(Type: dynamicDate!.Type)
            : null;
        var criterionToPersist = dynamicDate is not null && !persistsDynamicDate
            ? dynamicDate.Resolve(effectiveDate)
            : _criterion;

        // Best-effort: only mechanisms expressible as Excel <customFilter> elements (wildcard text
        // matches, numeric/date comparisons and AND/OR pairs of those, including between-bounds) are
        // persisted. Blank/non-blank criteria have no <customFilter> representation in Excel's schema
        // (they are the checklist's "Blanks" mechanism instead), so those intentionally leave the
        // model unmodified rather than emit a misleading customFilters entry.
        var built = FilterCriterionAutoFilterModelBuilder.Build(criterionToPersist, ctx.Workbook.Uses1904DateSystem);
        if (built is not null || dynamicFilter is not null || persistsDateGroups && !dateGroupsUnchanged)
        {
            var customFilters = built.HasValue ? built.Value.Filters : [];
            var customFiltersAnd = built.HasValue && built.Value.And;
            _previousAutoFilterColumns = WorksheetAutoFilterColumnSync.Apply(
                sheet,
                _range,
                (int)_filterColOffset,
                new WorksheetAutoFilterColumnModel(
                    ColumnId: (int)_filterColOffset,
                    Values: persistsDateGroups ? dateGroups!.Values : [],
                    IncludeBlank: persistsDateGroups && dateGroups!.IncludeBlank,
                    CustomFilters: customFilters,
                    CustomFiltersAnd: customFiltersAnd,
                    CustomFiltersAndRaw: null,
                    NativeCustomFiltersAttributes: null,
                    Top10: null,
                    DynamicFilter: dynamicFilter,
                    ColorFilter: null,
                    IconFilter: null,
                    DateGroups: persistsDateGroups ? dateGroups!.Groups : [],
                    NativeFiltersAttributes: null,
                    NativeFilterXmls: []));

            // Mirror custom criteria and dynamic date presets into the owning table's filter model.
            // A dynamic preset is first-class table metadata and round-trips its <dynamicFilter>
            // element; custom date bounds remain the fallback for ranges without a durable owner.
            if (built is not null || (persistsDynamicDate && isStructuredTableRange) ||
                (persistsDateGroups && isStructuredTableRange))
            {
                _tableFilterSnapshot = StructuredTableFilterColumnSync.Apply(
                    sheet,
                    _range,
                    (int)_filterColOffset,
                    new StructuredTableFilterColumnModel(
                        (int)_filterColOffset,
                        Values: persistsDateGroups ? dateGroups!.Values : [],
                        IncludeBlank: persistsDateGroups && dateGroups!.IncludeBlank,
                        CustomFilters: built is null
                            ? []
                            : [.. built.Value.Filters.Select(f => new StructuredTableCustomFilterModel(f.Operator, f.Value, f.NativeAttributes))],
                        CustomFiltersAnd: built?.And ?? false,
                        NativeCustomFiltersAttributes: null,
                        NativeFilterXmls: [])
                    {
                        DynamicFilter = isStructuredTableRange ? dynamicFilter : null,
                        DateGroups = persistsDateGroups ? dateGroups!.Groups : []
                    });
            }
        }

        // R100-commands-filter-totalsrow-1: see FilterCommand.RecomputeHiddenRows -- exclude a
        // structured table's shown Totals Row from the custom-condition data set.
        var lastDataRow = StructuredTableEditEffects.GetFilterableLastRow(sheet, _range);
        // table-semantics-F1: see FilterHiddenRowUpdater.GetFilterableFirstRow -- a headerless
        // table's first row is itself a data row and must be evaluated against the criterion.
        var firstDataRow = FilterHiddenRowUpdater.GetFilterableFirstRow(sheet, _range);
        for (uint row = firstDataRow; row <= lastDataRow; row++)
        {
            var value = sheet.GetValue(row, filterCol);
            var matches = MatchesCriterion(_criterion, value, ctx.Workbook, sheet, row, filterCol, effectiveDate);
            FilterHiddenRowUpdater.ApplyColumnOwnedVisibility(sheet, filterCol, row, matches);
        }

        return new CommandOutcome(true, IsNoOp: NothingChanged(sheet));
    }

    private static bool MatchesCriterion(IFilterCriterion criterion, ScalarValue value, Workbook workbook,
        Sheet sheet, uint row, uint col, DateOnly today)
    {
        if (criterion is CompositeFilterCriterion composite)
        {
            bool First() => MatchesCriterion(composite.First, value, workbook, sheet, row, col, today);
            bool Second() => MatchesCriterion(composite.Second, value, workbook, sheet, row, col, today);
            return composite.UseAnd ? First() && Second() : First() || Second();
        }

        // Literal checklist values are compared before converting a date-formatted numeric cell.
        if (criterion is DateGroupFilterCriterion group && group.MatchesValueList(value))
            return true;

        if (criterion is not (DateEqualsFilterCriterion or DateNotEqualsFilterCriterion or DateAfterFilterCriterion or
            DateOnOrAfterFilterCriterion or DateBeforeFilterCriterion or DateOnOrBeforeFilterCriterion or
            DateBetweenFilterCriterion or DynamicDateFilterCriterion or DateGroupFilterCriterion))
            return criterion.Matches(value);

        // Formula results are numeric serials. Only date-formatted numbers participate in date filters.
        if (value is NumberValue number)
        {
            var cell = sheet.GetCell(row, col);
            var styleId = cell is not null && cell.StyleId != StyleId.Default
                ? cell.StyleId : sheet.GetStyleOnly(row, col) ?? StyleId.Default;
            if (NumberFormatter.IsDateTimeNumberFormat(workbook.GetStyle(styleId).NumberFormat))
                value = new DateTimeValue(number.Value);
        }

        if (workbook.Uses1904DateSystem && value is DateTimeValue date)
        {
            try
            {
                value = DateTimeValue.FromDateTime(new DateTime(1904, 1, 1).AddDays(date.Value));
            }
            catch (ArgumentOutOfRangeException)
            {
                value = BlankValue.Instance;
            }
        }

        return criterion switch
        {
            DynamicDateFilterCriterion dynamicDate => dynamicDate.Matches(value, today),
            DateGroupFilterCriterion dateGroup => dateGroup.MatchesDate(value),
            _ => criterion.Matches(value)
        };
    }


    /// <summary>
    /// r254: this filter is re-applicable -- the Filter menu leaves the criterion in place, and
    /// picking the same one again writes exactly what is already there. Without this the command
    /// still pushed an undo entry, and UndoRedoStack.Push clears the redo stack, destroying a real
    /// edit the user could have redone.
    ///
    /// <para>The decision is POST-HOC and reads the command's own undo record, which is by
    /// construction the complete list of what Apply writes: Revert restores exactly these three
    /// snapshots and nothing else, so if none of them differs from the sheet, nothing was written.
    /// Nothing here mirrors the edit, so nothing here can drift from it.</para>
    /// </summary>
    private bool NothingChanged(Sheet? sheet) =>
        sheet is not null
        && WorksheetAutoFilterColumnSync.Unchanged(sheet, _range, _previousAutoFilterColumns)
        && StructuredTableFilterColumnSync.Unchanged(sheet, _tableFilterSnapshot)
        && (!_undoSnapshot.HasSnapshot || _undoSnapshot.Matches(sheet));

    public void Revert(ICommandContext ctx)
    {
        var sheet = ctx.GetSheet(_sheetId);
        WorksheetAutoFilterColumnSync.Restore(sheet, _range, _previousAutoFilterColumns);
        StructuredTableFilterColumnSync.Restore(sheet, _tableFilterSnapshot);

        if (!_undoSnapshot.HasSnapshot)
            return;

        _undoSnapshot.Restore(sheet);
    }
}

/// <summary>
/// R38-commands-autofilter-advanced-2-2: converts an in-session <see cref="IFilterCriterion"/> (built
/// by <c>FilterInputParser</c>/<c>FilterCriterionInputParser</c> from a Custom AutoFilter dialog/text
/// prompt) into the <see cref="WorksheetAutoFilterCustomFilterModel"/> shape
/// <c>XlsxWorksheetAutoFilterXmlMapper</c> serializes as a worksheet AutoFilter column's
/// <c>&lt;customFilters&gt;</c> XML, so the criterion survives save/reopen instead of only affecting
/// the in-session hidden-row state. Returns <c>null</c> for criteria with no faithful
/// <c>&lt;customFilter&gt;</c> representation (blank/non-blank, or a composite whose operand is itself
/// unsupported) rather than emit an incorrect/incomplete entry.
/// </summary>
internal static class FilterCriterionAutoFilterModelBuilder
{
    public static (IReadOnlyList<WorksheetAutoFilterCustomFilterModel> Filters, bool And)? Build(
        IFilterCriterion criterion, bool uses1904DateSystem = false)
    {
        switch (criterion)
        {
            case CompositeFilterCriterion composite:
                return BuildSingle(composite.First, uses1904DateSystem) is { } first &&
                    BuildSingle(composite.Second, uses1904DateSystem) is { } second
                    ? (new[] { first, second }, composite.UseAnd)
                    : null;

            case NumberBetweenFilterCriterion between:
                return (new[]
                {
                    new WorksheetAutoFilterCustomFilterModel("greaterThanOrEqual", FormatNumber(between.Minimum)),
                    new WorksheetAutoFilterCustomFilterModel("lessThanOrEqual", FormatNumber(between.Maximum))
                }, true);

            // Date UI criteria operate on whole calendar days. Persist half-open serial intervals
            // so that reapplying them still includes times on the selected days.
            case DateEqualsFilterCriterion equals:
                return DateInterval(equals.Expected, equals.Expected, uses1904DateSystem);
            case DateNotEqualsFilterCriterion notEquals:
                return (new[]
                {
                    new WorksheetAutoFilterCustomFilterModel("lessThan", FormatDateBoundary(notEquals.Expected, uses1904DateSystem)),
                    new WorksheetAutoFilterCustomFilterModel("greaterThanOrEqual", FormatDateBoundary(notEquals.Expected, uses1904DateSystem, 1))
                }, false);
            case DateAfterFilterCriterion after:
                return (new[] { new WorksheetAutoFilterCustomFilterModel("greaterThanOrEqual", FormatDateBoundary(after.Threshold, uses1904DateSystem, 1)) }, false);
            case DateOnOrAfterFilterCriterion onOrAfter:
                return (new[] { new WorksheetAutoFilterCustomFilterModel("greaterThanOrEqual", FormatDateBoundary(onOrAfter.Threshold, uses1904DateSystem)) }, false);
            case DateBeforeFilterCriterion before:
                return (new[] { new WorksheetAutoFilterCustomFilterModel("lessThan", FormatDateBoundary(before.Threshold, uses1904DateSystem)) }, false);
            case DateOnOrBeforeFilterCriterion onOrBefore:
                return (new[] { new WorksheetAutoFilterCustomFilterModel("lessThan", FormatDateBoundary(onOrBefore.Threshold, uses1904DateSystem, 1)) }, false);
            case DateBetweenFilterCriterion between:
                return DateInterval(between.Start, between.End, uses1904DateSystem);
            default:
                return BuildSingle(criterion, uses1904DateSystem) is { } single ? (new[] { single }, false) : null;
        }
    }

    private static WorksheetAutoFilterCustomFilterModel? BuildSingle(IFilterCriterion criterion, bool uses1904DateSystem) => criterion switch
    {
        TextContainsFilterCriterion c => new WorksheetAutoFilterCustomFilterModel(null, $"*{BeforeTrailingWildcard(c.Text)}*"),
        TextDoesNotContainFilterCriterion c => new WorksheetAutoFilterCustomFilterModel("notEqual", $"*{BeforeTrailingWildcard(c.Text)}*"),
        TextBeginsWithFilterCriterion c => new WorksheetAutoFilterCustomFilterModel(null, $"{BeforeTrailingWildcard(c.Text)}*"),
        TextEndsWithFilterCriterion c => new WorksheetAutoFilterCustomFilterModel(null, $"*{c.Text}"),
        TextEqualsFilterCriterion c => new WorksheetAutoFilterCustomFilterModel(null, c.Text),
        TextNotEqualsFilterCriterion c => new WorksheetAutoFilterCustomFilterModel("notEqual", c.Text),
        NumberGreaterThanFilterCriterion c => new WorksheetAutoFilterCustomFilterModel("greaterThan", FormatNumber(c.Threshold)),
        NumberGreaterThanOrEqualFilterCriterion c => new WorksheetAutoFilterCustomFilterModel("greaterThanOrEqual", FormatNumber(c.Threshold)),
        NumberLessThanFilterCriterion c => new WorksheetAutoFilterCustomFilterModel("lessThan", FormatNumber(c.Threshold)),
        NumberLessThanOrEqualFilterCriterion c => new WorksheetAutoFilterCustomFilterModel("lessThanOrEqual", FormatNumber(c.Threshold)),
        NumberEqualsFilterCriterion c => new WorksheetAutoFilterCustomFilterModel(null, FormatNumber(c.Expected)),
        NumberNotEqualsFilterCriterion c => new WorksheetAutoFilterCustomFilterModel("notEqual", FormatNumber(c.Expected)),
        // A composite has room for only two custom filters. Date equality and inequality need
        // two bounds each, so they cannot be represented as a single composite operand.
        DateAfterFilterCriterion c => new WorksheetAutoFilterCustomFilterModel("greaterThanOrEqual", FormatDateBoundary(c.Threshold, uses1904DateSystem, 1)),
        DateOnOrAfterFilterCriterion c => new WorksheetAutoFilterCustomFilterModel("greaterThanOrEqual", FormatDateBoundary(c.Threshold, uses1904DateSystem)),
        DateBeforeFilterCriterion c => new WorksheetAutoFilterCustomFilterModel("lessThan", FormatDateBoundary(c.Threshold, uses1904DateSystem)),
        DateOnOrBeforeFilterCriterion c => new WorksheetAutoFilterCustomFilterModel("lessThan", FormatDateBoundary(c.Threshold, uses1904DateSystem, 1)),
        // Blank/NonBlank criteria have no <customFilter> equivalent in Excel's schema.
        _ => null
    };

    // A final unpaired ~ is literal in the live criterion. Escape it before appending
    // the wildcard, or it would escape the appended * in the persisted Excel filter.
    private static string BeforeTrailingWildcard(string text)
    {
        var index = text.Length;
        while (index > 0 && text[index - 1] == '~')
            index--;
        return (text.Length - index) % 2 == 0 ? text : text + "~";
    }

    private static string FormatNumber(double value) => value.ToString(CultureInfo.InvariantCulture);

    private static (IReadOnlyList<WorksheetAutoFilterCustomFilterModel> Filters, bool And) DateInterval(
        DateOnly start, DateOnly end, bool uses1904DateSystem) =>
        (new[]
        {
            new WorksheetAutoFilterCustomFilterModel("greaterThanOrEqual", FormatDateBoundary(start, uses1904DateSystem)),
            new WorksheetAutoFilterCustomFilterModel("lessThan", FormatDateBoundary(end, uses1904DateSystem, 1))
        }, true);

    private static string FormatDateBoundary(DateOnly date, bool uses1904DateSystem, int offset = 0) =>
        (double.Parse(FormatDate(date, uses1904DateSystem), CultureInfo.InvariantCulture) + offset)
            .ToString(CultureInfo.InvariantCulture);

    // r156-remediation: Excel serial, not OADate. The two spaces differ by one for any date before
    // 1900-03-01, because Excel keeps a day that never existed (29 February 1900) and .NET does
    // not. This value is written into the worksheet's <customFilters> XML, so an OADate here means
    // the saved filter threshold disagrees with real Excel -- and with the NumberValue branch of
    // PersistedCustomFilterCriterion.Matches sitting a few lines below, which compares a genuine
    // Excel serial against it. The 1904 system counts days from 1904-01-01 instead.
    private static string FormatDate(DateOnly date, bool uses1904DateSystem)
    {
        var dateTime = date.ToDateTime(TimeOnly.MinValue);
        var serial = uses1904DateSystem
            ? (dateTime - new DateTime(1904, 1, 1)).TotalDays
            : DateTimeValue.FromDateTime(dateTime).Value;
        return serial.ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// R120-avalonia-datatools-reapply-1: the inverse of <see cref="FilterCriterionAutoFilterModelBuilder"/>
/// -- rebuilds a live <see cref="IFilterCriterion"/> from the persisted
/// <see cref="WorksheetAutoFilterCustomFilterModel"/> list a worksheet's AutoFilter column carries
/// (<c>&lt;customFilters&gt;</c>), so a shell's Data &gt; Reapply can re-run a Custom AutoFilter
/// condition (wildcard text, numeric/date comparison, or an AND/OR pair of those) purely from durable
/// worksheet metadata instead of needing an in-session record of the exact criterion object that
/// applied it.
/// </summary>
public static class CustomFilterModelReconstructor
{
    public static IFilterCriterion? Reconstruct(
        IReadOnlyList<WorksheetAutoFilterCustomFilterModel> filters,
        bool useAnd)
    {
        if (filters.Count is 0 or > 2)
            return null;

        var built = new IFilterCriterion[filters.Count];
        for (var i = 0; i < filters.Count; i++)
        {
            if (filters[i].Value is not { } value)
                return null;

            built[i] = new PersistedCustomFilterCriterion(filters[i].Operator, value);
        }

        return built.Length == 1
            ? built[0]
            : new CompositeFilterCriterion(built[0], built[1], useAnd);
    }
}

/// <summary>
/// Re-evaluates a persisted (Operator, Value) &lt;customFilter&gt; pair against the CURRENT value of a
/// cell, dispatching on that value's own runtime <see cref="ScalarValue"/> type rather than on any type
/// recorded at the moment the criterion was first applied -- the persisted model keeps no such record
/// (<see cref="FilterCriterionAutoFilterModelBuilder"/> formats a number/date threshold into the same
/// plain numeric string either way), so the cell's own type is the only faithful signal left.
///
/// This exactly reproduces every forward mapping in <see cref="FilterCriterionAutoFilterModelBuilder"/>:
/// <list type="bullet">
/// <item>A comparison operator (greaterThan/greaterThanOrEqual/lessThan/lessThanOrEqual) only ever came
/// from a Number/Date criterion, so it is evaluated numerically against a
/// <see cref="NumberValue"/> cell, or against a <see cref="DateTimeValue"/> cell using its full
/// workbook serial, including the time fraction -- and never matches any other cell type, mirroring
/// NumberGreaterThanFilterCriterion/DateAfterFilterCriterion (etc.) only ever matching their own type.</item>
/// <item>A null/"notEqual" operator additionally covers the Text family (Contains/Begins/Ends/Equals),
/// whose <c>Matches</c> methods all compare <see cref="FilterValueFormatter.ToText"/> of ANY cell type
/// against the (possibly wildcarded) pattern -- reproduced here the same way once the numeric/date
/// interpretation above does not apply (Value fails to parse, or the cell isn't Number/DateTimeValue).</item>
/// </list>
/// </summary>
internal sealed record PersistedCustomFilterCriterion(string? Operator, string Value) : IFilterCriterion
{
    public bool Matches(ScalarValue value)
    {
        var isNotEqual = string.Equals(Operator, "notEqual", StringComparison.OrdinalIgnoreCase);

        // r577: IsFinite -- Value is a persisted customFilters/@val read out of the file, and
        // NumberStyles.Float accepts "NaN"/"Infinity" and an overflowing magnitude. A NaN threshold
        // makes every ordering comparison false (the filter hides every row) and makes notEqual
        // true for every row -- r564's conditional-format threshold defect, in the autofilter. A
        // criterion that is not a usable number falls through to the text comparison below, which
        // is what an unparseable one already does.
        if (double.TryParse(Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var threshold) &&
            double.IsFinite(threshold))
        {
            switch (value)
            {
                case NumberValue number:
                    return CompareNumeric(number.Value, threshold, Operator);
                // TryToDateTime, not ToDateTime: an out-of-range serial must not crash the
                // filter re-apply (see the note on DateEqualsFilterCriterion). When the cell's
                // serial can't be converted, fall out of the switch to the text-comparison
                // fallback below -- the same place execution lands for any non-Number/Date cell
                // type, which already yields Excel's "unconvertible value doesn't match a
                // comparison operator, but non-blank text still resolves through notEqual"
                // behaviour.
                case DateTimeValue date when date.TryToDateTime(out _):
                    // The stored serial includes the time and is already in the workbook's date system.
                    return CompareNumeric(date.Value, threshold, Operator);
            }
        }

        // Comparison operators never originated from a Text-family criterion (see
        // FilterCriterionAutoFilterModelBuilder.BuildSingle), so once Number/DateTimeValue has been
        // ruled out above, only a null/notEqual operator can still faithfully match here.
        if (Operator is not null && !isNotEqual)
            return false;

        var text = FilterValueFormatter.ToText(value);
        var matched = FilterWildcard.IsMatch(text, Value, anchorStart: true, anchorEnd: true);
        return isNotEqual ? !matched : matched;
    }

    private static bool CompareNumeric(double actual, double threshold, string? op) => op switch
    {
        "greaterThan" => actual > threshold,
        "greaterThanOrEqual" => actual >= threshold,
        "lessThan" => actual < threshold,
        "lessThanOrEqual" => actual <= threshold,
        "notEqual" => Math.Abs(actual - threshold) >= double.Epsilon,
        _ => Math.Abs(actual - threshold) < double.Epsilon,
    };
}
