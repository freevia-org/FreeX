namespace FreeX.Core.Model;

/// <summary>Resolves Excel dynamic date filter tokens against the date they are applied.</summary>
public static class DynamicDateFilterRange
{
    public static bool IsSupportedType(string? type) => NormalizeType(type) is not null;

    public static string? NormalizeType(string? type) => type?.Trim().ToLowerInvariant() switch
    {
        "today" => "today",
        "yesterday" => "yesterday",
        "tomorrow" => "tomorrow",
        "thisweek" => "thisWeek",
        "lastweek" => "lastWeek",
        "nextweek" => "nextWeek",
        "thismonth" => "thisMonth",
        "lastmonth" => "lastMonth",
        "nextmonth" => "nextMonth",
        "thisquarter" => "thisQuarter",
        "lastquarter" => "lastQuarter",
        "nextquarter" => "nextQuarter",
        "thisyear" => "thisYear",
        "lastyear" => "lastYear",
        "nextyear" => "nextYear",
        "yeartodate" => "yearToDate",
        _ => null
    };

    public static bool TryGetRange(string? type, DateOnly today, out DateOnly start, out DateOnly end)
    {
        type = NormalizeType(type);
        var weekStart = today.AddDays(-(int)today.DayOfWeek);
        (start, end) = type switch
        {
            "today" => (today, today),
            "yesterday" => (today.AddDays(-1), today.AddDays(-1)),
            "tomorrow" => (today.AddDays(1), today.AddDays(1)),
            "thisWeek" => (weekStart, weekStart.AddDays(6)),
            "lastWeek" => (weekStart.AddDays(-7), weekStart.AddDays(-1)),
            "nextWeek" => (weekStart.AddDays(7), weekStart.AddDays(13)),
            "thisMonth" => MonthRange(today),
            "lastMonth" => MonthRange(today.AddMonths(-1)),
            "nextMonth" => MonthRange(today.AddMonths(1)),
            "thisQuarter" => QuarterRange(today),
            "lastQuarter" => QuarterRange(today.AddMonths(-3)),
            "nextQuarter" => QuarterRange(today.AddMonths(3)),
            "thisYear" => (new DateOnly(today.Year, 1, 1), new DateOnly(today.Year, 12, 31)),
            "lastYear" => (new DateOnly(today.Year - 1, 1, 1), new DateOnly(today.Year - 1, 12, 31)),
            "nextYear" => (new DateOnly(today.Year + 1, 1, 1), new DateOnly(today.Year + 1, 12, 31)),
            "yearToDate" => (new DateOnly(today.Year, 1, 1), today),
            _ => (default, default)
        };

        return type is not null;
    }

    private static (DateOnly Start, DateOnly End) MonthRange(DateOnly date) =>
        (new DateOnly(date.Year, date.Month, 1), new DateOnly(date.Year, date.Month, DateTime.DaysInMonth(date.Year, date.Month)));

    private static (DateOnly Start, DateOnly End) QuarterRange(DateOnly date)
    {
        var firstMonth = ((date.Month - 1) / 3) * 3 + 1;
        var lastMonth = firstMonth + 2;
        return (new DateOnly(date.Year, firstMonth, 1),
            new DateOnly(date.Year, lastMonth, DateTime.DaysInMonth(date.Year, lastMonth)));
    }
}
