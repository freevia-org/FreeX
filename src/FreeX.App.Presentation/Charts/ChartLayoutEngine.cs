using FreeX.Core.IO;
using System.Globalization;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using FreeX.App.Presentation.Text;

namespace FreeX.App.Presentation.Charts;

/// <summary>
/// Portable, UI-framework-free chart layout engine. Given a <see cref="ChartLayoutRequest"/> it
/// produces a fully positioned <see cref="ChartLayout"/> (axes, per-series geometry, legend,
/// data labels) in pixel space. The geometry mirrors the source (Windows) renderer's math so both
/// desktop hosts can draw identical charts from one engine.
///
/// Covered chart families: column (incl. stacked / percent-stacked), bar (incl. stacked /
/// percent-stacked), line, area, scatter, pie, doughnut, bubble, radar, stock
/// (high-low-close / open-high-low-close), waterfall, histogram, pareto, box-and-whisker,
/// treemap, sunburst, funnel, and surface (rendered as a 2D heatmap grid by the shell renderers).
/// Column/line/area/scatter charts additionally support a trendline overlay and a secondary value
/// axis (combo charts).
/// </summary>
public static class ChartLayoutEngine
{
    // The source renderer centers both clustered and stacked columns/bars at index ± 0.35 by
    // default (WPF's ColumnBarHalfWidth is a single shared function used by both paths); both are
    // reproduced exactly here.
    /// <summary>
    /// Returns the half-width of the full category slot for a clustered (non-stacked) column or bar
    /// chart, mirroring WPF ColumnBarHalfWidth. When <see cref="ChartModel.BarGapWidth"/> is set,
    /// the half-width is computed so that the gap between adjacent bars equals the requested
    /// percentage of the bar width (gapWidth=0 ⇒ no gap; gapWidth=150 ⇒ Excel default).
    /// </summary>
    private static double ClusteredBarHalfWidth(ChartModel chart) =>
        ChartRenderPolicyPlanner.ResolveBarHalfWidth(chart);

    /// <summary>
    /// Returns the half-width of a stacked column/bar segment, mirroring WPF's ColumnBarHalfWidth
    /// (the same shared default of 0.35 as the clustered path, applying the exact same
    /// <see cref="ChartModel.BarGapWidth"/> formula when the user sets a gap width). Stacked
    /// types are included in <see cref="ChartTypeSupport.SupportsBarGapWidth"/>, so a stacked chart's
    /// Gap Width setting must narrow/widen the stack just like a clustered chart's.
    /// </summary>
    private static double StackedBarHalfWidth(ChartModel chart) =>
        ChartRenderPolicyPlanner.ResolveBarHalfWidth(chart);

    /// <summary>
    /// Resolves the effective Series Overlap percentage for a clustered/stacked column or bar
    /// chart, mirroring Excel's own native default: when the chart XML has no explicit
    /// <c>&lt;c:overlap&gt;</c> (<see cref="ChartModel.BarOverlap"/> is null), real Excel still
    /// draws clustered AND stacked/100%-stacked 2-D bar/column charts with overlap=-27 (a small gap
    /// between bars in the same cluster) — see <c>XlsxChartPartReader.Bar.cs</c>'s
    /// NormalizeExcelNativeDefaultBarOverlap, which maps a written -27 back to null on read so a
    /// default chart round-trips cleanly. Falling back to a literal 0 here (edge-to-edge bars)
    /// would silently diverge from Excel's rendering for the overwhelming majority of real-world
    /// clustered charts, so the null case must resolve to -27 for the same chart-type family the
    /// writer/reader normalize, and to 0 for 3-D bar/column (which Excel does not apply the -27
    /// default to).
    /// </summary>
    private static int EffectiveBarOverlap(ChartModel chart) =>
        ChartRenderPolicyPlanner.ResolveEffectiveBarOverlap(chart);

    /// <summary>
    /// Returns the left/right offsets (relative to the category centre) for the bar of the
    /// <paramref name="clusterOrdinal"/>-th clustered series, given the full category half-width,
    /// the total clustered-series count, and Excel's Series Overlap percentage (-100..100, Format
    /// Data Series' "Overlap" slider; <see cref="ChartModel.BarOverlap"/>). Mirrors WPF
    /// ClusteredBarOffsets exactly: with one series the bar fills the whole slot regardless of
    /// overlap. With N series each bar has a fixed width <c>unitWidth</c> chosen so the whole
    /// cluster of N bars — spaced <c>unitWidth * (1 - overlap/100)</c> apart center-to-center —
    /// exactly fills <c>[-halfWidth, halfWidth]</c>: overlap=0 reproduces the previous disjoint
    /// side-by-side tiling, overlap=100 collapses every bar onto the same full-width position
    /// (Excel's fully-overlapping look), and overlap=-100 spreads the bars out with equal gaps.
    /// </summary>
    private static (double Left, double Right) ClusteredBarOffsets(
        double halfWidth,
        int clusterOrdinal,
        int clusterCount,
        int overlapPercent = 0)
    {
        return ChartRenderPolicyPlanner.ResolveClusteredBarOffsets(
            halfWidth,
            clusterOrdinal,
            clusterCount,
            overlapPercent);
    }

    /// <summary>Returns true when this engine can lay out the given chart type.</summary>
    public static bool IsSupported(ChartType type) =>
        type is ChartType.Column
            or ChartType.StackedColumn
            or ChartType.PercentStackedColumn
            or ChartType.ThreeDColumn
            or ChartType.Bar
            or ChartType.StackedBar
            or ChartType.PercentStackedBar
            or ChartType.ThreeDBar
            or ChartType.Line
            or ChartType.ThreeDLine
            or ChartType.Area
            or ChartType.StackedArea
            or ChartType.PercentStackedArea
            or ChartType.ThreeDArea
            or ChartType.Scatter
            or ChartType.Bubble
            or ChartType.Radar
            or ChartType.Stock
            or ChartType.Pie
            or ChartType.ThreeDPie
            or ChartType.Doughnut
            or ChartType.PieOfPie
            or ChartType.BarOfPie
            or ChartType.Funnel
            or ChartType.Waterfall
            or ChartType.Histogram
            or ChartType.Pareto
            or ChartType.BoxAndWhisker
            or ChartType.Treemap
            or ChartType.Sunburst
            or ChartType.Surface
            or ChartType.ThreeDSurface;

    /// <summary>
    /// Lays out <paramref name="request"/> into a <see cref="ChartLayout"/>. Throws
    /// <see cref="NotSupportedException"/> for chart types this engine does not cover (check with
    /// <see cref="IsSupported"/> first).
    /// </summary>
    public static ChartLayout Layout(ChartLayoutRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        request = ApplySeriesDisplayOrder(request);
        request = ChartTitleLayout.ReserveAutomaticSpace(request);
        var layout = LayoutCore(request);
        if (ResolveAxisTitleGutters(request, layout) is { } gutters)
            layout = LayoutCore(request.WithAxisTitleGutters(gutters.Left, gutters.Right, gutters.Bottom, gutters.Top));

        return ChartManualLayoutApplier.ApplyDataLabelOffsets(request, AddLegendKeySpace(request.Chart, layout));
    }

    private static ChartLayoutRequest ApplySeriesDisplayOrder(ChartLayoutRequest request)
    {
        var series = ChartRenderPolicyPlanner.OrderSeriesForDisplay(request.Chart, request.Series);
        return ReferenceEquals(series, request.Series) ? request : request.WithSeries(series);
    }

    private static ChartLayout AddLegendKeySpace(ChartModel chart, ChartLayout layout)
    {
        if (layout.DataLabels.Count == 0)
            return layout;

        var labels = layout.DataLabels.ToArray();
        var changed = false;
        for (var i = 0; i < labels.Length; i++)
        {
            var box = labels[i];
            if (box.SeriesIndex < 0 || !ChartDataLabelTextPlanner.ShowLegendKey(chart, box.SeriesIndex, box.PointIndex))
                continue;

            var fontSize = box.FontSize ?? ChartDataLabelTextPlanner.ResolveFontSize(chart, box.SeriesIndex, box.PointIndex);
            var keyWidth = Math.Max(1, fontSize * 0.8);
            var gutter = keyWidth + (string.IsNullOrEmpty(box.Text) ? 0 : 3);
            var height = Math.Max(box.Bounds.Height, keyWidth);
            var left = box.Bounds.Left - gutter / 2;
            if (box.LeaderLinePoints is { Count: > 0 } leader)
            {
                // Keep outside labels clear of the leader while expanding away from the plot.
                left = leader[^1].X <= box.Anchor.X ? box.Bounds.Left : box.Bounds.Left - gutter;
            }
            var bounds = new LayoutRect(left, box.Anchor.Y - height / 2, box.Bounds.Width + gutter, height);
            labels[i] = box with { Bounds = bounds, Anchor = bounds.Center, LegendKeyWidth = gutter };
            changed = true;
        }

        return !changed ? layout : new ChartLayout
        {
            Type = layout.Type, PlotArea = layout.PlotArea, CategoryAxis = layout.CategoryAxis,
            ValueAxis = layout.ValueAxis, SecondaryValueAxis = layout.SecondaryValueAxis,
            Radar = layout.Radar, Series = layout.Series, Legend = layout.Legend,
            DeviationBars = layout.DeviationBars, StackedSeriesLines = layout.StackedSeriesLines,
            FreeLabels = layout.FreeLabels, SurfaceBands = layout.SurfaceBands, DataLabels = labels
        };
    }

    private const double AxisTitleGutterPadding = 10;
    // Includes the tick offset and a small allowance for text rasterization overhang.
    private const double AxisTickLabelGutter = 12;

    /// <summary>
    /// Axis titles and value-axis tick labels need room outside the plot. The host's plot rectangle leaves only a
    /// fixed margin, so once the axes (and their sides) are known a second layout pass shrinks the plot by the
    /// missing width or title band. Null when no gutter is needed or one was already reserved (a manual plot-area
    /// layout owns the plot rectangle and is never shrunk further).
    /// </summary>
    private static (double Left, double Right, double Bottom, double Top)? ResolveAxisTitleGutters(ChartLayoutRequest request, ChartLayout layout)
    {
        if (!request.ReserveLegendGutter || request.AxisTitleGutterLeft > 0 || request.AxisTitleGutterRight > 0 || request.AxisTitleGutterBottom > 0 || request.AxisTitleGutterTop > 0)
            return null;
        if (request.Chart.PlotAreaLayout is not null)
            return null;

        double left = 0, right = 0, bottom = 0, top = 0;
        foreach (var axis in new[] { layout.CategoryAxis, layout.ValueAxis, layout.SecondaryValueAxis })
        {
            if (axis is null || string.IsNullOrWhiteSpace(axis.Title))
                continue;

            var horizontal = axis.Side is AxisSide.Bottom or AxisSide.Top;
            // With a known chart height, horizontal titles and labels are reserved together below.
            if (horizontal && request.ChartHeight > 0)
                continue;
            var secondary = ReferenceEquals(axis, layout.SecondaryValueAxis);
            var fontSize = ChartAxisTitleStyle.FontSize(request.Chart, horizontal, secondary);
            var measured = request.TextMeasurer.Measure(axis.Title, null, fontSize, false, false);
            var rotation = ChartAxisTitleStyle.Rotation(request.Chart, horizontal, secondary) ?? (horizontal ? 0 : 90);
            var rotated = ChartAxisTitleStyle.RotatedSize(measured.Width, measured.Height, rotation);
            var band = (horizontal ? rotated.Height : rotated.Width) + AxisTitleGutterPadding;
            var verticalLabels = horizontal ? 0 : ChartAxisTitleStyle.VerticalLabelOutwardExtent(request.Chart, axis, request.TextMeasurer, secondary: secondary);
            switch (axis.Side)
            {
                case AxisSide.Left:
                    left = Math.Max(left, Math.Max(band, band + verticalLabels + 7 - Math.Max(0, request.PlotArea.X)));
                    break;
                case AxisSide.Right:
                    var rightMargin = request.ChartWidth > 0 ? Math.Max(0, request.ChartWidth - request.PlotArea.Right) : 0;
                    right = Math.Max(right, Math.Max(band, band + verticalLabels + 7 - rightMargin));
                    break;
                case AxisSide.Bottom:
                    bottom = Math.Max(bottom, band);
                    break;
                case AxisSide.Top when request.Chart.XAxisTitleLayout is null:
                    // A top category axis places its labels and title above the axis rule. Keep
                    // that title inside the chart by moving the plot down only by the amount that
                    // the caller's existing top inset does not already provide.
                    var labelFontSize = request.Chart.XAxisLabelFontSize > 0 ? request.Chart.XAxisLabelFontSize : 10;
                    var labelAngle = Math.Abs(axis.LabelAngle) * Math.PI / 180;
                    var labelOutwardExtent = request.Chart.ShowXAxisLabels
                        ? axis.Ticks
                            .Where(tick => !string.IsNullOrEmpty(tick.Label))
                            .Select(tick =>
                            {
                                var size = request.TextMeasurer.Measure(tick.Label, null, labelFontSize, false, false);
                                return (size.Width / 2 * Math.Abs(Math.Sin(labelAngle))) +
                                       (size.Height * Math.Abs(Math.Cos(labelAngle)));
                            })
                            .DefaultIfEmpty(0)
                            .Max()
                        : 0;
                    var titleHeight = rotated.Height;
                    var requiredTop = titleHeight + 4 + 1 + labelOutwardExtent + 4;
                    var availableTop = Math.Max(0, layout.PlotArea.Top);
                    top = Math.Max(top, Math.Max(0, requiredTop - availableTop));
                    break;
            }
        }

        if (request.ChartHeight > 0)
        {
            foreach (var axis in new[] { layout.CategoryAxis, layout.ValueAxis, layout.SecondaryValueAxis })
            {
                if (axis is null || axis.Side is not (AxisSide.Top or AxisSide.Bottom))
                    continue;

                var atTop = axis.Side == AxisSide.Top;
                var edge = atTop ? layout.PlotArea.Top : layout.PlotArea.Bottom;
                // An axis crossing inside the plot already has space on its outward side.
                if (Math.Abs(axis.LinePosition - edge) > 0.01)
                    continue;

                var secondary = ReferenceEquals(axis, layout.SecondaryValueAxis);
                var labelSize = ChartAxisLabelStyle.FontSize(request.Chart, horizontal: true, secondary);
                var angle = Math.Abs(axis.LabelAngle) * Math.PI / 180;
                var labelExtent = request.Chart.ShowXAxisLabels
                    ? axis.Ticks.Where(tick => !string.IsNullOrEmpty(tick.Label)).Select(tick =>
                    {
                        var size = request.TextMeasurer.Measure(tick.Label, null, labelSize, false, false);
                        // Rotated labels pivot around the center of the edge nearest the axis.
                        return size.Width / 2 * Math.Abs(Math.Sin(angle)) + size.Height * Math.Abs(Math.Cos(angle));
                    }).DefaultIfEmpty(0).Max()
                    : 0;
                var titleExtent = 0d;
                var manualTitle = secondary ? request.Chart.SecondaryAxisTitleLayout : request.Chart.XAxisTitleLayout;
                if (!string.IsNullOrWhiteSpace(axis.Title) && manualTitle is null)
                {
                    var titleSize = ChartAxisTitleStyle.FontSize(request.Chart, horizontal: true, secondary);
                    var title = request.TextMeasurer.Measure(axis.Title, null, titleSize, true, false);
                    var rotation = ChartAxisTitleStyle.Rotation(request.Chart, horizontal: true, secondary) ?? 0;
                    titleExtent = ChartAxisTitleStyle.RotatedSize(title.Width, title.Height, rotation).Height + 2;
                }

                var required = labelExtent + titleExtent;
                if (required <= 0)
                    continue;
                required += AxisTickLabelGutter;
                var available = atTop ? axis.LinePosition : request.ChartHeight - axis.LinePosition;
                var legendSide = atTop ? ChartLegendPosition.Top : ChartLegendPosition.Bottom;
                if (!request.Chart.LegendOverlay && layout.Legend.Position == legendSide)
                    available = atTop
                        ? axis.LinePosition - layout.Legend.Bounds.Bottom
                        : layout.Legend.Bounds.Top - axis.LinePosition;
                var extra = Math.Max(0, required - Math.Max(0, available));
                if (atTop)
                    top = Math.Max(top, extra);
                else
                    // Preserve the established title band even when the host already supplies
                    // a generous outer inset.
                    bottom = Math.Max(bottom, Math.Max(extra, titleExtent > 0 ? titleExtent + 8 : 0));
            }
        }

        // The Avalonia renderer paints value-axis labels just outside their axis line. The initial
        // chart inset usually covers short primary labels, but a long right-axis label (or a side
        // legend occupying that gutter) can otherwise be clipped or overlap the legend. Reserve
        // only the width that the host's existing outer margin does not already provide.
        if (request.ChartWidth > 0 && (request.Chart.ShowYAxisLabels || request.Chart.SecondaryAxisShowLabels == true))
        {
            var hasLeftLegend = layout.Legend.Position == ChartLegendPosition.Left && !request.Chart.LegendOverlay;
            var hasRightLegend = layout.Legend.Position == ChartLegendPosition.Right && !request.Chart.LegendOverlay;
            var availableLeft = hasLeftLegend ? 0 : Math.Max(0, request.PlotArea.X);
            var availableRight = hasRightLegend
                ? 0
                : Math.Max(0, request.ChartWidth - request.PlotArea.Right);

            foreach (var axis in new[] { layout.CategoryAxis, layout.ValueAxis, layout.SecondaryValueAxis })
            {
                if (axis is null || axis.Ticks.Count == 0 || axis.Side is not (AxisSide.Left or AxisSide.Right))
                    continue;

                var labelFontSize = ChartAxisLabelStyle.FontSize(
                    request.Chart, horizontal: false, secondary: ReferenceEquals(axis, layout.SecondaryValueAxis));
                var maxLabelWidth = axis.Ticks
                    .Where(tick => !string.IsNullOrEmpty(tick.Label))
                    .Select(tick =>
                    {
                        var size = request.TextMeasurer.Measure(tick.Label, null, labelFontSize, false, false);
                        var angle = Math.Abs(axis.LabelAngle) * Math.PI / 180;
                        return (size.Width * Math.Abs(Math.Cos(angle))) + (size.Height * Math.Abs(Math.Sin(angle)));
                    })
                    .DefaultIfEmpty(0)
                    .Max();
                var requiredGutter = maxLabelWidth + AxisTickLabelGutter;
                if (axis.Side == AxisSide.Left)
                    left = Math.Max(left, Math.Max(0, requiredGutter - availableLeft));
                else if (axis.Side == AxisSide.Right)
                    right = Math.Max(right, Math.Max(0, requiredGutter - availableRight));
            }
        }

        // Low/High labels sit at the plot edge even when the axis crosses elsewhere.
        // Reserve space on that edge using the same measurements as the renderer.
        foreach (var axis in new[] { layout.CategoryAxis, layout.ValueAxis, layout.SecondaryValueAxis })
        {
            if (axis is null || axis.Ticks.Count == 0)
                continue;
            var horizontal = axis.Side is AxisSide.Bottom or AxisSide.Top;
            var position = ChartAxisLabelPlacement.GetPosition(request.Chart, axis.Side, ReferenceEquals(axis, layout.SecondaryValueAxis));
            var categorySpacing = ReferenceEquals(axis, layout.CategoryAxis) &&
                request.Chart.Type is not (ChartType.Scatter or ChartType.Bubble);
            if (!ChartAxisLabelPlacement.ShowLabels(request.Chart, horizontal, ReferenceEquals(axis, layout.SecondaryValueAxis)))
                continue;
            if (position == ChartAxisTickLabelPosition.NextTo && axis.GroupLabels.Count == 0 &&
                (!categorySpacing || request.Chart.XAxisLabelOffset <= 100))
                continue;

            var side = ChartAxisLabelPlacement.ResolveSide(axis.Side, position);
            if (position == ChartAxisTickLabelPosition.NextTo)
            {
                var edge = side switch
                {
                    AxisSide.Bottom => layout.PlotArea.Bottom,
                    AxisSide.Top => layout.PlotArea.Top,
                    AxisSide.Left => layout.PlotArea.Left,
                    _ => layout.PlotArea.Right
                };
                if (Math.Abs(axis.LinePosition - edge) > 0.01)
                    continue;
            }
            var fontSize = ChartAxisLabelStyle.FontSize(request.Chart, horizontal, ReferenceEquals(axis, layout.SecondaryValueAxis));
            var angle = Math.Abs(axis.LabelAngle) * Math.PI / 180;
            var extent = axis.Ticks.Where(tick => !string.IsNullOrEmpty(tick.Label)).Select(tick =>
            {
                var size = request.TextMeasurer.Measure(tick.Label, null, fontSize, false, false);
                return horizontal
                    ? size.Width / 2 * Math.Abs(Math.Sin(angle)) + size.Height * Math.Abs(Math.Cos(angle))
                    : size.Width * Math.Abs(Math.Cos(angle)) + size.Height * Math.Abs(Math.Sin(angle));
            }).DefaultIfEmpty(0).Max();
            if (extent <= 0)
                continue;
            var extraGap = categorySpacing ? Math.Max(0, ChartAxisLabelPlacement.CategoryGap(fontSize, request.Chart.XAxisLabelOffset) - 5) : 0;
            var groupExtent = axis.GroupLabels.Select(label => label.OutwardOffset + label.Extent).DefaultIfEmpty(0).Max();
            var groupTitleSpace = groupExtent > 0 && !string.IsNullOrWhiteSpace(axis.Title) &&
                ChartAxisLabelPlacement.ResolveSide(axis.Side, position) == axis.Side
                ? ChartAxisTitleStyle.FontSize(request.Chart, horizontal, ReferenceEquals(axis, layout.SecondaryValueAxis)) * 1.5 + 8 : 4;
            var required = Math.Max(extent + AxisTickLabelGutter + extraGap, groupExtent + groupTitleSpace);
            ChartLegendPosition? legend = request.Chart.LegendOverlay ? null : layout.Legend.Position;
            switch (side)
            {
                case AxisSide.Left when request.ChartWidth > 0:
                    left = Math.Max(left, Math.Max(0, required - (legend == ChartLegendPosition.Left ? 0 : layout.PlotArea.Left)));
                    break;
                case AxisSide.Right when request.ChartWidth > 0:
                    right = Math.Max(right, Math.Max(0, required - (legend == ChartLegendPosition.Right ? 0 : request.ChartWidth - layout.PlotArea.Right)));
                    break;
                case AxisSide.Top when request.ChartHeight > 0:
                    top = Math.Max(top, Math.Max(0, required - (legend == ChartLegendPosition.Top ? layout.PlotArea.Top - layout.Legend.Bounds.Bottom : layout.PlotArea.Top)));
                    break;
                case AxisSide.Bottom when request.ChartHeight > 0:
                    bottom = Math.Max(bottom, Math.Max(0, required - (legend == ChartLegendPosition.Bottom ? layout.Legend.Bounds.Top - layout.PlotArea.Bottom : request.ChartHeight - layout.PlotArea.Bottom)));
                    break;
            }
        }

        return left > 0 || right > 0 || bottom > 0 || top > 0 ? (left, right, bottom, top) : null;
    }

    private static ChartLayout LayoutCore(ChartLayoutRequest request)
    {
        var chart = request.Chart;

        if (!IsSupported(chart.Type))
            throw new NotSupportedException($"Chart type '{chart.Type}' is not laid out by the portable engine.");

        return chart.Type switch
        {
            ChartType.Pie or ChartType.ThreeDPie or ChartType.Doughnut => LayoutPie(request),
            ChartType.PieOfPie or ChartType.BarOfPie => LayoutOfPie(request),
            ChartType.Bar or ChartType.StackedBar or ChartType.PercentStackedBar or ChartType.ThreeDBar => LayoutBar(request),
            ChartType.Scatter => LayoutScatter(request),
            ChartType.Bubble => LayoutBubble(request),
            ChartType.Radar => LayoutRadar(request),
            ChartType.Stock => LayoutStock(request),
            ChartType.Funnel => LayoutFunnel(request),
            ChartType.Waterfall => LayoutWaterfall(request),
            ChartType.Histogram => LayoutHistogram(request),
            ChartType.Pareto => LayoutPareto(request),
            ChartType.BoxAndWhisker => LayoutBoxAndWhisker(request),
            ChartType.Treemap => LayoutTreemap(request),
            ChartType.Sunburst => LayoutSunburst(request),
            ChartType.Surface or ChartType.ThreeDSurface => LayoutSurface(request),
            _ => LayoutColumnLineArea(request),
        };
    }

    /// <summary>
    /// Builds the value axis that runs along the bottom (X, for Bar/Scatter/Bubble) using a
    /// logarithmic scale when the chart requests it (<see cref="ChartModel.XAxisLogScale"/>) and the
    /// chart type supports a log X axis (<see cref="ChartTypeSupport.SupportsXAxisLogScale"/>);
    /// otherwise falls back to the normal linear axis.
    /// </summary>
    private static AxisScale CreateXValueAxis(ChartModel chart, double dataMin, double dataMax, PlotRect plot, AxisSide side, bool includeZeroBaseline = true, bool exactDataRange = false)
    {
        if (chart.XAxisLogScale && ChartTypeSupport.SupportsXAxisLogScale(chart.Type))
        {
            return AxisScale.CreateLogValueAxis(dataMin, dataMax, plot, side,
                chart.XAxisMinimum, chart.XAxisMaximum, chart.XAxisLogBase, chart.XAxisReverseOrder);
        }

        return AxisScale.CreateValueAxis(dataMin, dataMax, plot, side,
            chart.XAxisMinimum, chart.XAxisMaximum, chart.XAxisMajorUnit, reverseOrder: chart.XAxisReverseOrder,
            includeZeroBaseline: includeZeroBaseline, exactDataRange: exactDataRange);
    }

    /// <summary>
    /// Builds the value axis that runs along the left (Y, for Column/Line/Area/Scatter/Bubble) using
    /// a logarithmic scale when the chart requests it (<see cref="ChartModel.YAxisLogScale"/>) and the
    /// chart type supports a log Y axis (<see cref="ChartTypeSupport.SupportsYAxisLogScale"/>);
    /// otherwise falls back to the normal linear axis.
    /// </summary>
    private static AxisScale CreateYValueAxis(ChartModel chart, double dataMin, double dataMax, PlotRect plot, AxisSide side, bool includeZeroBaseline = true, bool exactDataRange = false)
    {
        if (chart.YAxisLogScale && ChartTypeSupport.SupportsYAxisLogScale(chart.Type))
        {
            return AxisScale.CreateLogValueAxis(dataMin, dataMax, plot, side,
                chart.YAxisMinimum, chart.YAxisMaximum, chart.YAxisLogBase, chart.YAxisReverseOrder);
        }

        return AxisScale.CreateValueAxis(dataMin, dataMax, plot, side,
            chart.YAxisMinimum, chart.YAxisMaximum, chart.YAxisMajorUnit, reverseOrder: chart.YAxisReverseOrder,
            includeZeroBaseline: includeZeroBaseline, exactDataRange: exactDataRange);
    }

    /// <summary>
    /// R135-render-chart-secondary-axis-scale: the portable (Avalonia in-app + PDF export) twin of the
    /// WPF renderer's secondary-axis fix in <c>ChartRenderer.Axes.cs</c> (<c>ApplyAxisBounds</c>).
    /// Builds the secondary value axis (combo charts, e.g. bar-primary + line-secondary) using its OWN
    /// Minimum/Maximum/major-unit/log-scale fields (<see cref="ChartModel.SecondaryAxisMinimum"/>/
    /// <see cref="ChartModel.SecondaryAxisMaximum"/>/<see cref="ChartModel.SecondaryAxisMajorUnit"/>/
    /// <see cref="ChartModel.SecondaryAxisLogScale"/>, round-tripped separately from the primary Y
    /// axis's fields by <c>XlsxChartAxisReader.ApplySecondaryAxisProperties</c>) -- previously the
    /// secondary axis was built with <see cref="AxisScale.CreateValueAxis"/> passing only the plotted
    /// secondary-series data range and no explicit bounds at all, so an authored fixed secondary scale
    /// (e.g. Excel's Format Axis &gt; secondary value axis Minimum/Maximum) was silently ignored and the
    /// axis always auto-fit to the data instead, misrepresenting the intended scale.
    /// </summary>
    private static bool SecondaryIsLogarithmic(ChartModel chart, bool horizontal) =>
        ChartTypeSupport.SupportsSecondaryAxis(chart.Type) &&
        (chart.SecondaryAxisLogScale ?? (horizontal ? chart.XAxisLogScale : chart.YAxisLogScale));

    private static AxisScale CreateSecondaryValueAxis(ChartModel chart, double dataMin, double dataMax, PlotRect plot, AxisSide side, bool exactDataRange = false)
    {
        var horizontal = side is AxisSide.Bottom or AxisSide.Top;
        var reverseOrder = chart.SecondaryAxisReverseOrder ?? (horizontal ? chart.XAxisReverseOrder : chart.YAxisReverseOrder);
        var logScale = chart.SecondaryAxisLogScale ?? (horizontal ? chart.XAxisLogScale : chart.YAxisLogScale);
        var logBase = chart.SecondaryAxisLogBase ?? (horizontal ? chart.XAxisLogBase : chart.YAxisLogBase);
        if (logScale && ChartTypeSupport.SupportsSecondaryAxis(chart.Type))
        {
            return AxisScale.CreateLogValueAxis(dataMin, dataMax, plot, side,
                chart.SecondaryAxisMinimum, chart.SecondaryAxisMaximum,
                logBase, reverseOrder);
        }

        return AxisScale.CreateValueAxis(dataMin, dataMax, plot, side,
            chart.SecondaryAxisMinimum, chart.SecondaryAxisMaximum, chart.SecondaryAxisMajorUnit,
            reverseOrder: reverseOrder, exactDataRange: exactDataRange);
    }

    /// <summary>
    /// R131-render-chart-date-category-axis: the portable (Avalonia in-app + PDF export) twin of the
    /// WPF renderer's <c>TryBuildDateCategoryAxis</c> (ChartRenderer.Axes.cs). When the category axis
    /// is marked as a date axis (<see cref="ChartModel.XAxisIsDateAxis"/>, OOXML's <c>&lt;c:dateAx&gt;</c>)
    /// and every category label parses as a date, returns one X position per category proportional to
    /// its actual date (day-granularity, via <see cref="DateTime.ToOADate"/> -- the same day-based
    /// scale OxyPlot's <c>DateTimeAxis.ToDouble</c> uses on the WPF side, so both shells plot at
    /// identical positions) instead of the plain 0,1,2… index every category axis used unconditionally
    /// before this fix. Returns false -- leaving every out parameter at its default -- whenever the
    /// chart isn't marked as a date axis, has no categories, or any single category fails to parse as a
    /// date, so callers fall back to exactly the previous evenly-spaced indexed category axis; this
    /// also means a plain (non-date) text category axis is completely unaffected by this method ever
    /// being called.
    /// </summary>
    private static bool TryBuildDateCategoryPositions(
        ChartModel chart,
        IReadOnlyList<string> categories,
        out double[] positions,
        out double minValue,
        out double maxValue,
        double[]? resolved = null)
    {
        if (chart.XAxisIsDateAxis && resolved is { Length: > 0 } && resolved.Length == categories.Count)
        {
            positions = resolved;
            minValue = resolved.Min();
            maxValue = resolved.Max();
            return true;
        }
        return ChartRenderPolicyPlanner.TryResolveDateCategoryPositions(
            chart, categories, out positions, out minValue, out maxValue);
    }

    /// <summary>
    /// Resolves the plot-space X position for category index <paramref name="index"/>: the
    /// date-proportional position from <paramref name="positions"/> when non-null (a date category
    /// axis -- see <see cref="TryBuildDateCategoryPositions"/>), otherwise the plain category index
    /// unchanged.
    /// </summary>
    private static double CategoryX(double[]? positions, int index) =>
        positions is not null && index >= 0 && index < positions.Length ? positions[index] : index;

    // Date coordinates are OLE days. Intraday charts need a smaller category slot so their
    // columns and plot padding remain proportional to the time span.
    private static double DateCategoryUnit(double[]? positions)
    {
        if (positions is not { Length: > 1 } || !positions.Any(value => value != Math.Truncate(value)))
            return 1;
        var sorted = positions.Distinct().Order().ToArray();
        var unit = 1d;
        for (var i = 1; i < sorted.Length; i++)
            if (sorted[i] > sorted[i - 1])
                unit = Math.Min(unit, sorted[i] - sorted[i - 1]);
        return unit;
    }

    private static (double Minimum, double Maximum) DateCategoryBounds(double[] positions, double minimum, double maximum)
    {
        var padding = DateCategoryUnit(positions) / 2;
        return (minimum - padding, maximum + padding);
    }

    /// <summary>Positions an axis on the perpendicular scale using its authored crossing.</summary>
    private static (AxisSide Side, double LinePosition) ApplyNumericAxisCrosses(
        AxisSide side, double linePosition, ChartAxisCrosses crosses, double? crossesAt,
        AxisScale perpendicularScale, PlotRect plot)
    {
        if (crosses == ChartAxisCrosses.Custom && crossesAt is { } value && double.IsFinite(value))
            return (side, perpendicularScale.Transform(Math.Clamp(value, perpendicularScale.Minimum, perpendicularScale.Maximum)));

        if (crosses is ChartAxisCrosses.Minimum or ChartAxisCrosses.Maximum)
        {
            var position = perpendicularScale.Transform(crosses == ChartAxisCrosses.Minimum
                ? perpendicularScale.Minimum : perpendicularScale.Maximum);
            var resolvedSide = side is AxisSide.Bottom or AxisSide.Top
                ? position <= (plot.Top + plot.Bottom) / 2 ? AxisSide.Top : AxisSide.Bottom
                : position <= (plot.Left + plot.Right) / 2 ? AxisSide.Left : AxisSide.Right;
            return (resolvedSide, position);
        }

        return (side, linePosition);
    }

    private static double? CategoryCrossingValue(double? crossesAt, bool dateAxis) =>
        crossesAt is { } value && !dateAxis ? value - 1 : crossesAt;

    // ---- Pie / Doughnut -------------------------------------------------------------------

    private static ChartLayout LayoutPie(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        var center = plot.ToRect().Center;
        var projection = chart.Type == ChartType.ThreeDPie ? ThreeDPieProjection.Fit(plot.ToRect(), chart.ThreeDView) : default;
        var outerRadius = chart.Type == ChartType.ThreeDPie ? projection.Radius : Math.Max(0, Math.Min(plot.Width, plot.Height) / 2);
        if (chart.Type == ChartType.ThreeDPie)
            center = projection.Center;

        // Excel's Doughnut chart draws every <c:ser> as its own concentric ring (series 0 innermost,
        // rising outward); a multi-series Pie/3D-Pie still shows only the first series as a single
        // ring (Excel silently ignores the rest). Both keep today's single-ring geometry unchanged
        // when there is exactly one series.
        var isDoughnut = chart.Type == ChartType.Doughnut;
        var ringSeries = isDoughnut ? request.Series : request.Series.Count > 0 ? [request.Series[0]] : [];

        var holeRadius = isDoughnut
            ? outerRadius * Math.Clamp(chart.DoughnutHoleSize, 0, 0.95)
            : 0;
        var ringCount = Math.Max(1, ringSeries.Count);
        var ringBandWidth = (outerRadius - holeRadius) / ringCount;

        var seriesLayouts = new List<SeriesLayout>(Math.Max(1, ringSeries.Count));
        var dataLabels = new List<DataLabelBox>();

        for (var ringIndex = 0; ringIndex < ringSeries.Count; ringIndex++)
        {
            var series = ringSeries[ringIndex];
            // Single-series case reproduces the original fixed outerRadius/innerRadius pair exactly
            // (ringIndex 0 of 1: inner = holeRadius, outer = outerRadius).
            var ringInnerRadius = holeRadius + (ringIndex * ringBandWidth);
            var ringOuterRadius = holeRadius + ((ringIndex + 1) * ringBandWidth);

            var values = new List<(int Index, double Value, string Label)>();
            var total = 0.0;
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (series.Values[i] is not { } v || v <= 0)
                    continue;
                var label = i < request.Categories.Count ? request.Categories[i] : "";
                values.Add((i, v, label));
                total += v;
            }

            var slices = new List<SeriesSlice>(values.Count);
            // Angles measured clockwise from 12 o'clock, starting at the chart's first-slice angle.
            var angle = chart.ResolveFirstSliceAngle();
            for (var s = 0; s < values.Count; s++)
            {
                var (index, value, label) = values[s];
                var fraction = total > 0 ? value / total : 0;
                var sweep = fraction * 360.0;

                var sliceCenter = center;
                // Honor BOTH the legacy scalar ExplodedSliceIndex (single-slice explosion) AND every
                // entry in ExplodedSlices (per-point <c:dPt>/<c:explosion> overrides), so a chart
                // where several slices are individually exploded renders ALL of them exploded rather
                // than collapsing to just one -- mirrors the WPF renderer's IsPieSliceExploded.
                var isExploded = ChartRenderPolicyPlanner.IsPieSliceExploded(chart, series.SeriesIndex, index);
                if (isExploded && chart.ExplodedSliceDistance > 0)
                {
                    var mid = angle + (sweep / 2);
                    var offset = ringOuterRadius * chart.ExplodedSliceDistance;
                    sliceCenter = PolarToPixel(center, mid, offset);
                    if (chart.Type == ChartType.ThreeDPie)
                        sliceCenter = sliceCenter with { Y = center.Y + (sliceCenter.Y - center.Y) * projection.VerticalScale };
                }

                var arc = new LayoutArc(sliceCenter, ringOuterRadius, ringInnerRadius, angle, sweep)
                {
                    VerticalScale = chart.Type == ChartType.ThreeDPie ? projection.VerticalScale : 1,
                    Depth = chart.Type == ChartType.ThreeDPie ? projection.Depth : 0
                };
                slices.Add(new SeriesSlice(index, value, fraction, label, arc));

                var cellLabel = FindRangeDataLabel(chart, series.SeriesIndex, index);
                if (cellLabel is not null)
                {
                    if (!string.IsNullOrEmpty(cellLabel.Text) && !IsRangeDataLabelDeleted(chart, series.SeriesIndex, index))
                        dataLabels.Add(BuildPieDataLabel(request, arc, series.SeriesIndex, index, cellLabel.Text));
                }
                else if (ChartDataLabelTextPlanner.ShouldRenderLabel(chart, series.SeriesIndex, index))
                {
                    var seriesFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == series.SeriesIndex);
                    var pointFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
                        format.SeriesIndex == series.SeriesIndex && format.PointIndex == index);
                    pointFormat = LiveChartDataLabelNumberFormatResolver.ResolvePointFormat(request, series.SeriesIndex, index, pointFormat);
                    var text = ChartDataLabelTextPlanner.FormatPieDataLabel(
                        chart, series.Name ?? "", label, value, fraction, seriesFormat, pointFormat);
                    if (!string.IsNullOrEmpty(text) || ChartDataLabelTextPlanner.ShowLegendKey(chart, series.SeriesIndex, index))
                        dataLabels.Add(BuildPieDataLabel(request, arc, series.SeriesIndex, index, text));
                }

                angle += sweep;
            }

            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = series.SeriesIndex,
                Name = series.Name,
                Kind = SeriesGeometryKind.PieSlices,
                Slices = slices,
            });
        }

        if (seriesLayouts.Count == 0)
        {
            // No series at all (empty chart): keep a single empty ring so consumers still see a
            // Series list shaped like every other pie/doughnut layout.
            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = 0,
                Kind = SeriesGeometryKind.PieSlices,
                Slices = [],
            });
        }

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            Series = seriesLayouts,
            Legend = legend,
            DataLabels = dataLabels,
        };
    }

    private static ChartLayout LayoutOfPie(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);
        var dataLabels = new List<DataLabelBox>();
        if (request.Series.Count == 0)
        {
            return new ChartLayout
            {
                Type = chart.Type,
                PlotArea = plot.ToRect(),
                Series = [new SeriesLayout { SeriesIndex = 0, Kind = SeriesGeometryKind.PieSlices, Slices = [] }],
                Legend = legend,
                DataLabels = dataLabels,
            };
        }

        // Like a plain pie, an of-pie chart plots only its first series.
        var series = request.Series[0];
        var points = new List<OfPiePoint>(series.Values.Count);
        for (var i = 0; i < series.Values.Count; i++)
        {
            if (series.Values[i] is { } v && v > 0)
                points.Add(new OfPiePoint(i, v, i < request.Categories.Count ? request.Categories[i] : ""));
        }

        var pointCount = Math.Max(series.Values.Count, request.Categories.Count);
        var geometry = OfPieLayoutPlanner.Plan(chart, points, pointCount, plot.ToRect(), series.SeriesIndex);
        foreach (var slice in geometry.Slices)
        {
            var cellLabel = FindRangeDataLabel(chart, series.SeriesIndex, slice.PointIndex);
            if (cellLabel is not null)
            {
                if (!string.IsNullOrEmpty(cellLabel.Text) && !IsRangeDataLabelDeleted(chart, series.SeriesIndex, slice.PointIndex))
                    dataLabels.Add(BuildPieDataLabel(request, slice.Arc, series.SeriesIndex, slice.PointIndex, cellLabel.Text));
                continue;
            }
            if (!ChartDataLabelTextPlanner.ShouldRenderLabel(chart, series.SeriesIndex, slice.PointIndex))
                continue;
            var seriesFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == series.SeriesIndex);
            var pointFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
                format.SeriesIndex == series.SeriesIndex && format.PointIndex == slice.PointIndex);
            pointFormat = LiveChartDataLabelNumberFormatResolver.ResolvePointFormat(request, series.SeriesIndex, slice.PointIndex, pointFormat);
            var text = ChartDataLabelTextPlanner.FormatPieDataLabel(
                chart, series.Name ?? "", slice.Label, slice.Value, slice.Fraction, seriesFormat, pointFormat);
            if (!string.IsNullOrEmpty(text) || ChartDataLabelTextPlanner.ShowLegendKey(chart, series.SeriesIndex, slice.PointIndex))
                dataLabels.Add(BuildPieDataLabel(request, slice.Arc, series.SeriesIndex, slice.PointIndex, text));
        }

        foreach (var bar in geometry.Bars)
        {
            var cellLabel = FindRangeDataLabel(chart, series.SeriesIndex, bar.PointIndex);
            if (cellLabel is not null)
            {
                if (string.IsNullOrEmpty(cellLabel.Text) || IsRangeDataLabelDeleted(chart, series.SeriesIndex, bar.PointIndex))
                    continue;
            }
            else if (!ChartDataLabelTextPlanner.ShouldRenderLabel(chart, series.SeriesIndex, bar.PointIndex))
                continue;
            var label = bar.PointIndex < request.Categories.Count ? request.Categories[bar.PointIndex] : "";
            var fraction = geometry.Fractions.TryGetValue(bar.PointIndex, out var f) ? f : 0;
            var seriesFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == series.SeriesIndex);
            var pointFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
                format.SeriesIndex == series.SeriesIndex && format.PointIndex == bar.PointIndex);
            pointFormat = LiveChartDataLabelNumberFormatResolver.ResolvePointFormat(request, series.SeriesIndex, bar.PointIndex, pointFormat);
            var text = cellLabel?.Text ?? ChartDataLabelTextPlanner.FormatPieDataLabel(
                chart, series.Name ?? "", label, bar.Value, fraction, seriesFormat, pointFormat);
            if (string.IsNullOrEmpty(text) && !ChartDataLabelTextPlanner.ShowLegendKey(chart, series.SeriesIndex, bar.PointIndex))
                continue;

            var anchor = bar.Rect.Center;
            var fontSize = ChartDataLabelTextPlanner.ResolveFontSize(chart, series.SeriesIndex, bar.PointIndex);
            var size = ChartDataLabelMeasure.Measure(request, text, series.SeriesIndex, bar.PointIndex, fontSize);
            dataLabels.Add(new DataLabelBox(series.SeriesIndex, bar.PointIndex, text, anchor, CenteredRect(anchor, size), fontSize));
        }

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            Series =
            [
                new SeriesLayout
                {
                    SeriesIndex = series.SeriesIndex,
                    Name = series.Name,
                    Kind = SeriesGeometryKind.PieSlices,
                    Slices = geometry.Slices,
                    SecondaryBars = geometry.Bars,
                    OfPieSeriesLines = geometry.SeriesLines,
                },
            ],
            Legend = legend,
            DataLabels = dataLabels,
        };
    }

    private static DataLabelBox BuildPieDataLabel(ChartLayoutRequest request, LayoutArc arc, int seriesIndex, int index, string text)
    {
        var chart = request.Chart;
        // Inside-end / center labels sit at a fraction of the radius; outside-end sits just past it.
        var position = ChartDataLabelTextPlanner.ResolvePosition(chart, seriesIndex, index);
        if (position == ChartDataLabelPosition.OutsideEnd)
            return BuildPieOutsideDataLabel(request, arc, seriesIndex, index, text);

        var radiusFraction = ChartRenderPolicyPlanner.ResolvePieLabelRadiusFraction(position);
        var labelRadius = arc.OuterRadius * radiusFraction;
        var anchor = arc.Project(arc.MidAngleDegrees, labelRadius);
        var fontSize = ChartDataLabelTextPlanner.ResolveFontSize(chart, seriesIndex, index);
        var size = ChartDataLabelMeasure.Measure(request, text, seriesIndex, index, fontSize);
        var bounds = CenteredRect(anchor, size);
        return new DataLabelBox(seriesIndex, index, text, anchor, bounds, fontSize);
    }

    private static DataLabelBox BuildPieOutsideDataLabel(
        ChartLayoutRequest request,
        LayoutArc arc,
        int seriesIndex,
        int index,
        string text)
    {
        // Match OxyPlot PieSeries' default outside-label ticks: radial 6 DIPs, horizontal 8 DIPs,
        // and 4 DIPs between the tick and text. TickDistance defaults to zero. The shared arc angle
        // is clockwise from 12 o'clock; OxyPlot's is from 3 o'clock, hence the -90 degree conversion.
        const double tickDistance = 0;
        const double radialTickLength = 6;
        const double horizontalTickLength = 8;
        const double labelGap = 4;
        var radians = (arc.MidAngleDegrees - 90) * Math.PI / 180;
        var side = Math.Sign(Math.Cos(radians));
        var tickStart = arc.Project(arc.MidAngleDegrees, arc.OuterRadius + tickDistance);
        var radialEnd = arc.Project(arc.MidAngleDegrees, arc.OuterRadius + tickDistance + radialTickLength);
        var horizontalEnd = new LayoutPoint(radialEnd.X + (horizontalTickLength * side), radialEnd.Y);
        var labelPosition = new LayoutPoint(horizontalEnd.X + (labelGap * side), horizontalEnd.Y);
        var fontSize = ChartDataLabelTextPlanner.ResolveFontSize(request.Chart, seriesIndex, index);
        var size = ChartDataLabelMeasure.Measure(request, text, seriesIndex, index, fontSize);
        var projected = RotatedDataLabelSize(request.Chart, size);
        var anchorX = labelPosition.X + (side * projected.Width / 2);
        var bounds = new LayoutRect(anchorX - size.Width / 2, labelPosition.Y - size.Height / 2, size.Width, size.Height);
        var anchor = new LayoutPoint(anchorX, labelPosition.Y);
        return new DataLabelBox(
            seriesIndex,
            index,
            text,
            anchor,
            bounds,
            fontSize,
            [tickStart, radialEnd, horizontalEnd]);
    }

    // ---- Column / Line / Area (shared category-X, value-Y layout) -------------------------

    private static ChartLayout LayoutColumnLineArea(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);
        var categoryCount = ResolveCategoryCount(request);

        // Stacked/100%-stacked column AND area both share the running-stack value range and category
        // axis; the two families differ only in the geometry builder chosen below (bars vs bands).
        // Stacked Line / 100% Stacked Line (ChartType.Line + LineGrouping) share the same stacked value
        // range; each series' line rides on the running total of the series below it.
        var isStackedLine = ChartTypeSupport.IsStackedLine(chart);
        var isStacked = chart.Type is ChartType.StackedColumn or ChartType.PercentStackedColumn
            or ChartType.StackedArea or ChartType.PercentStackedArea || isStackedLine;
        var isStackedArea = chart.Type is ChartType.StackedArea or ChartType.PercentStackedArea;
        var isPercent = chart.Type is ChartType.PercentStackedColumn or ChartType.PercentStackedArea
            || ChartTypeSupport.IsPercentStackedLine(chart);

        // R131-render-chart-date-category-axis (Avalonia/PDF twin of the WPF fix in
        // ChartRenderer.cs/ChartRenderer.Stacked.cs): when the category axis is marked as a date axis
        // (XAxisIsDateAxis, OOXML's <c:dateAx>) and every category label parses as a date, plot each
        // category at its actual proportional date position instead of the plain 0,1,2… index --
        // covers stacked AND non-stacked Column/Area/Line alike since this portable engine (unlike the
        // WPF renderer's separate ChartRenderer.Stacked.cs) shares one category scale for both. When
        // this fails (not a date axis, no categories, or any category isn't parseable) categoryPositions
        // stays null and every call site below falls back to its original index-based behavior
        // unchanged -- including the catMin/catMax formula, so a plain (non-date) category axis is
        // completely unaffected by this ever being attempted.
        var hasDateCategoryAxis = TryBuildDateCategoryPositions(chart, request.Categories, out var categoryPositions, out var dateMin, out var dateMax,
            request.CategoryDatePositions);

        // Category axis: points sit between tick marks (axis spans [-0.5, count-0.5]) for column charts,
        // for line charts by default and for area charts when authored; otherwise on the tick marks
        // ([0, count-1]). A trendline's Forward forecast appends extra category slots, like Excel.
        var isColumnFamily = chart.Type is ChartType.Column or ChartType.ThreeDColumn
            or ChartType.StackedColumn or ChartType.PercentStackedColumn;
        var betweenTicks = ChartRenderPolicyPlanner.CategoryAxisIsBetweenTicks(chart);
        var forecastSlots = hasDateCategoryAxis ? 0 : CategoryForecastSlots(request, betweenTicks);
        var dateBounds = hasDateCategoryAxis ? DateCategoryBounds(categoryPositions, dateMin, dateMax) : default;
        var (catMin, catMax) = hasDateCategoryAxis
            ? dateBounds
            : betweenTicks
                ? (-0.5, Math.Max(0.5, categoryCount - 0.5 + forecastSlots))
                : (0.0, (double)Math.Max(1, categoryCount - 1 + forecastSlots));
        var categoryScale = AxisScale.CreateIndexAxis(catMin, catMax, plot, AxisSide.Bottom, chart.XAxisReverseOrder);

        var useSecondary = WantsSecondaryAxis(request);
        bool IsSecondary(ChartSeriesData series) => ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, series.SeriesIndex);
        var primaryRequest = isStacked && useSecondary
            ? request.WithSeries(request.Series.Where(series => !IsSecondary(series)).ToArray()) : request;
        var secondaryRequest = isStacked && useSecondary
            ? request.WithSeries(request.Series.Where(IsSecondary).ToArray()) : null;
        Func<ChartSeriesData, bool>? primarySeries = useSecondary ? series => !IsSecondary(series) : null;

        var (dataMin, dataMax) = isStacked
            ? StackedValueRange(primaryRequest, categoryCount, isPercent, singleRunningTotal: isStackedLine || isStackedArea,
                positiveOnly: chart.YAxisLogScale && ChartTypeSupport.SupportsYAxisLogScale(chart.Type))
            : PlainValueRange(request, primarySeries, categoryPositions: categoryPositions,
                positiveOnly: chart.YAxisLogScale && ChartTypeSupport.SupportsYAxisLogScale(chart.Type));

        var valueScale = CreateYValueAxis(chart, dataMin, dataMax, plot, AxisSide.Left, exactDataRange: isPercent);
        var secondaryRange = secondaryRequest is not null
            ? StackedValueRange(secondaryRequest, categoryCount, isPercent, singleRunningTotal: isStackedLine || isStackedArea,
                positiveOnly: SecondaryIsLogarithmic(chart, horizontal: false))
            : useSecondary ? SecondaryValueRange(request, categoryPositions) : (Min: 0.0, Max: 1.0);
        var secondaryScale = useSecondary
            ? CreateSecondaryValueAxis(chart, secondaryRange.Min, secondaryRange.Max, plot, AxisSide.Right, exactDataRange: isPercent)
            : null;

        var seriesLayouts = new List<SeriesLayout>(request.Series.Count);
        var dataLabels = new List<DataLabelBox>();
        var baselineY = valueScale.Transform(Clamp0(valueScale));

        if (isStacked)
        {
            void LayoutGroup(ChartLayoutRequest group, AxisScale scale, bool secondary)
            {
                var groupLayouts = new List<SeriesLayout>();
                if (isStackedLine)
                    LayoutStackedLines(group, categoryCount, isPercent, categoryScale, scale, groupLayouts, dataLabels, categoryPositions);
                else if (isStackedArea)
                    LayoutStackedAreas(group, categoryCount, isPercent, categoryScale, scale, groupLayouts, dataLabels, categoryPositions);
                else
                    LayoutStackedColumns(group, categoryCount, isPercent, categoryScale, scale, groupLayouts, dataLabels, categoryPositions);
                seriesLayouts.AddRange(groupLayouts.Select(layout => layout with { UsesSecondaryAxis = secondary }));
            }

            LayoutGroup(primaryRequest, valueScale, false);
            if (secondaryRequest is not null && secondaryScale is not null)
                LayoutGroup(secondaryRequest, secondaryScale, true);
            var order = request.Series.Select((series, index) => (series.SeriesIndex, index)).ToDictionary(item => item.SeriesIndex, item => item.index);
            seriesLayouts.Sort((left, right) => order[left.SeriesIndex].CompareTo(order[right.SeriesIndex]));
        }
        else
        {
            // For clustered (non-stacked) Column/ThreeDColumn charts each series gets a disjoint
            // sub-slot within the category so the bars sit side by side rather than overdrawing
            // each other (mirroring WPF ClusteredBarOffsets). The cluster count is the number of
            // series that will be laid out as columns; the ordinal increments for each such series.
            // Series promoted to a combo line/scatter overlay (ComboLineSeriesIndexes /
            // ComboScatterSeriesIndexes) are drawn as a line/scatter instead and excluded from both
            // the clustered slot count and the clustered ordinal, mirroring the source renderer's
            // CountClusteredBarSeries.
            var isClusteredColumn = chart.Type is ChartType.Column or ChartType.ThreeDColumn;
            var clusteredColumnCount = isClusteredColumn
                ? ChartRenderPolicyPlanner.CountClusteredSeries(chart, request.Series.Select(s => s.SeriesIndex))
                : 0;
            var clusteredColumnOrdinal = 0;

            foreach (var series in request.Series)
            {
                var onSecondary = useSecondary && ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, series.SeriesIndex);
                var yScale = onSecondary ? secondaryScale! : valueScale;
                var baseY = yScale.Transform(Clamp0(yScale));
                SeriesLayout laid;
                if (ChartRenderPolicyPlanner.IsComboScatterSeries(chart, series.SeriesIndex))
                {
                    laid = LayoutComboScatterSeries(request, series, categoryScale, yScale, dataLabels, categoryPositions);
                }
                else if (ChartRenderPolicyPlanner.IsComboAreaSeries(chart, series.SeriesIndex))
                {
                    laid = LayoutAreaSeries(request, series, categoryScale, yScale, baseY, dataLabels, categoryPositions);
                }
                else if (ChartRenderPolicyPlanner.IsComboLineSeries(chart, series.SeriesIndex))
                {
                    laid = LayoutLineSeries(request, series, categoryScale, yScale, dataLabels, categoryPositions: categoryPositions);
                }
                else if (isClusteredColumn)
                {
                    laid = LayoutColumnSeries(request, series, categoryScale, yScale, baseY, dataLabels,
                        clusteredColumnOrdinal, clusteredColumnCount, categoryPositions);
                    clusteredColumnOrdinal++;
                }
                else
                {
                    laid = chart.Type switch
                    {
                        // Stacked/100%-stacked area are handled by LayoutStackedAreas above (true
                        // cumulative bands); only plain Area / 3-D Area reach this non-stacked path,
                        // which fills each band down to the flat zero baseline.
                        ChartType.Area or ChartType.ThreeDArea =>
                            LayoutAreaSeries(request, series, categoryScale, yScale, baseY, dataLabels, categoryPositions),
                        _ => LayoutLineSeries(request, series, categoryScale, yScale, dataLabels, categoryPositions: categoryPositions),
                    };
                }
                seriesLayouts.Add(laid with { UsesSecondaryAxis = onSecondary });
            }

            // Excel z-order for a column + area combo: the filled areas sit behind the columns/lines.
            if (chart.ComboAreaSeriesIndexes.Count > 0)
            {
                var areas = seriesLayouts.Where(l => ChartRenderPolicyPlanner.IsComboAreaSeries(chart, l.SeriesIndex)).ToList();
                if (areas.Count > 0)
                {
                    seriesLayouts.RemoveAll(l => ChartRenderPolicyPlanner.IsComboAreaSeries(chart, l.SeriesIndex));
                    seriesLayouts.InsertRange(0, areas);
                }
            }
        }

        AttachTrendline(request, seriesLayouts, x => categoryScale.Transform(x), valueScale, secondaryScale, useSecondary, categoryPositions, plot.ToRect());
        AttachErrorBars(request, seriesLayouts, x => categoryScale.Transform(x), valueScale, secondaryScale, useSecondary, categoryPositions);
        AddRangeDataLabels(request, dataLabels, seriesLayouts, valueScale, secondaryScale);

        // R131-render-chart-axis-crosses (Avalonia/PDF twin of the WPF fix in
        // ChartRenderer.Axes.cs ApplyAxisCrossesPosition): flip the physical side of whichever axis
        // sits Bottom/Left over to Top/Right when the chart explicitly requests "Axis crosses at
        // maximum" -- ChartAxisCrosses.AutoZero (the default for the overwhelming majority of charts)
        // and every other value are a deliberate no-op, so this cannot regress a chart that never
        // touched the setting.
        var (categorySide, categoryLine) = ApplyNumericAxisCrosses(
            chart.YAxisReverseOrder ? AxisSide.Top : AxisSide.Bottom,
            valueScale.Transform(Clamp0(valueScale)), chart.XAxisCrosses, chart.XAxisCrossesAt, valueScale, plot);
        var (valueSide, valueLine) = ApplyNumericAxisCrosses(
            chart.XAxisReverseOrder ? AxisSide.Right : AxisSide.Left,
            chart.XAxisReverseOrder ? plot.Right : plot.Left, chart.YAxisCrosses,
            CategoryCrossingValue(chart.YAxisCrossesAt, hasDateCategoryAxis), categoryScale, plot);
        var (secondarySide, secondaryLine) = ApplyNumericAxisCrosses(
            chart.XAxisReverseOrder ? AxisSide.Left : AxisSide.Right,
            chart.XAxisReverseOrder ? plot.Left : plot.Right, chart.SecondaryAxisCrosses ?? chart.YAxisCrosses,
            CategoryCrossingValue(chart.SecondaryAxisCrossesAt ?? chart.YAxisCrossesAt, hasDateCategoryAxis), categoryScale, plot);

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            CategoryAxis = BuildCategoryAxisLayout(request, categoryScale, categorySide, categoryLine, chart.XAxisLabelAngle, categoryPositions, plot.Width),
            ValueAxis = BuildValueAxisLayout(chart, valueScale, valueSide, valueLine, chart.YAxisNumberFormat, chart.YAxisNumberFormatCode, chart.YAxisLabelAngle),
            // R135-render-chart-secondary-axis-scale: the secondary axis has its OWN number format
            // (ChartModel.SecondaryAxisNumberFormat/Code) -- previously this passed the PRIMARY Y
            // axis's chart.YAxisNumberFormat/Code here, so the secondary axis's tick labels silently
            // inherited the primary axis's format instead of its own.
            SecondaryValueAxis = secondaryScale is null
                ? null
                : BuildValueAxisLayout(chart, secondaryScale, secondarySide, secondaryLine, chart.SecondaryAxisNumberFormat, chart.SecondaryAxisNumberFormatCode, chart.SecondaryAxisLabelAngle ?? chart.YAxisLabelAngle, secondary: true),
            Series = seriesLayouts,
            DeviationBars = LayoutDeviationBars(request, categoryScale, valueScale, categoryPositions),
            StackedSeriesLines = StackedSeriesLinePlanner.Build(chart, seriesLayouts, valueScale, horizontal: false, secondaryScale: secondaryScale),
            Legend = legend,
            DataLabels = dataLabels,
        };
    }

    private static IReadOnlyList<ChartDeviationBar> LayoutDeviationBars(
        ChartLayoutRequest request, AxisScale categoryScale, AxisScale valueScale, double[]? categoryPositions)
    {
        var chart = request.Chart;
        if (!chart.ShowUpDownBars || chart.Type is not (ChartType.Column or ChartType.ThreeDColumn))
            return [];

        var columns = request.Series.Where(series =>
            !ChartRenderPolicyPlanner.IsComboLineSeries(chart, series.SeriesIndex) &&
            !ChartRenderPolicyPlanner.IsComboScatterSeries(chart, series.SeriesIndex) &&
            !ChartRenderPolicyPlanner.IsComboAreaSeries(chart, series.SeriesIndex)).Take(2).ToArray();
        if (columns.Length < 2)
            return [];

        var halfWidth = (chart.UpDownBarGapWidth is { } gap
            ? Math.Clamp(0.5 * 100.0 / (100.0 + Math.Max(0, gap)), 0.03, 0.25)
            : 0.06) * DateCategoryUnit(categoryPositions);
        var upColor = chart.UpBarFillColor ?? new CellColor(0x70, 0xAD, 0x47);
        var downColor = chart.DownBarFillColor ?? new CellColor(0x44, 0x72, 0xC4);
        var first = columns[0].Values;
        var second = columns[1].Values;
        var bars = new List<ChartDeviationBar>();
        for (var i = 0; i < Math.Min(first.Count, second.Count); i++)
        {
            var a = first[i] ?? (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero ? 0 : (double?)null);
            var b = second[i] ?? (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero ? 0 : (double?)null);
            if (a is not { } initial || b is not { } final ||
                !double.IsFinite(initial) || !double.IsFinite(final) || initial == final)
                continue;

            var x = CategoryX(categoryPositions, i);
            var x0 = categoryScale.Transform(x - halfWidth);
            var x1 = categoryScale.Transform(x + halfWidth);
            var y0 = valueScale.Transform(initial);
            var y1 = valueScale.Transform(final);
            if (!double.IsFinite(x0) || !double.IsFinite(x1) || !double.IsFinite(y0) || !double.IsFinite(y1))
                continue;
            var rising = final > initial;
            bars.Add(new ChartDeviationBar(LayoutRect.FromCorners(x0, y0, x1, y1),
                rising ? upColor : downColor, rising));
        }

        return bars;
    }

    /// <summary>
    /// Places each Value From Cells annotation at its own series and point. Geometry already
    /// incorporates clustering, stacking, secondary axes and numeric X coordinates.
    /// </summary>
    private static void AddRangeDataLabels(
        ChartLayoutRequest request,
        List<DataLabelBox> dataLabels,
        IReadOnlyList<SeriesLayout> seriesLayouts,
        AxisScale? valueScale = null,
        AxisScale? secondaryScale = null,
        bool horizontal = false)
    {
        if (request.Chart.RangeDataLabels.Count == 0)
            return;

        var positions = new Dictionary<(int Series, int Point),
            (LayoutPoint End, LayoutPoint? Base, LayoutPoint? Center, double Direction, bool Stacked)>();
        foreach (var series in seriesLayouts)
        {
            var scale = series.UsesSecondaryAxis && secondaryScale is not null ? secondaryScale : valueScale;
            foreach (var bar in series.Bars)
            {
                var growsTowardScreenEnd = scale is null || scale.ScreenMax > scale.ScreenMin;
                var atScreenEnd = (bar.Value >= 0) == growsTowardScreenEnd;
                var position = horizontal
                    ? new LayoutPoint(atScreenEnd ? bar.Rect.Right : bar.Rect.Left, bar.Rect.Center.Y)
                    : new LayoutPoint(bar.Rect.Center.X, atScreenEnd ? bar.Rect.Bottom : bar.Rect.Top);
                var basePosition = horizontal
                    ? new LayoutPoint(atScreenEnd ? bar.Rect.Left : bar.Rect.Right, bar.Rect.Center.Y)
                    : new LayoutPoint(bar.Rect.Center.X, atScreenEnd ? bar.Rect.Top : bar.Rect.Bottom);
                var stacked = request.Chart.Type is ChartType.StackedColumn or ChartType.PercentStackedColumn
                    or ChartType.StackedBar or ChartType.PercentStackedBar;
                positions[(series.SeriesIndex, bar.PointIndex)] =
                    (position, basePosition, bar.Rect.Center, atScreenEnd ? 1 : -1, stacked);
            }
            foreach (var point in series.Points)
                positions[(series.SeriesIndex, point.PointIndex)] = (point.Position, null, null, 0, false);
            foreach (var bubble in series.Bubbles)
                positions[(series.SeriesIndex, bubble.PointIndex)] = (bubble.Center, null, null, 0, false);
        }

        var seen = new HashSet<(int Series, int Point)>();
        foreach (var label in request.Chart.RangeDataLabels)
        {
            var key = (label.SeriesIndex, label.PointIndex);
            if (!seen.Add(key) ||
                !positions.TryGetValue(key, out var geometry) ||
                !double.IsFinite(geometry.End.X) || !double.IsFinite(geometry.End.Y))
                continue;
            // A blank cell also replaces the ordinary numeric label.
            dataLabels.RemoveAll(existing => existing.SeriesIndex == key.SeriesIndex && existing.PointIndex == key.PointIndex);
            if (string.IsNullOrEmpty(label.Text))
                continue;
            if (IsRangeDataLabelDeleted(request.Chart, key.SeriesIndex, key.PointIndex))
                continue;
            var fontSize = ChartDataLabelTextPlanner.ResolveFontSize(request.Chart, key.SeriesIndex, key.PointIndex);
            var size = request.TextMeasurer.Measure(label.Text, null, fontSize, false, false);
            var position = PositionDataLabel(ChartDataLabelTextPlanner.ResolvePosition(request.Chart, key.SeriesIndex, key.PointIndex),
                size, geometry.End, geometry.Direction, geometry.Base, horizontal, geometry.Center, geometry.Stacked);
            dataLabels.Add(new DataLabelBox(label.SeriesIndex, label.PointIndex, label.Text,
                position, CenteredRect(position, size), fontSize));
        }
    }

    private static ChartRangeDataLabel? FindRangeDataLabel(ChartModel chart, int series, int point) =>
        chart.RangeDataLabels.FirstOrDefault(label => label.SeriesIndex == series && label.PointIndex == point);

    private static bool IsRangeDataLabelDeleted(ChartModel chart, int series, int point)
    {
        var seriesFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == series);
        var pointFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
            format.SeriesIndex == series && format.PointIndex == point);
        return pointFormat?.IsDeleted == true ||
            (seriesFormat?.IsDeleted == true && pointFormat?.IsDeleted != false && string.IsNullOrEmpty(pointFormat?.CustomTextXml));
    }

    private static SeriesLayout LayoutColumnSeries(
        ChartLayoutRequest request,
        ChartSeriesData series,
        AxisScale categoryScale,
        AxisScale valueScale,
        double baselineY,
        List<DataLabelBox> dataLabels,
        int clusterOrdinal = 0,
        int clusterCount = 1,
        double[]? categoryPositions = null)
    {
        var chart = request.Chart;
        var bars = new List<SeriesBar>();
        // Compute the disjoint sub-slot for this series within the category slot.
        // With one series (clusterCount=1) the bar fills the full slot (no change).
        // With N series each occupies a 1/N sub-slot positioned at ordinal*subWidth,
        // mirroring WPF ClusteredBarOffsets so multi-series bars sit side by side.
        var halfWidth = ClusteredBarHalfWidth(chart) * DateCategoryUnit(categoryPositions);
        var (clusterLeft, clusterRight) = ClusteredBarOffsets(halfWidth, clusterOrdinal, clusterCount, EffectiveBarOverlap(chart));
        for (var i = 0; i < series.Values.Count; i++)
        {
            double v;
            if (series.Values[i] is { } actual)
                v = actual;
            else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero)
                v = 0;
            else
                continue;
            if (!double.IsFinite(v) || (valueScale.IsLogarithmic && v <= 0))
                continue;

            // Mirrors WPF RectangleBarItem(x + clusterLeft, min(0,v), x + clusterRight, max(0,v))
            // where x is the date-proportional position (R131-render-chart-date-category-axis) when
            // this is a date category axis, otherwise the plain category index i unchanged.
            var x = CategoryX(categoryPositions, i);
            var x0 = categoryScale.Transform(x + clusterLeft);
            var x1 = categoryScale.Transform(x + clusterRight);
            var yLow = valueScale.Transform(Math.Min(0, v));
            var yHigh = valueScale.Transform(Math.Max(0, v));
            var rect = LayoutRect.FromCorners(x0, yLow, x1, yHigh);
            bars.Add(new SeriesBar(i, v, rect));

            AddCartesianDataLabel(
                request,
                dataLabels,
                series,
                i,
                v,
                new LayoutPoint(rect.Center.X, valueScale.Transform(v)),
                valueScale,
                outsideDirection: v >= 0 ? -1 : 1,
                insideBaseAnchor: new LayoutPoint(rect.Center.X, valueScale.Transform(0)),
                centerAnchor: rect.Center);
        }

        return new SeriesLayout
        {
            SeriesIndex = series.SeriesIndex,
            Name = series.Name,
            Kind = SeriesGeometryKind.Columns,
            Bars = bars,
            AreaBaseline = baselineY,
        };
    }

    private static void LayoutStackedColumns(
        ChartLayoutRequest request,
        int categoryCount,
        bool isPercent,
        AxisScale categoryScale,
        AxisScale valueScale,
        List<SeriesLayout> seriesLayouts,
        List<DataLabelBox> dataLabels,
        double[]? categoryPositions = null)
    {
        var chart = request.Chart;
        var (posTotals, negTotals) = StackedTotals(request, categoryCount);
        var posBases = new double[categoryCount];
        var negBases = new double[categoryCount];
        var half = StackedBarHalfWidth(chart) * DateCategoryUnit(categoryPositions);

        foreach (var series in request.Series)
        {
            if (ChartRenderPolicyPlanner.IsComboScatterSeries(chart, series.SeriesIndex))
            {
                seriesLayouts.Add(LayoutComboScatterSeries(request, series, categoryScale, valueScale, dataLabels, categoryPositions));
                continue;
            }
            // A series promoted to a combo line overlay is drawn as a line over the stack instead
            // of a stacked segment, and does not participate in the running stack totals (mirrors
            // WPF BuildStackedColumnModel, which `continue`s before touching positiveBases/negativeBases).
            if (ChartRenderPolicyPlanner.IsComboLineSeries(chart, series.SeriesIndex))
            {
                seriesLayouts.Add(LayoutLineSeries(request, series, categoryScale, valueScale, dataLabels, categoryPositions: categoryPositions));
                continue;
            }

            var bars = new List<SeriesBar>();
            for (var i = 0; i < series.Values.Count && i < categoryCount; i++)
            {
                if (series.Values[i] is not { } raw || !double.IsFinite(raw))
                    continue;

                var v = isPercent ? NormalizePercent(raw, i, posTotals, negTotals) : raw;
                var start = v >= 0 ? posBases[i] : negBases[i];
                var end = start + v;
                if (v >= 0) posBases[i] = end; else negBases[i] = end;
                if (!double.IsFinite(end) || (valueScale.IsLogarithmic && end <= 0))
                    continue;

                // R131-render-chart-date-category-axis (WPF-family gap): x is the date-proportional
                // position when this is a date category axis, otherwise the plain category index i
                // unchanged -- mirrors the WPF renderer's stacked-column date-axis fix in
                // ChartRenderer.Stacked.cs.
                var x = CategoryX(categoryPositions, i);
                var x0 = categoryScale.Transform(x - half);
                var x1 = categoryScale.Transform(x + half);
                var yStart = valueScale.Transform(start);
                var yEnd = valueScale.Transform(end);
                var segment = LayoutRect.FromCorners(x0, yStart, x1, yEnd);
                bars.Add(new SeriesBar(i, raw, segment));
                // Excel labels a stacked segment at its centre (the default, and the only position besides
                // inside end/base) -- the segment, not the running total, owns the label.
                var startAnchor = new LayoutPoint(segment.Center.X, yStart);
                var endAnchor = new LayoutPoint(segment.Center.X, yEnd);
                var labelDirection = Math.Sign(yEnd - yStart);
                AddCartesianDataLabel(
                    request,
                    dataLabels,
                    series,
                    i,
                    raw,
                    endAnchor,
                    valueScale,
                    valueAxisPosition: end,
                    outsideDirection: labelDirection,
                    insideBaseAnchor: startAnchor,
                    centerAnchor: segment.Center,
                    bestFitCenters: true,
                    percentageFraction: isPercent ? v / 100 : null);

            }

            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = series.SeriesIndex,
                Name = series.Name,
                Kind = SeriesGeometryKind.Columns,
                Bars = bars,
            });
        }
    }

    /// <summary>
    /// Lays out Stacked Area / 100%-Stacked Area as one filled band per series, each riding on the
    /// cumulative baseline of the bands below it — the area-family analogue of
    /// <see cref="LayoutStackedColumns"/> and a mirror of the WPF renderer's <c>BuildStackedAreaModel</c>.
    /// Each band's top polyline is emitted as <see cref="SeriesLayout.Points"/> and its bottom (the
    /// running stack base) as <see cref="SeriesLayout.BaselinePoints"/>, so an area-fill consumer fills
    /// exactly the ribbon this series contributes (a true variable per-category baseline) instead of the
    /// old stopgap that dropped every band to the flat zero line. For <paramref name="isPercent"/> each
    /// category's stack is normalized to 100% via the same per-category totals
    /// (<see cref="StackedTotals"/>/<see cref="NormalizePercent"/>) the stacked column/bar path uses.
    /// A blank/non-numeric cell contributes 0 so the band stays continuous and the layers above keep a
    /// well-defined baseline (Excel stacks a blank area point as zero), matching WPF. A series promoted
    /// to a combo line overlay is drawn as a line over the stack and does not participate in the running
    /// totals (same as <see cref="LayoutStackedColumns"/>).
    /// </summary>
    private static void LayoutStackedAreas(
        ChartLayoutRequest request,
        int categoryCount,
        bool isPercent,
        AxisScale categoryScale,
        AxisScale valueScale,
        List<SeriesLayout> seriesLayouts,
        List<DataLabelBox> dataLabels,
        double[]? categoryPositions = null)
    {
        var chart = request.Chart;
        var (posTotals, negTotals) = StackedTotals(request, categoryCount);
        var bases = new double[categoryCount];
        // Fallback zero-line baseline (only consulted if a consumer ignores BaselinePoints); the real
        // per-category bottom is carried in each band's BaselinePoints.
        var baselineY = valueScale.Transform(Clamp0(valueScale));

        foreach (var series in request.Series)
        {
            if (ChartRenderPolicyPlanner.IsComboScatterSeries(chart, series.SeriesIndex))
            {
                seriesLayouts.Add(LayoutComboScatterSeries(request, series, categoryScale, valueScale, dataLabels, categoryPositions));
                continue;
            }
            // A series promoted to a combo line overlay is drawn as a line over the stack instead of a
            // stacked band, and does not participate in the running stack totals (mirrors
            // LayoutStackedColumns / WPF BuildStackedAreaModel, which `continue` before touching bases).
            // Its own data labels still ride over the stack (WPF calls AddLineDataLabelAnnotations), so
            // the real dataLabels list is threaded through — unlike the stacked bands, which emit none.
            if (ChartRenderPolicyPlanner.IsComboLineSeries(chart, series.SeriesIndex))
            {
                seriesLayouts.Add(LayoutLineSeries(request, series, categoryScale, valueScale, dataLabels, categoryPositions: categoryPositions));
                continue;
            }

            var topPoints = new List<SeriesPoint>(categoryCount);
            var bottomPoints = new List<SeriesPoint>(categoryCount);
            for (var i = 0; i < categoryCount; i++)
            {
                // Blank/non-numeric ⇒ 0 so the band is continuous and higher layers keep a defined base.
                var hasValue = i < series.Values.Count && series.Values[i] is { } value && double.IsFinite(value);
                var raw = hasValue ? series.Values[i]!.Value : 0;
                var display = isPercent ? NormalizeRunningPercent(raw, i, posTotals, negTotals) : raw;
                // Excel stacks areas as one running total: a negative value pulls the band's top
                // below the band underneath instead of starting a separate negative stack.
                var start = bases[i];
                var end = start + display;
                bases[i] = end;

                // R131-render-chart-date-category-axis (WPF-family gap): the band's top/bottom X
                // position uses the date-proportional position when this is a date category axis,
                // mirroring the WPF renderer's stacked-area date-axis fix in ChartRenderer.Stacked.cs.
                var catX = CategoryX(categoryPositions, i);
                var x = categoryScale.Transform(catX);
                var top = new LayoutPoint(x, valueScale.IsLogarithmic && end <= 0
                    ? double.NaN : valueScale.Transform(end));
                topPoints.Add(new SeriesPoint(i, i, end, top));
                bottomPoints.Add(new SeriesPoint(i, i, start, new LayoutPoint(x, valueScale.Transform(start))));

                if (hasValue && double.IsFinite(top.Y))
                {
                    AddCartesianDataLabel(request, dataLabels, series, i, raw, top, valueScale,
                        valueAxisPosition: end, percentageFraction: isPercent ? display / 100 : null);
                }
            }

            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = series.SeriesIndex,
                Name = series.Name,
                Kind = SeriesGeometryKind.Area,
                Points = topPoints,
                BaselinePoints = bottomPoints,
                AreaBaseline = baselineY,
            });
        }
    }

    /// <summary>
    /// Lays out Stacked Line / 100% Stacked Line: each series is a line through the running per-category
    /// total of itself and every series before it (positives and negatives stacked separately, the
    /// same totals the stacked column/area paths use), normalized to 100% per category for
    /// <paramref name="isPercent"/>. Excel labels a stacked line point with the series' own value, not
    /// the cumulative height, so data labels carry the raw value at the stacked position. A blank cell
    /// adds nothing to the stack; the series gaps, spans, or plots zero according to the blank mode. A
    /// series promoted to a combo line overlay is drawn unstacked, like the other stacked layouts.
    /// </summary>
    private static void LayoutStackedLines(
        ChartLayoutRequest request,
        int categoryCount,
        bool isPercent,
        AxisScale categoryScale,
        AxisScale valueScale,
        List<SeriesLayout> seriesLayouts,
        List<DataLabelBox> dataLabels,
        double[]? categoryPositions = null)
    {
        var chart = request.Chart;
        var (posTotals, negTotals) = StackedTotals(request, categoryCount);
        var bases = new double[categoryCount];

        foreach (var series in request.Series)
        {
            if (ChartRenderPolicyPlanner.IsComboLineSeries(chart, series.SeriesIndex))
            {
                seriesLayouts.Add(LayoutLineSeries(request, series, categoryScale, valueScale, dataLabels, categoryPositions: categoryPositions));
                continue;
            }

            var points = new List<SeriesPoint>(categoryCount);
            for (var i = 0; i < categoryCount && i < series.Values.Count; i++)
            {
                var x = categoryScale.Transform(CategoryX(categoryPositions, i));
                double raw;
                if (series.Values[i] is { } actual && double.IsFinite(actual))
                {
                    raw = actual;
                }
                else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero)
                {
                    raw = 0;
                }
                else
                {
                    if (chart.BlankDisplayMode != ChartBlankDisplayMode.Span)
                        points.Add(new SeriesPoint(i, i, double.NaN, new LayoutPoint(x, valueScale.Transform(double.NaN))));
                    continue;
                }

                var display = isPercent ? NormalizeRunningPercent(raw, i, posTotals, negTotals) : raw;
                var stacked = bases[i] + display;
                bases[i] = stacked;

                if (valueScale.IsLogarithmic && stacked <= 0)
                {
                    if (chart.BlankDisplayMode != ChartBlankDisplayMode.Span)
                        points.Add(new SeriesPoint(i, i, double.NaN, new LayoutPoint(x, double.NaN)));
                    continue;
                }
                var pos = new LayoutPoint(x, valueScale.Transform(stacked));
                points.Add(new SeriesPoint(i, i, stacked, pos));
                AddCartesianDataLabel(request, dataLabels, series, i, raw, pos, valueScale,
                    valueAxisPosition: stacked, percentageFraction: isPercent ? display / 100 : null);
            }

            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = series.SeriesIndex,
                Name = series.Name,
                Kind = SeriesGeometryKind.Line,
                Points = points,
                CurvePoints = ChartStylePlanner.IsSeriesSmooth(chart, series.SeriesIndex)
                    ? ChartCurveSmoother.Smooth(points)
                    : [],
            });
        }
    }

    private static SeriesLayout LayoutLineSeries(
        ChartLayoutRequest request,
        ChartSeriesData series,
        AxisScale categoryScale,
        AxisScale valueScale,
        List<DataLabelBox> dataLabels,
        bool emitGapBreakPoint = true,
        double[]? categoryPositions = null,
        bool omitBlankPoints = false)
    {
        var chart = request.Chart;
        var points = new List<SeriesPoint>();
        for (var i = 0; i < series.Values.Count; i++)
        {
            // R131-render-chart-date-category-axis: x is the date-proportional position when this is
            // a date category axis, otherwise the plain category index i unchanged.
            var x = CategoryX(categoryPositions, i);
            double v;
            if (series.Values[i] is { } actual && double.IsFinite(actual) &&
                (!valueScale.IsLogarithmic || actual > 0))
            {
                v = actual;
            }
            else if (omitBlankPoints)
            {
                continue;
            }
            else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero)
            {
                v = 0;
            }
            else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Span)
            {
                // A missing point is omitted so the stroke connects its neighboring values.
                // Keep the original category indexes on the remaining points.
                continue;
            }
            else if (emitGapBreakPoint)
            {
                // Gap: emit an explicit NaN-valued point (mirrors the WPF renderer's
                // `DataPoint(i, double.NaN)` in ChartRenderer.SeriesFormatting.cs) so a NaN-aware
                // line/area renderer breaks the connecting geometry at this index, instead of
                // silently omitting the index — an omitted index lets the line/area jump straight
                // across the gap (round-29 finding R29-chart-render-pixel-deep-2). No data label
                // for a blank point.
                var gapPos = new LayoutPoint(categoryScale.Transform(x), valueScale.Transform(double.NaN));
                points.Add(new SeriesPoint(i, i, double.NaN, gapPos));
                continue;
            }
            else
            {
                // Gap, but this call is for a marker-only overlay (combo scatter): Excel never
                // draws a marker for a blank cell regardless of BlankDisplayMode, so the point is
                // omitted rather than given a NaN placeholder (see LayoutComboScatterSeries).
                continue;
            }

            if (valueScale.IsLogarithmic && v <= 0)
                continue;
            var pos = new LayoutPoint(categoryScale.Transform(x), valueScale.Transform(v));
            points.Add(new SeriesPoint(i, i, v, pos));
            AddCartesianDataLabel(request, dataLabels, series, i, v, pos, valueScale);
        }

        return new SeriesLayout
        {
            SeriesIndex = series.SeriesIndex,
            Name = series.Name,
            Kind = SeriesGeometryKind.Line,
            Points = points,
            LineDepthOffset = chart.Type == ChartType.ThreeDLine
                ? ThreeDAreaProjection.DepthOffset(request.PlotArea.ToRect(), chart.ThreeDView)
                : default,
            CurvePoints = emitGapBreakPoint && ChartStylePlanner.IsSeriesSmooth(chart, series.SeriesIndex)
                ? ChartCurveSmoother.Smooth(points)
                : [],
        };
    }

    // Combo scatter overlay: same category-index x positions as the line overlay, but rendered as
    // unconnected markers (ScatterPoints), mirroring the source renderer's IsComboScatterSeries path
    // (a ScatterSeries with circle markers, no connecting line). Blanks are always omitted here
    // (emitGapBreakPoint: false) — unlike a connected line, a marker-only overlay has no line to
    // break, and the WPF reference renderer's combo-scatter path never plots a point for a blank
    // cell regardless of BlankDisplayMode (see ChartRenderer.cs's IsComboScatterSeries branch).
    private static SeriesLayout LayoutComboScatterSeries(
        ChartLayoutRequest request,
        ChartSeriesData series,
        AxisScale categoryScale,
        AxisScale valueScale,
        List<DataLabelBox> dataLabels,
        double[]? categoryPositions = null)
    {
        var line = LayoutLineSeries(request, series, categoryScale, valueScale, dataLabels,
            emitGapBreakPoint: false, categoryPositions: categoryPositions, omitBlankPoints: true);
        return new SeriesLayout
        {
            SeriesIndex = series.SeriesIndex,
            Name = series.Name,
            Kind = SeriesGeometryKind.ScatterPoints,
            Points = line.Points,
        };
    }

    private static SeriesLayout LayoutAreaSeries(
        ChartLayoutRequest request,
        ChartSeriesData series,
        AxisScale categoryScale,
        AxisScale valueScale,
        double baselineY,
        List<DataLabelBox> dataLabels,
        double[]? categoryPositions = null)
    {
        var line = LayoutLineSeries(request, series, categoryScale, valueScale, dataLabels, categoryPositions: categoryPositions);
        return new SeriesLayout
        {
            SeriesIndex = series.SeriesIndex,
            Name = series.Name,
            Kind = SeriesGeometryKind.Area,
            Points = line.Points,
            AreaDepthOffset = request.Chart.Type == ChartType.ThreeDArea
                ? ThreeDAreaProjection.DepthOffset(request.PlotArea.ToRect(), request.Chart.ThreeDView)
                : default,
            AreaBaseline = baselineY,
        };
    }

    // ---- Bar (category-Y, value-X) --------------------------------------------------------

    private static ChartLayout LayoutBar(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);
        var categoryCount = ResolveCategoryCount(request);
        var isStacked = chart.Type is ChartType.StackedBar or ChartType.PercentStackedBar;
        var isPercent = chart.Type == ChartType.PercentStackedBar;

        var hasDateAxis = TryBuildDateCategoryPositions(chart, request.Categories, out var dates, out var dateMin, out var dateMax,
            request.CategoryDatePositions);
        var categoryPositions = hasDateAxis ? dates : null;
        var forecastSlots = hasDateAxis ? 0 : CategoryForecastSlots(request, betweenTicks: true);
        var categoryBounds = hasDateAxis
            ? DateCategoryBounds(dates, dateMin, dateMax)
            : (-0.5, Math.Max(0.5, categoryCount - 0.5 + forecastSlots));
        var categoryScale = AxisScale.CreateIndexAxis(categoryBounds.Item1, categoryBounds.Item2, plot, AxisSide.Left, chart.YAxisReverseOrder);
        var categoryUnit = DateCategoryUnit(categoryPositions);

        var useSecondary = WantsSecondaryAxis(request);
        bool IsSecondary(ChartSeriesData series) => ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, series.SeriesIndex);
        var primaryRequest = isStacked && useSecondary
            ? request.WithSeries(request.Series.Where(series => !IsSecondary(series)).ToArray()) : request;
        var secondaryRequest = isStacked && useSecondary
            ? request.WithSeries(request.Series.Where(IsSecondary).ToArray()) : null;
        var (dataMin, dataMax) = isStacked
            ? StackedValueRange(primaryRequest, categoryCount, isPercent,
                positiveOnly: chart.XAxisLogScale && ChartTypeSupport.SupportsXAxisLogScale(chart.Type))
            : PlainValueRange(request, include: useSecondary ? series => !IsSecondary(series) : null, swapTrendAxes: true, categoryPositions: categoryPositions,
                positiveOnly: chart.XAxisLogScale && ChartTypeSupport.SupportsXAxisLogScale(chart.Type));
        var valueScale = CreateXValueAxis(chart, dataMin, dataMax, plot, AxisSide.Bottom, exactDataRange: isPercent);

        var secondaryRange = secondaryRequest is not null
            ? StackedValueRange(secondaryRequest, categoryCount, isPercent,
                positiveOnly: SecondaryIsLogarithmic(chart, horizontal: true))
            : useSecondary ? PlainValueRange(request, IsSecondary, swapTrendAxes: true, categoryPositions: categoryPositions,
                positiveOnly: SecondaryIsLogarithmic(chart, horizontal: true)) : (Min: 0.0, Max: 1.0);
        var secondaryScale = useSecondary
            ? CreateSecondaryValueAxis(chart, secondaryRange.Min, secondaryRange.Max, plot, AxisSide.Top, exactDataRange: isPercent)
            : null;

        var seriesLayouts = new List<SeriesLayout>(request.Series.Count);
        var dataLabels = new List<DataLabelBox>();
        var (primaryPosTotals, primaryNegTotals) = isStacked ? StackedTotals(primaryRequest, categoryCount) : ([], []);
        var (secondaryPosTotals, secondaryNegTotals) = secondaryRequest is not null ? StackedTotals(secondaryRequest, categoryCount) : ([], []);
        var secondaryPosBases = new double[categoryCount];
        var secondaryNegBases = new double[categoryCount];
        var posBases = new double[categoryCount];
        var negBases = new double[categoryCount];
        var baselineX = valueScale.Transform(Clamp0(valueScale));

        // For clustered (non-stacked) Bar/ThreeDBar each series gets a disjoint sub-slot within
        // the category so the bars sit side by side rather than overdrawing each other, mirroring
        // WPF ClusteredBarOffsets. Stacked bars keep the full slot (half=StackedBarHalfWidth, which
        // also honors the chart's Gap Width setting like the clustered path does).
        var clusteredBarCount = isStacked ? 0 : request.Series.Count;
        var clusteredBarOrdinal = 0;
        var stackedHalfWidth = isStacked ? StackedBarHalfWidth(chart) * categoryUnit : 0;

        foreach (var series in request.Series)
        {
            var onSecondary = useSecondary && IsSecondary(series);
            var seriesScale = onSecondary ? secondaryScale! : valueScale;
            var posTotals = onSecondary ? secondaryPosTotals : primaryPosTotals;
            var negTotals = onSecondary ? secondaryNegTotals : primaryNegTotals;
            var activePosBases = onSecondary ? secondaryPosBases : posBases;
            var activeNegBases = onSecondary ? secondaryNegBases : negBases;
            var bars = new List<SeriesBar>();

            // Determine the y-slot offsets (category axis) for this series.
            double ySlotLeft, ySlotRight;
            if (isStacked)
            {
                ySlotLeft  = -stackedHalfWidth;
                ySlotRight =  stackedHalfWidth;
            }
            else
            {
                var barHalfWidth = ClusteredBarHalfWidth(chart) * categoryUnit;
                (ySlotLeft, ySlotRight) = ClusteredBarOffsets(barHalfWidth, clusteredBarOrdinal, clusteredBarCount, EffectiveBarOverlap(chart));
                clusteredBarOrdinal++;
            }

            for (var i = 0; i < series.Values.Count && i < categoryCount; i++)
            {
                double raw;
                if (series.Values[i] is { } actual)
                    raw = actual;
                else if (!isStacked && chart.BlankDisplayMode == ChartBlankDisplayMode.Zero)
                    raw = 0;
                else
                    continue;

                if (!double.IsFinite(raw) || (!isStacked && seriesScale.IsLogarithmic && raw <= 0))
                    continue;

                double x0;
                double x1;
                double valueAxisPosition;
                double valueStartValue;
                double valueEndValue;
                if (isStacked)
                {
                    var v = isPercent ? NormalizePercent(raw, i, posTotals, negTotals) : raw;
                    var start = v >= 0 ? activePosBases[i] : activeNegBases[i];
                    var end = start + v;
                    valueStartValue = start;
                    valueEndValue = end;
                    x0 = seriesScale.Transform(start);
                    x1 = seriesScale.Transform(end);
                    valueAxisPosition = end;
                    if (v >= 0) activePosBases[i] = end; else activeNegBases[i] = end;
                    if (!double.IsFinite(end) || (seriesScale.IsLogarithmic && end <= 0))
                        continue;
                }
                else
                {
                    valueStartValue = 0;
                    valueEndValue = raw;
                    x0 = seriesScale.Transform(Math.Min(0, raw));
                    x1 = seriesScale.Transform(Math.Max(0, raw));
                    valueAxisPosition = raw;
                }

                var category = CategoryX(categoryPositions, i);
                var y0 = categoryScale.Transform(category + ySlotLeft);
                var y1 = categoryScale.Transform(category + ySlotRight);
                var rect = LayoutRect.FromCorners(x0, y0, x1, y1);
                bars.Add(new SeriesBar(i, raw, rect));

                var valueStart = seriesScale.Transform(valueStartValue);
                var valueEnd = seriesScale.Transform(valueEndValue);
                var labelDirection = Math.Sign(valueEnd - valueStart);

                AddCartesianDataLabel(
                    request,
                    dataLabels,
                    series,
                    i,
                    raw,
                    new LayoutPoint(valueEnd, rect.Center.Y),
                    seriesScale,
                    valueAxisPosition: valueAxisPosition,
                    outsideDirection: labelDirection,
                    insideBaseAnchor: new LayoutPoint(valueStart, rect.Center.Y),
                    valueAxisHorizontal: true,
                    centerAnchor: rect.Center,
                    bestFitCenters: isStacked,
                    percentageFraction: isPercent ? (valueEndValue - valueStartValue) / 100 : null);
            }

            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = series.SeriesIndex,
                Name = series.Name,
                UsesSecondaryAxis = onSecondary,
                Kind = SeriesGeometryKind.Bars,
                Bars = bars,
                AreaBaseline = baselineX,
            });
        }

        AddRangeDataLabels(request, dataLabels, seriesLayouts, valueScale, secondaryScale, horizontal: true);

        // F7: the WPF renderer honors ShowLinearTrendline for horizontal Bar charts too
        // (swapTrendlineAxes: true); attach the trendline here so every renderer draws it for
        // Bar/StackedBar/PercentStackedBar/ThreeDBar.
        AttachBarTrendline(request, seriesLayouts, categoryScale, valueScale, plot.ToRect(), categoryPositions, secondaryScale);
        AttachBarErrorBars(request, seriesLayouts, categoryScale, valueScale, categoryPositions, secondaryScale);

        // R131-render-chart-axis-crosses (Avalonia/PDF twin of the WPF fix in
        // ChartRenderer.Axes.cs ApplyAxisCrossesPosition): the category axis physically sits Left ->
        // YAxisCrosses; the value axis physically sits Bottom -> XAxisCrosses. See the
        // ApplyAxisCrosses doc comment for why ChartAxisCrosses.AutoZero (the default) is a no-op.
        var (categorySide, categoryLine) = ApplyNumericAxisCrosses(
            chart.XAxisReverseOrder ? AxisSide.Right : AxisSide.Left, baselineX,
            chart.YAxisCrosses, chart.YAxisCrossesAt, valueScale, plot);
        var (valueSide, valueLine) = ApplyNumericAxisCrosses(
            chart.YAxisReverseOrder ? AxisSide.Top : AxisSide.Bottom,
            chart.YAxisReverseOrder ? plot.Top : plot.Bottom, chart.XAxisCrosses,
            CategoryCrossingValue(chart.XAxisCrossesAt, hasDateAxis), categoryScale, plot);

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            CategoryAxis = BuildCategoryAxisLayout(request, categoryScale, categorySide, categoryLine, chart.YAxisLabelAngle,
                categoryPositions, availableLabelSpan: plot.Height),
            ValueAxis = BuildValueAxisLayout(chart, valueScale, valueSide, valueLine, chart.XAxisNumberFormat, chart.XAxisNumberFormatCode, chart.XAxisLabelAngle),
            SecondaryValueAxis = secondaryScale is null ? null :
                BuildValueAxisLayout(chart, secondaryScale, AxisSide.Top, plot.Top,
                    chart.SecondaryAxisNumberFormat, chart.SecondaryAxisNumberFormatCode,
                    chart.SecondaryAxisLabelAngle ?? chart.XAxisLabelAngle, secondary: true),
            Series = seriesLayouts,
            StackedSeriesLines = StackedSeriesLinePlanner.Build(chart, seriesLayouts, valueScale, horizontal: true, secondaryScale: secondaryScale),
            Legend = legend,
            DataLabels = dataLabels,
        };
    }

    // ---- Scatter --------------------------------------------------------------------------

    private static ChartLayout LayoutScatter(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        var (xMin, xMax) = ScatterRange(request, useX: true, positiveOnly: chart.XAxisLogScale);
        var useSecondary = WantsSecondaryAxis(request);
        bool IsSecondary(ChartSeriesData series) => ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, series.SeriesIndex);
        var (yMin, yMax) = ScatterRange(request, useX: false, include: useSecondary ? series => !IsSecondary(series) : null,
            positiveOnly: chart.YAxisLogScale);

        // Scatter has no zero-anchored geometry (just plotted points), so both axes auto-fit tight
        // to the actual data extents rather than being forced to include zero -- matching the WPF
        // renderer's plain LinearAxis (no Minimum/Maximum override) for ChartType.Scatter.
        var xScale = CreateXValueAxis(chart, xMin, xMax, plot, AxisSide.Bottom);
        var yScale = CreateYValueAxis(chart, yMin, yMax, plot, AxisSide.Left);
        var secondaryRange = useSecondary ? ScatterRange(request, useX: false, include: IsSecondary,
            positiveOnly: SecondaryIsLogarithmic(chart, horizontal: false)) : (Min: 0.0, Max: 1.0);
        var secondaryScale = useSecondary
            ? CreateSecondaryValueAxis(chart, secondaryRange.Min, secondaryRange.Max, plot, AxisSide.Right)
            : null;

        var seriesLayouts = new List<SeriesLayout>(request.Series.Count);
        var dataLabels = new List<DataLabelBox>();
        foreach (var series in request.Series)
        {
            var onSecondary = useSecondary && IsSecondary(series);
            var seriesScale = onSecondary ? secondaryScale! : yScale;
            var points = new List<SeriesPoint>();
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (!TryGetPlottedScatterPoint(chart, series, i, out var x, out var y))
                    continue;
                var pos = new LayoutPoint(xScale.Transform(x), seriesScale.Transform(y));
                points.Add(new SeriesPoint(i, x, y, pos));
                AddCartesianDataLabel(request, dataLabels, series, i, y, pos, seriesScale);
            }

            var connect = ChartStylePlanner.ScatterConnectsPoints(chart, series.SeriesIndex);
            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = series.SeriesIndex,
                Name = series.Name,
                UsesSecondaryAxis = onSecondary,
                Kind = SeriesGeometryKind.ScatterPoints,
                Points = points,
                ConnectPoints = connect,
                CurvePoints = connect && ChartStylePlanner.IsSeriesSmooth(chart, series.SeriesIndex)
                    ? ChartCurveSmoother.Smooth(points)
                    : [],
            });
        }

        AddRangeDataLabels(request, dataLabels, seriesLayouts, yScale, secondaryScale);
        AttachScatterTrendline(request, seriesLayouts, xScale, yScale, plot.ToRect(), secondaryScale);
        AttachScatterErrorBars(request, seriesLayouts, xScale, yScale, secondaryScale);

        var (xSide, xLine) = ApplyNumericAxisCrosses(
            chart.YAxisReverseOrder ? AxisSide.Top : AxisSide.Bottom,
            chart.YAxisReverseOrder ? plot.Top : plot.Bottom, chart.XAxisCrosses, chart.XAxisCrossesAt, yScale, plot);
        var (ySide, yLine) = ApplyNumericAxisCrosses(
            chart.XAxisReverseOrder ? AxisSide.Right : AxisSide.Left,
            chart.XAxisReverseOrder ? plot.Right : plot.Left, chart.YAxisCrosses, chart.YAxisCrossesAt, xScale, plot);

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            CategoryAxis = BuildValueAxisLayout(chart, xScale, xSide, xLine, chart.XAxisNumberFormat, chart.XAxisNumberFormatCode, chart.XAxisLabelAngle),
            ValueAxis = BuildValueAxisLayout(chart, yScale, ySide, yLine, chart.YAxisNumberFormat, chart.YAxisNumberFormatCode, chart.YAxisLabelAngle),
            SecondaryValueAxis = secondaryScale is null ? null :
                BuildValueAxisLayout(chart, secondaryScale, AxisSide.Right, plot.Right,
                    chart.SecondaryAxisNumberFormat, chart.SecondaryAxisNumberFormatCode,
                    chart.SecondaryAxisLabelAngle ?? chart.YAxisLabelAngle, secondary: true),
            Series = seriesLayouts,
            Legend = legend,
            DataLabels = dataLabels,
        };
    }

    // ---- Bubble ---------------------------------------------------------------------------

    private static ChartLayout LayoutBubble(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        var (xMin, xMax) = ScatterRange(request, useX: true, positiveOnly: chart.XAxisLogScale);
        var (yMin, yMax) = ScatterRange(request, useX: false, positiveOnly: chart.YAxisLogScale);

        // Bubble has no zero-anchored geometry either (bubble radius encodes size, not a baseline
        // offset), so both axes auto-fit tight to the actual data extents, matching Scatter.
        var xScale = CreateXValueAxis(chart, xMin, xMax, plot, AxisSide.Bottom);
        var yScale = CreateYValueAxis(chart, yMin, yMax, plot, AxisSide.Left);

        var maxSize = MaxBubbleSize(request);
        var scale = Math.Max(0, chart.BubbleScale) / 100.0;

        var seriesLayouts = new List<SeriesLayout>(request.Series.Count);
        var dataLabels = new List<DataLabelBox>();
        foreach (var series in request.Series)
        {
            var bubbles = new List<SeriesBubble>();
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (!TryGetBubblePoint(series, i, chart.ShowNegativeBubbles, out var x, out var y, out var rawSize) ||
                    !IsPlottableOnLogAxes(chart, series.SeriesIndex, x, y))
                    continue;

                var center = new LayoutPoint(xScale.Transform(x), yScale.Transform(y));
                var radius = ChartRenderPolicyPlanner.ResolveBubbleRadius(
                    Math.Abs(rawSize),
                    maxSize,
                    chart.BubbleSizeRepresents) * scale;
                bubbles.Add(new SeriesBubble(i, x, y, rawSize, center, radius));
                AddCartesianDataLabel(request, dataLabels, series, i, y, center, yScale);
            }

            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = series.SeriesIndex,
                Name = series.Name,
                Kind = SeriesGeometryKind.Bubbles,
                Bubbles = bubbles,
            });
        }

        AddRangeDataLabels(request, dataLabels, seriesLayouts);
        AttachScatterTrendline(request, seriesLayouts, xScale, yScale, plot.ToRect());
        AttachScatterErrorBars(request, seriesLayouts, xScale, yScale);

        var (xSide, xLine) = ApplyNumericAxisCrosses(
            chart.YAxisReverseOrder ? AxisSide.Top : AxisSide.Bottom,
            chart.YAxisReverseOrder ? plot.Top : plot.Bottom, chart.XAxisCrosses, chart.XAxisCrossesAt, yScale, plot);
        var (ySide, yLine) = ApplyNumericAxisCrosses(
            chart.XAxisReverseOrder ? AxisSide.Right : AxisSide.Left,
            chart.XAxisReverseOrder ? plot.Right : plot.Left, chart.YAxisCrosses, chart.YAxisCrossesAt, xScale, plot);

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            CategoryAxis = BuildValueAxisLayout(chart, xScale, xSide, xLine, chart.XAxisNumberFormat, chart.XAxisNumberFormatCode, chart.XAxisLabelAngle),
            ValueAxis = BuildValueAxisLayout(chart, yScale, ySide, yLine, chart.YAxisNumberFormat, chart.YAxisNumberFormatCode, chart.YAxisLabelAngle),
            Series = seriesLayouts,
            Legend = legend,
            DataLabels = dataLabels,
        };
    }

    private static double MaxBubbleSize(ChartLayoutRequest request)
    {
        var max = 0.0;
        foreach (var series in request.Series)
        {
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (TryGetBubblePoint(series, i, request.Chart.ShowNegativeBubbles, out _, out _, out var size))
                    max = Math.Max(max, Math.Abs(size));
            }
        }

        return max;
    }

    // ---- Radar ----------------------------------------------------------------------------

    private const int RadarMaxIntervals = 5;
    private const double RadarLabelMargin = 24;

    private static ChartLayout LayoutRadar(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);
        var categoryCount = ResolveCategoryCount(request);
        var spokeCount = Math.Max(1, categoryCount);

        // Radius axis runs from zero (center) out to the data maximum. Mirrors the source renderer's
        // MagnitudeAxis (minimum pinned at zero).
        var (_, dataMax) = PlainValueRange(request);
        var auto = ExcelAxisAutoScale.Compute(0, Math.Max(dataMax, 0), RadarMaxIntervals);
        var valueMax = chart.YAxisMaximum ?? Math.Max(auto.Maximum, 0);
        if (valueMax <= 0)
            valueMax = 1;
        var majorUnit = chart.YAxisMajorUnit ?? auto.MajorUnit;

        var center = plot.ToRect().Center;
        // Keep the usual inset for short labels, then reduce the radius when a category
        // label would extend beyond the plot. The renderers anchor labels outside each spoke.
        var outerRadius = Math.Max(0, (Math.Min(plot.Width, plot.Height) / 2) - RadarLabelMargin);
        if (!chart.HideXAxis && chart.ShowXAxisLabels)
        {
            for (var i = 0; i < Math.Min(spokeCount, request.Categories.Count); i++)
            {
                var label = request.Categories[i];
                if (string.IsNullOrEmpty(label))
                    continue;

                var size = request.TextMeasurer.Measure(label, null, ChartAxisLabelStyle.FontSize(chart, horizontal: true), false, false);
                var angle = i * 2 * Math.PI / spokeCount;
                var (sin, cos) = Math.SinCos(angle);
                // Label bounds relative to the center at radius zero, using the same
                // outward alignment as the Avalonia and PDF radar renderers.
                var rotated = RadarLabelPlacement.RotatedSize(size, chart.XAxisLabelAngle);
                var centerX = 10 * sin + sin * size.Width / 2;
                var centerY = -10 * cos - cos * size.Height / 2;
                var left = centerX - rotated.Width / 2;
                var right = centerX + rotated.Width / 2;
                var top = centerY - rotated.Height / 2;
                var bottom = centerY + rotated.Height / 2;
                if (sin > 1e-8)
                    outerRadius = Math.Min(outerRadius, (plot.Width / 2 - right) / sin);
                else if (sin < -1e-8)
                    outerRadius = Math.Min(outerRadius, (-plot.Width / 2 - left) / sin);
                if (cos > 1e-8)
                    outerRadius = Math.Min(outerRadius, (-plot.Height / 2 - top) / -cos);
                else if (cos < -1e-8)
                    outerRadius = Math.Min(outerRadius, (plot.Height / 2 - bottom) / -cos);
            }
            // Extremely long labels are moved inward by the renderers. Preserve a usable
            // plot even when the requested outward placement cannot fit.
            var minimumRadius = Math.Max(0, Math.Min(plot.Width, plot.Height) / 2 - RadarLabelMargin) / 2;
            outerRadius = Math.Max(minimumRadius, outerRadius);
        }
        var rings = new List<RadarRing>();
        if (majorUnit > 0)
        {
            for (var value = majorUnit; value < valueMax + (majorUnit * 1e-9); value += majorUnit)
                rings.Add(new RadarRing(value, outerRadius * Math.Clamp(value / valueMax, 0, 1)));
        }

        // Angle per category, clockwise from 12 o'clock (the source renderer starts the angle axis at
        // the top and steps a full turn across the categories).
        var spokes = new List<RadarSpoke>(spokeCount);
        for (var i = 0; i < spokeCount; i++)
        {
            var angle = i * 360.0 / spokeCount;
            spokes.Add(new RadarSpoke(i, angle, PolarToPixel(center, angle, outerRadius)));
        }

        var seriesLayouts = new List<SeriesLayout>(request.Series.Count);
        foreach (var series in request.Series)
        {
            var points = new List<SeriesPoint>();
            for (var i = 0; i < series.Values.Count && i < spokeCount; i++)
            {
                if (series.Values[i] is not { } v)
                    continue;
                var angle = i * 360.0 / spokeCount;
                var radius = outerRadius * Math.Clamp(v / valueMax, 0, 1);
                points.Add(new SeriesPoint(i, i, v, PolarToPixel(center, angle, radius)));
            }

            // Close the polyline back to the first vertex (matching the source renderer's loop).
            if (points.Count > 1)
                points.Add(points[0] with { PointIndex = points.Count });

            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = series.SeriesIndex,
                Name = series.Name,
                Kind = SeriesGeometryKind.RadarPolyline,
                Points = points,
                CurvePoints = ChartStylePlanner.IsSeriesSmooth(chart, series.SeriesIndex)
                    ? ChartCurveSmoother.Smooth(points)
                    : [],
            });
        }

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            Radar = new RadarLayout
            {
                Center = center,
                PlotBounds = plot.ToRect(),
                OuterRadius = outerRadius,
                Spokes = spokes,
                ValueMaximum = valueMax,
                Rings = rings,
                CategoryLabels = request.Categories,
                Filled = chart.RadarFilled == true,
            },
            Series = seriesLayouts,
            Legend = legend,
        };
    }

    // ---- Stock ----------------------------------------------------------------------------

    private static ChartLayout LayoutStock(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);
        var stock = request.Series.FirstOrDefault();
        var categoryCount = Math.Max(ResolveCategoryCount(request), stock?.VolumeValues?.Count ?? 0);
        var hasDateAxis = TryBuildStockDateAxisPositions(
            request.Categories,
            out var datePositions,
            out var dateMinimum,
            out var dateMaximum,
            out var dateLabels,
            request.CategoryDatePositions);
        var (categoryMinimum, categoryMaximum) = hasDateAxis
            ? DateCategoryBounds(datePositions, dateMinimum, dateMaximum)
            : (-0.5, Math.Max(0.5, categoryCount - 0.5));
        var categoryScale = AxisScale.CreateIndexAxis(categoryMinimum, categoryMaximum, plot, AxisSide.Bottom, chart.XAxisReverseOrder);
        var (dataMin, dataMax) = StockValueRange(request, hasDateAxis ? Math.Min(categoryCount, datePositions.Length) : categoryCount);
        var volumeValues = stock?.VolumeValues;
        var plottedVolumeCount = Math.Min(volumeValues?.Count ?? 0,
            hasDateAxis ? Math.Min(categoryCount, datePositions.Length) : categoryCount);
        var hasVolume = volumeValues?.Take(plottedVolumeCount)
            .Any(value => value is { } number && double.IsFinite(number)) == true;
        AxisScale? secondaryValueScale = hasVolume
            ? CreateSecondaryValueAxis(chart, dataMin, dataMax, plot, AxisSide.Right)
            : null;
        var volumeRange = hasVolume ? StockVolumeRange(volumeValues!, plottedVolumeCount) : (Min: dataMin, Max: dataMax);
        var valueScale = AxisScale.CreateValueAxis(
            volumeRange.Min,
            volumeRange.Max,
            plot,
            AxisSide.Left,
            chart.YAxisMinimum,
            chart.YAxisMaximum,
            chart.YAxisMajorUnit,
            reverseOrder: chart.YAxisReverseOrder);

        var seriesLayouts = new List<SeriesLayout>(request.Series.Count + (hasVolume ? 1 : 0));
        if (hasVolume && stock is not null)
        {
            var volumeHalfWidth = 0.2 * DateCategoryUnit(hasDateAxis ? datePositions : null);
            var baselineY = valueScale.Transform(0);
            var bars = new List<SeriesBar>(volumeValues!.Count);
            for (var index = 0; index < plottedVolumeCount; index++)
            {
                if (hasDateAxis && index >= datePositions.Length)
                    break;
                if (volumeValues[index] is not { } volume || !double.IsFinite(volume))
                    continue;

                var x = hasDateAxis ? datePositions[index] : index;
                var x0 = categoryScale.Transform(x - volumeHalfWidth);
                var x1 = categoryScale.Transform(x + volumeHalfWidth);
                var y0 = valueScale.Transform(Math.Min(0, volume));
                var y1 = valueScale.Transform(Math.Max(0, volume));
                bars.Add(new SeriesBar(index, volume, LayoutRect.FromCorners(x0, y0, x1, y1)));
            }

            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = 0,
                Name = "Volume",
                Kind = SeriesGeometryKind.Columns,
                Bars = bars,
                AreaBaseline = baselineY,
                IsStockVolumeSeries = true,
            });
        }

        foreach (var series in request.Series)
        {
            var elements = new List<StockElement>();
            var highs = series.HighValues;
            var lows = series.LowValues;
            if (highs is null || lows is null)
            {
                seriesLayouts.Add(new SeriesLayout
                {
                    SeriesIndex = series.SeriesIndex,
                    Name = series.Name,
                    Kind = SeriesGeometryKind.StockBars,
                    StockElements = elements,
                });
                continue;
            }

            for (var i = 0; i < series.Values.Count && i < categoryCount; i++)
            {
                if (hasDateAxis && i >= datePositions.Length)
                    break;
                if (!TryGetStockPoint(series, i, out var high, out var low, out var close, out var openValue))
                    continue;

                var open = openValue ?? close;
                var xValue = hasDateAxis ? datePositions[i] : i;
                var x = categoryScale.Transform(xValue);
                var priceScale = secondaryValueScale ?? valueScale;
                elements.Add(new StockElement(
                    i, x,
                    priceScale.Transform(high), priceScale.Transform(low),
                    priceScale.Transform(open), priceScale.Transform(close),
                    open, high, low, close, openValue.HasValue));
            }

            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = series.SeriesIndex,
                Name = series.Name,
                Kind = SeriesGeometryKind.StockBars,
                StockElements = elements,
            });
        }

        var (stockCategorySide, stockCategoryLine) = ApplyNumericAxisCrosses(
            chart.YAxisReverseOrder ? AxisSide.Top : AxisSide.Bottom,
            chart.YAxisReverseOrder ? plot.Top : plot.Bottom,
            chart.XAxisCrosses, chart.XAxisCrossesAt, valueScale, plot);
        var (stockValueSide, stockValueLine) = ApplyNumericAxisCrosses(
            chart.XAxisReverseOrder ? AxisSide.Right : AxisSide.Left,
            chart.XAxisReverseOrder ? plot.Right : plot.Left, chart.YAxisCrosses,
            CategoryCrossingValue(chart.YAxisCrossesAt, hasDateAxis), categoryScale, plot);
        var (stockSecondarySide, stockSecondaryLine) = ApplyNumericAxisCrosses(
            chart.XAxisReverseOrder ? AxisSide.Left : AxisSide.Right,
            chart.XAxisReverseOrder ? plot.Left : plot.Right, chart.SecondaryAxisCrosses ?? chart.YAxisCrosses,
            CategoryCrossingValue(chart.SecondaryAxisCrossesAt ?? chart.YAxisCrossesAt, hasDateAxis), categoryScale, plot);

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            CategoryAxis = BuildCategoryAxisLayout(
                request,
                categoryScale,
                stockCategorySide,
                stockCategoryLine,
                chart.XAxisLabelAngle,
                categoryPositions: hasDateAxis ? datePositions : null,
                availableLabelSpan: plot.Width,
                categoryLabels: hasDateAxis ? dateLabels : null),
            ValueAxis = BuildValueAxisLayout(chart, valueScale,
                stockValueSide, stockValueLine, chart.YAxisNumberFormat, chart.YAxisNumberFormatCode, chart.YAxisLabelAngle),
            SecondaryValueAxis = secondaryValueScale is null
                ? null
                : BuildValueAxisLayout(
                    chart,
                    secondaryValueScale,
                    stockSecondarySide,
                    stockSecondaryLine,
                    chart.SecondaryAxisNumberFormat,
                    chart.SecondaryAxisNumberFormatCode,
                    chart.SecondaryAxisLabelAngle ?? chart.YAxisLabelAngle,
                    secondary: true),
            Series = seriesLayouts,
            Legend = legend,
        };
    }

    private static (double Min, double Max) StockVolumeRange(IReadOnlyList<double?> values, int count)
    {
        var minimum = 0d;
        var maximum = 0d;
        for (var index = 0; index < count; index++)
        {
            var value = values[index];
            if (value is not { } number || !double.IsFinite(number))
                continue;
            minimum = Math.Min(minimum, number);
            maximum = Math.Max(maximum, number);
        }

        return minimum == maximum ? (0, 1) : (minimum, maximum);
    }

    /// <summary>
    /// WPF treats stock category values as dates whenever every category parses. Keep the date
    /// coordinates for the plotted OHLC/volume marks and the corresponding short-date labels.
    /// Returning false for a single non-date category preserves the ordinary indexed category axis.
    /// </summary>
    private static bool TryBuildStockDateAxisPositions(
        IReadOnlyList<string> categories,
        out double[] positions,
        out double minimum,
        out double maximum,
        out IReadOnlyList<string> labels,
        double[]? resolved = null)
    {
        positions = [];
        labels = [];
        minimum = 0;
        maximum = 0;
        if (categories.Count == 0)
            return false;

        var datePositions = new double[categories.Count];
        var dateLabels = new string[categories.Count];
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        var labeledDates = new HashSet<double>();
        for (var index = 0; index < categories.Count; index++)
        {
            DateTime parsed;
            if (resolved is { Length: > 0 } && resolved.Length == categories.Count)
                parsed = DateTime.FromOADate(resolved[index]);
            else if (!ChartRenderPolicyPlanner.TryParseDateCategory(categories[index], out parsed))
                return false;
            var value = parsed.ToOADate();
            datePositions[index] = value;
            // Multiple stock rows can share a trading date. The date axis has one tick label
            // at that coordinate, even though all corresponding stock marks remain visible.
            dateLabels[index] = labeledDates.Add(value)
                ? parsed.ToString(parsed.TimeOfDay == TimeSpan.Zero ? "d" : "g", CultureInfo.CurrentCulture)
                : string.Empty;
            min = Math.Min(min, value);
            max = Math.Max(max, value);
        }

        positions = datePositions;
        labels = dateLabels;
        minimum = min;
        maximum = max;
        return true;
    }

    private static bool TryGetStockPoint(
        ChartSeriesData series, int index, out double high, out double low, out double close, out double? open)
    {
        high = series.HighValues is { } highs && index < highs.Count ? highs[index] ?? double.NaN : double.NaN;
        low = series.LowValues is { } lows && index < lows.Count ? lows[index] ?? double.NaN : double.NaN;
        close = series.Values[index] ?? double.NaN;
        open = series.OpenValues is { } opens && index < opens.Count && opens[index] is { } value && double.IsFinite(value)
            ? value : null;
        return double.IsFinite(high) && double.IsFinite(low) && double.IsFinite(close);
    }

    private static (double Min, double Max) StockValueRange(ChartLayoutRequest request, int categoryCount)
    {
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        foreach (var series in request.Series)
        {
            for (var i = 0; i < Math.Min(series.Values.Count, categoryCount); i++)
            {
                if (!TryGetStockPoint(series, i, out var high, out var low, out var close, out var open))
                    continue;
                min = Math.Min(min, Math.Min(low, Math.Min(high, open ?? close)));
                max = Math.Max(max, Math.Max(high, Math.Max(low, open ?? close)));
                min = Math.Min(min, close);
                max = Math.Max(max, close);
            }
        }

        return double.IsInfinity(min) || double.IsInfinity(max) ? (0, 1) : (min, max);
    }

    // ---- Axis layout builders -------------------------------------------------------------

    private static AxisLayout BuildValueAxisLayout(
        ChartModel chart,
        AxisScale scale,
        AxisSide side,
        double linePosition,
        ChartDataLabelNumberFormat numberFormat,
        string? numberFormatCode = null,
        double labelAngle = 0,
        bool secondary = false,
        string? defaultTitle = null)
    {
        var isXAxis = side is AxisSide.Bottom or AxisSide.Top;
        var displayUnit = secondary
            ? chart.SecondaryAxisDisplayUnit
            : isXAxis ? chart.XAxisDisplayUnit : chart.YAxisDisplayUnit;
        var customDisplayUnit = secondary
            ? chart.SecondaryAxisCustomDisplayUnit
            : isXAxis ? chart.XAxisCustomDisplayUnit : chart.YAxisCustomDisplayUnit;
        var divisor = GetAxisDisplayUnitDivisor(displayUnit, customDisplayUnit);

        var ticks = new List<AxisTick>();
        var majorValues = scale.IsLogarithmic
            ? BuildLogarithmicMajorTickValues(scale)
            : scale.GetMajorTickValues();
        foreach (var value in majorValues)
        {
            var scaledValue = divisor is { } d && d > 0 && double.IsFinite(d) ? value / d : value;
            scaledValue = ChartRenderPolicyPlanner.ScalePercentStackedAxisLabelValue(chart, isXAxis, numberFormat, numberFormatCode, scaledValue);
            var label = !string.IsNullOrEmpty(numberFormatCode)
                ? NumberFormatter.Format(new NumberValue(scaledValue), numberFormatCode)
                : ChartDataLabelTextPlanner.FormatAxisValue(numberFormat, scaledValue);
            ticks.Add(new AxisTick(value, scale.Transform(value), label));
        }

        var title = secondary ? chart.SecondaryAxisTitle : isXAxis ? chart.XAxisTitle : chart.YAxisTitle;
        if (string.IsNullOrEmpty(title) && defaultTitle is not null)
            title = defaultTitle;
        // A display unit scales tick values independently of its optional caption.
        var showUnitLabel = secondary ? chart.ShowSecondaryAxisDisplayUnitLabel
            : isXAxis ? chart.ShowXAxisDisplayUnitLabel : chart.ShowYAxisDisplayUnitLabel;
        var unitLabel = showUnitLabel ? GetAxisDisplayUnitLabel(displayUnit, customDisplayUnit) : "";
        if (!string.IsNullOrEmpty(unitLabel))
            title = string.IsNullOrEmpty(title) ? unitLabel : $"{title} ({unitLabel})";

        // R87-render-chart-plot-5-4: the desktop renderer draws minor gridlines whenever the chart model
        // asks for them (ApplyGridlineStyle sets axis.MinorGridlineStyle = Dot); the portable layout
        // previously never computed minor-tick positions at all, so the portable-shell renderers
        // silently dropped them. Populate the same data here so the portable-shell renderers can draw them too.
        var showMinorGridlines = isXAxis ? chart.ShowXAxisMinorGridlines : chart.ShowYAxisMinorGridlines;
        var minorTickStyle = secondary
            ? chart.SecondaryAxisMinorTickStyle ?? chart.YAxisMinorTickStyle
            : isXAxis ? chart.XAxisMinorTickStyle : chart.YAxisMinorTickStyle;
        var minorUnit = secondary
            ? chart.SecondaryAxisMinorUnit ?? chart.YAxisMinorUnit
            : isXAxis ? chart.XAxisMinorUnit : chart.YAxisMinorUnit;
        var minorTicks = (showMinorGridlines || minorTickStyle != ChartAxisTickStyle.None)
            ? scale.IsLogarithmic
                ? BuildLogarithmicMinorTickValues(scale, ticks)
                : BuildMinorTickValues(scale, minorUnit)
            : null;

        return new AxisLayout
        {
            Side = side,
            Title = title,
            LinePosition = linePosition,
            Ticks = ticks,
            MinorTicks = minorTicks,
            Scale = scale,
            LabelAngle = labelAngle,
        };
    }

    /// <summary>
    /// Enumerates minor-gridline tick positions between <paramref name="scale"/>'s bounds, stepping
    /// by <paramref name="minorUnit"/> when the chart specifies one, otherwise by a fifth of the
    /// major step (a conventional auto subdivision, matching OxyPlot's own auto minor-step behavior
    /// when no explicit minor interval is set).
    /// </summary>
    private static List<AxisTick> BuildMinorTickValues(AxisScale scale, double? minorUnit)
    {
        var ticks = new List<AxisTick>();
        var step = minorUnit is { } u && u > 0 ? u : scale.MajorStep / 5;
        if (step <= 0 || double.IsNaN(step) || double.IsInfinity(step))
            return ticks;

        var firstIndex = Math.Ceiling(scale.Minimum / step - 1e-9);
        var lastIndex = Math.Floor(scale.Maximum / step + 1e-9);
        // Imported or manually entered intervals can be much smaller than the visible range.
        // Share the bounded, whole-interval grid used for major ticks.
        double? previous = null;
        foreach (var index in AxisScale.EnumerateTickIndexes(firstIndex, lastIndex))
        {
            var value = index * step;
            if (!double.IsFinite(value) || previous == value)
                continue;
            ticks.Add(new AxisTick(value, scale.Transform(value), ""));
            previous = value;
        }

        return ticks;
    }

    /// <summary>
    /// Generates major values using OxyPlot 2.2's logarithmic-axis density bands. At medium
    /// densities it chooses from the 1..(base-1) mantissa candidates rather than always labeling
    /// only powers of the base.
    /// </summary>
    private static IReadOnlyList<double> BuildLogarithmicMajorTickValues(AxisScale scale)
    {
        var logBase = scale.LogBase;
        if (!double.IsFinite(logBase) || logBase <= 1 || scale.Minimum <= 0 || scale.Maximum <= scale.Minimum)
            return scale.GetMajorTickValues();

        var logMinimum = Math.Log(scale.Minimum, logBase);
        var logMaximum = Math.Log(scale.Maximum, logBase);
        var logSpan = Math.Abs(logMaximum - logMinimum);
        var ticksPerDecade = Math.Abs(scale.ScreenMax - scale.ScreenMin) / (60 * logSpan);
        if (!double.IsFinite(ticksPerDecade))
            return scale.GetMajorTickValues();

        if (ticksPerDecade < 0.75)
        {
            var decadesPerMajor = Math.Pow(2, Math.Ceiling(Math.Log(1 / ticksPerDecade, 2)));
            return EnumerateLogPowers(scale, decadesPerMajor);
        }

        var integerBase = Math.Abs(logBase - Math.Round(logBase)) < 1e-10;
        if (!integerBase)
        {
            var desiredStep = 1 / Math.Floor(ticksPerDecade);
            return EnumerateLogPowers(scale, desiredStep);
        }

        if (ticksPerDecade < 2)
            return EnumerateLogPowers(scale, 1);

        if (ticksPerDecade > logBase * 1.5)
            return BuildLinearFallbackMajorTicks(scale);

        var candidateValues = BuildLogMantissaCandidates(scale).ToArray();
        if (candidateValues.Length < 2)
            return BuildLinearFallbackMajorTicks(scale);

        var desiredLogStep = 1 / Math.Floor(ticksPerDecade);
        var selected = new List<double>();
        var previous = double.NaN;
        for (var target = Math.Floor(logMinimum); target <= logMaximum + desiredLogStep && selected.Count < 10_000; target += desiredLogStep)
        {
            if (target < logMinimum - desiredLogStep)
                continue;

            var nearest = candidateValues.MinBy(value => Math.Abs(Math.Log(value, logBase) - target));
            var nearestLog = Math.Log(nearest, logBase);
            if (Math.Abs(nearestLog - previous) < 1e-12 || nearest < scale.Minimum || nearest > scale.Maximum)
                continue;

            selected.Add(nearest);
            previous = nearestLog;
        }

        return selected;
    }

    /// <summary>Builds logarithmic minor ticks and removes values selected as major ticks.</summary>
    private static List<AxisTick> BuildLogarithmicMinorTickValues(AxisScale scale, IReadOnlyList<AxisTick> majorTicks)
    {
        var ticks = new List<AxisTick>();
        var logBase = scale.LogBase;
        if (!double.IsFinite(logBase) || logBase <= 1 || scale.Minimum <= 0 || scale.Maximum <= scale.Minimum)
            return ticks;

        var logMinimum = Math.Log(scale.Minimum, logBase);
        var logMaximum = Math.Log(scale.Maximum, logBase);
        var logSpan = Math.Abs(logMaximum - logMinimum);
        var ticksPerDecade = Math.Abs(scale.ScreenMax - scale.ScreenMin) / (60 * logSpan);
        if (!double.IsFinite(ticksPerDecade))
            return ticks;

        if (ticksPerDecade < 0.75)
        {
            var decadesPerMajor = Math.Pow(2, Math.Ceiling(Math.Log(1 / ticksPerDecade, 2)));
            var minorPowerStep = Math.Ceiling(decadesPerMajor / 8);
            return BuildPowerTicks(scale, minorPowerStep, majorTicks);
        }

        var integerBase = Math.Abs(logBase - Math.Round(logBase)) < 1e-10;
        if (!integerBase)
        {
            var desiredStep = 1 / Math.Floor(ticksPerDecade);
            return BuildPowerTicks(scale, desiredStep / 2, majorTicks);
        }

        if (ticksPerDecade > logBase * 1.5)
        {
            var majorStep = AxisScale.CalculateNiceStep(scale.Maximum - scale.Minimum,
                Math.Max(1, (int)(Math.Abs(scale.ScreenMax - scale.ScreenMin) / 60)));
            return BuildLinearMinorTicks(scale, majorTicks, majorStep / 5);
        }

        return BuildMantissaMinorTicks(scale, majorTicks, ticksPerDecade);
    }

    private static IReadOnlyList<double> EnumerateLogPowers(AxisScale scale, double exponentStep)
    {
        var values = new List<double>();
        if (!double.IsFinite(exponentStep) || exponentStep <= 0)
            return scale.GetMajorTickValues();

        var firstExponent = Math.Ceiling(Math.Log(scale.Minimum, scale.LogBase));
        var lastExponent = Math.Log(scale.Maximum, scale.LogBase);
        for (var exponent = firstExponent; exponent <= lastExponent + 1e-10 && values.Count < 10_000; exponent += exponentStep)
        {
            var value = Math.Pow(scale.LogBase, exponent);
            if (value >= scale.Minimum && value <= scale.Maximum)
                values.Add(value);
        }

        return values;
    }

    private static IEnumerable<double> BuildLogMantissaCandidates(AxisScale scale)
    {
        var logBase = (int)Math.Round(scale.LogBase);
        var firstExponent = (int)Math.Floor(Math.Log(scale.Minimum, scale.LogBase));
        var lastExponent = (int)Math.Floor(Math.Log(scale.Maximum, scale.LogBase));
        for (var exponent = firstExponent; exponent <= lastExponent && exponent - firstExponent <= 1024; exponent++)
        {
            var decade = Math.Pow(scale.LogBase, exponent);
            for (var mantissa = 1; mantissa < logBase; mantissa++)
            {
                var value = decade * mantissa;
                if (double.IsFinite(value))
                    yield return value;
            }
        }
    }

    private static List<AxisTick> BuildMantissaMinorTicks(
        AxisScale scale,
        IReadOnlyList<AxisTick> majorTicks,
        double ticksPerDecade)
    {
        var ticks = new List<AxisTick>();
        var candidates = BuildLogMantissaCandidates(scale).ToArray();
        var desiredLogStep = 1 / Math.Floor(ticksPerDecade);
        for (var index = 1; index < candidates.Length && ticks.Count < 10_000; index++)
        {
            var previous = candidates[index - 1];
            var current = candidates[index];
            if (current < scale.Minimum)
                continue;
            if (previous > scale.Maximum)
                break;

            var previousLog = Math.Log(previous, scale.LogBase);
            var currentLog = Math.Log(current, scale.LogBase);
            var gapRatio = (currentLog - previousLog) / desiredLogStep;
            var subdivisionCount = gapRatio > 2
                ? ChooseLogIntervalSubdivisionCount(scale.LogBase, gapRatio)
                : 1;

            var count = Math.Min(subdivisionCount, 10_000 - ticks.Count);
            for (var subdivision = 1; subdivision < count; subdivision++)
            {
                var value = previous + ((current - previous) * subdivision / subdivisionCount);
                AddMinorTickIfVisible(ticks, scale, majorTicks, value);
            }

            AddMinorTickIfVisible(ticks, scale, majorTicks, current);
        }

        return ticks;
    }

    private static int ChooseLogIntervalSubdivisionCount(double logBase, double requestedSteps)
    {
        if (!double.IsFinite(requestedSteps) || requestedSteps < 2)
            return 1;

        var integerBase = (int)Math.Round(logBase);
        var steps = 1;
        if (Math.Abs(logBase - integerBase) > logBase * 1e-10)
            return Math.Clamp((int)Math.Ceiling(requestedSteps), 1, 10_000);

        if ((integerBase & (integerBase - 1)) == 0)
        {
            while (steps < requestedSteps && steps < 10_000)
                steps *= 2;
            return steps;
        }

        if (integerBase != 10)
            steps = integerBase;

        while (steps < requestedSteps && steps < 10_000)
        {
            steps *= 2;
            if (steps >= requestedSteps)
                break;

            steps = (int)(steps * 2.5);
        }

        return Math.Max(1, steps);
    }

    private static void AddMinorTickIfVisible(
        ICollection<AxisTick> ticks,
        AxisScale scale,
        IReadOnlyList<AxisTick> majorTicks,
        double value)
    {
        if (value <= scale.Minimum || value >= scale.Maximum || !double.IsFinite(value) || IsMajorTick(value, majorTicks))
            return;

        ticks.Add(new AxisTick(value, scale.Transform(value), string.Empty));
    }

    private static List<AxisTick> BuildPowerTicks(AxisScale scale, double exponentStep, IReadOnlyList<AxisTick> majorTicks)
    {
        var ticks = new List<AxisTick>();
        if (!double.IsFinite(exponentStep) || exponentStep <= 0)
            return ticks;

        var firstExponent = Math.Ceiling(Math.Log(scale.Minimum, scale.LogBase));
        var lastExponent = Math.Log(scale.Maximum, scale.LogBase);
        for (var exponent = firstExponent; exponent <= lastExponent + 1e-10 && ticks.Count < 10_000; exponent += exponentStep)
        {
            var value = Math.Pow(scale.LogBase, exponent);
            if (!IsMajorTick(value, majorTicks))
                ticks.Add(new AxisTick(value, scale.Transform(value), string.Empty));
        }

        return ticks;
    }

    private static List<double> BuildLinearFallbackMajorTicks(AxisScale scale)
    {
        var step = AxisScale.CalculateNiceStep(scale.Maximum - scale.Minimum,
            Math.Max(1, (int)(Math.Abs(scale.ScreenMax - scale.ScreenMin) / 60)));
        var ticks = new List<double>();
        var first = Math.Ceiling(scale.Minimum / step - 1e-10) * step;
        for (var value = first; value <= scale.Maximum + step * 1e-10 && ticks.Count < 10_000; value += step)
            ticks.Add(value);
        return ticks;
    }

    private static List<AxisTick> BuildLinearMinorTicks(AxisScale scale, IReadOnlyList<AxisTick> majorTicks, double step)
    {
        var ticks = new List<AxisTick>();
        if (!double.IsFinite(step) || step <= 0)
            return ticks;

        var first = Math.Ceiling(scale.Minimum / step - 1e-10) * step;
        for (var value = first; value <= scale.Maximum + step * 1e-10 && ticks.Count < 10_000; value += step)
        {
            if (!IsMajorTick(value, majorTicks))
                ticks.Add(new AxisTick(value, scale.Transform(value), string.Empty));
        }

        return ticks;
    }

    private static bool IsMajorTick(double value, IReadOnlyList<AxisTick> majorTicks) =>
        majorTicks.Any(tick => Math.Abs(tick.Value - value) <= Math.Max(1, Math.Abs(value)) * 1e-10);

    /// <summary>
    /// Resolves Excel's Format Axis &gt; Display Units (<c>&lt;c:dispUnits&gt;</c>, round-tripped via
    /// <see cref="ChartModel.XAxisDisplayUnit"/>/<see cref="ChartModel.YAxisDisplayUnit"/> and their
    /// custom-unit overrides) to the numeric divisor Excel scales tick labels by. Mirrors
    /// ChartRenderer.Axes.cs GetAxisDisplayUnitDivisor (WPF) so both shells agree on tick text.
    /// </summary>
    private static double? GetAxisDisplayUnitDivisor(ChartAxisDisplayUnit? unit, double? customUnit)
        => ChartRenderPolicyPlanner.ResolveAxisDisplayUnitDivisor(unit, customUnit);

    /// <summary>Mirrors ChartRenderer.Axes.cs GetAxisDisplayUnitLabel (WPF's axis-title suffix).</summary>
    private static string GetAxisDisplayUnitLabel(ChartAxisDisplayUnit? unit, double? customUnit)
        => ChartRenderPolicyPlanner.ResolveAxisDisplayUnitLabel(unit, customUnit);

    private static AxisLayout BuildCategoryAxisLayout(
        ChartLayoutRequest request,
        AxisScale scale,
        AxisSide side,
        double linePosition,
        double labelAngle = 0,
        double[]? categoryPositions = null,
        double availableLabelSpan = 0,
        IReadOnlyList<string>? categoryLabels = null)
    {
        categoryLabels ??= request.Categories;
        // Excel numbers the categories when a series has no category source.
        // Keep explicitly supplied empty labels empty.
        var useDefaultLabels = categoryLabels.Count == 0;
        if (useDefaultLabels)
            categoryLabels = new string[ResolveCategoryCount(request)];
        // WPF uses DateTimeAxis with automatic day-based intervals for date categories, so ticks
        // are calendar positions across the whole date range rather than one tick per source row.
        // Keep authored skip intervals on the generic path, which also preserves non-date stock
        // labels and their explicitly configured tick/label skips.
        var usesDateAxis = request.Chart.Type == ChartType.Stock || request.Chart.XAxisIsDateAxis;
        if (usesDateAxis && categoryPositions is { Length: > 0 } &&
            request.Chart.XAxisLabelSkip <= 1 && request.Chart.XAxisTickMarkSkip <= 1)
        {
            return BuildDateCategoryAxisLayout(
                request,
                scale,
                side,
                linePosition,
                labelAngle,
                availableLabelSpan);
        }

        var hierarchy = ChartCategoryHierarchy.Read(request.Chart);
        var leaves = hierarchy?.Items[0].ToDictionary(point => point.Index, point => point.Text);
        string CategoryLabel(int index)
        {
            var source = request.SourcePointIndexes is { } indexes && index < indexes.Count ? indexes[index] : index;
            if (leaves is not null)
                return leaves.GetValueOrDefault(source, "");
            return useDefaultLabels
                ? (source + 1).ToString(CultureInfo.InvariantCulture)
                : categoryLabels[index];
        }

        // R90-render-chart-axis-titles-5-2: honor Excel's Format Axis > Labels "Interval between
        // labels" (<c:tickLblSkip>) and "Interval between tick marks" (<c:tickMarkSkip>), both read
        // into the model by XlsxChartAxisReader. A thinned label becomes an empty label (the tick
        // itself stays, so gridlines and the axis extent are untouched); a thinned tick mark clears
        // DrawTickMark. Both properties live on the X* model fields regardless of which side the
        // category axis sits on (the reader always writes XAxisLabelSkip/XAxisTickMarkSkip), so this
        // builder keys off them for its Bottom and Left callers alike.
        var labelInterval = ChartCategoryAxisSkip.ResolveInterval(request.Chart.XAxisLabelSkip);
        var tickInterval = ChartCategoryAxisSkip.ResolveInterval(request.Chart.XAxisTickMarkSkip);

        // Excel automatically spaces category labels as a chart gets narrower or the category
        // count grows. The portable layout used to render every label unless the file explicitly
        // stored <c:tickLblSkip>, leaving small charts with unreadable overlapping labels. Keep
        // authored intervals intact; otherwise derive an interval from measured text extents and
        // the actual category positions in the plot (including irregular date-axis spacing).
        var showCategoryLabels = side is AxisSide.Left or AxisSide.Right ? request.Chart.ShowYAxisLabels : request.Chart.ShowXAxisLabels;
        if (request.Chart.XAxisLabelSkip == 0 && showCategoryLabels &&
            categoryLabels.Count > 1 && availableLabelSpan > 0)
        {
            var minimumGap = double.PositiveInfinity;
            var previousPosition = scale.Transform(CategoryX(categoryPositions, 0));
            for (var i = 1; i < categoryLabels.Count; i++)
            {
                var position = scale.Transform(CategoryX(categoryPositions, i));
                var gap = Math.Abs(position - previousPosition);
                if (gap > 0 && double.IsFinite(gap))
                    minimumGap = Math.Min(minimumGap, gap);
                previousPosition = position;
            }

            if (double.IsFinite(minimumGap) && minimumGap > 0)
            {
                var fontSize = request.Chart.XAxisLabelFontSize > 0 ? request.Chart.XAxisLabelFontSize : 10;
                var angle = Math.Abs(labelAngle) * Math.PI / 180;
                var maximumAlongAxis = Enumerable.Range(0, categoryLabels.Count)
                    .Select(index => request.TextMeasurer.Measure(CategoryLabel(index), null, fontSize, false, false))
                    .Select(size => side is AxisSide.Bottom or AxisSide.Top
                        ? (size.Width * Math.Abs(Math.Cos(angle))) + (size.Height * Math.Abs(Math.Sin(angle)))
                        : (size.Width * Math.Abs(Math.Sin(angle))) + (size.Height * Math.Abs(Math.Cos(angle))))
                    .DefaultIfEmpty(0)
                    .Max();
                labelInterval = Math.Max(labelInterval, Math.Max(1, (int)Math.Ceiling((maximumAlongAxis + 3) / minimumGap)));
            }
        }

        // R131-render-chart-date-category-axis: categoryPositions is non-null only for the
        // Column/Line/Area date-axis caller (LayoutColumnLineArea); every other caller passes null,
        // so its tick falls back to the plain category index i exactly as before.
        var ticks = new List<AxisTick>();
        for (var i = 0; i < categoryLabels.Count; i++)
        {
            var text = CategoryLabel(i);
            var label = ChartCategoryAxisSkip.IsShown(i, labelInterval) ? text : "";
            var x = CategoryX(categoryPositions, i);
            ticks.Add(new AxisTick(i, scale.Transform(x), label, ChartCategoryAxisSkip.IsShown(i, tickInterval)));
        }

        var groups = ChartCategoryHierarchy.LayoutGroups(request, hierarchy, ticks, side, labelAngle, scale);
        if (request.SuppressCategoryTickLabels && side is AxisSide.Bottom or AxisSide.Top)
        {
            // The table supplies the leaf labels. Move the remaining groups inward by the
            // leaf-label extent used when their offsets were calculated.
            var gap = ChartAxisLabelPlacement.CategoryGap(ChartAxisLabelStyle.FontSize(request.Chart, true),
                request.Chart.XAxisLabelOffset) + 3;
            var leafExtent = groups.Count == 0 ? 0 : Math.Max(0, groups.Min(group => group.OutwardOffset) - gap);
            groups = groups.Select(group => group with { OutwardOffset = group.OutwardOffset - leafExtent }).ToArray();
            ticks = ticks.Select(tick => tick with { Label = string.Empty }).ToList();
        }

        return new AxisLayout
        {
            Side = side,
            Title = side is AxisSide.Bottom or AxisSide.Top ? request.Chart.XAxisTitle : request.Chart.YAxisTitle,
            LinePosition = linePosition,
            Ticks = ticks,
            GroupLabels = groups,
            Scale = scale,
            LabelAngle = labelAngle,
        };
    }

    private static AxisLayout BuildDateCategoryAxisLayout(
        ChartLayoutRequest request,
        AxisScale scale,
        AxisSide side,
        double linePosition,
        double labelAngle,
        double availableLabelSpan)
    {
        var axisMinimum = scale.Minimum;
        var axisMaximum = scale.Maximum;
        var range = axisMaximum - axisMinimum;

        if (TryBuildAuthoredDateTicks(request.Chart, scale, out var authoredTicks))
        {
            return new AxisLayout
            {
                Side = side,
                Title = side is AxisSide.Bottom or AxisSide.Top ? request.Chart.XAxisTitle : request.Chart.YAxisTitle,
                LinePosition = linePosition,
                Ticks = authoredTicks,
                Scale = scale,
                LabelAngle = labelAngle,
            };
        }

        // OxyPlot's DateTimeAxis default IntervalLength is 60 device-independent pixels. It
        // selects from these same useful calendar-day intervals, then places ticks on the time
        // scale. Since FreeX's date coordinates are OLE Automation days, the interval can be
        // applied directly before transforming through the shared category scale.
        ReadOnlySpan<double> goodIntervals =
        [
            1d / 86400, 2d / 86400, 5d / 86400, 10d / 86400, 30d / 86400,
            1d / 1440, 2d / 1440, 5d / 1440, 10d / 1440, 30d / 1440,
            1d / 24, 4d / 24, 8d / 24, 12d / 24,
            1, 2, 5, 7, 14, 30.5, 61, 91.5, 122, 183, 365.25,
        ];
        var intervalCount = Math.Max((int)(availableLabelSpan / 60), 2);
        var interval = goodIntervals[^1] * 2;
        foreach (var candidate in goodIntervals)
        {
            if (range / candidate < intervalCount)
            {
                interval = candidate;
                break;
            }
        }
        while (range / interval >= intervalCount)
            interval *= 2;

        var ticks = new List<AxisTick>();
        var labeledDates = new HashSet<string>();
        var tickValue = Math.Ceiling(axisMinimum / interval) * interval;
        var epsilon = interval * 1e-9;
        if (tickValue > axisMinimum + epsilon)
            ticks.Add(new AxisTick(axisMinimum, scale.Transform(axisMinimum), string.Empty, DrawTickMark: false));

        for (var index = 0; index < 512 && tickValue <= axisMaximum + epsilon; index++, tickValue += interval)
        {
            DateTime date;
            try
            {
                date = DateTime.FromOADate(tickValue);
            }
            catch (ArgumentException)
            {
                continue;
            }

            var crossesDays = Math.Floor(axisMinimum) != Math.Floor(axisMaximum);
            var format = interval < 1d / 1440 ? (crossesDays ? "G" : "T")
                : interval < 1 ? (crossesDays ? "g" : "t") : "d";
            var text = FormatDateAxisTick(request.Chart, date, date.ToString(format, CultureInfo.CurrentCulture));
            var label = labeledDates.Add(text) ? text : string.Empty;
            ticks.Add(new AxisTick(tickValue, scale.Transform(tickValue), label));
        }

        if (ticks.Count == 0 || ticks[^1].Value < axisMaximum - epsilon)
            ticks.Add(new AxisTick(axisMaximum, scale.Transform(axisMaximum), string.Empty, DrawTickMark: false));

        return new AxisLayout
        {
            Side = side,
            Title = side is AxisSide.Bottom or AxisSide.Top ? request.Chart.XAxisTitle : request.Chart.YAxisTitle,
            LinePosition = linePosition,
            Ticks = ticks,
            Scale = scale,
            LabelAngle = labelAngle,
        };
    }

    private static string FormatDateAxisTick(ChartModel chart, DateTime date, string fallback)
    {
        var format = chart.XAxisNumberFormatCode;
        if (string.IsNullOrWhiteSpace(format) || format.Equals("General", StringComparison.OrdinalIgnoreCase))
            return fallback;

        try
        {
            // The scale uses OLE Automation days. NumberFormatter expects the workbook's Excel serial.
            var serial = DateTimeValue.FromDateTime(date).Value - (chart.Uses1904DateSystem ? 1462 : 0);
            var text = NumberFormatter.Format(new NumberValue(serial), format, chart.Uses1904DateSystem);
            return string.IsNullOrEmpty(text) ? fallback : text;
        }
        catch (ArgumentException)
        {
            return fallback;
        }
    }

    private static bool TryBuildAuthoredDateTicks(ChartModel chart, AxisScale scale, out List<AxisTick> ticks)
    {
        ticks = [];
        if (chart.XAxisMajorTimeUnit is null && chart.XAxisMajorUnit is null)
            return false;

        var step = chart.XAxisMajorUnit ?? 1;
        if (!double.IsFinite(step) || step < 1 || step > int.MaxValue || step != Math.Truncate(step))
            return false;

        var unit = chart.XAxisMajorTimeUnit ?? chart.XAxisBaseTimeUnit ?? ChartDateAxisUnit.Days;
        if (!Enum.IsDefined(unit))
            return false;

        DateTime date;
        try
        {
            var start = DateTime.FromOADate(scale.Minimum);
            var monthIndex = ((long)start.Year * 12 + start.Month - 1) / (long)step * (long)step;
            date = unit switch
            {
                ChartDateAxisUnit.Months => new DateTime((int)(monthIndex / 12), (int)(monthIndex % 12) + 1, 1),
                ChartDateAxisUnit.Years => new DateTime(Math.Max(1, start.Year / (int)step * (int)step), 1, 1),
                _ => start.Date,
            };
            if (date.Year < 100)
                return false;
        }
        catch (ArgumentException)
        {
            return false;
        }

        // Calendar arithmetic keeps month and year ticks on their boundaries, including leap years.
        var labeledDates = new HashSet<string>();
        var index = 0;
        for (; index < 512; index++)
        {
            var value = date.ToOADate();
            if (value > scale.Maximum)
                break;
            if (value >= scale.Minimum)
            {
                var label = FormatDateAxisTick(chart, date, date.ToString("d", CultureInfo.CurrentCulture));
                ticks.Add(new AxisTick(value, scale.Transform(value), labeledDates.Add(label) ? label : string.Empty));
            }

            try
            {
                date = unit switch
                {
                    ChartDateAxisUnit.Months => date.AddMonths((int)step),
                    ChartDateAxisUnit.Years => date.AddYears((int)step),
                    _ => date.AddDays(step),
                };
            }
            catch (ArgumentOutOfRangeException)
            {
                break;
            }
        }

        // Fall back to the automatic interval when the requested step would exceed the tick budget.
        if (ticks.Count == 0 || index == 512 && date.ToOADate() <= scale.Maximum)
            return false;
        if (ticks[0].Value > scale.Minimum)
            ticks.Insert(0, new AxisTick(scale.Minimum, scale.Transform(scale.Minimum), string.Empty, DrawTickMark: false));
        if (ticks[^1].Value < scale.Maximum)
            ticks.Add(new AxisTick(scale.Maximum, scale.Transform(scale.Maximum), string.Empty, DrawTickMark: false));
        return true;
    }

    // ---- Value-range helpers --------------------------------------------------------------

    private static void IncludeRangeValue(double value, bool positiveOnly, ref double min, ref double max)
    {
        if (!double.IsFinite(value) || (positiveOnly && value <= 0))
            return;
        min = Math.Min(min, value);
        max = Math.Max(max, value);
    }

    private static (double Min, double Max) PlainValueRange(
        ChartLayoutRequest request,
        Func<ChartSeriesData, bool>? include = null,
        bool swapTrendAxes = false,
        double[]? categoryPositions = null,
        bool positiveOnly = false)
    {
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        foreach (var series in request.Series)
        {
            if (include is not null && !include(series))
                continue;
            foreach (var value in series.Values)
            {
                if (value is not { } v || double.IsNaN(v))
                    continue;
                IncludeRangeValue(v, positiveOnly, ref min, ref max);
            }
        }

        if (double.IsInfinity(min) || double.IsInfinity(max))
            return (0, 1);

        // Excel's automatic value axis also spans the whisker ends and the trendline (forecast
        // included), so neither pokes out of (or is clipped by) the plot area.
        ExtendRangeForErrorBars(request, include, scatter: false, useX: false, ref min, ref max, positiveOnly);
        ExtendRangeForTrendlines(request, include, scatter: false, swapTrendAxes, useX: false, categoryPositions, ref min, ref max, positiveOnly);
        return (min, max);
    }

    /// <summary>
    /// Widens <paramref name="min"/>/<paramref name="max"/> to cover the error-bar ends of every
    /// included series. For scatter/bubble charts only whiskers running along the requested axis
    /// (<paramref name="useX"/>) count; category charts always whisker along the value axis.
    /// </summary>
    private static void ExtendRangeForErrorBars(
        ChartLayoutRequest request,
        Func<ChartSeriesData, bool>? include,
        bool scatter,
        bool useX,
        ref double min,
        ref double max,
        bool positiveOnly = false)
    {
        var chart = request.Chart;
        if (!chart.HasAnyErrorBars())
            return;

        foreach (var series in request.Series)
        {
            if (include is not null && !include(series))
                continue;
            foreach (var errorChart in ResolveErrorBarDirections(chart, series.SeriesIndex, scatter))
            {

                if (scatter && (errorChart.ErrorBarAxisDirection == ChartErrorBarAxisDirection.X) != useX)
                    continue;
                if (!scatter && useX)
                    continue;

                // Same blank handling as the Attach*ErrorBars builders so amounts index the same point list.
                var values = new List<double>(series.Values.Count);
                var pointIndexes = new List<int>(series.Values.Count);
                for (var i = 0; i < series.Values.Count; i++)
                {
                    if (scatter)
                    {
                        if (!TryGetPlottedScatterPoint(request.Chart, series, i, out var x, out var y))
                            continue;
                        values.Add(useX ? x : y);
                        pointIndexes.Add(i);
                    }
                    else if (series.Values[i] is { } actual && !double.IsNaN(actual))
                    {
                        values.Add(actual);
                        pointIndexes.Add(i);
                    }
                    else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero &&
                             !ChartRenderPolicyPlanner.IsComboScatterSeries(chart, series.SeriesIndex))
                    {
                        values.Add(0);
                        pointIndexes.Add(i);
                    }
                }

                if (values.Count == 0)
                    continue;

                var array = values.ToArray();
                var customPlus = ChartRenderPolicyPlanner.ParseErrorBarRangeCache(errorChart.ErrorBarPlusRangeCacheXml, preserveIndexes: true);
                var customMinus = ChartRenderPolicyPlanner.ParseErrorBarRangeCache(errorChart.ErrorBarMinusRangeCacheXml, preserveIndexes: true) ?? customPlus;
                for (var i = 0; i < array.Length; i++)
                {
                    var amounts = ChartRenderPolicyPlanner.ResolveErrorBarAmounts(errorChart, array, i, customPlus, customMinus, pointIndexes[i]);
                    var center = ChartRenderPolicyPlanner.ResolveErrorBarCenter(errorChart, array, i);
                    if (amounts.Plus > 0 && double.IsFinite(amounts.Plus))
                        IncludeRangeValue(center + amounts.Plus, positiveOnly, ref min, ref max);
                    if (amounts.Minus > 0 && double.IsFinite(amounts.Minus))
                        IncludeRangeValue(center - amounts.Minus, positiveOnly, ref min, ref max);
                }
            }
        }
    }

    /// <summary>
    /// Widens <paramref name="min"/>/<paramref name="max"/> to cover each included series' trendline,
    /// forecast and backcast included (Excel autoscales to the drawn trendline). For scatter charts
    /// <paramref name="useX"/> picks the X or the Y extent; for category charts the trendline's value
    /// extent is used (<paramref name="swapAxes"/> for horizontal bars, whose plan is value-first).
    /// </summary>
    private static void ExtendRangeForTrendlines(
        ChartLayoutRequest request,
        Func<ChartSeriesData, bool>? include,
        bool scatter,
        bool swapAxes,
        bool useX,
        double[]? categoryPositions,
        ref double min,
        ref double max,
        bool positiveOnly = false)
    {
        foreach (var series in request.Series)
        {
            if (include is not null && !include(series))
                continue;
            foreach (var trendChart in ChartTrendlineRenderPlanner.Resolve(request.Chart, series.SeriesIndex))
            {
                if (PlanSeriesTrendline(trendChart, series, scatter, swapAxes, categoryPositions, request.Chart) is not { } plan)
                    continue;

                foreach (var point in plan.Points)
                {
                    var value = scatter
                        ? (useX ? point.X : point.Y)
                        : (swapAxes ? point.X : point.Y);
                    if (!double.IsFinite(value))
                        continue;
                    IncludeRangeValue(value, positiveOnly, ref min, ref max);
                }
            }
        }
    }

    private static TrendlineProjectionPlan? PlanSeriesTrendline(
        ChartModel trendChart,
        ChartSeriesData series,
        bool scatter,
        bool swapAxes,
        double[]? categoryPositions,
        ChartModel? sourceChart = null)
    {
        // Excel numbers plain (non-date) categories 1, 2, 3, ... when it fits a trendline; scatter and
        // date axes keep their real X (see TrendlineProjectionPlanner.Plan).
        var sourcePoints = new List<TrendPoint>(series.Values.Count);
        for (var i = 0; i < series.Values.Count; i++)
        {
            double x, v;
            if (scatter)
            {
                if (!TryGetPlottedScatterPoint(sourceChart ?? trendChart, series, i, out x, out v))
                    continue;
            }
            else
            {
                if (series.Values[i] is not { } value || double.IsNaN(value))
                    continue;
                x = CategoryX(categoryPositions, i);
                v = value;
            }
            sourcePoints.Add(new TrendPoint(x, v));
        }

        var origin = !scatter && categoryPositions is not { Length: > 0 } ? 1.0 : 0.0;
        return TrendlineProjectionPlanner.Plan(trendChart, sourcePoints, swapAxes && !scatter, seriesName: SeriesDisplayName(series), categoryOrigin: origin);
    }

    /// <summary>
    /// How many extra category slots Excel appends to a category axis for a trendline's Forward forecast.
    /// Slots sit between tick marks (a point occupies +-0.5), so a forecast of 1.5 periods needs one extra
    /// slot while 2 needs two; an axis whose points sit on the tick marks needs <c>ceil(forward)</c>.
    /// Backward forecasts are limited to half a period on category charts and never add a slot.
    /// </summary>
    private static int CategoryForecastSlots(ChartLayoutRequest request, bool betweenTicks)
    {
        var chart = request.Chart;
        var slots = 0;
        foreach (var series in request.Series)
        {
            foreach (var trendChart in ChartTrendlineRenderPlanner.Resolve(chart, series.SeriesIndex))
            {
                if (trendChart.TrendlineType == ChartTrendlineType.MovingAverage ||
                    trendChart.TrendlineForward is not { } forward || !(forward > 0) || !double.IsFinite(forward))
                    continue;
                var extra = (int)Math.Ceiling((betweenTicks ? forward - 0.5 : forward) - 1e-9);
                slots = Math.Max(slots, extra);
            }
        }

        return slots;
    }

    private static (double Min, double Max) StackedValueRange(
        ChartLayoutRequest request,
        int categoryCount,
        bool isPercent,
        bool singleRunningTotal = false,
        bool positiveOnly = false)
    {
        if (singleRunningTotal)
            return RunningTotalValueRange(request, categoryCount, isPercent, positiveOnly);

        if (isPercent)
        {
            var (posTotals, negTotals) = StackedTotals(request, categoryCount);
            var hasPos = posTotals.Any(t => t > 0);
            var hasNeg = negTotals.Any(t => t > 0);
            var percentMin = hasNeg ? -100.0 : 0;
            var percentMax = hasPos || !hasNeg ? 100.0 : 0;
            ExtendRangeForStackedComboOverlays(request, ref percentMin, ref percentMax, positiveOnly);
            ExtendStackedRangeForErrorBars(request, categoryCount, isPercent, false, ref percentMin, ref percentMax, positiveOnly);
            return (percentMin, percentMax);
        }

        // Excel scales a stacked axis to every cumulative top (each layer's running total per
        // category, positives and negatives stacked separately), not to the grand totals only: a stack
        // of [100,102] with a thin layer on top gets a truncated axis around 100..103.
        var posRun = new double[categoryCount];
        var negRun = new double[categoryCount];
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        foreach (var series in request.Series)
        {
            var overlay = IsStackedComboOverlay(request.Chart, series.SeriesIndex);
            for (var i = 0; i < series.Values.Count && i < categoryCount; i++)
            {
                if (series.Values[i] is not { } v || !double.IsFinite(v))
                    continue;
                var top = overlay ? v : v >= 0 ? (posRun[i] += v) : (negRun[i] += v);
                IncludeRangeValue(top, positiveOnly, ref min, ref max);
            }
        }

        if (double.IsInfinity(min) || double.IsInfinity(max))
            return (0, 0);

        ExtendStackedRangeForErrorBars(request, categoryCount, false, false, ref min, ref max, positiveOnly);
        return (min, max);
    }

    /// <summary>
    /// Value range of a stacked line/area chart, which Excel stacks as one running total per category:
    /// every cumulative point counts. 100% stacks use the same fixed percent axis as columns.
    /// </summary>
    private static (double Min, double Max) RunningTotalValueRange(ChartLayoutRequest request, int categoryCount, bool isPercent, bool positiveOnly = false)
    {
        // 100% stacks keep the shared 0..100 axis (-100 once any value is negative), like the WPF host.
        if (isPercent)
        {
            var (positive, negative) = StackedTotals(request, categoryCount);
            var minPercent = negative.Any(value => value > 0) ? -100.0 : 0;
            var maxPercent = positive.Any(value => value > 0) || minPercent == 0 ? 100.0 : 0;
            ExtendRangeForStackedComboOverlays(request, ref minPercent, ref maxPercent, positiveOnly);
            ExtendStackedRangeForErrorBars(request, categoryCount, true, true, ref minPercent, ref maxPercent, positiveOnly);
            return (minPercent, maxPercent);
        }

        var run = new double[categoryCount];
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        foreach (var series in request.Series)
        {
            var overlay = IsStackedComboOverlay(request.Chart, series.SeriesIndex);
            for (var i = 0; i < series.Values.Count && i < categoryCount; i++)
            {
                if (series.Values[i] is not { } v || !double.IsFinite(v))
                    continue;
                var top = overlay ? v : (run[i] += v);
                IncludeRangeValue(top, positiveOnly, ref min, ref max);
            }
        }

        if (double.IsInfinity(min) || double.IsInfinity(max))
            return (0, 0);

        ExtendStackedRangeForErrorBars(request, categoryCount, false, true, ref min, ref max, positiveOnly);
        return (min, max);
    }

    private static bool IsStackedComboOverlay(ChartModel chart, int seriesIndex) =>
        ChartRenderPolicyPlanner.IsComboScatterSeries(chart, seriesIndex) ||
        ChartRenderPolicyPlanner.IsComboLineSeries(chart, seriesIndex);

    // Combo overlays are plotted in raw units and do not contribute to the stack's percentages.
    private static void ExtendRangeForStackedComboOverlays(ChartLayoutRequest request, ref double min, ref double max, bool positiveOnly = false)
    {
        foreach (var series in request.Series)
        {
            if (!IsStackedComboOverlay(request.Chart, series.SeriesIndex))
                continue;
            foreach (var value in series.Values)
            {
                if (value is not { } v || !double.IsFinite(v))
                    continue;
                IncludeRangeValue(v, positiveOnly, ref min, ref max);
            }
        }
    }

    private static void ExtendStackedRangeForErrorBars(
        ChartLayoutRequest request, int categoryCount, bool isPercent, bool singleRunningTotal,
        ref double min, ref double max, bool positiveOnly = false)
    {
        if (!request.Chart.HasAnyErrorBars())
            return;

        var (positiveTotals, negativeTotals) = StackedTotals(request, categoryCount);
        var positive = new double[categoryCount];
        var negative = new double[categoryCount];
        foreach (var series in request.Series)
        {
            var values = new List<double>();
            var indexes = new List<int>();
            var overlay = IsStackedComboOverlay(request.Chart, series.SeriesIndex);
            for (var i = 0; i < series.Values.Count && i < categoryCount; i++)
            {
                double raw;
                if (series.Values[i] is { } actual && double.IsFinite(actual))
                    raw = actual;
                else if (request.Chart.BlankDisplayMode == ChartBlankDisplayMode.Zero &&
                         !ChartRenderPolicyPlanner.IsComboScatterSeries(request.Chart, series.SeriesIndex) &&
                         (overlay || request.Chart.Type is ChartType.Line or ChartType.ThreeDLine or ChartType.StackedArea or ChartType.PercentStackedArea))
                    raw = 0;
                else
                    continue;

                var value = raw;
                if (!overlay)
                {
                    if (isPercent)
                        value = singleRunningTotal
                            ? NormalizeRunningPercent(raw, i, positiveTotals, negativeTotals)
                            : NormalizePercent(raw, i, positiveTotals, negativeTotals);
                    if (singleRunningTotal || value >= 0)
                        value = positive[i] += value;
                    else
                        value = negative[i] += value;
                }
                values.Add(value);
                indexes.Add(i);
            }

            if (request.Chart.ResolveErrorBars(series.SeriesIndex) is not { } style || values.Count == 0)
                continue;

            var plus = ChartRenderPolicyPlanner.ParseErrorBarRangeCache(style.ErrorBarPlusRangeCacheXml, preserveIndexes: true);
            var minus = ChartRenderPolicyPlanner.ParseErrorBarRangeCache(style.ErrorBarMinusRangeCacheXml, preserveIndexes: true) ?? plus;
            for (var i = 0; i < values.Count; i++)
            {
                var amounts = ChartRenderPolicyPlanner.ResolveErrorBarAmounts(style, values, i, plus, minus, indexes[i]);
                var center = ChartRenderPolicyPlanner.ResolveErrorBarCenter(style, values, i);
                if (amounts.Plus > 0 && double.IsFinite(amounts.Plus))
                    IncludeRangeValue(center + amounts.Plus, positiveOnly, ref min, ref max);
                if (amounts.Minus > 0 && double.IsFinite(amounts.Minus))
                    IncludeRangeValue(center - amounts.Minus, positiveOnly, ref min, ref max);
            }
        }
    }

    /// <summary>
    /// A 100% stacked line/area value as a percentage of the category's total magnitude (positives plus
    /// the absolute negatives), so an all-positive stack still tops out at exactly 100.
    /// </summary>
    private static double NormalizeRunningPercent(double value, int index, double[] posTotals, double[] negTotals)
    {
        var total = posTotals[index] + negTotals[index];
        return total == 0 ? 0 : value / total * 100;
    }

    private static (double[] Positive, double[] Negative) StackedTotals(ChartLayoutRequest request, int categoryCount)
    {
        var pos = new double[categoryCount];
        var neg = new double[categoryCount];
        foreach (var series in request.Series)
        {
            if (IsStackedComboOverlay(request.Chart, series.SeriesIndex))
                continue;
            for (var i = 0; i < series.Values.Count && i < categoryCount; i++)
            {
                if (series.Values[i] is not { } v || !double.IsFinite(v))
                    continue;
                if (v >= 0) pos[i] += v; else neg[i] += Math.Abs(v);
            }
        }

        return (pos, neg);
    }

    private static double NormalizePercent(double value, int index, double[] posTotals, double[] negTotals)
    {
        var total = value >= 0 ? posTotals[index] : negTotals[index];
        return total == 0 ? 0 : value / total * 100;
    }

    // A scatter or bubble point contributes to either axis only when both coordinates can be plotted.
    private static bool TryGetScatterPoint(ChartSeriesData series, int index, out double x, out double y)
    {
        x = series.XValues is { } xs && index < xs.Count ? xs[index] : index;
        y = series.Values[index] ?? double.NaN;
        return double.IsFinite(x) && double.IsFinite(y);
    }

    private static bool TryGetBubblePoint(ChartSeriesData series, int index, bool showNegative, out double x, out double y, out double size)
    {
        size = series.SizeValues is { } sizes && index < sizes.Count && sizes[index] is { } value ? value : 1;
        return TryGetScatterPoint(series, index, out x, out y)
            && double.IsFinite(size) && (size >= 0 || showNegative);
    }

    private static bool TryGetPlottedScatterPoint(ChartModel chart, ChartSeriesData series, int index, out double x, out double y)
    {
        var valid = chart.Type == ChartType.Bubble
            ? TryGetBubblePoint(series, index, chart.ShowNegativeBubbles, out x, out y, out _)
            : TryGetScatterPoint(series, index, out x, out y);
        return valid && IsPlottableOnLogAxes(chart, series.SeriesIndex, x, y);
    }

    private static bool IsPlottableOnLogAxes(ChartModel chart, int seriesIndex, double x, double y)
    {
        if (chart.Type is not (ChartType.Scatter or ChartType.Bubble))
            return true;
        var yLog = ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, seriesIndex)
            ? SecondaryIsLogarithmic(chart, horizontal: false)
            : chart.YAxisLogScale;
        return (!chart.XAxisLogScale || x > 0) && (!yLog || y > 0);
    }

    private static (double Min, double Max) ScatterRange(ChartLayoutRequest request, bool useX, Func<ChartSeriesData, bool>? include = null, bool positiveOnly = false)
    {
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        foreach (var series in request.Series)
        {
            if (include is not null && !include(series))
                continue;
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (!TryGetPlottedScatterPoint(request.Chart, series, i, out var x, out var y))
                    continue;
                var value = useX ? x : y;
                IncludeRangeValue(value, positiveOnly, ref min, ref max);
            }
        }

        if (double.IsInfinity(min) || double.IsInfinity(max))
            return (0, 1);

        // Whisker ends and the (forecast) trendline widen the scatter axes like any plotted extent.
        ExtendRangeForErrorBars(request, include, scatter: true, useX, ref min, ref max, positiveOnly);
        ExtendRangeForTrendlines(request, include, scatter: true, swapAxes: false, useX, null, ref min, ref max, positiveOnly);
        return (min, max);
    }

    // ---- Secondary axis (combo) -----------------------------------------------------------

    private static bool WantsSecondaryAxis(ChartLayoutRequest request)
        => ChartRenderPolicyPlanner.HasAnySecondaryAxisSeries(
            request.Chart,
            request.Series.Select(series => series.SeriesIndex));

    // Mirrors the source renderer (ChartRenderer.SeriesFormatting.UsesSecondaryAxis): a series uses
    // the secondary axis when the chart enables it and either an explicit assignment list contains
    // this series index — valid for ANY series, including the first (R25-chart-axis-series-deep-1,
    // Excel's Format Data Series > Secondary Axis works on series 0 too) — or no list is given, in
    // which case Excel's implicit default sends every series AFTER the first to the secondary axis.
    // Mirrors the source renderer's IsComboLineSeries: membership in ComboLineSeriesIndexes is
    // authoritative (populated from the chart XML's <c:lineChart> plot group), so a real Excel combo
    // chart (e.g. bar-plus-line) draws the designated series as a line overlay instead of a
    // column/area, even at series index 0 (Excel commonly draws the line series first over bar
    // helper series). An empty list means "no combo lines" so a plain chart is unaffected.
    // Mirrors the source renderer's IsComboScatterSeries: a series in ComboScatterSeriesIndexes is
    // drawn as a scatter overlay (markers only, no connecting line) instead of column/area.
    private static (double Min, double Max) SecondaryValueRange(ChartLayoutRequest request, double[]? categoryPositions = null)
        => PlainValueRange(
            request,
            series => ChartRenderPolicyPlanner.UsesSecondaryAxis(request.Chart, series.SeriesIndex),
            swapTrendAxes: false,
            categoryPositions,
            positiveOnly: SecondaryIsLogarithmic(request.Chart, horizontal: false));

    // ---- Trendline overlay ----------------------------------------------------------------

    // Computes the trendline overlay for every plotted series that carries one (Excel stores trendlines
    // per series: ChartSeriesAdornmentExtensions.ResolveTrendline) and attaches each to its own series'
    // layout.
    private static void SetTrendlines(List<SeriesLayout> layouts, int index, List<TrendlineLayout> trends)
    {
        layouts[index] = layouts[index] with
        {
            Trendline = trends.FirstOrDefault(),
            AdditionalTrendlines = trends.Skip(1).ToList(),
        };
    }

    // Combo areas are reordered for painting. Match the source data by series identity so
    // adornments stay attached to the geometry they describe.
    private static IEnumerable<(int Index, ChartSeriesData Series)> MatchSeriesLayouts(
        ChartLayoutRequest request, List<SeriesLayout> layouts)
    {
        var source = request.Series.ToLookup(series => series.SeriesIndex);
        for (var index = 0; index < layouts.Count; index++)
            if (source[layouts[index].SeriesIndex].FirstOrDefault() is { } series)
                yield return (index, series);
    }

    private static void AttachTrendline(
        ChartLayoutRequest request,
        List<SeriesLayout> seriesLayouts,
        Func<double, double> xToPixel,
        AxisScale primaryScale,
        AxisScale? secondaryScale,
        bool useSecondary,
        double[]? categoryPositions = null,
        LayoutRect? clip = null)
    {
        foreach (var (s, series) in MatchSeriesLayouts(request, seriesLayouts))
        {
            var onSecondary = useSecondary && ChartRenderPolicyPlanner.UsesSecondaryAxis(request.Chart, series.SeriesIndex) && secondaryScale is not null;
            var yScale = onSecondary ? secondaryScale! : primaryScale;
            LayoutPoint Map(TrendPoint point) => new(xToPixel(point.X), yScale.Transform(point.Y));
            var trends = new List<TrendlineLayout>();
            foreach (var (trendIndex, trendChart) in ChartTrendlineRenderPlanner.ResolveIndexed(request.Chart, series.SeriesIndex))
            {
                var plan = PlanSeriesTrendline(trendChart, series, scatter: false, swapAxes: false, categoryPositions);
                if (plan is not null)
                    trends.Add(BuildTrendlineLayout(plan, plan.Points.Select(Map).ToList(), Map, trendChart, clip, trendIndex));
            }
            SetTrendlines(seriesLayouts, s, trends);
        }
    }

    private static void AttachBarTrendline(
        ChartLayoutRequest request,
        List<SeriesLayout> seriesLayouts,
        AxisScale categoryScale,
        AxisScale valueScale,
        LayoutRect? clip = null,
        double[]? categoryPositions = null,
        AxisScale? secondaryScale = null)
    {
        foreach (var (s, series) in MatchSeriesLayouts(request, seriesLayouts))
        {
            var seriesScale = seriesLayouts[s].UsesSecondaryAxis ? secondaryScale ?? valueScale : valueScale;
            LayoutPoint Map(TrendPoint point) => new(seriesScale.Transform(point.X), categoryScale.Transform(point.Y));
            var trends = new List<TrendlineLayout>();
            foreach (var (trendIndex, trendChart) in ChartTrendlineRenderPlanner.ResolveIndexed(request.Chart, series.SeriesIndex))
            {
                var plan = PlanSeriesTrendline(trendChart, series, scatter: false, swapAxes: true, categoryPositions);
                if (plan is not null)
                    trends.Add(BuildTrendlineLayout(plan, plan.Points.Select(Map).ToList(), Map, trendChart, clip, trendIndex));
            }
            SetTrendlines(seriesLayouts, s, trends);
        }
    }

    private static void AttachScatterTrendline(
        ChartLayoutRequest request,
        List<SeriesLayout> seriesLayouts,
        AxisScale xScale,
        AxisScale yScale,
        LayoutRect? clip = null,
        AxisScale? secondaryScale = null)
    {
        foreach (var (s, series) in MatchSeriesLayouts(request, seriesLayouts))
        {
            var seriesScale = seriesLayouts[s].UsesSecondaryAxis ? secondaryScale ?? yScale : yScale;
            LayoutPoint Map(TrendPoint point) => new(xScale.Transform(point.X), seriesScale.Transform(point.Y));
            var sourcePoints = new List<TrendPoint>(series.Values.Count);
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (!TryGetPlottedScatterPoint(request.Chart, series, i, out var x, out var y))
                    continue;
                sourcePoints.Add(new TrendPoint(x, y));
            }

            var trends = new List<TrendlineLayout>();
            foreach (var (trendIndex, trendChart) in ChartTrendlineRenderPlanner.ResolveIndexed(request.Chart, series.SeriesIndex))
            {
                var plan = TrendlineProjectionPlanner.Plan(trendChart, sourcePoints, seriesName: SeriesDisplayName(series));
                if (plan is not null)
                    trends.Add(BuildTrendlineLayout(plan, plan.Points.Select(Map).ToList(), Map, trendChart, clip, trendIndex));
            }
            SetTrendlines(seriesLayouts, s, trends);
        }
    }

    private static string SeriesDisplayName(ChartSeriesData series) => series.Name ?? $"Series {series.SeriesIndex + 1}";

    // Maps the portable data-space plan to layout pixels; projection and annotation semantics stay
    // in TrendlineProjectionPlanner so every renderer consumes the same result.
    private static TrendlineLayout BuildTrendlineLayout(
        TrendlineProjectionPlan plan,
        IReadOnlyList<LayoutPoint> pixelPoints,
        Func<TrendPoint, LayoutPoint> toPixel,
        ChartModel style,
        LayoutRect? clip = null,
        int trendlineIndex = 0)
    {
        // A forecast (Forward/Backward) can run past the axes; Excel only draws what is inside the
        // plot area, so the line must stop at the plot edge instead of running under the legend.
        if (clip is { } plotClip)
            pixelPoints = ClipPolylineToRect(pixelPoints, plotClip);

        var anchor = plan.AnnotationAnchor is { } dataAnchor
            ? toPixel(dataAnchor)
            : default;

        return new TrendlineLayout
        {
            Fit = ToFitKind(plan.Type),
            TrendlineIndex = trendlineIndex,
            Label = plan.Title,
            Points = pixelPoints,
            AnnotationLines = plan.AnnotationLines,
            AnnotationAnchor = anchor,
            Style = style,
        };
    }

    /// <summary>Clips a polyline to <paramref name="rect"/> (Liang-Barsky per segment, contiguous runs merged).</summary>
    internal static IReadOnlyList<LayoutPoint> ClipPolylineToRect(IReadOnlyList<LayoutPoint> points, LayoutRect rect)
    {
        if (points.Count < 2)
            return points;

        // Sub-pixel tolerance so points that sit exactly on the plot edge are not nibbled away.
        const double Tolerance = 0.5;
        double left = rect.Left - Tolerance, right = rect.Right + Tolerance;
        double top = rect.Top - Tolerance, bottom = rect.Bottom + Tolerance;

        var result = new List<LayoutPoint>(points.Count);
        for (var i = 0; i < points.Count - 1; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            if (!double.IsFinite(a.X) || !double.IsFinite(a.Y) || !double.IsFinite(b.X) || !double.IsFinite(b.Y))
                continue;
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            double t0 = 0, t1 = 1;
            if (!ClipTest(-dx, a.X - left, ref t0, ref t1) ||
                !ClipTest(dx, right - a.X, ref t0, ref t1) ||
                !ClipTest(-dy, a.Y - top, ref t0, ref t1) ||
                !ClipTest(dy, bottom - a.Y, ref t0, ref t1))
            {
                continue;
            }

            var start = t0 == 0 ? a : new LayoutPoint(a.X + (t0 * dx), a.Y + (t0 * dy));
            var end = t1 == 1 ? b : new LayoutPoint(a.X + (t1 * dx), a.Y + (t1 * dy));
            if (result.Count > 0 && result[^1] != start)
                result.Add(new LayoutPoint(double.NaN, double.NaN));
            if (result.Count == 0 || result[^1] != start)
                result.Add(start);
            result.Add(end);
        }

        return result;
    }

    private static bool ClipTest(double p, double q, ref double t0, ref double t1)
    {
        if (p == 0)
            return q >= 0;

        var r = q / p;
        if (p < 0)
        {
            if (r > t1)
                return false;
            if (r > t0)
                t0 = r;
        }
        else
        {
            if (r < t0)
                return false;
            if (r < t1)
                t1 = r;
        }

        return true;
    }

    private static TrendlineFitKind ToFitKind(ChartTrendlineType type) =>
        type switch
        {
            ChartTrendlineType.Exponential => TrendlineFitKind.Exponential,
            ChartTrendlineType.Logarithmic => TrendlineFitKind.Logarithmic,
            ChartTrendlineType.Power => TrendlineFitKind.Power,
            ChartTrendlineType.MovingAverage => TrendlineFitKind.MovingAverage,
            ChartTrendlineType.Polynomial => TrendlineFitKind.Polynomial,
            _ => TrendlineFitKind.Linear,
        };

    // ---- Error bars (Std Error / Percentage / Fixed Value / Custom) -----------------------

    // Uses the shared error-amount policy so every plotted series on every chart family that
    // supports error bars (column/bar/line/scatter/bubble/area — ChartTypeSupport.SupportsTrendlines)
    // draws identical whiskers on the portable rendering path. Like the trendline overlay, error bars are
    // attached per plotted series that carries them (ChartSeriesAdornmentExtensions.ResolveErrorBars),
    // matching Excel (every series in the plot can carry its own error bars).

    /// <summary>
    /// Attaches the error-bar overlay to <paramref name="seriesLayouts"/> for the column/line/area
    /// family, where the category index maps to the horizontal pixel axis via
    /// <paramref name="xToPixel"/> and the plotted value maps to <paramref name="yScale"/> (or the
    /// secondary axis, when the series uses one).
    /// </summary>
    private static void AttachErrorBars(
        ChartLayoutRequest request,
        List<SeriesLayout> seriesLayouts,
        Func<double, double> xToPixel,
        AxisScale primaryScale,
        AxisScale? secondaryScale,
        bool useSecondary,
        double[]? categoryPositions = null)
    {
        var chart = request.Chart;
        if (!chart.HasAnyErrorBars())
            return;

        foreach (var (s, series) in MatchSeriesLayouts(request, seriesLayouts))
        {
            if (chart.ResolveErrorBars(series.SeriesIndex) is not { } errorChart)
                continue;

            var onSecondary = useSecondary && ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, series.SeriesIndex) && secondaryScale is not null;
            var yScale = onSecondary ? secondaryScale! : primaryScale;

            // Mirrors the same blank-handling every column/line/area layout uses (LayoutColumnSeries/
            // LayoutLineSeries): a blank cell contributes a zero-valued anchor when BlankDisplayMode
            // is Zero, otherwise it is skipped entirely, so the error-bar overlay never draws a
            // whisker at a point the series geometry itself has no marker for.
            var bars = seriesLayouts[s].Bars.ToDictionary(bar => bar.PointIndex);
            var points = seriesLayouts[s].Points
                .Where(point => double.IsFinite(point.Position.X) && double.IsFinite(point.Position.Y))
                .ToDictionary(point => point.PointIndex);
            var stackedColumns = chart.Type is ChartType.StackedColumn or ChartType.PercentStackedColumn;
            var anchors = new List<(int Index, double Value, double PerpendicularValue, LayoutPoint Pixel)>(series.Values.Count);
            for (var i = 0; i < series.Values.Count; i++)
            {
                double v;
                if (series.Values[i] is { } actual && double.IsFinite(actual))
                    v = actual;
                else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero &&
                         !ChartRenderPolicyPlanner.IsComboScatterSeries(chart, series.SeriesIndex))
                    v = 0;
                else
                    continue;

                var categoryValue = CategoryX(categoryPositions, i);
                LayoutPoint pixel;
                if (bars.TryGetValue(i, out var bar))
                {
                    var y = stackedColumns
                        ? v >= 0 ? bar.Rect.Top : bar.Rect.Bottom
                        : yScale.Transform(v);
                    pixel = new LayoutPoint(bar.Rect.Center.X, y);
                    if (stackedColumns)
                        v = yScale.InverseTransform(y);
                }
                else if (points.TryGetValue(i, out var point))
                {
                    // Stacked lines and areas are plotted at the cumulative value.
                    pixel = point.Position;
                    v = point.DataY;
                }
                else if (seriesLayouts[s].Kind == SeriesGeometryKind.Columns)
                    continue;
                else
                    pixel = new LayoutPoint(xToPixel(categoryValue), yScale.Transform(v));

                anchors.Add((i, v, categoryValue, pixel));
            }

            var whiskers = BuildErrorBarWhiskers(errorChart, anchors, isHorizontal: false, yScale, xToPixel,
                DateCategoryUnit(categoryPositions));
            if (whiskers is not null)
                seriesLayouts[s] = seriesLayouts[s] with { ErrorBars = whiskers };
        }
    }

    /// <summary>
    /// Attaches the error-bar overlay for the horizontal Bar/StackedBar/PercentStackedBar/ThreeDBar
    /// family, where the category index maps to the vertical pixel axis via
    /// <paramref name="categoryScale"/> and the plotted value maps to the horizontal
    /// <paramref name="valueScale"/> — the mirror image of <see cref="AttachErrorBars"/> (matching the
    /// source renderer's isBarOrientedHorizontal path, which always whiskers along the value/X axis).
    /// </summary>
    private static void AttachBarErrorBars(
        ChartLayoutRequest request,
        List<SeriesLayout> seriesLayouts,
        AxisScale categoryScale,
        AxisScale valueScale,
        double[]? categoryPositions = null,
        AxisScale? secondaryScale = null)
    {
        var chart = request.Chart;
        if (!chart.HasAnyErrorBars())
            return;

        foreach (var (s, series) in MatchSeriesLayouts(request, seriesLayouts))
        {
            if (chart.ResolveErrorBars(series.SeriesIndex) is not { } errorChart)
                continue;

            var seriesScale = seriesLayouts[s].UsesSecondaryAxis ? secondaryScale ?? valueScale : valueScale;
            // Mirrors LayoutBar's own blank-handling (BlankDisplayMode.Zero ⇒ zero-valued anchor,
            // otherwise skipped) so the overlay never draws a whisker at a point with no bar.
            var bars = seriesLayouts[s].Bars.ToDictionary(bar => bar.PointIndex);
            var stacked = chart.Type is ChartType.StackedBar or ChartType.PercentStackedBar;
            var anchors = new List<(int Index, double Value, double PerpendicularValue, LayoutPoint Pixel)>(series.Values.Count);
            for (var i = 0; i < series.Values.Count; i++)
            {
                double v;
                if (series.Values[i] is { } actual && double.IsFinite(actual))
                    v = actual;
                else if (!stacked && chart.BlankDisplayMode == ChartBlankDisplayMode.Zero)
                    v = 0;
                else
                    continue;

                if (!bars.TryGetValue(i, out var bar))
                    continue;

                // Clustered bars occupy separate slots within each category. Stack endpoints
                // also differ from the raw series value.
                var x = stacked
                    ? v >= 0 ? bar.Rect.Right : bar.Rect.Left
                    : seriesScale.Transform(v);
                if (stacked)
                    v = seriesScale.InverseTransform(x);
                anchors.Add((i, v, CategoryX(categoryPositions, i), new LayoutPoint(x, bar.Rect.Center.Y)));
            }

            var whiskers = BuildErrorBarWhiskers(errorChart, anchors, isHorizontal: true, seriesScale, categoryScale.Transform,
                DateCategoryUnit(categoryPositions));
            if (whiskers is not null)
                seriesLayouts[s] = seriesLayouts[s] with { ErrorBars = whiskers };
        }
    }

    /// <summary>
    /// Attaches the error-bar overlay for scatter/bubble series, where each point's own X value (not
    /// the category index) maps through <paramref name="xScale"/>. Whiskers run along Y by default,
    /// matching every other family, unless the chart XML explicitly requests X-direction error bars
    /// (only meaningful — and only ever set by Excel — for Scatter/Bubble, whose X axis carries real
    /// values rather than a category index), mirroring the source renderer exactly.
    /// </summary>
    private static void AttachScatterErrorBars(
        ChartLayoutRequest request,
        List<SeriesLayout> seriesLayouts,
        AxisScale xScale,
        AxisScale yScale,
        AxisScale? secondaryScale = null)
    {
        var chart = request.Chart;
        if (!chart.HasAnyErrorBars())
            return;

        foreach (var (s, series) in MatchSeriesLayouts(request, seriesLayouts))
        {
            var layouts = new List<ErrorBarLayout>();
            foreach (var errorChart in ResolveErrorBarDirections(chart, series.SeriesIndex, true))
            {

                var seriesScale = seriesLayouts[s].UsesSecondaryAxis ? secondaryScale ?? yScale : yScale;
                var isHorizontal = errorChart.ErrorBarAxisDirection == ChartErrorBarAxisDirection.X;
                var anchors = new List<(int Index, double Value, double PerpendicularValue, LayoutPoint Pixel)>(series.Values.Count);
                for (var i = 0; i < series.Values.Count; i++)
                {
                    if (!TryGetPlottedScatterPoint(chart, series, i, out var x, out var y))
                        continue;
                    var pixel = new LayoutPoint(xScale.Transform(x), seriesScale.Transform(y));
                    // The amount kind (Standard Error/Percentage/Fixed) is always computed off the
                    // plotted value the whisker direction runs along, mirroring GetErrorBarAnchorPoints'
                    // `values[i] = isHorizontal ? points[i].X : points[i].Y`.
                    anchors.Add((i, isHorizontal ? x : y, isHorizontal ? y : x, pixel));
                }

                var perpendicularScale = isHorizontal ? seriesScale : xScale;
                var whiskers = BuildErrorBarWhiskers(errorChart, anchors, isHorizontal, isHorizontal ? xScale : seriesScale, perpendicularScale.Transform);
                if (whiskers is not null)
                    layouts.Add(whiskers);
            }
            if (layouts.Count > 0)
                seriesLayouts[s] = seriesLayouts[s] with { ErrorBars = layouts[0], AdditionalErrorBars = layouts.Skip(1).ToArray() };
        }
    }

    private static IEnumerable<ChartModel> ResolveErrorBarDirections(ChartModel chart, int seriesIndex, bool includeAdditional)
    {
        if (chart.ResolveErrorBars(seriesIndex) is not { } primary)
            yield break;
        yield return primary;
        if (!includeAdditional) yield break;

        // Rendering projections can contain multiple typed entries for a series.
        foreach (var entry in chart.SeriesErrorBars.Where(entry => entry.SeriesIndex == seriesIndex).Skip(1))
        {
            var projection = chart.ShallowClone();
            entry.ApplyTo(projection);
            yield return projection;
        }
        foreach (var raw in chart.AdditionalSeriesErrorBarsXml.Where(entry => entry.SeriesIndex == seriesIndex))
        {
            if (ChartErrorBarXmlReader.Read(raw.RawXml, seriesIndex) is not { } entry) continue;
            var projection = chart.ShallowClone();
            entry.ApplyTo(projection);
            yield return projection;
        }
    }

    /// <summary>
    /// Builds the whisker overlay for one series from its plotted (index, value, perpendicular value, pixel-anchor)
    /// triples, mirroring the source renderer's native whisker materialization: computes each point's
    /// plus/minus amount per <see cref="ChartModel.ErrorBarKind"/>, maps it through
    /// <paramref name="amountScale"/> (the axis the whisker direction runs along, so amounts are
    /// expressed and transformed in the same data units as the plotted value) to get the whisker's
    /// pixel half-length, and builds the perpendicular end-cap tick endpoints. Returns null when no
    /// point has a positive amount on either side (nothing to draw), matching the source renderer's
    /// `any` guard that skips adding an empty whiskers series.
    /// </summary>
    private static ErrorBarLayout? BuildErrorBarWhiskers(
        ChartModel chart,
        IReadOnlyList<(int Index, double Value, double PerpendicularValue, LayoutPoint Pixel)> anchors,
        bool isHorizontal,
        AxisScale amountScale,
        Func<double, double> perpendicularToPixel,
        double perpendicularUnit = 1)
    {
        if (anchors.Count == 0)
            return null;

        var values = new double[anchors.Count];
        for (var i = 0; i < anchors.Count; i++)
            values[i] = anchors[i].Value;

        var customPlus = ChartRenderPolicyPlanner.ParseErrorBarRangeCache(chart.ErrorBarPlusRangeCacheXml, preserveIndexes: true);
        var customMinus = ChartRenderPolicyPlanner.ParseErrorBarRangeCache(chart.ErrorBarMinusRangeCacheXml, preserveIndexes: true) ?? customPlus;

        var endCapHalfWidth = 0.08 * perpendicularUnit;

        var whiskers = new List<ErrorBarWhisker>(anchors.Count);
        var any = false;
        for (var i = 0; i < anchors.Count; i++)
        {
            var amounts = ChartRenderPolicyPlanner.ResolveErrorBarAmounts(
                chart,
                values,
                i,
                customPlus,
                customMinus,
                anchors[i].Index);
            var plus = amounts.Plus;
            var minus = amounts.Minus;
            if (plus <= 0 && minus <= 0)
                continue;

            any = true;
            var (index, anchorValue, perpendicularValue, anchorPixel) = anchors[i];

            // Standard Deviation whiskers hang off the series mean, not the point (Excel measured).
            var value = ChartRenderPolicyPlanner.ResolveErrorBarCenter(chart, values, i);
            var pixel = value == anchorValue
                ? anchorPixel
                : isHorizontal
                    ? new LayoutPoint(amountScale.Transform(value), anchorPixel.Y)
                    : new LayoutPoint(anchorPixel.X, amountScale.Transform(value));

            LayoutPoint PixelAt(double coordinate) =>
                isHorizontal ? new LayoutPoint(coordinate, pixel.Y) : new LayoutPoint(pixel.X, coordinate);

            var plusEnd = plus > 0 ? PixelAt(amountScale.Transform(value + plus)) : pixel;
            var minusEnd = minus > 0 ? PixelAt(amountScale.Transform(value - minus)) : pixel;

            LayoutPoint PerpendicularAt(LayoutPoint end, double offset) =>
                isHorizontal
                    ? new LayoutPoint(end.X, end.Y + offset)
                    : new LayoutPoint(end.X + offset, end.Y);

            // WPF's AddWhisker offsets cap endpoints by -0.08/+0.08 data units along the
            // perpendicular axis. Transform each endpoint independently: on a logarithmic
            // axis the distances from the anchor are asymmetric in pixel space.
            var perpendicularPixel = perpendicularToPixel(perpendicularValue);
            var capStartOffset = perpendicularToPixel(perpendicularValue - endCapHalfWidth) - perpendicularPixel;
            var capEndOffset = perpendicularToPixel(perpendicularValue + endCapHalfWidth) - perpendicularPixel;

            whiskers.Add(new ErrorBarWhisker(
                index,
                pixel,
                plusEnd,
                minusEnd,
                HasPlus: plus > 0,
                HasMinus: minus > 0,
                PlusCapStart: plus > 0 ? PerpendicularAt(plusEnd, capStartOffset) : plusEnd,
                PlusCapEnd: plus > 0 ? PerpendicularAt(plusEnd, capEndOffset) : plusEnd,
                MinusCapStart: minus > 0 ? PerpendicularAt(minusEnd, capStartOffset) : minusEnd,
                MinusCapEnd: minus > 0 ? PerpendicularAt(minusEnd, capEndOffset) : minusEnd));
        }

        if (!any)
            return null;

        return new ErrorBarLayout { Whiskers = whiskers, EndCaps = chart.ErrorBarEndCaps, Style = chart };
    }

    // ---- Data-label helpers ---------------------------------------------------------------

    private static void AddCartesianDataLabel(
        ChartLayoutRequest request,
        List<DataLabelBox> dataLabels,
        ChartSeriesData series,
        int pointIndex,
        double value,
        LayoutPoint anchor,
        AxisScale valueAxisScale,
        double? valueAxisPosition = null,
        double outsideDirection = 0,
        LayoutPoint? insideBaseAnchor = null,
        bool valueAxisHorizontal = false,
        LayoutPoint? centerAnchor = null,
        bool bestFitCenters = false,
        double? percentageFraction = null)
    {
        var chart = request.Chart;
        if (!ChartDataLabelTextPlanner.ShouldRenderLabel(chart, series.SeriesIndex, pointIndex))
            return;

        // Excel only applies showDLblsOverMax to 2-D charts. In Office, labels below an
        // explicitly bounded axis minimum are governed by the same setting as labels above
        // the maximum, even though the OOXML element name mentions only the maximum.
        var isThreeDimensional = chart.Type is ChartType.ThreeDColumn or ChartType.ThreeDBar or
            ChartType.ThreeDLine or ChartType.ThreeDArea or ChartType.ThreeDPie or ChartType.ThreeDSurface;
        if (!chart.ShowDataLabelsOverMaximum && !isThreeDimensional &&
            ((valueAxisPosition ?? value) < valueAxisScale.Minimum ||
             (valueAxisPosition ?? value) > valueAxisScale.Maximum))
            return;

        var category = pointIndex < request.Categories.Count ? request.Categories[pointIndex] : "";
        var seriesDataLabelFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == series.SeriesIndex);
        var pointDataLabelFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
            format.SeriesIndex == series.SeriesIndex && format.PointIndex == pointIndex);
        pointDataLabelFormat = LiveChartDataLabelNumberFormatResolver.ResolvePointFormat(
            request, series.SeriesIndex, pointIndex, pointDataLabelFormat);
        var bubbleSize = pointIndex < (series.SizeValues?.Count ?? 0) ? series.SizeValues![pointIndex] : null;
        var text = ChartDataLabelTextPlanner.FormatDataLabel(
            chart, series.Name ?? "", category, value, seriesDataLabelFormat, pointDataLabelFormat, bubbleSize, percentageFraction);
        if (string.IsNullOrEmpty(text) && !ChartDataLabelTextPlanner.ShowLegendKey(chart, series.SeriesIndex, pointIndex))
            return;

        var fontSize = ChartDataLabelTextPlanner.ResolveFontSize(chart, series.SeriesIndex, pointIndex);
        var size = ChartDataLabelMeasure.Measure(request, text, series.SeriesIndex, pointIndex, fontSize);
        var position = ChartDataLabelTextPlanner.ResolvePosition(chart, series.SeriesIndex, pointIndex);
        anchor = PositionDataLabel(position, RotatedDataLabelSize(chart, size), anchor, outsideDirection, insideBaseAnchor,
            valueAxisHorizontal, centerAnchor, bestFitCenters);

        dataLabels.Add(new DataLabelBox(series.SeriesIndex, pointIndex, text, anchor, CenteredRect(anchor, size), fontSize));
    }

    // Position using the on-screen extent while retaining the unrotated text box for painting.
    private static TextSize RotatedDataLabelSize(ChartModel chart, TextSize size)
    {
        if (chart.Type == ChartType.Funnel || !double.IsFinite(chart.DataLabelAngle))
            return size;
        var radians = chart.DataLabelAngle * Math.PI / 180;
        var cos = Math.Abs(Math.Cos(radians));
        var sin = Math.Abs(Math.Sin(radians));
        return new TextSize(size.Width * cos + size.Height * sin, size.Width * sin + size.Height * cos);
    }

    private static LayoutPoint PositionDataLabel(
        ChartDataLabelPosition position, TextSize size, LayoutPoint anchor, double outsideDirection,
        LayoutPoint? insideBaseAnchor, bool valueAxisHorizontal, LayoutPoint? centerAnchor, bool bestFitCenters)
    {
        if (bestFitCenters && position == ChartDataLabelPosition.BestFit)
            position = ChartDataLabelPosition.Center;
        switch (position)
        {
            case ChartDataLabelPosition.Center when centerAnchor is { } centered:
                anchor = centered;
                break;
            case ChartDataLabelPosition.Top:
                anchor = new LayoutPoint(anchor.X, anchor.Y - (size.Height / 2.0) - 2.0);
                break;
            case ChartDataLabelPosition.Bottom:
                anchor = new LayoutPoint(anchor.X, anchor.Y + (size.Height / 2.0) + 2.0);
                break;
            case ChartDataLabelPosition.Left:
                anchor = new LayoutPoint(anchor.X - (size.Width / 2.0) - 2.0, anchor.Y);
                break;
            case ChartDataLabelPosition.Right:
                anchor = new LayoutPoint(anchor.X + (size.Width / 2.0) + 2.0, anchor.Y);
                break;
            case ChartDataLabelPosition.InsideBase when insideBaseAnchor is { } baseAnchor:
                anchor = valueAxisHorizontal
                    ? new LayoutPoint(baseAnchor.X + (outsideDirection * ((size.Width / 2.0) + 2.0)), baseAnchor.Y)
                    : new LayoutPoint(baseAnchor.X, baseAnchor.Y + (outsideDirection * ((size.Height / 2.0) + 2.0)));
                break;
            case ChartDataLabelPosition.BestFit:
            case ChartDataLabelPosition.OutsideEnd:
            case ChartDataLabelPosition.InsideEnd when outsideDirection != 0:
                if (outsideDirection != 0)
                {
                    // Excel parks an end label beside the bar end (outside by default, inside for InsideEnd)
                    // instead of centring it on the bar's edge. The value axis is vertical for columns
                    // and horizontal for bars.
                    var inward = position == ChartDataLabelPosition.InsideEnd ? -1 : 1;
                    anchor = valueAxisHorizontal
                        ? new LayoutPoint(anchor.X + (outsideDirection * inward * ((size.Width / 2.0) + 2.0)), anchor.Y)
                        : new LayoutPoint(anchor.X, anchor.Y + (outsideDirection * inward * ((size.Height / 2.0) + 2.0)));
                }
                break;
        }

        return anchor;
    }

    // ---- Shared geometry helpers ----------------------------------------------------------

    private static int ResolveCategoryCount(ChartLayoutRequest request)
    {
        if (request.Categories.Count > 0)
            return request.Categories.Count;
        var max = 0;
        foreach (var series in request.Series)
            max = Math.Max(max, series.Values.Count);
        return max;
    }

    private static double Clamp0(AxisScale scale) => Math.Clamp(0, scale.Minimum, scale.Maximum);

    /// <summary>Converts a polar angle (degrees, clockwise from 12 o'clock) + radius to a pixel point.</summary>
    internal static LayoutPoint PolarToPixel(LayoutPoint center, double angleDegrees, double radius)
    {
        // 0° points straight up; clockwise positive. Screen Y grows downward.
        var radians = (Math.PI / 180.0) * angleDegrees;
        var x = center.X + (radius * Math.Sin(radians));
        var y = center.Y - (radius * Math.Cos(radians));
        return new LayoutPoint(x, y);
    }

    private static LayoutRect CenteredRect(LayoutPoint center, TextSize size) =>
        new(center.X - (size.Width / 2), center.Y - (size.Height / 2), size.Width, size.Height);

    // ---- Funnel ---------------------------------------------------------------------------

    // Funnel: horizontal bars centered on a vertical axis, widths proportional to value, stacked
    // top-to-bottom (first item widest, last narrowest). Produces Bars geometry (horizontal).
    // Math mirrors WPF BuildFunnelModel: halfWidth = value/maxVal * 0.45, placed at index i.
    // Per-stage colors are resolved by renderers from the active workbook's Excel Accent palette.
    private static ChartLayout LayoutFunnel(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        var series = request.Series.Count > 0 ? request.Series[0] : null;
        var allValues = new List<(int Index, double Value, string Label)>();
        var maxVal = 0.0;
        if (series is not null)
        {
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (series.Values[i] is not { } v)
                    continue;
                var absVal = Math.Abs(v);
                var label = i < request.Categories.Count ? request.Categories[i] : $"Stage {i + 1}";
                allValues.Add((i, absVal, label));
                if (absVal > maxVal)
                    maxVal = absVal;
            }
        }

        if (allValues.Count == 0 || maxVal <= 0)
        {
            return new ChartLayout
            {
                Type = chart.Type,
                PlotArea = plot.ToRect(),
                Series = [],
                Legend = legend,
            };
        }

        var n = allValues.Count;

        // Funnel axis: category-Y runs 0..n-1 (top-to-bottom), value-X is symmetric around 0.5
        // mirroring WPF's 0..1 X range. We map to pixel coords directly rather than going through
        // AxisScale because funnel axes are hidden — we just need the plot-rect extents.
        var plotW = plot.Width;
        var plotH = plot.Height;
        const double valueAxisMaximum = 0.5;
        var valueAxisMinimum = -(n + 0.1);
        var valueAxisSpan = valueAxisMaximum - valueAxisMinimum;
        double MapY(double value) => plot.Top + (valueAxisMaximum - value) / valueAxisSpan * plotH;
        var half = 0.45; // max half-width fraction of plot width

        var bars = new List<SeriesBar>(n);
        var dataLabels = new List<DataLabelBox>(n);
        for (var i = 0; i < n; i++)
        {
            var (index, value, label) = allValues[i];
            var barHalfW = value / maxVal * half * plotW;
            var cx = plot.Left + plotW / 2;
            var yTop = MapY(-i);
            var yBot = MapY(-(i + 0.9));
            var rect = LayoutRect.FromCorners(cx - barHalfW, yTop, cx + barHalfW, yBot);
            bars.Add(new SeriesBar(index, value, rect));

            // WPF's Funnel renderer always shows a centered white stage label, independent of the
            // chart's general ShowDataLabels flag.
            var anchor = rect.Center;
            var size = request.TextMeasurer.Measure(label, null, 10, false, false);
            dataLabels.Add(new DataLabelBox(series?.SeriesIndex ?? 0, index, label, anchor, CenteredRect(anchor, size)));
        }

        var seriesLayout = new SeriesLayout
        {
            SeriesIndex = series?.SeriesIndex ?? 0,
            Name = series?.Name,
            Kind = SeriesGeometryKind.Bars,
            Bars = bars,
        };

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            Series = [seriesLayout],
            Legend = legend,
            DataLabels = dataLabels,
        };
    }

    // ---- Waterfall ------------------------------------------------------------------------

    // Waterfall: vertical floating bars — each bar starts at the running total of prior values.
    // Increase/decrease/total bars are colored differently. Connectors are emitted as WaterfallConnectors.
    // Math: uses the existing WaterfallBarPlanner.Compute() from Core.Model (same as WPF renderer).
    private static ChartLayout LayoutWaterfall(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);
        var categoryCount = ResolveCategoryCount(request);

        // Collect values from the first series (waterfall is single-series).
        var series = request.Series.Count > 0 ? request.Series[0] : null;
        var rawValues = new List<double>(categoryCount);
        if (series is not null)
        {
            foreach (var v in series.Values)
                rawValues.Add(v ?? 0.0);
        }

        // Waterfall geometry is computed by the shared WaterfallBarPlanner (ported from WPF).
        var plan = WaterfallBarPlanner.Compute(
            rawValues,
            chart.WaterfallTotalPointIndices,
            WaterfallNullTotalsPolicy.LastPointIsTotal);

        // Compute the full value range so we can build a proper value axis.
        var yMin = double.PositiveInfinity;
        var yMax = double.NegativeInfinity;
        foreach (var bar in plan)
        {
            yMin = Math.Min(yMin, bar.Bottom);
            yMax = Math.Max(yMax, bar.Top);
        }
        if (double.IsInfinity(yMin) || double.IsInfinity(yMax))
        {
            yMin = 0;
            yMax = 1;
        }

        var categoryScale = AxisScale.CreateIndexAxis(-0.5, Math.Max(0.5, plan.Count - 0.5), plot, AxisSide.Bottom);
        var valueScale = AxisScale.CreateValueAxis(
            yMin, yMax, plot, AxisSide.Left,
            chart.YAxisMinimum, chart.YAxisMaximum, chart.YAxisMajorUnit);

        const double WaterfallHalfWidth = 0.35;
        var bars = new List<SeriesBar>(plan.Count);
        var connectors = new List<(LayoutPoint Left, LayoutPoint Right)>(plan.Count);

        for (var i = 0; i < plan.Count; i++)
        {
            var bar = plan[i];
            var color = ChartRenderPolicyPlanner.ResolveWaterfallBarColor(bar.Kind);

            var x0 = categoryScale.Transform(i - WaterfallHalfWidth);
            var x1 = categoryScale.Transform(i + WaterfallHalfWidth);
            var yLow = valueScale.Transform(bar.Bottom);
            var yHigh = valueScale.Transform(bar.Top);
            var rect = LayoutRect.FromCorners(x0, yHigh, x1, yLow);
            bars.Add(new SeriesBar(i, rawValues.Count > i ? rawValues[i] : 0, rect, color) { WaterfallKind = bar.Kind });

            // Connector line: horizontal segment at the cumulative-after level, connecting right
            // edge of bar i to the left edge of bar i+1. Mirrors WPF AddWaterfallConnector.
            if (i < plan.Count - 1)
            {
                var cy = valueScale.Transform(bar.CumulativeAfter);
                var leftPt  = new LayoutPoint(x1, cy);
                var rightPt = new LayoutPoint(categoryScale.Transform(i + 1 - WaterfallHalfWidth), cy);
                connectors.Add((leftPt, rightPt));
            }
        }

        // Category labels
        var catLabels = new List<string>(plan.Count);
        for (var i = 0; i < plan.Count; i++)
            catLabels.Add(i < request.Categories.Count ? request.Categories[i] : $"Point {i + 1}");

        var catAxis = BuildWaterfallCategoryAxis(request, categoryScale, catLabels, valueScale.Transform(Clamp0(valueScale)));
        var valAxis = BuildValueAxisLayout(chart, valueScale, AxisSide.Left, plot.Left, chart.YAxisNumberFormat, chart.YAxisNumberFormatCode, chart.YAxisLabelAngle);

        var seriesLayout = new SeriesLayout
        {
            SeriesIndex = series?.SeriesIndex ?? 0,
            Name = series?.Name,
            Kind = SeriesGeometryKind.Columns,
            Bars = bars,
            WaterfallConnectors = connectors,
        };

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            CategoryAxis = catAxis,
            ValueAxis = valAxis,
            Series = [seriesLayout],
            Legend = legend,
        };
    }

    private static AxisLayout BuildWaterfallCategoryAxis(
        ChartLayoutRequest request,
        AxisScale scale,
        List<string> labels,
        double linePosition)
    {
        var ticks = new List<AxisTick>(labels.Count);
        for (var i = 0; i < labels.Count; i++)
            ticks.Add(new AxisTick(i, scale.Transform(i), labels[i]));

        return new AxisLayout
        {
            Side = AxisSide.Bottom,
            Title = request.Chart.XAxisTitle,
            LinePosition = linePosition,
            Ticks = ticks,
            Scale = scale,
        };
    }

    // ---- Histogram ------------------------------------------------------------------------

    // Histogram: bin the single data series into equal-width buckets (using HistogramBinPlanner,
    // the same binning logic the WPF renderer uses), then emit one SeriesBar per bin. Category
    // labels are the bin-range strings produced by the planner. Math is fully ported from WPF.
    private static ChartLayout LayoutHistogram(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        // Collect all numeric values from the first series.
        var series = request.Series.Count > 0 ? request.Series[0] : null;
        var rawValues = new List<double>();
        if (series is not null)
        {
            foreach (var v in series.Values)
                if (v is { } val)
                    rawValues.Add(val);
        }

        if (rawValues.Count == 0)
        {
            return new ChartLayout
            {
                Type = chart.Type,
                PlotArea = plot.ToRect(),
                Series = [],
                Legend = legend,
            };
        }

        // Binning: uses HistogramBinPlanner from Core.Model (same as WPF renderer).
        var bins = HistogramBinPlanner.Compute(rawValues, chart.HistogramBinning ?? new HistogramBinningModel());
        if (bins.Count == 0)
        {
            return new ChartLayout
            {
                Type = chart.Type,
                PlotArea = plot.ToRect(),
                Series = [],
                Legend = legend,
            };
        }

        var maxCount = bins.Max(b => b.Count);
        var categoryScale = AxisScale.CreateIndexAxis(-0.5, Math.Max(0.5, bins.Count - 0.5), plot, AxisSide.Bottom);
        var valueScale = AxisScale.CreateValueAxis(
            0, Math.Max(1, maxCount), plot, AxisSide.Left,
            chart.YAxisMinimum, chart.YAxisMaximum, chart.YAxisMajorUnit);

        const double HistogramHalfWidth = 0.5; // Excel: gap width 0, columns touch
        var bars = new List<SeriesBar>(bins.Count);
        var baselineY = valueScale.Transform(0);
        for (var i = 0; i < bins.Count; i++)
        {
            var bin = bins[i];
            var x0 = categoryScale.Transform(i - HistogramHalfWidth);
            var x1 = categoryScale.Transform(i + HistogramHalfWidth);
            var yHigh = valueScale.Transform(bin.Count);
            var rect = LayoutRect.FromCorners(x0, yHigh, x1, baselineY);
            bars.Add(new SeriesBar(i, bin.Count, rect));
        }

        // Category axis ticks use bin labels (e.g. "0–10", "10–20").
        var catTicks = new List<AxisTick>(bins.Count);
        for (var i = 0; i < bins.Count; i++)
            catTicks.Add(new AxisTick(i, categoryScale.Transform(i), bins[i].Label));

        var catAxis = new AxisLayout
        {
            Side = AxisSide.Bottom,
            Title = chart.XAxisTitle,
            LinePosition = baselineY,
            Ticks = catTicks,
            Scale = categoryScale,
        };

        var valAxis = BuildValueAxisLayout(
            chart, valueScale, AxisSide.Left, plot.Left,
            chart.YAxisNumberFormat, chart.YAxisNumberFormatCode, chart.YAxisLabelAngle);

        var seriesLayout = new SeriesLayout
        {
            SeriesIndex = series?.SeriesIndex ?? 0,
            Name = series?.Name,
            Kind = SeriesGeometryKind.Columns,
            Bars = bars,
            AreaBaseline = baselineY,
        };

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            CategoryAxis = catAxis,
            ValueAxis = valAxis,
            Series = [seriesLayout],
            Legend = legend,
        };
    }

    // ---- Pareto ---------------------------------------------------------------------------

    // Pareto: histogram-style bars sorted descending by value + a cumulative-% line on a secondary
    // axis (0–100%). Bars are sorted by value (largest first), the cumulative line plots the
    // running percentage at each bar's right edge. Math matches WPF BuildParetoModel.
    private static ChartLayout LayoutPareto(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        var series = request.Series.Count > 0 ? request.Series[0] : null;

        // WPF's Pareto renderer combines duplicate category labels before sorting and computing
        // cumulative percentages. Preserve the first-seen category order for ties.
        var labels = new List<string>();
        var totalsByLabel = new Dictionary<string, double>(StringComparer.Ordinal);
        var total = 0.0;
        if (series is not null)
        {
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (series.Values[i] is not { } v)
                    continue;
                var label = i < request.Categories.Count ? request.Categories[i] : $"Item {i + 1}";
                if (!totalsByLabel.ContainsKey(label))
                    labels.Add(label);
                totalsByLabel[label] = totalsByLabel.TryGetValue(label, out var current) ? current + v : v;
                total += v;
            }
        }

        var items = labels.Select(label => (Label: label, Value: totalsByLabel[label])).ToList();

        // Sort descending by value (Pareto order).
        items.Sort((a, b) => b.Value.CompareTo(a.Value));
        var n = items.Count;

        if (n == 0)
        {
            return new ChartLayout
            {
                Type = chart.Type,
                PlotArea = plot.ToRect(),
                Series = [],
                Legend = legend,
            };
        }

        var maxValue = items.Count > 0 ? items[0].Value : 1;
        var categoryScale = AxisScale.CreateIndexAxis(-0.5, Math.Max(0.5, n - 0.5), plot, AxisSide.Bottom);
        var valueScale = AxisScale.CreateValueAxis(
            0, Math.Max(1, maxValue), plot, AxisSide.Left,
            chart.YAxisMinimum, chart.YAxisMaximum, chart.YAxisMajorUnit);

        // Secondary axis: 0–100% for the cumulative line.
        var pctScale = AxisScale.CreateValueAxis(0, 100, plot, AxisSide.Right, explicitMin: 0, explicitMax: 100, explicitStep: 20);

        const double ParetoHalfWidth = 0.40;
        var bars = new List<SeriesBar>(n);
        var linePoints = new List<SeriesPoint>(n);
        var baselineY = valueScale.Transform(0);
        var runningSum = 0.0;

        for (var i = 0; i < n; i++)
        {
            var (_, value) = items[i];

            // Bar geometry.
            var x0 = categoryScale.Transform(i - ParetoHalfWidth);
            var x1 = categoryScale.Transform(i + ParetoHalfWidth);
            var yHigh = valueScale.Transform(value);
            var rect = LayoutRect.FromCorners(x0, yHigh, x1, baselineY);
            bars.Add(new SeriesBar(i, value, rect));

            // Cumulative % line point at the right edge of each bar (bar center x).
            runningSum += value;
            var pct = total > 0 ? 100.0 * runningSum / total : 0;
            var px = categoryScale.Transform(i);
            var py = pctScale.Transform(pct);
            linePoints.Add(new SeriesPoint(i, i, pct, new LayoutPoint(px, py)));
        }

        // Category axis ticks from the sorted labels.
        var catTicks = new List<AxisTick>(n);
        for (var i = 0; i < n; i++)
            catTicks.Add(new AxisTick(i, categoryScale.Transform(i), items[i].Label));

        var catAxis = new AxisLayout
        {
            Side = AxisSide.Bottom,
            Title = chart.XAxisTitle,
            LinePosition = baselineY,
            Ticks = catTicks,
            Scale = categoryScale,
        };

        var valAxis = BuildValueAxisLayout(
            chart, valueScale, AxisSide.Left, plot.Left,
            chart.YAxisNumberFormat, chart.YAxisNumberFormatCode, chart.YAxisLabelAngle,
            defaultTitle: "Count");

        // Right axis: 0–100% with 20% major ticks.
        var pctTicks = new List<AxisTick>();
        for (var pct = 0; pct <= 100; pct += 20)
            pctTicks.Add(new AxisTick(pct, pctScale.Transform(pct), $"{pct}%"));

        var pctAxis = new AxisLayout
        {
            Side = AxisSide.Right,
            Title = "%",
            LinePosition = plot.Right,
            Ticks = pctTicks,
            Scale = pctScale,
        };

        // Bars series (index 0 of the layout) + cumulative-% line (index 1, uses secondary axis).
        var barSeries = new SeriesLayout
        {
            SeriesIndex = series?.SeriesIndex ?? 0,
            Name = series?.Name,
            Kind = SeriesGeometryKind.Columns,
            Bars = bars,
            AreaBaseline = baselineY,
        };

        // The line series gets SeriesIndex = -1 (a sentinel that does not appear in ChartModel.SeriesFormats),
        // flagged as secondary so the renderer knows it maps to the right axis.
        var lineSeries = new SeriesLayout
        {
            SeriesIndex = -1,
            Name = "%",
            Kind = SeriesGeometryKind.Line,
            Points = linePoints,
            UsesSecondaryAxis = true,
        };

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            CategoryAxis = catAxis,
            ValueAxis = valAxis,
            SecondaryValueAxis = pctAxis,
            Series = [barSeries, lineSeries],
            Legend = legend,
        };
    }

    // ---- Box-and-Whisker -----------------------------------------------------------------

    // Box-and-Whisker: one box per series column. Each column of values is sorted; Q1/median/Q3
    // are computed via linear interpolation (mirrors WPF BoxPercentile). IQR-based fences
    // (1.5×IQR) determine whisker extents. Box: Q1→Q3 rect. Median: horizontal line.
    // Whiskers: vertical lines from box edges to fence extremes. Outliers: small circles.
    // Uses Columns geometry kind (box rect as SeriesBar) + SeriesPoints for median/whiskers.
    private static ChartLayout LayoutBoxAndWhisker(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        // Collect one set of values per series — each series is one box.
        var boxes = new List<BoxWhiskerStat>(request.Series.Count);
        for (var si = 0; si < request.Series.Count; si++)
        {
            var series = request.Series[si];
            var statistics = ChartRenderPolicyPlanner.PlanBoxAndWhisker(series.Values);
            if (statistics is null)
                continue;

            boxes.Add(new BoxWhiskerStat(
                si,
                statistics.LowerWhisker,
                statistics.FirstQuartile,
                statistics.Median,
                statistics.ThirdQuartile,
                statistics.UpperWhisker,
                statistics.Outliers));
        }

        if (boxes.Count == 0)
        {
            return new ChartLayout
            {
                Type = chart.Type,
                PlotArea = plot.ToRect(),
                Series = [],
                Legend = legend,
            };
        }

        // Value range from all box extents.
        var yMin = double.PositiveInfinity;
        var yMax = double.NegativeInfinity;
        foreach (var b in boxes)
        {
            yMin = Math.Min(yMin, b.LowerWhisker);
            yMax = Math.Max(yMax, b.UpperWhisker);
            foreach (var o in b.Outliers) { yMin = Math.Min(yMin, o); yMax = Math.Max(yMax, o); }
        }
        if (double.IsInfinity(yMin) || double.IsInfinity(yMax)) { yMin = 0; yMax = 1; }

        // Empty series still occupy a category slot, as in the Windows renderer.
        var n = request.Series.Count;
        var categoryScale = AxisScale.CreateIndexAxis(-0.5, Math.Max(0.5, n - 0.5), plot, AxisSide.Bottom);
        var valueScale    = AxisScale.CreateValueAxis(yMin, yMax, plot, AxisSide.Left,
            chart.YAxisMinimum, chart.YAxisMaximum, chart.YAxisMajorUnit);

        // WPF's OxyPlot BoxPlotSeries uses BoxWidth = 0.4 category units.
        const double BoxHalfWidth = 0.20;
        // We emit multiple SeriesLayout: index 0 = boxes (Columns), index 1 = whisker/median lines (Line).
        var barsList   = new List<SeriesBar>();
        var linePoints = new List<SeriesPoint>(); // pairs: (lowerWhisker,top) then (UpperWhisker,bottom) then median
        var outlierPts = new List<SeriesPoint>();

        foreach (var b in boxes)
        {
            var i = b.SeriesIndex;
            // Box rect: Q1 → Q3.
            var cx   = categoryScale.Transform(i);
            var x0   = categoryScale.Transform(i - BoxHalfWidth);
            var x1   = categoryScale.Transform(i + BoxHalfWidth);
            var yQ1  = valueScale.Transform(b.Q1);
            var yQ3  = valueScale.Transform(b.Q3);
            barsList.Add(new SeriesBar(i, b.Q3 - b.Q1, LayoutRect.FromCorners(x0, yQ3, x1, yQ1)));

            // Median line: two sentinel points with same Y but different X used as a horizontal segment.
            var yMed = valueScale.Transform(b.Median);
            linePoints.Add(new SeriesPoint(i * 6 + 0, i - BoxHalfWidth, b.Median, new LayoutPoint(x0, yMed)));
            linePoints.Add(new SeriesPoint(i * 6 + 1, i + BoxHalfWidth, b.Median, new LayoutPoint(x1, yMed)));

            // Whisker lines: vertical center line from lowerWhisker to Q1, and Q3 to upperWhisker.
            // Encode as two-point line segments interleaved (renderer draws them as separate strokes).
            var yLow = valueScale.Transform(b.LowerWhisker);
            var yHigh = valueScale.Transform(b.UpperWhisker);
            // Lower whisker vertical: lowerWhisker → Q1
            linePoints.Add(new SeriesPoint(i * 6 + 2, i, b.LowerWhisker, new LayoutPoint(cx, yLow)));
            linePoints.Add(new SeriesPoint(i * 6 + 3, i, b.Q1,           new LayoutPoint(cx, yQ1)));
            // Upper whisker vertical: Q3 → upperWhisker
            linePoints.Add(new SeriesPoint(i * 6 + 4, i, b.Q3,           new LayoutPoint(cx, yQ3)));
            linePoints.Add(new SeriesPoint(i * 6 + 5, i, b.UpperWhisker, new LayoutPoint(cx, yHigh)));

            // Outlier points.
            foreach (var o in b.Outliers)
                outlierPts.Add(new SeriesPoint(i, i, o, new LayoutPoint(cx, valueScale.Transform(o))));
        }

        // Category ticks.
        var catTicks = new List<AxisTick>(n);
        for (var i = 0; i < n; i++)
        {
            var label = request.Series[i].Name ?? $"Series {i + 1}";
            catTicks.Add(new AxisTick(i, categoryScale.Transform(i), label));
        }

        var catAxis = new AxisLayout
        {
            Side = AxisSide.Bottom,
            Title = chart.XAxisTitle,
            LinePosition = valueScale.Transform(Math.Max(0, yMin)),
            Ticks = catTicks,
            Scale = categoryScale,
        };
        var valAxis = BuildValueAxisLayout(chart, valueScale, AxisSide.Left, plot.Left, chart.YAxisNumberFormat, chart.YAxisNumberFormatCode, chart.YAxisLabelAngle);

        // Boxes as Columns series (filled Q1-Q3 rect), whiskers/median as Line, outliers as ScatterPoints.
        var boxSeries = new SeriesLayout
        {
            SeriesIndex = 0,
            Name = "Box",
            Kind = SeriesGeometryKind.Columns,
            Bars = barsList,
        };
        // Whisker/median lines stored as SeriesPoints — the renderer handles BoxAndWhisker specially.
        var whiskerSeries = new SeriesLayout
        {
            SeriesIndex = -2, // sentinel: box whisker overlay
            Name = "Whiskers",
            Kind = SeriesGeometryKind.BoxWhiskers,
            Points = linePoints,
        };
        var outlierSeries = new SeriesLayout
        {
            SeriesIndex = -3,
            Name = "Outliers",
            Kind = SeriesGeometryKind.ScatterPoints,
            Points = outlierPts,
        };

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            CategoryAxis = catAxis,
            ValueAxis = valAxis,
            Series = outlierPts.Count > 0
                ? [boxSeries, whiskerSeries, outlierSeries]
                : [boxSeries, whiskerSeries],
            Legend = legend,
        };
    }

    private readonly record struct BoxWhiskerStat(
        int SeriesIndex,
        double LowerWhisker,
        double Q1,
        double Median,
        double Q3,
        double UpperWhisker,
        IReadOnlyList<double> Outliers);

    // ---- Treemap -------------------------------------------------------------------------

    // Treemap: tiles the plot rect into horizontal strips, each strip width proportional to its
    // value's share of the total. Single-row tiling (slice/dice) mirrors WPF BuildTreemapModel
    // which uses a single horizontal pass (width = value/total across the full plot height).
    // Each tile is a SeriesBar (rect) with a per-bar palette color.
    private static ChartLayout LayoutTreemap(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        // Collect positive values from the first series (treemap is single-series, per-category tiles).
        var series = request.Series.Count > 0 ? request.Series[0] : null;
        var items = new List<(int Index, double Value, string Label)>();
        var total = 0.0;
        if (series is not null)
        {
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (series.Values[i] is not { } v || v <= 0)
                    continue;
                var label = i < request.Categories.Count ? request.Categories[i] : $"Item {i + 1}";
                items.Add((i, v, label));
                total += v;
            }
        }

        if (items.Count == 0 || total <= 0)
        {
            return new ChartLayout
            {
                Type = chart.Type,
                PlotArea = plot.ToRect(),
                Series = [],
                Legend = legend,
            };
        }

        var bars = new List<SeriesBar>(items.Count);
        var plotLeft = plot.Left;
        var plotTop  = plot.Top;
        var plotW    = plot.Width;
        var plotH    = plot.Height;
        var curX     = plotLeft;

        for (var i = 0; i < items.Count; i++)
        {
            var (index, value, _) = items[i];
            // Last tile gets remainder to avoid floating-point gap.
            double tileW;
            if (i == items.Count - 1)
                tileW = plotLeft + plotW - curX;
            else
                tileW = value / total * plotW;

            var rect = new LayoutRect(curX, plotTop, Math.Max(1, tileW), plotH);
            // Treemap colors are a renderer concern because the active workbook theme is resolved
            // at paint time. WPF uses the Excel Accent palette rather than fixed chart colors.
            bars.Add(new SeriesBar(index, value, rect));
            curX += tileW;
        }

        // Category labels become data labels centered in each tile.
        var dataLabels = new List<DataLabelBox>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var (_, _, label) = items[i];
            var bar = bars[i];
            var anchor = bar.Rect.Center;
            var size = request.TextMeasurer.Measure(label, null, 10, false, false);
            dataLabels.Add(new DataLabelBox(0, bars[i].PointIndex, label, anchor, CenteredRect(anchor, size)));
        }

        var seriesLayout = new SeriesLayout
        {
            SeriesIndex = series?.SeriesIndex ?? 0,
            Name = series?.Name,
            Kind = SeriesGeometryKind.TreemapTiles,
            Bars = bars,
        };

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            Series = [seriesLayout],
            Legend = legend,
            DataLabels = dataLabels,
        };
    }

    // ---- Surface ------------------------------------------------------------------------

    // Excel's surface family: the data grid coloured by value bands, projected as a 3-D box (3-D
    // Surface / Wireframe 3-D Surface) or seen from straight above (Contour / Wireframe Contour).
    // The geometry and axis labels come from SurfaceChartPlanner; no AxisLayout is produced because
    // the projected axes run along the box edges.
    private static ChartLayout LayoutSurface(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);
        var plotRect = plot.ToRect();
        var geometry = SurfaceChartPlanner.Build(chart, request.Series, request.Categories, plotRect, request.TextMeasurer);
        if (geometry.Primitives.Count == 0)
        {
            return new ChartLayout
            {
                Type = chart.Type,
                PlotArea = plotRect,
                Series = [],
                Legend = legend,
                SurfaceBands = geometry.Bands,
            };
        }

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plotRect,
            Series =
            [
                new SeriesLayout
                {
                    SeriesIndex = 0,
                    Kind = SeriesGeometryKind.SurfacePolygons,
                    SurfacePrimitives = geometry.Primitives,
                },
            ],
            Legend = legend,
            FreeLabels = geometry.Labels,
            SurfaceBands = geometry.Bands,
        };
    }

    /// <summary>
    /// Maps a z-value to a cell fill color using a blue→yellow gradient that mirrors the desktop
    /// shell renderer's heatmap color scale (R: 68→255, G: 114→192, B: 196→0).
    /// </summary>
    public static CellColor GetSurfaceCellColor(double value, double minValue, double maxValue) =>
        ChartRenderPolicyPlanner.ResolveSurfaceCellColor(value, minValue, maxValue);

    // ---- Sunburst ------------------------------------------------------------------------

    // Sunburst: doughnut-ring approximation (matching WPF BuildSunburstModel: PieSeries with
    // InnerDiameter=0.35). Slices are proportional to value; each slice is a LayoutArc with
    // inner radius set to 35% of the outer radius. Uses PieSlices geometry kind.
    private static ChartLayout LayoutSunburst(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        var series = request.Series.Count > 0 ? request.Series[0] : null;
        var values = new List<(int Index, double Value, string Label)>();
        var total  = 0.0;
        if (series is not null)
        {
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (series.Values[i] is not { } v || v <= 0)
                    continue;
                var label = i < request.Categories.Count ? request.Categories[i] : $"Item {i + 1}";
                values.Add((i, v, label));
                total += v;
            }
        }

        var center      = plot.ToRect().Center;
        // Leave a label gutter outside the ring, like OxyPlot's PieSeries outside labels.
        var outerRadius = Math.Max(0, Math.Min(plot.Width, plot.Height) * 0.39);
        // WPF uses InnerDiameter=0.35, so innerRadius = outerRadius * 0.35.
        var innerRadius = outerRadius * 0.35;

        var slices     = new List<SeriesSlice>(values.Count);
        var dataLabels = new List<DataLabelBox>();
        var angle      = 0.0; // start at 12 o'clock, clockwise

        for (var s = 0; s < values.Count; s++)
        {
            var (index, value, label) = values[s];
            var fraction = total > 0 ? value / total : 0;
            var sweep    = fraction * 360.0;
            var arc      = new LayoutArc(center, outerRadius, innerRadius, angle, sweep);
            // WPF sets OutsideLabelFormat="{0}" and leaves InsideLabelFormat empty. OxyPlot's
            // {0} placeholder is the numeric slice value, and these labels are always visible.
            slices.Add(new SeriesSlice(index, value, fraction, label, arc, s));
            var valueLabel = value.ToString(CultureInfo.CurrentCulture);
            dataLabels.Add(BuildPieOutsideDataLabel(request, arc, 0, index, valueLabel));

            angle += sweep;
        }

        var seriesLayout = new SeriesLayout
        {
            SeriesIndex = series?.SeriesIndex ?? 0,
            Name = series?.Name,
            Kind = SeriesGeometryKind.PieSlices,
            Slices = slices,
        };

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            Series = [seriesLayout],
            Legend = legend,
            DataLabels = dataLabels,
        };
    }
}
