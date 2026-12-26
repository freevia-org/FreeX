using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Builds table rows from the plotted series for worksheet and export renderers.</summary>
public static class ChartDataTableRowsPlanner
{
    public static IReadOnlyList<IReadOnlyList<string>> Build(
        ChartModel chart, IReadOnlyList<ChartSeriesData> series, IReadOnlyList<string> categories)
    {
        if (series.Count == 0)
            return [];
        return chart.Type switch
        {
            ChartType.Scatter or ChartType.Bubble => ChartXYDataTablePlanner.Build(chart, series),
            ChartType.Stock => ChartStockDataTablePlanner.Build(chart, series[0], categories),
            _ => BuildSeriesRows(chart, series, categories)
        };
    }

    /// <summary>
    /// True when the chart's data table is Excel's series-by-category grid (series names down the
    /// first column, categories across the header row). XY and stock charts keep their own
    /// column-per-series schemas.
    /// </summary>
    public static bool UsesSeriesRows(ChartModel chart) =>
        chart.Type is not (ChartType.Scatter or ChartType.Bubble or ChartType.Stock);

    /// <summary>
    /// True when the chart has a horizontal category axis whose labels can be replaced
    /// by the table header. Radial and axis-free charts have no such axis.
    /// </summary>
    public static bool AlignsToCategoryAxis(ChartModel chart) =>
        chart.Type is ChartType.Column or ChartType.StackedColumn or ChartType.PercentStackedColumn
            or ChartType.Line or ChartType.Area or ChartType.StackedArea or ChartType.PercentStackedArea
            or ChartType.ThreeDColumn or ChartType.ThreeDLine or ChartType.ThreeDArea;

    private static IReadOnlyList<IReadOnlyList<string>> BuildSeriesRows(
        ChartModel chart, IReadOnlyList<ChartSeriesData> series, IReadOnlyList<string> categories)
    {
        if (series.Count == 0)
            return [];

        // Excel lays a category chart's data table out with one row per series (its name, with the
        // legend key when shown, in the first column) and one column per category, the category
        // names forming the header row under the plot. Use the plotted series and points so hidden
        // or removed source columns cannot reappear in the table. Series indexes retain the
        // chart's mapping after filtering.
        var ordered = series.ToArray();
        // The category axis uses the supplied category count when present. Keep the table
        // aligned with those same slots when category and value ranges have different lengths.
        var pointCount = categories.Count > 0 ? categories.Count : ordered.Max(item => item.Values.Count);
        var header = new List<string> { string.Empty };
        for (var point = 0; point < pointCount; point++)
            header.Add(ChartDataLabelTextPlanner.GetCategory(categories, point));

        var rows = new List<IReadOnlyList<string>> { header };
        var horizontal = chart.Type is ChartType.Bar or ChartType.StackedBar or ChartType.PercentStackedBar or ChartType.ThreeDBar;
        foreach (var item in ordered)
        {
            var name = string.IsNullOrWhiteSpace(item.Name) ? $"Series {item.SeriesIndex + 1}" : item.Name;
            var row = new List<string> { chart.DataTable?.ShowLegendKeys == true ? $"* {name}" : name };
            var secondary = ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, item.SeriesIndex);
            var format = secondary ? chart.SecondaryAxisNumberFormat : horizontal ? chart.XAxisNumberFormat : chart.YAxisNumberFormat;
            var formatCode = secondary ? chart.SecondaryAxisNumberFormatCode : horizontal ? chart.XAxisNumberFormatCode : chart.YAxisNumberFormatCode;
            for (var point = 0; point < pointCount; point++)
            {
                var value = point < item.Values.Count && item.DisplayValues is { } display && point < display.Count
                    ? display[point]
                    : point < item.Values.Count && item.Values[point] is { } number && double.IsFinite(number)
                        ? ChartDataLabelTextPlanner.FormatAxisValue(format, number, formatCode)
                        : string.Empty;
                row.Add(value);
            }
            rows.Add(row);
        }
        return rows;
    }

}
