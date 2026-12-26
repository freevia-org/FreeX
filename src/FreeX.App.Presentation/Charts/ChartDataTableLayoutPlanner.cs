using FreeX.App.Presentation.Text;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

public static class ChartDataTableLayoutPlanner
{
    private const double AxisTickLength = 4;
    private const double DataTableAxisGap = 4;

    public sealed record ColumnLayout(double FontSize, IReadOnlyList<double> Widths);

    /// <summary>Fits table text and allocates columns using their measured contents.</summary>
    public static ColumnLayout PlanColumns(
        IReadOnlyList<IReadOnlyList<string>> rows,
        IReadOnlyDictionary<int, int> legendKeys,
        double width,
        double fontSize,
        ITextMeasurer measurer,
        string? fontFamily = null)
    {
        var count = Math.Max(1, rows.Count == 0 ? 0 : rows.Max(row => row.Count));
        var textWidths = new double[count];
        var padding = new double[count];
        for (var column = 0; column < count; column++)
        {
            padding[column] = 10 + (legendKeys.ContainsKey(column) ? 12 : 0);
            for (var row = 0; row < rows.Count; row++)
            {
                if (column >= rows[row].Count)
                    continue;
                var label = ChartDataTableLegendKeyPlanner.GetLabel(rows[row][column], row == 0 && legendKeys.ContainsKey(column));
                textWidths[column] = Math.Max(textWidths[column], measurer.Measure(label, fontFamily, fontSize, false, false).Width);
            }
        }

        double Preferred(int column, double size) => Math.Max(28, textWidths[column] * size / fontSize + padding[column]);
        double Total(double size) => Enumerable.Range(0, count).Sum(column => Preferred(column, size));
        var fitted = fontSize;
        if (Total(fitted) > width)
        {
            var low = Math.Min(5, fontSize);
            var high = fontSize;
            for (var iteration = 0; iteration < 16; iteration++)
            {
                var middle = (low + high) / 2;
                if (Total(middle) <= width)
                    low = middle;
                else
                    high = middle;
            }
            fitted = low;
        }

        var preferred = Enumerable.Range(0, count).Select(column => Preferred(column, fitted)).ToArray();
        var total = preferred.Sum();
        return new ColumnLayout(fitted, preferred.Select(value => value * Math.Max(0, width) / total).ToArray());
    }

    /// <summary>
    /// Excel's series-by-category data table: the series-name column sits to the left of the plot
    /// area (under the value axis labels) and the category columns divide the plot width into the
    /// plot's category slots, so each value sits under its category. <see cref="SeriesRowLayout.Left"/>
    /// is the table's left edge, <c>plotLeft - Widths[0]</c>.
    /// </summary>
    public sealed record SeriesRowLayout(double Left, double FontSize, IReadOnlyList<double> Widths);

    /// <summary>Width the series-name column needs, keys included, at <paramref name="fontSize"/>.</summary>
    public static double MeasureSeriesNameColumn(
        IReadOnlyList<IReadOnlyList<string>> rows,
        IReadOnlyDictionary<int, int> legendKeys,
        double fontSize,
        ITextMeasurer measurer,
        string? fontFamily = null)
    {
        var width = 0.0;
        for (var row = 1; row < rows.Count; row++)
        {
            if (rows[row].Count == 0)
                continue;
            var hasKey = legendKeys.ContainsKey(row);
            var label = ChartDataTableLegendKeyPlanner.GetLabel(rows[row][0], hasKey);
            width = Math.Max(width, measurer.Measure(label, fontFamily, fontSize, false, false).Width + (hasKey ? 12 : 0));
        }

        return Math.Max(28, width + 10);
    }

    public static SeriesRowLayout PlanSeriesRowColumns(
        IReadOnlyList<IReadOnlyList<string>> rows,
        IReadOnlyDictionary<int, int> legendKeys,
        double plotLeft,
        double plotWidth,
        double fontSize,
        ITextMeasurer measurer,
        string? fontFamily = null)
    {
        var categoryCount = Math.Max(1, rows.Count == 0 ? 0 : rows.Max(row => row.Count) - 1);
        var slot = Math.Max(0, plotWidth) / categoryCount;

        // Shrink the font (down to 5 pt) until every category header and value fits its slot and
        // the series names fit the room left of the plot.
        bool Fits(double size)
        {
            if (MeasureSeriesNameColumn(rows, legendKeys, size, measurer, fontFamily) > Math.Max(0, plotLeft) + 0.5)
                return false;
            foreach (var row in rows)
            {
                for (var column = 1; column < row.Count; column++)
                {
                    if (measurer.Measure(row[column], fontFamily, size, false, false).Width + 8 > slot)
                        return false;
                }
            }
            return true;
        }

        var fitted = fontSize;
        if (!Fits(fitted))
        {
            var low = Math.Min(5, fontSize);
            var high = fontSize;
            for (var iteration = 0; iteration < 16; iteration++)
            {
                var middle = (low + high) / 2;
                if (Fits(middle))
                    low = middle;
                else
                    high = middle;
            }
            fitted = low;
        }

        var nameWidth = Math.Min(Math.Max(0, plotLeft), MeasureSeriesNameColumn(rows, legendKeys, fitted, measurer, fontFamily));
        var widths = new double[categoryCount + 1];
        widths[0] = nameWidth;
        for (var column = 1; column <= categoryCount; column++)
            widths[column] = slot;
        return new SeriesRowLayout(plotLeft - nameWidth, fitted, widths);
    }

    /// <summary>
    /// For a series-by-category table under a horizontal category axis, the chart with its category
    /// axis labels hidden: the table's header row shows the category names in their place, as in
    /// Excel. Other charts are returned unchanged.
    /// </summary>
    public static ChartModel HideCategoryLabelsUnderTable(ChartModel chart)
    {
        if (chart.DataTable is null || !ChartDataTableRowsPlanner.AlignsToCategoryAxis(chart) || !chart.ShowXAxisLabels)
            return chart;
        var clone = chart.ShallowClone();
        clone.ShowXAxisLabels = false;
        return clone;
    }

    /// <summary>Projects category labels for a table while retaining multi-level groups.</summary>
    public static ChartLayoutRequest PrepareCategoryLabels(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        if (chart.DataTable is not null && chart.ShowXAxisLabels &&
            ChartDataTableRowsPlanner.AlignsToCategoryAxis(chart) && !chart.XAxisNoMultiLevelLabels &&
            ChartCategoryHierarchy.Read(chart) is { Items.Count: > 1 } hierarchy)
        {
            var rows = request.DataTableRows ?? ChartDataTableRowsPlanner.Build(chart, request.Series, request.Categories);
            if (rows.Count > 0)
            {
                var leaves = hierarchy.Items[0].ToDictionary(point => point.Index, point => point.Text);
                var header = rows[0].ToArray();
                for (var column = 1; column < header.Length; column++)
                {
                    var index = column - 1;
                    var source = request.SourcePointIndexes is { } indexes && index < indexes.Count ? indexes[index] : index;
                    header[column] = leaves.GetValueOrDefault(source, string.Empty);
                }
                rows = new[] { (IReadOnlyList<string>)header }.Concat(rows.Skip(1)).ToArray();
            }
            return request.WithDataTableRows(rows).WithSuppressedCategoryTickLabels();
        }

        var projected = HideCategoryLabelsUnderTable(chart);
        return ReferenceEquals(projected, chart) ? request : request.WithChart(projected);
    }

    /// <summary>Measures the physical height of a horizontal axis title, including rotation.</summary>
    public static double MeasureBottomTitleExtent(
        ChartModel chart, AxisLayout axis, bool secondary, ITextMeasurer textMeasurer)
    {
        if (string.IsNullOrWhiteSpace(axis.Title))
            return 0;

        var size = textMeasurer.Measure(axis.Title, null, ChartAxisTitleStyle.FontSize(chart, true, secondary), false, false);
        var rotation = ChartAxisTitleStyle.Rotation(chart, true, secondary) ?? 0;
        return ChartAxisTitleStyle.RotatedSize(size.Width, size.Height, rotation).Height + 2;
    }

    public static double ResolveBottomAxisGutter(
        ChartModel chart,
        ChartLayout layout,
        ITextMeasurer textMeasurer)
    {
        // Excel's series-by-category table sits right on the category axis line: its header row
        // replaces the axis labels.
        if (ChartDataTableRowsPlanner.AlignsToCategoryAxis(chart) && !chart.ShowXAxisLabels &&
            layout.CategoryAxis?.Side == AxisSide.Bottom && string.IsNullOrWhiteSpace(layout.CategoryAxis.Title))
            return 0;

        var bottomAxes = new[] { layout.CategoryAxis, layout.ValueAxis, layout.SecondaryValueAxis }
            .Where(axis => axis?.Side == AxisSide.Bottom)
            .ToArray();
        if (bottomAxes.Length == 0)
            return 0;

        return bottomAxes.Max(axis =>
        {
            // The laid-out angle is axis-specific. A value axis can cross at the bottom, and in a
            // horizontal bar chart the bottom value axis uses the chart's X-axis settings even
            // though it is the value axis. Use the same axis identity/orientation as layout when
            // choosing the font size, rather than assuming every bottom axis is the category axis.
            var isHorizontalBarValueAxis = chart.Type is
                    ChartType.Bar or ChartType.StackedBar or ChartType.PercentStackedBar or ChartType.ThreeDBar &&
                ReferenceEquals(axis, layout.ValueAxis);
            var isXAxis = ReferenceEquals(axis, layout.CategoryAxis) || isHorizontalBarValueAxis;
            var labelFontSize = isXAxis
                ? (chart.XAxisLabelFontSize > 0 ? chart.XAxisLabelFontSize : 10)
                : (chart.YAxisLabelFontSize > 0 ? chart.YAxisLabelFontSize : 10);
            var labelAngle = Math.Abs(axis!.LabelAngle) * Math.PI / 180;
            var sin = Math.Abs(Math.Sin(labelAngle));
            var cos = Math.Abs(Math.Cos(labelAngle));
            var labelExtent = (isXAxis ? chart.ShowXAxisLabels : chart.ShowYAxisLabels)
                ? axis.Ticks
                    .Where(tick => !string.IsNullOrEmpty(tick.Label))
                    .Select(tick =>
                    {
                        var size = textMeasurer.Measure(tick.Label, null, labelFontSize, false, false);
                        return (size.Width / 2 * sin) + (size.Height * cos);
                    })
                    .DefaultIfEmpty(0)
                    .Max()
                : 0;
            var titleExtent = MeasureBottomTitleExtent(chart, axis!,
                ReferenceEquals(axis, layout.SecondaryValueAxis), textMeasurer);

            // Axis labels and titles are painted outside the plot rectangle. Keep them above the
            // data-table footer instead of letting the footer start on the same line as the axis rule.
            var groupExtent = axis.GroupLabels.Select(group => group.OutwardOffset + group.Extent).DefaultIfEmpty(0).Max();
            return Math.Max(AxisTickLength + 1 + labelExtent, groupExtent) + titleExtent + DataTableAxisGap;
        });
    }
}
