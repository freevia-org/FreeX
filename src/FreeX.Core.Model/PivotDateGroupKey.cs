using System.Globalization;

namespace FreeX.Core.Model;

/// <summary>
/// The pivot item label for a date/time value under a date grouping level, as Excel shows (and saves in
/// groupItems): "2024", "Qtr1", "Jan", "5-Jan", "1 AM", ":05". Like Excel, a level carries no coarser
/// parts, so "Jan" on its own covers January of every year; nest it under Years to split them.
/// </summary>
public static class PivotDateGroupKey
{
    private static readonly CultureInfo Excel = CultureInfo.InvariantCulture;

    private static readonly string[] MonthLabels =
        ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    public static bool IsDateGrouping(PivotFieldGrouping grouping) =>
        grouping is PivotFieldGrouping.Year
            or PivotFieldGrouping.Quarter
            or PivotFieldGrouping.Month
            or PivotFieldGrouping.Day
            or PivotFieldGrouping.Hour
            or PivotFieldGrouping.Minute
            or PivotFieldGrouping.Second;

    /// <summary>The label for <paramref name="date"/>, or null when <paramref name="grouping"/> is not a date level.</summary>
    public static string? Format(DateTime date, PivotFieldGrouping grouping) =>
        grouping switch
        {
            PivotFieldGrouping.Year => date.Year.ToString(Excel),
            PivotFieldGrouping.Quarter => QuarterLabel(((date.Month - 1) / 3) + 1),
            PivotFieldGrouping.Month => MonthLabels[date.Month - 1],
            PivotFieldGrouping.Day => DayLabel(date),
            PivotFieldGrouping.Hour => HourLabel(date.Hour),
            PivotFieldGrouping.Minute => MinuteLabel(date.Minute),
            PivotFieldGrouping.Second => MinuteLabel(date.Second),
            _ => null
        };

    /// <summary>
    /// The self-contained key FreeX used before it switched to Excel's labels ("2024-Q1", "2024-01",
    /// "2024-01-05", ...). Still matched so filters saved by those builds keep working.
    /// </summary>
    public static string? FormatLegacy(DateTime date, PivotFieldGrouping grouping) =>
        grouping switch
        {
            PivotFieldGrouping.Quarter => string.Create(Excel, $"{date.Year}-Q{((date.Month - 1) / 3) + 1}"),
            PivotFieldGrouping.Month => date.ToString("yyyy-MM", Excel),
            PivotFieldGrouping.Day => date.ToString("yyyy-MM-dd", Excel),
            PivotFieldGrouping.Hour => date.ToString("yyyy-MM-dd HH:00", Excel),
            PivotFieldGrouping.Minute => date.ToString("yyyy-MM-dd HH:mm", Excel),
            PivotFieldGrouping.Second => date.ToString("yyyy-MM-dd HH:mm:ss", Excel),
            _ => null
        };

    public static string QuarterLabel(int quarter) => "Qtr" + quarter.ToString(Excel);

    public static string MonthLabel(int month) => MonthLabels[month - 1];

    public static string DayLabel(DateTime date) => date.ToString("d-MMM", Excel);

    public static string HourLabel(int hour) =>
        string.Create(Excel, $"{(hour % 12 == 0 ? 12 : hour % 12)} {(hour < 12 ? "AM" : "PM")}");

    public static string MinuteLabel(int minuteOrSecond) => ":" + minuteOrSecond.ToString("00", Excel);

    /// <summary>
    /// The position of an Excel date-group label within its level (Qtr1..Qtr4, Jan..Dec, 1-Jan..31-Dec,
    /// 12 AM..11 PM, :00..:59), so those labels sort in calendar order rather than alphabetically. Plain
    /// month names sort by month too, as Excel's built-in custom list does.
    /// </summary>
    public static bool TryGetSortRank(string label, out int rank)
    {
        rank = 0;
        if (string.IsNullOrEmpty(label))
            return false;

        if (label.Length == 4 && label.StartsWith("Qtr", StringComparison.OrdinalIgnoreCase) &&
            label[3] is >= '1' and <= '4')
        {
            rank = label[3] - '0';
            return true;
        }

        var month = Array.FindIndex(MonthLabels, name => string.Equals(name, label, StringComparison.OrdinalIgnoreCase));
        if (month >= 0)
        {
            rank = month + 1;
            return true;
        }

        if (label.Length == 3 && label[0] == ':' && char.IsAsciiDigit(label[1]) && char.IsAsciiDigit(label[2]))
        {
            rank = ((label[1] - '0') * 10) + (label[2] - '0');
            return true;
        }

        if (DateTime.TryParseExact(label, "d-MMM", Excel, DateTimeStyles.None, out var day))
        {
            rank = new DateTime(2000, day.Month, day.Day).DayOfYear;
            return true;
        }

        if (DateTime.TryParseExact(label, "h tt", Excel, DateTimeStyles.None, out var hour))
        {
            rank = hour.Hour;
            return true;
        }

        return false;
    }
}
