using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Free.Shared.Drawing;

using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Charts;

/// <summary>Chart data-table content and geometry reserved below the plot.</summary>
internal sealed record AvaloniaChartDataTablePlan(
    IReadOnlyList<IReadOnlyList<string>> Rows,
    IReadOnlyList<double> ColumnWidths,
    double Left,
    double Width,
    double Top,
    double Height,
    double FontSize,
    IBrush Background,
    IBrush TextBrush,
    IBrush BorderBrush,
    double BorderThickness,
    bool ShowOutline,
    bool ShowHorizontalBorder,
    bool ShowVerticalBorder,
    IReadOnlyDictionary<int, int> LegendKeySeries)
{
    public AvaloniaChartDataTablePlan AlignToPlotArea(double left, double width)
    {
        var alignedWidth = Math.Max(1, width);
        var widthScale = alignedWidth / Math.Max(1, Width);
        return this with
        {
            Left = left,
            Width = alignedWidth,
            ColumnWidths = ColumnWidths.Select(columnWidth => columnWidth * widthScale).ToArray(),
        };
    }

    public static AvaloniaChartDataTablePlan? TryCreate(
        ChartModel chart,
        ChartLayoutRequest request,
        WorkbookTheme theme)
    {
        if (chart.DataTable is not { } table || request.Series.Count == 0)
        {
            return null;
        }

        var rows = request.DataTableRows is { Count: > 0 }
            ? request.DataTableRows.ToList()
            : BuildFallbackRows(chart, request, table);

        if (rows.Count == 0 || request.PlotArea.Height <= 1)
            return null;

        var requestedFontSize = table.FontSize is { } size && double.IsFinite(size)
            ? Math.Clamp(size, 1, 96)
            : 9;
        var rowHeight = Math.Max(14, request.TextMeasurer.Measure("Ag", null, requestedFontSize, false, false).Height + 5);
        var idealHeight = rows.Count * rowHeight;
        var reserveLimit = Math.Max(1, request.PlotArea.Height * 0.45);
        var height = Math.Min(idealHeight, reserveLimit);
        var fittedFontSize = Math.Clamp(
            Math.Min(requestedFontSize, (height / rows.Count) - 4),
            Math.Min(5, requestedFontSize),
            requestedFontSize);
        var outline = table.ShowOutline != false;
        var horizontal = table.ShowHorizontalBorder != false;
        var vertical = table.ShowVerticalBorder != false;
        var defaultBorder = outline || horizontal || vertical;
        var borderColor = table.ResolveBorderColor(theme) ?? new CellColor(166, 166, 166);
        var fillColor = table.ResolveFillColor(theme) ?? new CellColor(255, 255, 255);
        var fillAlpha = table.ResolveFillColor(theme) is null ? (byte)225 : (byte)255;
        var textColor = table.ResolveTextColor(theme) ?? new CellColor(64, 64, 64);
        var thickness = table.BorderThickness is { } lineWidth && double.IsFinite(lineWidth)
            ? Math.Clamp(lineWidth, 0, 20)
            : 1;
        var columnCount = Math.Max(1, rows.Max(row => row.Count));
        var legendKeys = ChartDataTableLegendKeyPlanner.GetKeys(chart, request, rows);
        var preferredColumnWidths = Enumerable.Range(0, columnCount)
            .Select(column => Math.Max(28, rows
                .Select((row, index) => (row, index))
                .Where(item => column < item.row.Count)
                .Select(item =>
                {
                    var hasKey = item.index == 0 && legendKeys.ContainsKey(column);
                    var label = ChartDataTableLegendKeyPlanner.GetLabel(item.row[column], hasKey);
                    return request.TextMeasurer.Measure(label, AvaloniaChartRenderer.ChartUiFontFamily.Name,
                        fittedFontSize, false, false).Width + 10 + (hasKey ? 12 : 0);
                })
                .DefaultIfEmpty(28)
                .Max()))
            .ToArray();
        var totalPreferredWidth = preferredColumnWidths.Sum();
        var columnWidths = preferredColumnWidths
            .Select(columnWidth => columnWidth * request.PlotArea.Width / totalPreferredWidth)
            .ToArray();

        return new AvaloniaChartDataTablePlan(
            rows,
            columnWidths,
            request.PlotArea.X,
            request.PlotArea.Width,
            request.PlotArea.Y + request.PlotArea.Height - height,
            height,
            fittedFontSize,
            new SolidColorBrush(Color.FromArgb(fillAlpha, fillColor.R, fillColor.G, fillColor.B)),
            new SolidColorBrush(Color.FromRgb(textColor.R, textColor.G, textColor.B)),
            defaultBorder
                ? new SolidColorBrush(Color.FromRgb(borderColor.R, borderColor.G, borderColor.B))
                : Brushes.Transparent,
            defaultBorder ? thickness : 0,
            outline,
            horizontal,
            vertical,
            legendKeys);
    }

    private static List<IReadOnlyList<string>> BuildFallbackRows(
        ChartModel chart,
        ChartLayoutRequest request,
        ChartDataTableModel table)
    {
        var rows = new List<IReadOnlyList<string>>();
        if (chart.Type == ChartType.Stock && request.Series[0] is { } stock)
        {
            var dimensions = new List<(string Name, IReadOnlyList<double?>? Values)>();
            if (stock.VolumeValues is not null)
                dimensions.Add((string.IsNullOrWhiteSpace(stock.StockVolumeName) ? "Volume" : stock.StockVolumeName, stock.VolumeValues));
            if (stock.OpenValues is not null)
                dimensions.Add(("Open", stock.OpenValues));
            dimensions.Add(("High", stock.HighValues));
            dimensions.Add(("Low", stock.LowValues));
            dimensions.Add(("Close", stock.Values));
            var names = stock.StockLegendNames;
            if (chart.FirstRowIsHeader)
            {
                var headers = new List<string> { string.Empty };
                headers.AddRange(dimensions.Select((dimension, index) =>
                {
                    var stockDimensionIndex = index - (stock.VolumeValues is null ? 0 : 1);
                    var name = stockDimensionIndex >= 0 && names is not null && stockDimensionIndex < names.Count && !string.IsNullOrWhiteSpace(names[stockDimensionIndex])
                        ? names[stockDimensionIndex]
                        : dimension.Name;
                    return table.ShowLegendKeys == true ? $"* {name}" : name;
                }));
                rows.Add(headers);
            }

            var count = Math.Max(request.Categories.Count, dimensions.Max(dimension => dimension.Values?.Count ?? 0));
            for (var point = 0; point < count; point++)
            {
                var parts = new List<string> { ChartDataLabelTextPlanner.GetCategory(request.Categories, point) };
                foreach (var dimension in dimensions)
                {
                    parts.Add(dimension.Values is { } values && point < values.Count && values[point] is { } value
                        ? ChartDataLabelTextPlanner.FormatAxisValue(chart.DataLabelNumberFormat, value)
                        : string.Empty);
                }
                rows.Add(parts);
            }

            return rows;
        }

        if (chart.Type == ChartType.Bubble)
        {
            var headers = new List<string> { "X" };
            foreach (var (series, index) in request.Series.Select((series, index) => (series, index)))
            {
                var name = string.IsNullOrWhiteSpace(series.Name) ? $"Series {index + 1}" : series.Name.Trim();
                headers.Add(table.ShowLegendKeys == true ? $"* {name}" : name);
                headers.Add($"{name} Size");
            }
            if (chart.FirstRowIsHeader)
                rows.Add(headers);

            var count = request.Series.Max(series => Math.Max(
                series.Values.Count,
                Math.Max(series.XValues?.Count ?? 0, series.SizeValues?.Count ?? 0)));
            for (var point = 0; point < count; point++)
            {
                var x = request.Series[0].XValues is { } xValues && point < xValues.Count
                    ? ChartDataLabelTextPlanner.FormatAxisValue(chart.XAxisNumberFormat, xValues[point])
                    : string.Empty;
                var parts = new List<string> { x };
                foreach (var series in request.Series)
                {
                    parts.Add(point < series.Values.Count && series.Values[point] is { } value
                        ? ChartDataLabelTextPlanner.FormatAxisValue(chart.DataLabelNumberFormat, value)
                        : string.Empty);
                    parts.Add(series.SizeValues is { } sizes && point < sizes.Count && sizes[point] is { } size
                        ? ChartDataLabelTextPlanner.FormatAxisValue(chart.DataLabelNumberFormat, size)
                        : string.Empty);
                }
                rows.Add(parts);
            }

            return rows;
        }

        if (chart.FirstRowIsHeader)
        {
            var headers = new List<string> { string.Empty };
            headers.AddRange(request.Series
                .Select((series, index) => string.IsNullOrWhiteSpace(series.Name)
                    ? $"Series {index + 1}"
                    : series.Name.Trim())
                .Select(name => table.ShowLegendKeys == true ? $"* {name}" : name));
            rows.Add(headers);
        }

        var pointCount = Math.Max(request.Categories.Count, request.Series.Max(series => series.Values.Count));
        for (var point = 0; point < pointCount; point++)
        {
            var parts = new List<string>(request.Series.Count + 1)
            {
                ChartDataLabelTextPlanner.GetCategory(request.Categories, point)
            };
            foreach (var series in request.Series)
            {
                var text = series.DisplayValues is { } displayValues && point < displayValues.Count
                    ? displayValues[point]
                    : point < series.Values.Count && series.Values[point] is { } value
                        ? ChartDataLabelTextPlanner.FormatAxisValue(chart.DataLabelNumberFormat, value)
                        : string.Empty;
                parts.Add(text);
            }

            rows.Add(parts);
        }

        return rows;
    }

    public void Render(Canvas canvas, Action<int, LayoutRect> renderLegendKey)
    {
        var rowHeight = Height / Rows.Count;
        canvas.Children.Add(new Rectangle
        {
            Width = this.Width,
            Height = this.Height,
            Fill = Background,
            Stroke = ShowOutline ? BorderBrush : null,
            StrokeThickness = ShowOutline ? BorderThickness : 0,
            IsHitTestVisible = false,
        }.Place(Left, Top));

        var columnLeft = Left;
        for (var column = 0; column < ColumnWidths.Count - 1; column++)
        {
            columnLeft += ColumnWidths[column];
            if (ShowVerticalBorder && BorderThickness > 0)
                AddVerticalBorder(canvas, columnLeft);
        }

        for (var index = 0; index < Rows.Count; index++)
        {
            var columnX = Left;
            for (var column = 0; column < ColumnWidths.Count; column++)
            {
                var value = column < Rows[index].Count ? Rows[index][column] : string.Empty;
                var hasKey = index == 0 && LegendKeySeries.TryGetValue(column, out _);
                var keyWidth = hasKey ? Math.Min(12, Math.Max(0, ColumnWidths[column] - 8)) : 0;
                if (hasKey)
                {
                    value = ChartDataTableLegendKeyPlanner.GetLabel(value, hasKey);
                    var keySize = Math.Min(8, Math.Min(keyWidth, rowHeight));
                    if (keySize > 0)
                        renderLegendKey(LegendKeySeries[column], new LayoutRect(
                            columnX + 4, Top + index * rowHeight + (rowHeight - keySize) / 2, keySize, keySize));
                }
                var text = new TextBlock
                {
                    Text = value,
                    FontFamily = AvaloniaChartRenderer.ChartUiFontFamily,
                    FontSize = FontSize,
                    Foreground = TextBrush,
                    VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Center,
                    TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new global::Avalonia.Thickness(4, 0),
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(text, columnX + keyWidth);
                Canvas.SetTop(text, Top + index * rowHeight);
                text.Width = Math.Max(0, ColumnWidths[column] - keyWidth);
                text.Height = rowHeight;
                canvas.Children.Add(text);
                columnX += ColumnWidths[column];
            }

            if (ShowHorizontalBorder && BorderThickness > 0 && index > 0)
                AddHorizontalBorder(canvas, Top + index * rowHeight);
        }

    }

    private void AddHorizontalBorder(Canvas canvas, double y)
    {
        canvas.Children.Add(new Line
        {
            StartPoint = new global::Avalonia.Point(Left, y),
            EndPoint = new global::Avalonia.Point(Left + Width, y),
            Stroke = BorderBrush,
            StrokeThickness = BorderThickness,
            IsHitTestVisible = false,
        });
    }

    private void AddVerticalBorder(Canvas canvas, double x)
    {
        canvas.Children.Add(new Line
        {
            StartPoint = new global::Avalonia.Point(x, Top),
            EndPoint = new global::Avalonia.Point(x, Top + Height),
            Stroke = BorderBrush,
            StrokeThickness = BorderThickness,
            IsHitTestVisible = false,
        });
    }

}

internal static class AvaloniaChartDataTableControlExtensions
{
    public static T Place<T>(this T control, double left, double top) where T : Control
    {
        Canvas.SetLeft(control, left);
        Canvas.SetTop(control, top);
        return control;
    }
}
