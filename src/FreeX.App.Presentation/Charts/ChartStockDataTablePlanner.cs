using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Builds stock table rows from the plotted volume and price dimensions.</summary>
public static class ChartStockDataTablePlanner
{
    public static IReadOnlyList<IReadOnlyList<string>> Build(
        ChartModel chart, ChartSeriesData series, IReadOnlyList<string> categories)
    {
        var dimensions = new List<(string Name, IReadOnlyList<double?>? Values, IReadOnlyList<string>? Display)>();
        if (series.VolumeValues is not null)
            dimensions.Add((string.IsNullOrWhiteSpace(series.StockVolumeName) ? "Volume" : series.StockVolumeName,
                series.VolumeValues, series.VolumeDisplayValues));

        var priceIndex = 0;
        string PriceName(string fallback)
        {
            var name = series.StockLegendNames is { } names && priceIndex < names.Count &&
                !string.IsNullOrWhiteSpace(names[priceIndex]) ? names[priceIndex] : fallback;
            priceIndex++;
            return name;
        }

        if (series.OpenValues is not null)
            dimensions.Add((PriceName("Open"), series.OpenValues, series.OpenDisplayValues));
        dimensions.Add((PriceName("High"), series.HighValues, series.HighDisplayValues));
        dimensions.Add((PriceName("Low"), series.LowValues, series.LowDisplayValues));
        dimensions.Add((PriceName("Close"), series.Values, series.DisplayValues));

        var headers = new List<string> { string.Empty };
        headers.AddRange(dimensions.Select(dimension => chart.DataTable?.ShowLegendKeys == true
            ? $"* {dimension.Name}" : dimension.Name));
        var rows = new List<IReadOnlyList<string>> { headers };
        var count = Math.Max(categories.Count, dimensions.Max(dimension => dimension.Values?.Count ?? 0));
        for (var point = 0; point < count; point++)
        {
            var row = new List<string> { ChartDataLabelTextPlanner.GetCategory(categories, point) };
            foreach (var dimension in dimensions)
            {
                var value = dimension.Values is { } values && point < values.Count ? values[point] : null;
                row.Add(value is not { } number || !double.IsFinite(number) ? string.Empty
                    : dimension.Display is { } display && point < display.Count ? display[point]
                    : ChartDataLabelTextPlanner.FormatAxisValue(chart.DataLabelNumberFormat, number, chart.DataLabelNumberFormatCode));
            }
            rows.Add(row);
        }
        return rows;
    }
}
