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
            // Column positions follow the XY table schema. Series names can themselves
            // begin with "* ", so text prefixes cannot identify the key columns reliably.
            var sharedX = ChartXYDataTablePlanner.HasSharedX(request.Series);
            var column = sharedX ? 1 : 0;
            foreach (var series in request.Series)
            {
                if (!sharedX)
                    column++;
                if (column < rows[0].Count)
                    keys[column] = series.SeriesIndex;
                column += chart.Type == ChartType.Bubble ? 2 : 1;
            }
            return keys;
        }

        if (chart.DataTable?.ShowLegendKeys != true ||
            rows.Count == 0 || request.Series.Count == 0)
            return keys;

        if (ChartDataTableRowsPlanner.UsesSeriesRows(chart))
        {
            // Series-by-category table: the key sits in front of each series name in the first
            // column, so keys are indexed by row.
            for (var row = 1; row < rows.Count; row++)
            {
                if (rows[row].Count == 0 || !rows[row][0].StartsWith("* ", StringComparison.Ordinal))
                    continue;
                keys[row] = request.Series[Math.Min(row - 1, request.Series.Count - 1)].SeriesIndex;
            }
            return keys;
        }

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

    /// <summary>
    /// Whether table cell (<paramref name="row"/>, <paramref name="column"/>) carries a legend
    /// key: the series-name column of a series-by-category table, or the header row otherwise.
    /// </summary>
    public static bool TryGetKey(
        bool seriesRows,
        IReadOnlyDictionary<int, int> keys,
        int row,
        int column,
        out int seriesIndex)
    {
        seriesIndex = 0;
        return seriesRows
            ? column == 0 && row > 0 && keys.TryGetValue(row, out seriesIndex)
            : row == 0 && keys.TryGetValue(column, out seriesIndex);
    }

    public static string GetLabel(string text, bool hasKey) => hasKey && text.StartsWith("* ", StringComparison.Ordinal)
        ? text[2..]
        : text;
}
