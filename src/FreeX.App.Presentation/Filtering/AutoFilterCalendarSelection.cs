using FreeX.Core.Model;

namespace FreeX.App.Presentation.Filtering;

/// <summary>Tracks calendar groups explicitly selected in the date checklist.</summary>
public sealed class AutoFilterCalendarSelection
{
    private readonly List<WorksheetAutoFilterDateGroupItemModel> _groups = [];

    public AutoFilterCalendarSelection(IEnumerable<WorksheetAutoFilterDateGroupItemModel>? existing = null)
    {
        if (existing is not null)
            _groups.AddRange(existing.Where(group => group.DateTimeGrouping is "year" or "month" or "day" or "hour" or "minute" or "second" &&
                group.Year.HasValue && (group.DateTimeGrouping == "year" || group.Month.HasValue) &&
                (group.DateTimeGrouping is "year" or "month" || group.Day.HasValue)));
    }

    public void SetGroup(string key, bool selected, string? search, IEnumerable<AutoFilterDialogItem> items)
    {
        var item = items.FirstOrDefault(candidate => KeyMatches(key, candidate));
        if (item?.DateYear is not int year || item.DateMonth is not int month || item.DateDay is not int day)
            return;

        var group = key == AutoFilterChecklistHierarchyPlanner.YearKey(year)
            ? new WorksheetAutoFilterDateGroupItemModel(year, DateTimeGrouping: "year")
            : key == AutoFilterChecklistHierarchyPlanner.MonthKey(year, month)
                ? new WorksheetAutoFilterDateGroupItemModel(year, month, DateTimeGrouping: "month")
                : new WorksheetAutoFilterDateGroupItemModel(year, month, day, DateTimeGrouping: "day");

        _groups.RemoveAll(existing => Overlaps(existing, group));
        if (selected && string.IsNullOrWhiteSpace(search))
            _groups.Add(group);
    }

    public void SetValue(AutoFilterDialogItem item) => _groups.RemoveAll(group =>
        Covers(group, item) || group.DateTimeGrouping is "hour" or "minute" or "second" &&
        group.Year == item.DateYear && group.Month == item.DateMonth && group.Day == item.DateDay);

    public void Clear() => _groups.Clear();

    public AutoFilterDialogResult Apply(AutoFilterDialogResult result, IEnumerable<AutoFilterDialogItem> items)
    {
        if (_groups.Count == 0 || !string.IsNullOrWhiteSpace(result.SearchText) ||
            !string.IsNullOrWhiteSpace(result.CriteriaText))
            return result;

        var byValue = items.ToDictionary(item => item.Value, StringComparer.OrdinalIgnoreCase);
        var values = result.SelectedValues.Where(value =>
            !byValue.TryGetValue(value, out var item) || !_groups.Any(group => Covers(group, item))).ToArray();
        return result with { SelectedValues = values, DateGroups = _groups.ToArray() };
    }

    private static bool KeyMatches(string key, AutoFilterDialogItem item) =>
        item.DateYear is int year && item.DateMonth is int month && item.DateDay is int day &&
        (key == AutoFilterChecklistHierarchyPlanner.YearKey(year) ||
         key == AutoFilterChecklistHierarchyPlanner.MonthKey(year, month) ||
         key == AutoFilterChecklistHierarchyPlanner.DayKey(year, month, day));

    private static bool Covers(WorksheetAutoFilterDateGroupItemModel group, AutoFilterDialogItem item) =>
        group.DateTimeGrouping is "year" or "month" or "day" &&
        group.Year == item.DateYear && item.DateYear.HasValue &&
        (group.DateTimeGrouping == "year" || group.Month == item.DateMonth &&
         (group.DateTimeGrouping == "month" || group.Day == item.DateDay));

    private static bool Overlaps(WorksheetAutoFilterDateGroupItemModel left, WorksheetAutoFilterDateGroupItemModel right) =>
        left.Year == right.Year &&
        (left.DateTimeGrouping == "year" || right.DateTimeGrouping == "year" ||
         left.Month == right.Month && (left.DateTimeGrouping == "month" ||
          right.DateTimeGrouping == "month" || left.Day == right.Day));
}
