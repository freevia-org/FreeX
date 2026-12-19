using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Builds scatter and bubble tables from the same points used by the chart.</summary>
public static class ChartXYDataTablePlanner
{
    public static IReadOnlyList<IReadOnlyList<string>> Build(ChartModel chart, IReadOnlyList<ChartSeriesData> series)
    {
        if (series.Count == 0)
            return [];

        var bubble = chart.Type == ChartType.Bubble;
        var sharedX = series.Skip(1).All(item => SameX(series[0].XValues, item.XValues));
        var headers = new List<string>();
        if (sharedX)
            headers.Add("X");
        foreach (var item in series)
        {
            var name = string.IsNullOrWhiteSpace(item.Name) ? $"Series {item.SeriesIndex + 1}" : item.Name;
            if (!sharedX)
                headers.Add($"{name} X");
            headers.Add(chart.DataTable?.ShowLegendKeys == true ? $"* {name}" : name);
            if (bubble)
                headers.Add($"{name} Size");
        }

        var rows = new List<IReadOnlyList<string>> { headers };
        var count = series.Max(item => Math.Max(item.Values.Count,
            Math.Max(item.XValues?.Count ?? 0, bubble ? item.SizeValues?.Count ?? 0 : 0)));
        for (var point = 0; point < count; point++)
        {
            var row = new List<string>(headers.Count);
            if (sharedX)
                row.Add(X(series[0], point));
            foreach (var item in series)
            {
                if (!sharedX)
                    row.Add(X(item, point));
                row.Add(Value(item.Values, item.DisplayValues, point, chart.DataLabelNumberFormat, chart.DataLabelNumberFormatCode));
                if (bubble)
                    row.Add(Value(item.SizeValues, item.SizeDisplayValues, point, chart.DataLabelNumberFormat, chart.DataLabelNumberFormatCode));
            }
            rows.Add(row);
        }
        return rows;

        string X(ChartSeriesData item, int point)
        {
            if (item.XValues is not { } xs || point >= xs.Count)
                return string.Empty;
            if (item.XDisplayValues is { } display && point < display.Count)
                return display[point];
            return ChartDataLabelTextPlanner.FormatAxisValue(chart.XAxisNumberFormat, xs[point], chart.XAxisNumberFormatCode);
        }
    }

    private static bool SameX(IReadOnlyList<double>? left, IReadOnlyList<double>? right) =>
        ReferenceEquals(left, right) || left is not null && right is not null && left.SequenceEqual(right);

    private static string Value(IReadOnlyList<double?>? values, IReadOnlyList<string>? display, int point,
        ChartDataLabelNumberFormat format, string? formatCode)
    {
        if (values is null || point >= values.Count || values[point] is not { } value)
            return string.Empty;
        return display is not null && point < display.Count
            ? display[point] : ChartDataLabelTextPlanner.FormatAxisValue(format, value, formatCode);
    }
}
