using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

public static class ChartDataTableLegendKeyPlanner
{
    public const int StockVolume = -1;
    public const int StockPrice = -2;

    public static IReadOnlyDictionary<int, int> GetKeys(
        ChartModel chart,
        ChartLayoutRequest request,
        IReadOnlyList<IReadOnlyList<string>> rows)
    {
        var keys = new Dictionary<int, int>();
        if (chart.DataTable?.ShowLegendKeys == true &&
            chart.Type is ChartType.Scatter or ChartType.Bubble && rows.Count > 0)
        {
            var seriesIndex = 0;
            for (var column = 0; column < rows[0].Count && seriesIndex < request.Series.Count; column++)
                if (rows[0][column].StartsWith("* ", StringComparison.Ordinal))
                    keys[column] = request.Series[seriesIndex++].SeriesIndex;
            return keys;
        }

        if (chart.DataTable?.ShowLegendKeys != true ||
            rows.Count == 0 || request.Series.Count == 0)
            return keys;

        for (var column = 1; column < rows[0].Count; column++)
        {
            if (!rows[0][column].StartsWith("* ", StringComparison.Ordinal))
                continue;

            var position = column - 1;
            keys[column] = chart.Type == ChartType.Stock
                ? request.Series[0].VolumeValues is not null && column == 1 ? StockVolume : StockPrice
                : request.Series[Math.Min(position, request.Series.Count - 1)].SeriesIndex;
        }
        return keys;
    }

    public static string GetLabel(string text, bool hasKey) => hasKey && text.StartsWith("* ", StringComparison.Ordinal)
        ? text[2..]
        : text;
}
