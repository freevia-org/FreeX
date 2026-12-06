using System.Globalization;

namespace FreeX.Core.Model;

/// <summary>
/// The pivot item key for a date/time value under a date grouping level. Keys are culture-invariant and
/// self-contained (each carries the coarser parts), so they sort chronologically as plain text and stay
/// unique when a level is shown on its own.
/// </summary>
public static class PivotDateGroupKey
{
    public static bool IsDateGrouping(PivotFieldGrouping grouping) =>
        grouping is PivotFieldGrouping.Year
            or PivotFieldGrouping.Quarter
            or PivotFieldGrouping.Month
            or PivotFieldGrouping.Day
            or PivotFieldGrouping.Hour
            or PivotFieldGrouping.Minute
            or PivotFieldGrouping.Second;

    /// <summary>The key for <paramref name="date"/>, or null when <paramref name="grouping"/> is not a date level.</summary>
    public static string? Format(DateTime date, PivotFieldGrouping grouping) =>
        grouping switch
        {
            PivotFieldGrouping.Year => date.Year.ToString(CultureInfo.InvariantCulture),
            PivotFieldGrouping.Quarter => string.Create(CultureInfo.InvariantCulture, $"{date.Year}-Q{((date.Month - 1) / 3) + 1}"),
            PivotFieldGrouping.Month => date.ToString("yyyy-MM", CultureInfo.InvariantCulture),
            PivotFieldGrouping.Day => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            PivotFieldGrouping.Hour => date.ToString("yyyy-MM-dd HH:00", CultureInfo.InvariantCulture),
            PivotFieldGrouping.Minute => date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            PivotFieldGrouping.Second => date.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            _ => null
        };
}
