using System.Globalization;

namespace FreeX.App.Presentation.Filtering;

/// <summary>
/// Builds the shared year/month/day presentation used by both desktop AutoFilter checklists.
/// The returned group rows are display-only; callers keep and submit only the original leaf items.
/// </summary>
public static class AutoFilterChecklistHierarchyPlanner
{
    /// <summary>
    /// Excel shows at most 10,000 unique values in an AutoFilter checklist. This is a display
    /// limit only: callers keep the full item collection for search, selection, and filter apply.
    /// </summary>
    public const int MaximumVisibleValueItems = 10_000;

    public static IReadOnlyList<AutoFilterChecklistRow> CreateRows(
        IEnumerable<AutoFilterDialogItem> items,
        string? searchText,
        IReadOnlySet<string>? expandedGroups = null,
        IReadOnlySet<string>? collapsedGroups = null,
        CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        culture ??= CultureInfo.CurrentCulture;
        var allItems = items.ToList();
        // Search the complete value set before applying Excel's checklist display cap. This lets
        // users find values beyond the first 10,000 while leaving selection/apply state in the
        // caller's full item collection unchanged.
        var visibleItems = AutoFilterDialogCriteriaPlanner.FilterItems(allItems, searchText)
            .Take(MaximumVisibleValueItems)
            .ToList();
        var hasSearch = !string.IsNullOrWhiteSpace(searchText);
        bool IsExpanded(string key) => collapsedGroups?.Contains(key) != true &&
            (hasSearch || expandedGroups?.Contains(key) == true);
        var visibleDateItems = visibleItems.Where(item => item.DateYear is not null && item.DateMonth is not null).ToList();
        var datesByYear = visibleDateItems.ToLookup(item => item.DateYear!.Value);
        var datesByMonth = visibleDateItems.ToLookup(item => (item.DateYear!.Value, item.DateMonth!.Value));
        var datesByDay = visibleDateItems.Where(item => item.DateDay is not null)
            .ToLookup(item => (item.DateYear!.Value, item.DateMonth!.Value, item.DateDay!.Value));
        var rows = new List<AutoFilterChecklistRow>();
        var emittedYears = new HashSet<int>();
        var emittedMonths = new HashSet<(int Year, int Month)>();
        var emittedDays = new HashSet<(int Year, int Month, int Day)>();

        foreach (var item in visibleItems)
        {
            if (item.DateYear is not int year || item.DateMonth is not int month)
            {
                rows.Add(new AutoFilterChecklistRow(
                    ValueKey(item.Value), item.DisplayText, AutoFilterChecklistRowKind.Value, 0, false, item.IsSelected, item.Value));
                continue;
            }

            var yearKey = YearKey(year);
            if (emittedYears.Add(year))
            {
                var yearItems = datesByYear[year].ToList();
                var isExpanded = IsExpanded(yearKey);
                rows.Add(new AutoFilterChecklistRow(
                    yearKey,
                    year.ToString(CultureInfo.InvariantCulture),
                    AutoFilterChecklistRowKind.Year,
                    0,
                    isExpanded,
                    SelectionState(yearItems)));
            }

            var isYearExpanded = IsExpanded(yearKey);
            if (!isYearExpanded)
                continue;

            var monthKey = MonthKey(year, month);
            if (emittedMonths.Add((year, month)))
            {
                var monthItems = datesByMonth[(year, month)].ToList();
                var isExpanded = IsExpanded(monthKey);
                rows.Add(new AutoFilterChecklistRow(
                    monthKey,
                    culture.DateTimeFormat.GetMonthName(month),
                    AutoFilterChecklistRowKind.Month,
                    1,
                    isExpanded,
                    SelectionState(monthItems)));
            }

            var isMonthExpanded = IsExpanded(monthKey);
            if (isMonthExpanded && item.DateDay is int day)
            {
                if (emittedDays.Add((year, month, day)))
                    rows.Add(new AutoFilterChecklistRow(
                        DayKey(year, month, day), day.ToString("D2", culture),
                        AutoFilterChecklistRowKind.Day, 2, false, SelectionState(datesByDay[(year, month, day)].ToList())));
            }
            else if (isMonthExpanded)
            {
                rows.Add(new AutoFilterChecklistRow(
                    ValueKey(item.Value), item.DisplayText, AutoFilterChecklistRowKind.Value, 2, false, item.IsSelected, item.Value));
            }
        }

        return rows;
    }

    public static IReadOnlyList<AutoFilterDialogItem> SetGroupSelection(
        IEnumerable<AutoFilterDialogItem> items,
        string groupKey,
        string? searchText,
        bool isSelected)
    {
        ArgumentNullException.ThrowIfNull(items);
        var allItems = items.ToList();
        var visibleValues = AutoFilterDialogCriteriaPlanner.FilterItems(allItems, searchText)
            .Select(item => item.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var updated = new List<AutoFilterDialogItem>(allItems.Count);
        foreach (var item in allItems)
        {
            var belongsToGroup = false;
            if (TryParseYearKey(groupKey, out var year))
                belongsToGroup = item.DateYear == year;
            else if (TryParseMonthKey(groupKey, out year, out var month))
                belongsToGroup = item.DateYear == year && item.DateMonth == month;
            else if (TryParseDayKey(groupKey, out year, out month, out var day))
                belongsToGroup = item.DateYear == year && item.DateMonth == month && item.DateDay == day;
            updated.Add(belongsToGroup && visibleValues.Contains(item.Value)
                ? item with { IsSelected = isSelected }
                : item);
        }

        return updated;
    }

    public static string YearKey(int year) => $"date-year:{year.ToString(CultureInfo.InvariantCulture)}";

    public static string MonthKey(int year, int month) =>
        $"date-month:{year.ToString(CultureInfo.InvariantCulture)}:{month.ToString("D2", CultureInfo.InvariantCulture)}";

    public static string DayKey(int year, int month, int day) =>
        $"date-day:{year.ToString(CultureInfo.InvariantCulture)}:{month.ToString("D2", CultureInfo.InvariantCulture)}:{day.ToString("D2", CultureInfo.InvariantCulture)}";

    public static string ValueKey(string value) => "value:" + value;

    private static bool? SelectionState(IReadOnlyCollection<AutoFilterDialogItem> items)
    {
        if (items.Count == 0)
            return false;
        var selectedCount = items.Count(item => item.IsSelected);
        return selectedCount == items.Count ? true : selectedCount == 0 ? false : null;
    }

    private static bool TryParseYearKey(string key, out int year)
    {
        const string prefix = "date-year:";
        year = 0;
        return key.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(key.AsSpan(prefix.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out year);
    }

    private static bool TryParseDayKey(string key, out int year, out int month, out int day)
    {
        year = month = day = 0;
        const string prefix = "date-day:";
        if (!key.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        var parts = key[prefix.Length..].Split(':');
        return parts.Length == 3 &&
            int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out year) &&
            int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out month) &&
            int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out day) &&
            month is >= 1 and <= 12 && day is >= 1 and <= 31;
    }

    private static bool TryParseMonthKey(string key, out int year, out int month)
    {
        year = 0;
        month = 0;
        const string prefix = "date-month:";
        if (!key.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        var parts = key.AsSpan(prefix.Length);
        var separator = parts.IndexOf(':');
        return separator > 0
            && int.TryParse(parts[..separator], NumberStyles.None, CultureInfo.InvariantCulture, out year)
            && int.TryParse(parts[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out month)
            && month is >= 1 and <= 12;
    }
}
