using FreeX.Core.IO;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Projects preserved additional trendlines for display without changing the workbook.</summary>
internal static class ChartTrendlineRenderPlanner
{
    public static IEnumerable<ChartModel> Resolve(ChartModel chart, int seriesIndex)
    {
        if (chart.ResolveTrendline(seriesIndex) is not { } primary)
            yield break;

        yield return primary;
        foreach (var raw in chart.AdditionalSeriesTrendlinesXml)
        {
            if (raw.SeriesIndex != seriesIndex || ChartTrendlineXmlReader.Read(raw.RawXml, seriesIndex) is not { } entry)
                continue;

            var projection = chart.ShallowClone();
            entry.ApplyTo(projection);
            projection.TrendlineSeriesIndex = seriesIndex;
            yield return projection;
        }
    }
}
