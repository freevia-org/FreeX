using System.Globalization;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>
/// Fills in the parts of a grouped cache field that Excel needs but a grouping made in FreeX does not carry:
/// the group's label list (CT_GroupItems), the date bounds of a date grouping, and a manual group's item map
/// covering every item of its base field. Excel's pivotField items index into groupItems, so a grouped field
/// without them is not readable. Labels follow Excel's own (en-US) forms: "&lt;1/5/2024", "Qtr1", "Jan",
/// "1-Jan", "12 AM", ":00", "0-9", "&gt;100".
/// </summary>
internal static class XlsxPivotGroupItemsBuilder
{
    private static readonly CultureInfo Excel = CultureInfo.GetCultureInfo("en-US");

    public static PivotCacheFieldModel Normalize(IReadOnlyList<PivotCacheFieldModel> fields, int index)
    {
        var field = fields[index];
        var baseField = field.GroupBaseFieldIndex is { } baseIndex && baseIndex >= 0 && baseIndex < fields.Count
            ? fields[baseIndex]
            : field;

        if (field.Grouping == PivotFieldGrouping.Discrete)
            return NormalizeDiscrete(field, baseField);

        if (field.GroupItems is { Count: > 0 })
            return field;

        if (PivotDateGroupKey.IsDateGrouping(field.Grouping))
        {
            var startText = field.GroupStartDate ?? baseField.GroupStartDate ?? baseField.MinDate;
            var endText = field.GroupEndDate ?? baseField.GroupEndDate ?? baseField.MaxDate;
            if (!TryParseDate(startText, out var start) || !TryParseDate(endText, out var end) || end < start)
                return field;

            return field with
            {
                GroupStartDate = start.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                GroupEndDate = end.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                GroupItems = DateGroupItems(field.Grouping, start, end),
            };
        }

        if (field.Grouping == PivotFieldGrouping.NumberRange)
        {
            var start = field.GroupStart ?? baseField.MinValue;
            var end = field.GroupEnd ?? baseField.MaxValue;
            var interval = field.GroupInterval is > 0 and var value && double.IsFinite(value) ? value : 1;
            if (start is not { } from || end is not { } to || !double.IsFinite(from) || !double.IsFinite(to) || to < from)
                return field;

            return field with { GroupStart = from, GroupEnd = to, GroupInterval = interval, GroupItems = NumberGroupItems(from, to, interval) };
        }

        return field;
    }

    // discretePr must hold one entry per base item; items added after grouping are their own groups.
    private static PivotCacheFieldModel NormalizeDiscrete(PivotCacheFieldModel field, PivotCacheFieldModel baseField)
    {
        var baseItems = baseField.SharedItems ?? [];
        var groupItems = (field.GroupItems ?? []).ToList();
        var map = (field.DiscreteGroupMap ?? []).ToList();
        if (map.Count >= baseItems.Count && map.All(value => value >= 0 && value < groupItems.Count))
            return field;

        for (var index = 0; index < map.Count; index++)
        {
            if (map[index] < 0 || map[index] >= groupItems.Count)
            {
                map[index] = groupItems.Count;
                groupItems.Add(index < baseItems.Count ? baseItems[index] : string.Empty);
            }
        }

        for (var index = map.Count; index < baseItems.Count; index++)
        {
            map.Add(groupItems.Count);
            groupItems.Add(PivotSharedItemCaptionResolver.Resolve(
                baseItems[index],
                baseField.SharedItemKinds is { } kinds && index < kinds.Count ? kinds[index] : null,
                baseField with { Grouping = PivotFieldGrouping.None }));
        }

        return field with { GroupItems = groupItems, DiscreteGroupMap = map };
    }

    internal static IReadOnlyList<string> DateGroupItems(PivotFieldGrouping level, DateTime start, DateTime end)
    {
        var items = new List<string> { "<" + start.ToString("M/d/yyyy", Excel) };
        switch (level)
        {
            case PivotFieldGrouping.Year:
                for (var year = start.Year; year <= end.Year; year++)
                    items.Add(year.ToString(CultureInfo.InvariantCulture));
                break;
            case PivotFieldGrouping.Quarter:
                for (var quarter = 1; quarter <= 4; quarter++)
                    items.Add("Qtr" + quarter.ToString(CultureInfo.InvariantCulture));
                break;
            case PivotFieldGrouping.Month:
                for (var month = 1; month <= 12; month++)
                    items.Add(new DateTime(2000, month, 1).ToString("MMM", Excel));
                break;
            case PivotFieldGrouping.Day:
                // Excel lists all 366 days of a leap year.
                for (var day = new DateTime(2000, 1, 1); day.Year == 2000; day = day.AddDays(1))
                    items.Add(day.ToString("d-MMM", Excel));
                break;
            case PivotFieldGrouping.Hour:
                for (var hour = 0; hour < 24; hour++)
                    items.Add(new DateTime(2000, 1, 1, hour, 0, 0).ToString("h tt", Excel));
                break;
            case PivotFieldGrouping.Minute:
            case PivotFieldGrouping.Second:
                for (var value = 0; value < 60; value++)
                    items.Add(":" + value.ToString("00", CultureInfo.InvariantCulture));
                break;
        }

        items.Add(">" + end.ToString("M/d/yyyy", Excel));
        return items;
    }

    internal static IReadOnlyList<string> NumberGroupItems(double start, double end, double interval)
    {
        var items = new List<string> { "<" + Format(start) };
        // Excel caps a numeric grouping's items; keep the list bounded for degenerate intervals.
        const int maxBuckets = 10000;
        var count = 0;
        for (var bucket = start; bucket <= end && count < maxBuckets; bucket += interval, count++)
        {
            var upper = interval == Math.Floor(interval) && bucket == Math.Floor(bucket)
                ? bucket + interval - 1
                : bucket + interval;
            items.Add(Format(bucket) + "-" + Format(upper));
        }

        items.Add(">" + Format(end));
        return items;
    }

    private static string Format(double value) => value.ToString("0.##########", CultureInfo.InvariantCulture);

    private static bool TryParseDate(string? text, out DateTime date) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
