using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>
/// Positions the chart legend and reserves its gutter from the plot rectangle. The legend is placed
/// on the side named by the chart model; each entry gets a color swatch box plus a label box sized
/// by the text measurer. When the legend overlays the plot (or is hidden) the full plot rectangle is
/// returned unchanged.
/// </summary>
internal static class LegendLayoutBuilder
{
    private const double SwatchSize = 12;
    private const double SwatchLabelGap = 4;
    private const double EntrySpacing = 6;
    private const double LegendPadding = 6;
    private const double LegendEdgeMargin = 4;
    // Height of the tick-label band the plot rectangle leaves below itself for the category axis.
    private const double AxisLabelBand = 20;

    /// <summary>
    /// Builds the legend and outputs the <paramref name="plot"/> rectangle remaining for the series
    /// after the legend gutter is reserved.
    /// </summary>
    public static LegendLayout Build(ChartLayoutRequest request, out PlotRect plot)
    {
        var legend = BuildAutomatic(request, out plot);
        plot = ReserveAxisTitleGutters(request, plot);
        return ApplyManualLayouts(request, legend, ref plot);
    }

    // The legend gutter is carved out first; axis titles then reserve space at their own plot edge,
    // keeping them outside tick labels and clear of the legend.
    private static PlotRect ReserveAxisTitleGutters(ChartLayoutRequest request, PlotRect plot)
    {
        var left = Math.Max(0, request.AxisTitleGutterLeft);
        var right = Math.Max(0, request.AxisTitleGutterRight);
        var bottom = Math.Max(0, request.AxisTitleGutterBottom);
        var top = Math.Max(0, request.AxisTitleGutterTop);
        if (left + right + bottom + top <= 0)
            return plot;

        return new PlotRect(
            plot.X + left,
            plot.Y + top,
            Math.Max(1, plot.Width - left - right),
            Math.Max(1, plot.Height - bottom - top));
    }

    private static LegendLayout ApplyManualLayouts(ChartLayoutRequest request, LegendLayout legend, ref PlotRect plot)
    {
        var chart = request.Chart;
        var w = request.ChartWidth;
        var h = request.ChartHeight;
        if (!(w > 0) || !(h > 0))
            return legend;

        // A manually placed legend releases its automatic gutter. Resolve both the authored
        // rectangle and its contents, since a resized legend can wrap into additional rows.
        if (legend.Position != ChartLegendPosition.None && legend.Entries.Count > 0 &&
            ChartManualLayoutGeometry.TryResolveRect(chart.LegendLayout, w, h, legend.Bounds, out var manual))
        {
            var sized = new LayoutRect(manual.Left, manual.Top,
                Math.Clamp(manual.Width, Math.Min(1, w), w), Math.Clamp(manual.Height, Math.Min(1, h), h));
            var moved = ChartManualLayoutGeometry.ClampInside(sized, w, h);
            var resized = Math.Abs(moved.Width - legend.Bounds.Width) > 0.01 ||
                          Math.Abs(moved.Height - legend.Bounds.Height) > 0.01;
            IReadOnlyList<LegendEntry> entries;
            if (resized)
            {
                entries = ReflowManualLegend(request, legend, moved);
            }
            else
            {
                var dx = moved.Left - legend.Bounds.Left;
                var dy = moved.Top - legend.Bounds.Top;
                entries = legend.Entries.Select(e => e with
                {
                    SwatchRect = Shift(e.SwatchRect, dx, dy),
                    LabelRect = Shift(e.LabelRect, dx, dy)
                }).ToList();
            }
            legend = new LegendLayout { Position = legend.Position, Bounds = moved, Entries = entries };
            plot = ReserveAxisTitleGutters(request, request.PlotArea);
        }

        if (chart.PlotAreaLayout is { } plotLayout &&
            string.Equals(plotLayout.LayoutTarget, ChartManualLayoutGeometry.InnerTarget, StringComparison.OrdinalIgnoreCase) &&
            ChartManualLayoutGeometry.TryResolveRect(plotLayout, w, h, plot.ToRect(), out var rect) &&
            rect.Width > 1 && rect.Height > 1)
        {
            plot = new PlotRect(rect.Left, rect.Top, rect.Width, rect.Height);
        }

        return legend;
    }

    private static IReadOnlyList<LegendEntry> ReflowManualLegend(
        ChartLayoutRequest request, LegendLayout original, LayoutRect bounds)
    {
        var chart = request.Chart;
        var measured = original.Entries.Select(e =>
        {
            var style = ChartLegendTextStyle.Entry(chart, e);
            var size = request.TextMeasurer.Measure(e.Label, ChartLegendTextStyle.FontFamily(chart, style, request.Theme), ChartLegendTextStyle.FontSize(chart, style),
                ChartLegendTextStyle.Bold(chart, style), ChartLegendTextStyle.Italic(chart, style));
            return (e.SeriesIndex, e.Label, size.Width, size.Height, e.TrendlineStyle, e.TrendlineLegendIndex);
        }).ToArray();
        var entryHeight = Math.Max(SwatchSize, measured.Max(e => e.Height));

        IReadOnlyList<LegendEntry> Arrange(bool vertical)
        {
            var positions = BuildEntries(measured, bounds, vertical, entryHeight);
            var result = new List<LegendEntry>();
            for (var i = 0; i < positions.Count; i++)
            {
                var p = positions[i];
                if (p.SwatchRect.Right > bounds.Right || p.SwatchRect.Bottom > bounds.Bottom ||
                    p.LabelRect.Bottom > bounds.Bottom)
                    continue;
                result.Add(original.Entries[i] with { SwatchRect = p.SwatchRect, LabelRect = p.LabelRect });
            }
            return result;
        }

        var preferVertical = original.Position is ChartLegendPosition.Left or ChartLegendPosition.Right or ChartLegendPosition.TopRight;
        var preferred = Arrange(preferVertical);
        var alternate = Arrange(!preferVertical);
        return alternate.Count > preferred.Count ? alternate : preferred;
    }

    private static LayoutRect Shift(LayoutRect r, double dx, double dy) => new(r.X + dx, r.Y + dy, r.Width, r.Height);

    private static LegendLayout BuildAutomatic(ChartLayoutRequest request, out PlotRect plot)
    {
        var chart = request.Chart;
        plot = request.PlotArea;

        if (!chart.ShowLegend || chart.LegendPosition == ChartLegendPosition.None)
            return LegendLayout.None;

        var labels = CollectLabels(request);
        if (labels.Count == 0)
            return LegendLayout.None;

        // Measure each label to size the legend.
        var measured = new (int SeriesIndex, string Label, double Width, double Height, ChartModel? Trend, int? TrendIndex)[labels.Count];
        var maxLabelHeight = 0.0;
        for (var i = 0; i < labels.Count; i++)
        {
            var entry = labels[i].TrendIndex is { } trendIndex
                ? chart.LegendEntries.FirstOrDefault(e => e.Index == trendIndex)
                : ChartLegendTextStyle.Entry(chart, labels[i].SeriesIndex);
            var size = request.TextMeasurer.Measure(labels[i].Label, ChartLegendTextStyle.FontFamily(chart, entry, request.Theme), ChartLegendTextStyle.FontSize(chart, entry),
                ChartLegendTextStyle.Bold(chart, entry), ChartLegendTextStyle.Italic(chart, entry));
            measured[i] = (labels[i].SeriesIndex, labels[i].Label, size.Width, size.Height, labels[i].Trend, labels[i].TrendIndex);
            maxLabelHeight = Math.Max(maxLabelHeight, size.Height);
        }

        var isTopRight = chart.LegendPosition == ChartLegendPosition.TopRight;
        var isVertical = chart.LegendPosition is ChartLegendPosition.Left or ChartLegendPosition.Right or ChartLegendPosition.TopRight;
        var entryHeight = Math.Max(SwatchSize, maxLabelHeight);

        LayoutRect bounds;
        if (isVertical)
        {
            // A tall legend flows into additional columns before its entries leave the chart.
            var legendHeight = Math.Min(LegendPadding * 2 + measured.Length * entryHeight +
                (measured.Length - 1) * EntrySpacing, Math.Max(0, plot.Height));
            var rowsPerColumn = VerticalRows(legendHeight, entryHeight);
            var columnWidths = MeasureVerticalColumns(measured, rowsPerColumn);
            var desiredWidth = LegendPadding * 2 + columnWidths.Sum() + (columnWidths.Length - 1) * EntrySpacing;
            // Keep at least half the plot width available for the series.
            var width = Math.Min(desiredWidth, Math.Max(0, plot.Width * 0.5));
            // Excel centres a side legend vertically beside the plot rather than hanging it from the top.
            // TopRight is a compact corner placement, so it remains at the top edge of the plot.
            var legendTop = isTopRight
                ? plot.Y
                : request.ChartHeight > 0 ? plot.Y + ((plot.Height - legendHeight) / 2.0) : plot.Y;
            if (chart.LegendPosition is ChartLegendPosition.Right or ChartLegendPosition.TopRight)
            {
                bounds = new LayoutRect(plot.Right - width, legendTop, width, legendHeight);
                if (!chart.LegendOverlay)
                    plot = new PlotRect(plot.X, plot.Y, Math.Max(0, plot.Width - width), plot.Height);
            }
            else
            {
                bounds = new LayoutRect(plot.X, legendTop, width, legendHeight);
                if (!chart.LegendOverlay)
                    plot = new PlotRect(plot.X + width, plot.Y, Math.Max(0, plot.Width - width), plot.Height);
            }
        }
        else
        {
            var (legendWidth, rowCount) = MeasureHorizontalLegend(measured, plot.Width);
            var height = LegendPadding * 2 + (rowCount * entryHeight);
            // Excel centres a top/bottom legend horizontally and parks a bottom legend under the axis
            // labels at the chart's lower edge (not on top of them, inside the plot rectangle).
            var legendLeft = request.ChartWidth > 0 ? plot.X + ((plot.Width - legendWidth) / 2.0) : plot.X;
            if (chart.LegendPosition == ChartLegendPosition.Top)
            {
                bounds = new LayoutRect(legendLeft, plot.Y, legendWidth, height);
                if (!chart.LegendOverlay)
                    plot = new PlotRect(plot.X, plot.Y + height, plot.Width, Math.Max(0, plot.Height - height));
            }
            else if (request.ChartHeight > 0 && request.ChartHeight - plot.Bottom >= 0)
            {
                // The request's plot rectangle leaves a band below it for the axis labels; the legend
                // sits below that band at the chart's lower edge and the plot gives up the legend height.
                var legendTop = Math.Max(plot.Y, request.ChartHeight - height - LegendEdgeMargin);
                bounds = new LayoutRect(legendLeft, legendTop, legendWidth, height);
                if (!chart.LegendOverlay)
                {
                    var reserve = Math.Max(0, plot.Bottom + AxisLabelBand - legendTop);
                    plot = new PlotRect(plot.X, plot.Y, plot.Width, Math.Max(0, plot.Height - reserve));
                }
            }
            else
            {
                bounds = new LayoutRect(legendLeft, plot.Bottom - height, legendWidth, height);
                if (!chart.LegendOverlay)
                    plot = new PlotRect(plot.X, plot.Y, plot.Width, Math.Max(0, plot.Height - height));
            }
        }

        var entries = BuildEntries(measured, bounds, isVertical, entryHeight);
        if (chart.Type == ChartType.Stock)
            entries = entries.Select(e => e.SeriesIndex < 0
                ? e with { IsStockVolume = true }
                : e with { HideSwatch = true }).ToList();
        if (SurfaceChartPlanner.IsSurface(chart.Type))
            entries = entries.Select(e => e with { IsSurfaceBand = true }).ToList();
        if (chart.Type == ChartType.Waterfall)
        {
            // Index 0/1/2 of the synthetic waterfall labels map to Increase / Decrease / Total.
            entries = entries
                .Select(e => e with { WaterfallKind = (WaterfallBarKind)Math.Clamp(e.SeriesIndex, 0, 2) })
                .ToList();
        }

        // A host whose own renderer already settled the plot rectangle (WPF/OxyPlot) lays the series out
        // inside exactly that rectangle instead of letting the portable legend gutter shrink it again.
        if (!request.ReserveLegendGutter)
            plot = request.PlotArea;

        return new LegendLayout
        {
            Position = chart.LegendPosition,
            Bounds = bounds,
            Entries = entries,
        };
    }

    private static IReadOnlyList<LegendEntry> BuildEntries(
        (int SeriesIndex, string Label, double Width, double Height, ChartModel? Trend, int? TrendIndex)[] measured,
        LayoutRect bounds,
        bool isVertical,
        double entryHeight)
    {
        var entries = new List<LegendEntry>(measured.Length);
        if (isVertical)
        {
            var rows = VerticalRows(bounds.Height, entryHeight);
            var widths = MeasureVerticalColumns(measured, rows);
            var padding = Math.Min(LegendPadding, Math.Max(0, bounds.Width / 2));
            var innerWidth = Math.Max(0, bounds.Width - 2 * padding);
            var columnGap = Math.Min(EntrySpacing, innerWidth / (2 * widths.Length));
            var available = Math.Max(0, innerWidth - (widths.Length - 1) * columnGap);
            var desired = widths.Sum();
            var scale = desired > 0 ? Math.Min(1, available / desired) : 1;
            var x = bounds.Left + padding;
            for (var column = 0; column < widths.Length; column++)
            {
                var width = widths[column] * scale;
                for (var row = 0; row < rows && column * rows + row < measured.Length; row++)
                {
                    var m = measured[column * rows + row];
                    var y = bounds.Top + LegendPadding + row * (entryHeight + EntrySpacing);
                    var swatchWidth = Math.Min(SwatchSize, width);
                    var swatch = new LayoutRect(x, y + (entryHeight - SwatchSize) / 2, swatchWidth, SwatchSize);
                    var labelWidth = Math.Min(m.Width, Math.Max(0, width - swatchWidth - SwatchLabelGap));
                    var label = new LayoutRect(swatch.Right + Math.Min(SwatchLabelGap, Math.Max(0, width - swatchWidth)),
                        y + (entryHeight - m.Height) / 2, labelWidth, m.Height);
                    entries.Add(new LegendEntry(m.SeriesIndex, m.Label, swatch, label) { IsTrendline = m.Trend is not null, TrendlineStyle = m.Trend, TrendlineLegendIndex = m.TrendIndex });
                }
                x += width + columnGap;
            }
        }
        else
        {
            var x = bounds.X + LegendPadding;
            var y = bounds.Y + LegendPadding;
            var availableWidth = Math.Max(0, bounds.Width - (LegendPadding * 2));
            foreach (var m in measured)
            {
                var itemWidth = SwatchSize + SwatchLabelGap + m.Width;
                if (x > bounds.X + LegendPadding && x + EntrySpacing + itemWidth > bounds.Right - LegendPadding)
                {
                    x = bounds.X + LegendPadding;
                    y += entryHeight;
                }

                if (x > bounds.X + LegendPadding)
                    x += EntrySpacing;

                var labelWidth = Math.Min(m.Width, Math.Max(0, availableWidth - (x - bounds.X - LegendPadding) - SwatchSize - SwatchLabelGap));
                var swatch = new LayoutRect(x, y + (entryHeight - SwatchSize) / 2, SwatchSize, SwatchSize);
                var label = new LayoutRect(swatch.Right + SwatchLabelGap, y + (entryHeight - m.Height) / 2, labelWidth, m.Height);
                entries.Add(new LegendEntry(m.SeriesIndex, m.Label, swatch, label) { IsTrendline = m.Trend is not null, TrendlineStyle = m.Trend, TrendlineLegendIndex = m.TrendIndex });
                x = label.Right;
            }
        }

        return entries;
    }

    private static int VerticalRows(double height, double entryHeight) =>
        Math.Max(1, (int)Math.Floor(Math.Max(0, height - 2 * LegendPadding + EntrySpacing) / (entryHeight + EntrySpacing)));

    private static double[] MeasureVerticalColumns(
        (int SeriesIndex, string Label, double Width, double Height, ChartModel? Trend, int? TrendIndex)[] measured, int rows)
    {
        var widths = new double[(measured.Length + rows - 1) / rows];
        for (var i = 0; i < measured.Length; i++)
            widths[i / rows] = Math.Max(widths[i / rows], SwatchSize + SwatchLabelGap + measured[i].Width);
        return widths;
    }

    private static (double Width, int RowCount) MeasureHorizontalLegend(
        (int SeriesIndex, string Label, double Width, double Height, ChartModel? Trend, int? TrendIndex)[] measured,
        double plotWidth)
    {
        var availableWidth = Math.Max(0, plotWidth - (LegendPadding * 2));
        var rowWidth = 0.0;
        var maxRowWidth = 0.0;
        var rowCount = 1;
        foreach (var entry in measured)
        {
            var itemWidth = Math.Min(availableWidth, SwatchSize + SwatchLabelGap + entry.Width);
            var nextWidth = rowWidth > 0 ? rowWidth + EntrySpacing + itemWidth : itemWidth;
            if (rowWidth > 0 && nextWidth > availableWidth)
            {
                maxRowWidth = Math.Max(maxRowWidth, rowWidth);
                rowCount++;
                rowWidth = itemWidth;
            }
            else
            {
                rowWidth = nextWidth;
            }
        }

        maxRowWidth = Math.Max(maxRowWidth, rowWidth);
        return (Math.Min(plotWidth, maxRowWidth + (LegendPadding * 2)), rowCount);
    }

    private static IReadOnlyList<(int SeriesIndex, string Label, ChartModel? Trend, int? TrendIndex)> CollectLabels(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        // Pie/doughnut legends list categories, not series.
        if (ChartTypeSupport.IsPieFamily(chart.Type))
        {
            var labels = new List<(int, string, ChartModel?, int?)>();
            for (var i = 0; i < request.Categories.Count; i++)
            {
                if (ChartRenderPolicyPlanner.IsPieLegendEntryDeleted(chart, i))
                    continue;
                labels.Add((i, request.Categories[i], null, null));
            }
            return labels;
        }

        // A surface legend lists the value bands the surface is coloured by (Excel: "0-10", "10-20", ...).
        if (SurfaceChartPlanner.IsSurface(chart.Type))
        {
            var bands = SurfaceChartPlanner.BuildBands(chart, request.Series);
            var bandLabels = new List<(int, string, ChartModel?, int?)>(bands.Count);
            for (var i = 0; i < bands.Count; i++)
                bandLabels.Add((i, bands[i].Label, null, null));
            return bandLabels;
        }

        // A waterfall legend lists the column roles, not the series (Excel: Increase, Decrease, Total).
        if (chart.Type == ChartType.Waterfall)
            return [(0, "Increase", null, null), (1, "Decrease", null, null), (2, "Total", null, null)];

        // A stock legend lists the High / Low / Close (and Open) columns by name, without swatches.
        if (chart.Type == ChartType.Stock && request.Series.Count > 0)
        {
            var stock = request.Series[0];
            IReadOnlyList<string> names = stock.StockLegendNames
                ?? (stock.OpenValues is null ? new[] { "High", "Low", "Close" } : new[] { "Open", "High", "Low", "Close" });
            var stockLabels = new List<(int, string, ChartModel?, int?)>(names.Count);
            if (stock.VolumeValues is not null)
                stockLabels.Add((-1, string.IsNullOrWhiteSpace(stock.StockVolumeName) ? "Volume" : stock.StockVolumeName, null, null));
            for (var i = 0; i < names.Count; i++)
                stockLabels.Add((i, names[i], null, null));
            return stockLabels;
        }

        var entries = new List<(int, string, ChartModel?, int?)>(request.Series.Count);
        // A column + area combo lists the area group first (Excel declares <c:areaChart> before <c:barChart>).
        IEnumerable<ChartSeriesData> orderedSeries = chart.SeriesOrderOverrides.Count == 0 &&
            chart.ComboAreaSeriesIndexes.Count > 0 && chart.SeriesPlotOrder.Count > 0
            ? request.Series.OrderBy(s => { var at = chart.SeriesPlotOrder.IndexOf(s.SeriesIndex); return at < 0 ? int.MaxValue : at; })
            : request.Series;
        foreach (var series in orderedSeries)
        {
            if (ChartRenderPolicyPlanner.IsLegendEntryDeleted(chart, series.SeriesIndex))
                continue;
            entries.Add((series.SeriesIndex, series.Name ?? $"Series {series.SeriesIndex + 1}", null, null));
        }

        // Excel lists the series of a stacked column/area top-down in stacking order when the legend is
        // beside the plot (last series first), matching the order of the stack itself.
        if (chart.LegendPosition is ChartLegendPosition.Left or ChartLegendPosition.Right or ChartLegendPosition.TopRight &&
            chart.Type is ChartType.StackedColumn or ChartType.PercentStackedColumn or ChartType.StackedArea or ChartType.PercentStackedArea)
        {
            entries.Reverse();
        }

        // Excel lists every trendline after the series ("Linear (Sales)", "Expon. (Sales)", ...).
        if (ChartTypeSupport.SupportsTrendlines(chart.Type))
        {
            var trendLegendIndex = chart.SeriesPlotOrder.Count > 0 ? chart.SeriesPlotOrder.Count : request.Series.Count;
            foreach (var series in request.Series)
            {
                if (CountPlottedValues(series) < 2)
                    continue;
                foreach (var trend in ChartTrendlineRenderPlanner.Resolve(chart, series.SeriesIndex))
                {
                    var index = trendLegendIndex++;
                    if (chart.LegendEntries.Any(e => e.Index == index && e.IsDeleted == true))
                        continue;
                    entries.Add((
                        series.SeriesIndex,
                        TrendlineAnnotationFormatter.GetLegendName(trend, series.Name ?? $"Series {series.SeriesIndex + 1}"),
                        trend, index));
                }
            }
        }

        return entries;
    }

    private static int CountPlottedValues(ChartSeriesData series)
    {
        var count = 0;
        foreach (var value in series.Values)
        {
            if (value is { } v && !double.IsNaN(v))
                count++;
        }

        return count;
    }
}
