using FreeX.Core.Model;

namespace FreeX.Core.Commands;

/// <summary>
/// Applies Excel's Line-family subtype choice (Line, Stacked Line, 100% Stacked Line, each with or
/// without markers) on top of a <see cref="ChartType"/>: the subtypes share <see cref="ChartType.Line"/>
/// and differ only in <see cref="ChartModel.LineGrouping"/> and whether the series show markers.
/// </summary>
public static class ChartLineSubtypeApplier
{
    /// <summary>
    /// The line grouping a chart of <paramref name="targetType"/> should carry. Only a 2-D
    /// <see cref="ChartType.Line"/> stacks (Excel's 3-D Line has no stacked subtype); for it a null
    /// <paramref name="requested"/> keeps the grouping of a chart that already is a 2-D line chart.
    /// </summary>
    public static ChartLineGrouping ResolveGrouping(
        ChartType targetType,
        ChartType currentType,
        ChartLineGrouping currentGrouping,
        ChartLineGrouping? requested)
    {
        if (targetType != ChartType.Line)
            return ChartLineGrouping.Standard;
        if (requested is { } grouping && Enum.IsDefined(grouping))
            return grouping;
        return currentType == ChartType.Line ? currentGrouping : ChartLineGrouping.Standard;
    }

    /// <summary>
    /// Returns the chart's series formats with markers turned on (every plotted series gets an
    /// automatic marker unless it already shows one) or off (every visible marker becomes
    /// <see cref="ChartMarkerStyle.None"/>), or null when nothing changes.
    /// </summary>
    public static List<ChartSeriesFormat>? WithSeriesMarkers(ChartModel chart, bool showMarkers)
    {
        ArgumentNullException.ThrowIfNull(chart);
        var formats = new List<ChartSeriesFormat>(chart.SeriesFormats);
        var changed = false;
        if (showMarkers)
        {
            var seriesCount = Math.Max(0, ChartTypeSupport.GetDataSeriesCount(chart));
            for (var seriesIndex = 0; seriesIndex < seriesCount; seriesIndex++)
            {
                var at = formats.FindIndex(format => format.SeriesIndex == seriesIndex);
                if (at < 0)
                {
                    formats.Add(new ChartSeriesFormat(seriesIndex, MarkerStyle: ChartMarkerStyle.Auto));
                    changed = true;
                }
                else if (formats[at].MarkerStyle is null or ChartMarkerStyle.None)
                {
                    formats[at] = formats[at] with { MarkerStyle = ChartMarkerStyle.Auto };
                    changed = true;
                }
            }
        }
        else
        {
            for (var at = 0; at < formats.Count; at++)
            {
                if (formats[at].MarkerStyle is { } style && style != ChartMarkerStyle.None)
                {
                    formats[at] = formats[at] with { MarkerStyle = ChartMarkerStyle.None };
                    changed = true;
                }
            }
        }

        return changed ? formats : null;
    }
}
