using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>Stock plot series are ordered HLC or OHLC. Volume is a separate column plot.</summary>
public static class StockSeriesPlanner
{
    public sealed record Dimensions(int? Open, int High, int Low, int Close, int? Volume);

    public static bool TryResolve(ChartShape chart, out Dimensions? dimensions)
    {
        dimensions = null;
        if (chart.ChartType != ChartType.Stock)
            return false;

        var primary = Enumerable.Range(0, chart.Series.Count)
            .Where(i => chart.Series[i].PlotGroupIndex == 0).ToArray();
        var additional = Enumerable.Range(0, chart.Series.Count)
            .Where(i => chart.Series[i].PlotGroupIndex != 0).ToArray();
        int? volume = null;
        if (chart.AdditionalPlotGroups.Count == 1 &&
            chart.AdditionalPlotGroups[0].ChartType == ChartType.ColumnClustered &&
            additional.Length == 1 && chart.Series[additional[0]].PlotGroupIndex == 1)
            volume = additional[0];
        else if (chart.AdditionalPlotGroups.Count != 0 || additional.Length != 0)
            return false;
        else if (primary.Length == 5)
        {
            // Legacy in-memory representation: volume precedes OHLC.
            volume = primary[0];
            primary = primary[1..];
        }
        else if (primary.Length == 4 && chart.Series[primary[0]].OverrideChartType == ChartType.ColumnClustered)
        {
            // An explicitly marked legacy volume series precedes HLC.
            volume = primary[0];
            primary = primary[1..];
        }
        else if (primary.Length == 4 && string.Equals(chart.Series[primary[0]].Name?.Trim(), "Volume", StringComparison.OrdinalIgnoreCase))
        {
            // Without plot ownership this could be either volume/HLC or OHLC.
            return false;
        }

        if (primary.Length is not (3 or 4))
            return false;
        int offset = primary.Length - 3;
        dimensions = new(offset == 1 ? primary[0] : null, primary[offset], primary[offset + 1],
            primary[offset + 2], volume);
        return true;
    }
}
