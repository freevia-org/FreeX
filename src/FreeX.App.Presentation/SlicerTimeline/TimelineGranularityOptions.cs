namespace FreeX.App.Presentation.SlicerTimeline;

/// <summary>Maps the four Timeline display choices to their persisted OOXML levels and menu text.</summary>
public static class TimelineGranularityOptions
{
    private static readonly TimelineGranularity[] LevelOrder =
    [
        TimelineGranularity.Year,
        TimelineGranularity.Quarter,
        TimelineGranularity.Month,
        TimelineGranularity.Day,
    ];

    public static IReadOnlyList<TimelineGranularity> All { get; } = Array.AsReadOnly(LevelOrder);

    public static TimelineGranularity FromLevel(int? level, TimelineGranularity fallback) =>
        level is >= 0 and < 4 ? LevelOrder[level.Value] : fallback;

    public static int ToLevel(TimelineGranularity granularity) =>
        granularity switch
        {
            TimelineGranularity.Year => 0,
            TimelineGranularity.Quarter => 1,
            TimelineGranularity.Month => 2,
            TimelineGranularity.Day => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(granularity), granularity, null),
        };

    public static string MenuLabel(TimelineGranularity granularity) =>
        granularity switch
        {
            TimelineGranularity.Year => "Years",
            TimelineGranularity.Quarter => "Quarters",
            TimelineGranularity.Month => "Months",
            TimelineGranularity.Day => "Days",
            _ => throw new ArgumentOutOfRangeException(nameof(granularity), granularity, null),
        };
}
