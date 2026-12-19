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

    public static double ResolveBottomAxisGutter(
        ChartModel chart,
        ChartLayout layout,
        ITextMeasurer textMeasurer)
    {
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
            var titleExtent = string.IsNullOrWhiteSpace(axis.Title)
                ? 0
                : 2 + textMeasurer.Measure(
                    axis.Title,
                    null,
                    chart.AxisTitleFontSize > 0 ? chart.AxisTitleFontSize : 12,
                    false,
                    false).Height;

            // Axis labels and titles are painted outside the plot rectangle. Keep them above the
            // data-table footer instead of letting the footer start on the same line as the axis rule.
            return AxisTickLength + 1 + labelExtent + titleExtent + DataTableAxisGap;
        });
    }
}
