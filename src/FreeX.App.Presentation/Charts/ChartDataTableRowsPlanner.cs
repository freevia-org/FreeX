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

    private static IReadOnlyList<IReadOnlyList<string>> BuildSeriesRows(
        ChartModel chart, IReadOnlyList<ChartSeriesData> series, IReadOnlyList<string> categories)
    {
        if (series.Count == 0)
            return [];

        // Use the plotted series and points so hidden or removed source columns cannot reappear
        // in the table. Series indexes retain the chart's mapping after filtering.
        var ordered = series.ToArray();
        var headers = new List<string> { string.Empty };
        foreach (var item in ordered)
        {
            var name = string.IsNullOrWhiteSpace(item.Name) ? $"Series {item.SeriesIndex + 1}" : item.Name;
            headers.Add(chart.DataTable?.ShowLegendKeys == true ? $"* {name}" : name);
        }

        var rows = new List<IReadOnlyList<string>> { headers };
        var pointCount = ordered.Max(item => item.Values.Count);
        for (var point = 0; point < pointCount; point++)
        {
            var row = new List<string> { ChartDataLabelTextPlanner.GetCategory(categories, point) };
            foreach (var item in ordered)
            {
                var secondary = ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, item.SeriesIndex);
                var horizontal = chart.Type is ChartType.Bar or ChartType.StackedBar or ChartType.PercentStackedBar or ChartType.ThreeDBar;
                var format = secondary ? chart.SecondaryAxisNumberFormat : horizontal ? chart.XAxisNumberFormat : chart.YAxisNumberFormat;
                var formatCode = secondary ? chart.SecondaryAxisNumberFormatCode : horizontal ? chart.XAxisNumberFormatCode : chart.YAxisNumberFormatCode;
                var value = item.DisplayValues is { } display && point < display.Count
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
