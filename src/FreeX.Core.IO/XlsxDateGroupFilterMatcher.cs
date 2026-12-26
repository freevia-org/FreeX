using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.Core.IO;

/// <summary>Evaluates the date groups in an Excel AutoFilter checklist.</summary>
internal static class XlsxDateGroupFilterMatcher
{
    internal static bool IsSupported(WorksheetAutoFilterDateGroupItemModel group)
    {
        if (group.NativeAttributes?.Count > 0 || group.Year is not >= 1 or > 9999)
            return false;
        try
        {
            _ = group.DateTimeGrouping switch
            {
                "year" => new DateTime(group.Year.Value, 1, 1),
                "month" => new DateTime(group.Year.Value, group.Month ?? 0, 1),
                "day" => new DateTime(group.Year.Value, group.Month ?? 0, group.Day ?? 0),
                "hour" => new DateTime(group.Year.Value, group.Month ?? 0, group.Day ?? 0, group.Hour ?? -1, 0, 0),
                "minute" => new DateTime(group.Year.Value, group.Month ?? 0, group.Day ?? 0, group.Hour ?? -1, group.Minute ?? -1, 0),
                "second" => new DateTime(group.Year.Value, group.Month ?? 0, group.Day ?? 0, group.Hour ?? -1, group.Minute ?? -1, group.Second ?? -1),
                _ => throw new ArgumentOutOfRangeException(nameof(group))
            };
            return true;
        }
        catch (ArgumentOutOfRangeException) { return false; }
    }

    internal static HashSet<uint> BuildKeptRows(
        Sheet sheet, Workbook? workbook, GridRange range, uint column, WorksheetAutoFilterColumnModel filter) =>
        BuildKeptRows(sheet, workbook, range.Start.Row + 1, range.End.Row, column,
            filter.Values, filter.IncludeBlank, filter.DateGroups);

    internal static HashSet<uint> BuildKeptRows(
        Sheet sheet, Workbook? workbook, uint firstRow, uint lastRow, uint column,
        IReadOnlyList<string> filterValues, bool includeBlank, IReadOnlyList<WorksheetAutoFilterDateGroupItemModel> groups)
    {
        var kept = new HashSet<uint>();
        var values = new HashSet<string>(filterValues, StringComparer.OrdinalIgnoreCase);
        for (var row = firstRow; row <= lastRow; row++)
        {
            var value = sheet.GetValue(row, column);
            var text = XlsxFilterValueTextFormatter.ToFilterText(value);
            if ((includeBlank && text.Length == 0) || values.Contains(text) ||
                TryGetDate(sheet, workbook, row, column, value, out var date) &&
                groups.Any(group => Matches(group, date)))
                kept.Add(row);
        }
        return kept;
    }

    private static bool Matches(WorksheetAutoFilterDateGroupItemModel group, DateTime date)
    {
        if (group.Year != date.Year)
            return false;
        return group.DateTimeGrouping switch
        {
            "year" => true,
            "month" => group.Month == date.Month,
            "day" => group.Month == date.Month && group.Day == date.Day,
            "hour" => group.Month == date.Month && group.Day == date.Day && group.Hour == date.Hour,
            "minute" => group.Month == date.Month && group.Day == date.Day && group.Hour == date.Hour && group.Minute == date.Minute,
            "second" => group.Month == date.Month && group.Day == date.Day && group.Hour == date.Hour &&
                group.Minute == date.Minute && group.Second == date.Second,
            _ => false
        };
    }

    private static bool TryGetDate(Sheet sheet, Workbook? workbook, uint row, uint column, ScalarValue value, out DateTime date)
    {
        date = default;
        if (value is NumberValue number && workbook is not null)
        {
            var cell = sheet.GetCell(row, column);
            var style = cell is not null && cell.StyleId != StyleId.Default
                ? cell.StyleId : sheet.GetStyleOnly(row, column) ?? StyleId.Default;
            if (NumberFormatter.IsDateTimeNumberFormat(workbook.GetStyle(style).NumberFormat))
                value = new DateTimeValue(number.Value);
        }
        if (value is not DateTimeValue serial)
            return false;
        if (workbook?.Uses1904DateSystem != true)
            return serial.TryToDateTime(out date);
        try { date = new DateTime(1904, 1, 1).AddDays(serial.Value); return true; }
        catch (ArgumentOutOfRangeException) { return false; }
    }
}
