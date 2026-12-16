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
        var layout = LayoutCore(request);
        if (ResolveAxisTitleGutters(request, layout) is { } gutters)
            layout = LayoutCore(request.WithAxisTitleGutters(gutters.Left, gutters.Right, gutters.Bottom));

        return ChartManualLayoutApplier.ApplyDataLabelOffsets(request, layout);
    }

    private const double AxisTitleGutterPadding = 10;

    /// <summary>
    /// A titled axis needs room for its title outside the tick labels. The host's plot rectangle only leaves a
    /// fixed margin around the plot, so once the axes (and with them their sides) are known a second layout pass
    /// shrinks the plot by one title line on each titled edge. Null when no gutter is needed or one was already
    /// reserved (a manual plot-area layout owns the plot rectangle and is never shrunk further).
    /// </summary>
    private static (double Left, double Right, double Bottom)? ResolveAxisTitleGutters(ChartLayoutRequest request, ChartLayout layout)
    {
        if (!request.ReserveLegendGutter || request.AxisTitleGutterLeft > 0 || request.AxisTitleGutterRight > 0 || request.AxisTitleGutterBottom > 0)
            return null;
        if (request.Chart.PlotAreaLayout is not null)
            return null;

        double left = 0, right = 0, bottom = 0;
        foreach (var axis in new[] { layout.CategoryAxis, layout.ValueAxis, layout.SecondaryValueAxis })
        {
            if (axis is null || string.IsNullOrWhiteSpace(axis.Title))
                continue;

            var fontSize = request.Chart.AxisTitleFontSize > 0 ? request.Chart.AxisTitleFontSize : 12;
            var band = request.TextMeasurer.Measure(axis.Title, null, fontSize, false, false).Height + AxisTitleGutterPadding;
            switch (axis.Side)
            {
                case AxisSide.Left:
                    left = Math.Max(left, band);
                    break;
                case AxisSide.Right:
                    right = Math.Max(right, band);
                    break;
                case AxisSide.Bottom:
                    bottom = Math.Max(bottom, band);
                    break;
            }
        }

        return left > 0 || right > 0 || bottom > 0 ? (left, right, bottom) : null;
    }

    private static ChartLayout LayoutCore(ChartLayoutRequest request)
    {
        var chart = request.Chart;

        if (!IsSupported(chart.Type))
            throw new NotSupportedException($"Chart type '{chart.Type}' is not laid out by the portable engine.");

        return chart.Type switch
        {
            ChartType.Pie or ChartType.ThreeDPie or ChartType.Doughnut => LayoutPie(request),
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
    private static AxisScale CreateSecondaryValueAxis(ChartModel chart, double dataMin, double dataMax, PlotRect plot, AxisSide side)
    {
        if (chart.SecondaryAxisLogScale == true && ChartTypeSupport.SupportsSecondaryAxis(chart.Type))
        {
            return AxisScale.CreateLogValueAxis(dataMin, dataMax, plot, side,
                chart.SecondaryAxisMinimum, chart.SecondaryAxisMaximum, chart.SecondaryAxisLogBase);
        }

        return AxisScale.CreateValueAxis(dataMin, dataMax, plot, side,
            chart.SecondaryAxisMinimum, chart.SecondaryAxisMaximum, chart.SecondaryAxisMajorUnit);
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
        out double maxValue)
        => ChartRenderPolicyPlanner.TryResolveDateCategoryPositions(
            chart,
            categories,
            out positions,
            out minValue,
            out maxValue);

    /// <summary>
    /// Resolves the plot-space X position for category index <paramref name="index"/>: the
    /// date-proportional position from <paramref name="positions"/> when non-null (a date category
    /// axis -- see <see cref="TryBuildDateCategoryPositions"/>), otherwise the plain category index
    /// unchanged.
    /// </summary>
    private static double CategoryX(double[]? positions, int index) =>
        positions is not null && index >= 0 && index < positions.Length ? positions[index] : index;

    /// <summary>
    /// R131-render-chart-axis-crosses: the portable (Avalonia in-app + PDF export) twin of the WPF
    /// renderer's <c>ApplyAxisCrossesPosition</c> (ChartRenderer.Axes.cs). Applies Excel's Format Axis
    /// &gt; Axis crosses &gt; Maximum category (<see cref="ChartAxisCrosses.Maximum"/>, OOXML's
    /// <c>&lt;c:crosses val="max"/&gt;</c>) to where the axis line and its labels are actually drawn --
    /// flipping the physical <paramref name="side"/> to the opposite edge of the plot rectangle
    /// (Bottom&lt;-&gt;Top, Left&lt;-&gt;Right) and recomputing <paramref name="linePosition"/> to that
    /// opposite edge's pixel coordinate. Every other <see cref="ChartAxisCrosses"/> value is a
    /// deliberate no-op -- <see cref="ChartAxisCrosses.AutoZero"/> (the <see cref="ChartModel"/>
    /// default for the overwhelming majority of charts that never touch this setting) and
    /// <see cref="ChartAxisCrosses.Minimum"/> both keep the axis at its original side, and
    /// <see cref="ChartAxisCrosses.Custom"/> (crosses at a specific authored value) has no single edge
    /// to flip to -- so this fix cannot regress any chart that didn't explicitly opt into "crosses at
    /// maximum".
    /// </summary>
    private static (AxisSide Side, double LinePosition) ApplyAxisCrosses(
        AxisSide side, double linePosition, ChartAxisCrosses crosses, PlotRect plot)
    {
        var resolvedSide = ChartRenderPolicyPlanner.ResolveAxisSide(side, crosses);
        if (resolvedSide == side)
            return (side, linePosition);

        return resolvedSide switch
        {
            AxisSide.Bottom => (resolvedSide, plot.Bottom),
            AxisSide.Top => (resolvedSide, plot.Top),
            AxisSide.Left => (resolvedSide, plot.Left),
            AxisSide.Right => (resolvedSide, plot.Right),
            _ => (resolvedSide, linePosition),
        };
    }

    // ---- Pie / Doughnut -------------------------------------------------------------------

    private static ChartLayout LayoutPie(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        var center = plot.ToRect().Center;
        var outerRadius = Math.Max(0, Math.Min(plot.Width, plot.Height) / 2);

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
            var angle = chart.FirstSliceAngle;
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
                }

                var arc = new LayoutArc(sliceCenter, ringOuterRadius, ringInnerRadius, angle, sweep);
                slices.Add(new SeriesSlice(index, value, fraction, label, arc));

                if (ChartDataLabelTextPlanner.ShouldRenderDataLabel(chart, series.SeriesIndex, index))
                {
                    var seriesFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == series.SeriesIndex);
                    var pointFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
                        format.SeriesIndex == series.SeriesIndex && format.PointIndex == index);
                    var text = ChartDataLabelTextPlanner.FormatPieDataLabel(
                        chart,
                        series.Name ?? "",
                        label,
                        value,
                        fraction,
                        seriesFormat,
                        pointFormat);
                    var showLegendKey = ChartDataLabelTextPlanner.ShouldShowLegendKey(chart, series.SeriesIndex, index);
                    var labelPosition = pointFormat?.Position ?? seriesFormat?.Position ?? chart.DataLabelPosition;
                    var fontSize = pointFormat?.FontSize ?? seriesFormat?.FontSize ?? chart.DataLabelFontSize;
                    if (!string.IsNullOrEmpty(text) || showLegendKey)
                        dataLabels.Add(BuildPieDataLabel(
                            request,
                            arc,
                            series.SeriesIndex,
                            index,
                            text,
                            showLegendKey,
                            labelPosition,
                            fontSize) with
                        {
                            RichTextRuns = ChartDataLabelTextPlanner.ReadCustomDataLabelTextRuns(pointFormat),
                        });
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

    private static DataLabelBox BuildPieDataLabel(
        ChartLayoutRequest request,
        LayoutArc arc,
        int seriesIndex,
        int pointIndex,
        string text,
        bool showLegendKey,
        ChartDataLabelPosition position,
        double fontSize)
    {
        var chart = request.Chart;
        // Inside-end / center labels sit at a fraction of the radius; outside-end sits just past it.
        var radiusFraction = ChartRenderPolicyPlanner.ResolvePieLabelRadiusFraction(
            position);
        var labelRadius = arc.OuterRadius * radiusFraction;
        var anchor = PolarToPixel(arc.Center, arc.MidAngleDegrees, labelRadius);
        var measured = request.TextMeasurer.Measure(text, null, fontSize, false, false);
        var size = new TextSize(
            measured.Width + (showLegendKey ? 12 : 0),
            Math.Max(measured.Height, showLegendKey ? 8 : 0));
        var bounds = CenteredRect(anchor, size);
        return new DataLabelBox(seriesIndex, pointIndex, text, anchor, bounds, showLegendKey);
    }

    // ---- Column / Line / Area (shared category-X, value-Y layout) -------------------------

    private static ChartLayout LayoutColumnLineArea(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);
        var categoryCount = ResolveCategoryCount(request);

        // Stacked/100%-stacked column AND area both share the running-stack value range and category
        // axis; the two families differ only in the geometry builder chosen below (bars vs bands).
        var isStacked = chart.Type is ChartType.StackedColumn or ChartType.PercentStackedColumn
            or ChartType.StackedArea or ChartType.PercentStackedArea;
        var isStackedArea = chart.Type is ChartType.StackedArea or ChartType.PercentStackedArea;
        var isPercent = chart.Type is ChartType.PercentStackedColumn or ChartType.PercentStackedArea;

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
        var hasDateCategoryAxis = TryBuildDateCategoryPositions(chart, request.Categories, out var categoryPositions, out var dateMin, out var dateMax);

        // Category axis: points sit between tick marks (axis spans [-0.5, count-0.5]) for column charts,
        // for line charts by default and for area charts when authored; otherwise on the tick marks
        // ([0, count-1]). A trendline's Forward forecast appends extra category slots, like Excel.
        var isColumnFamily = chart.Type is ChartType.Column or ChartType.ThreeDColumn
            or ChartType.StackedColumn or ChartType.PercentStackedColumn;
        var betweenTicks = ChartRenderPolicyPlanner.CategoryAxisIsBetweenTicks(chart);
        var forecastSlots = hasDateCategoryAxis ? 0 : CategoryForecastSlots(request, betweenTicks);
        var (catMin, catMax) = hasDateCategoryAxis
            ? (dateMin - 0.5, dateMax + 0.5)
            : betweenTicks
                ? (-0.5, Math.Max(0.5, categoryCount - 0.5 + forecastSlots))
                : (0.0, (double)Math.Max(1, categoryCount - 1 + forecastSlots));
        var categoryScale = AxisScale.CreateIndexAxis(catMin, catMax, plot, AxisSide.Bottom);

        // Combo charts: a secondary value axis on the right carries the assigned series. Stacked
        // charts do not split across axes (matching the source renderer). The primary axis then scales
        // to the primary series only, exactly like Excel.
        var useSecondary = !isStacked && WantsSecondaryAxis(request);
        Func<ChartSeriesData, bool>? primarySeries = useSecondary
            ? series => !ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, series.SeriesIndex)
            : null;

        var (dataMin, dataMax) = isStacked
            ? StackedValueRange(request, categoryCount, isPercent)
            : PlainValueRange(request, primarySeries, categoryPositions: categoryPositions);

        // Excel scales line and area value axes with the same rule as columns (see ExcelAxisAutoScale).
        var valueScale = CreateYValueAxis(chart, dataMin, dataMax, plot, AxisSide.Left, exactDataRange: isPercent);

        var secondaryRange = useSecondary ? SecondaryValueRange(request, categoryPositions) : (Min: 0.0, Max: 1.0);
        var secondaryScale = useSecondary
            ? CreateSecondaryValueAxis(chart, secondaryRange.Min, secondaryRange.Max, plot, AxisSide.Right)
            : null;

        var seriesLayouts = new List<SeriesLayout>(request.Series.Count);
        var dataLabels = new List<DataLabelBox>();
        var baselineY = valueScale.Transform(Clamp0(valueScale));

        if (isStacked)
        {
            if (isStackedArea)
                LayoutStackedAreas(request, categoryCount, isPercent, categoryScale, valueScale, seriesLayouts, dataLabels, categoryPositions);
            else
                LayoutStackedColumns(request, categoryCount, isPercent, categoryScale, valueScale, seriesLayouts, dataLabels, categoryPositions);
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
        AddRangeDataLabels(request, dataLabels, categoryScale, valueScale, categoryPositions);

        // R131-render-chart-axis-crosses (Avalonia/PDF twin of the WPF fix in
        // ChartRenderer.Axes.cs ApplyAxisCrossesPosition): flip the physical side of whichever axis
        // sits Bottom/Left over to Top/Right when the chart explicitly requests "Axis crosses at
        // maximum" -- ChartAxisCrosses.AutoZero (the default for the overwhelming majority of charts)
        // and every other value are a deliberate no-op, so this cannot regress a chart that never
        // touched the setting.
        var (categorySide, categoryLine) = ApplyAxisCrosses(AxisSide.Bottom, valueScale.Transform(Clamp0(valueScale)), chart.XAxisCrosses, plot);
        var (valueSide, valueLine) = ApplyAxisCrosses(AxisSide.Left, plot.Left, chart.YAxisCrosses, plot);
        var (secondarySide, secondaryLine) = ApplyAxisCrosses(AxisSide.Right, plot.Right, chart.YAxisCrosses, plot);

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            CategoryAxis = BuildCategoryAxisLayout(request, categoryScale, categorySide, categoryLine, chart.XAxisLabelAngle, categoryPositions),
            ValueAxis = BuildValueAxisLayout(chart, valueScale, valueSide, valueLine, chart.YAxisNumberFormat, chart.YAxisNumberFormatCode, chart.YAxisLabelAngle),
            // R135-render-chart-secondary-axis-scale: the secondary axis has its OWN number format
            // (ChartModel.SecondaryAxisNumberFormat/Code) -- previously this passed the PRIMARY Y
            // axis's chart.YAxisNumberFormat/Code here, so the secondary axis's tick labels silently
            // inherited the primary axis's format instead of its own.
            SecondaryValueAxis = secondaryScale is null
                ? null
                : BuildValueAxisLayout(chart, secondaryScale, secondarySide, secondaryLine, chart.SecondaryAxisNumberFormat, chart.SecondaryAxisNumberFormatCode, chart.YAxisLabelAngle, secondary: true),
            Series = seriesLayouts,
            Legend = legend,
            DataLabels = dataLabels,
        };
    }

    /// <summary>
    /// Draws Excel's "Value From Cells" data labels (<c>c15:datalabelsRange</c>,
    /// <see cref="ChartModel.RangeDataLabels"/>) as extra label boxes positioned above the tallest
    /// plotted value at each category (point) index, independent of <see cref="ChartModel.ShowDataLabels"/>
    /// — mirroring the WPF renderer's AddRangeDataLabelAnnotations (ChartRenderer.DeviationOverlay.cs),
    /// which floats the literal cached label text over the taller of the clustered column series for
    /// that category regardless of whether ordinary value/series/category data labels are on. When two
    /// series both label the same point, the first one wins (same precedence as the WPF path). No-op
    /// when the chart has no range data labels or no plotted values.
    /// </summary>
    private static void AddRangeDataLabels(
        ChartLayoutRequest request,
        List<DataLabelBox> dataLabels,
        AxisScale categoryScale,
        AxisScale valueScale,
        double[]? categoryPositions = null)
    {
        var chart = request.Chart;
        if (chart.RangeDataLabels.Count == 0 || request.Series.Count == 0)
            return;

        // Merge labels per category (point index): mirrors the WPF path's byPoint.TryAdd, which keeps
        // the first series' label when two series both label the same point.
        var byPoint = new Dictionary<int, string>();
        foreach (var label in chart.RangeDataLabels)
        {
            if (string.IsNullOrEmpty(label.Text))
                continue;
            byPoint.TryAdd(label.PointIndex, label.Text);
        }

        if (byPoint.Count == 0)
            return;

        foreach (var (pointIndex, text) in byPoint)
        {
            if (CategoryTopValue(request.Series, pointIndex) is not { } top)
                continue;

            var position = new LayoutPoint(categoryScale.Transform(CategoryX(categoryPositions, pointIndex)), valueScale.Transform(top));
            var size = request.TextMeasurer.Measure(text, null, chart.DataLabelFontSize, false, false);
            dataLabels.Add(new DataLabelBox(-1, pointIndex, text, position, CenteredRect(position, size))
            {
                DataPointAnchor = position,
            });
        }
    }

    /// <summary>Returns the tallest plotted value across all series at <paramref name="pointIndex"/>.</summary>
    private static double? CategoryTopValue(IReadOnlyList<ChartSeriesData> series, int pointIndex)
    {
        double? top = null;
        foreach (var s in series)
        {
            if (pointIndex < 0 || pointIndex >= s.Values.Count || s.Values[pointIndex] is not { } v)
                continue;
            top = top is { } existing ? Math.Max(existing, v) : v;
        }

        return top;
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
        var halfWidth = ClusteredBarHalfWidth(chart);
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
                outsideDirection: v >= 0 ? -1 : 1,
                baseAnchor: new LayoutPoint(rect.Center.X, valueScale.Transform(0)));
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
        var half = StackedBarHalfWidth(chart);

        foreach (var series in request.Series)
        {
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
                if (series.Values[i] is not { } raw)
                    continue;

                var v = isPercent ? NormalizePercent(raw, i, posTotals, negTotals) : raw;
                var start = v >= 0 ? posBases[i] : negBases[i];
                var end = start + v;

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
                AddCartesianDataLabel(request, dataLabels, series, i, raw, segment.Center);

                if (v >= 0) posBases[i] = end; else negBases[i] = end;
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
        var posBases = new double[categoryCount];
        var negBases = new double[categoryCount];
        // Fallback zero-line baseline (only consulted if a consumer ignores BaselinePoints); the real
        // per-category bottom is carried in each band's BaselinePoints.
        var baselineY = valueScale.Transform(Clamp0(valueScale));

        foreach (var series in request.Series)
        {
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
                var raw = i < series.Values.Count && series.Values[i] is { } v ? v : 0;
                var display = isPercent ? NormalizePercent(raw, i, posTotals, negTotals) : raw;
                var start = display >= 0 ? posBases[i] : negBases[i];
                var end = start + display;

                // R131-render-chart-date-category-axis (WPF-family gap): the band's top/bottom X
                // position uses the date-proportional position when this is a date category axis,
                // mirroring the WPF renderer's stacked-area date-axis fix in ChartRenderer.Stacked.cs.
                var catX = CategoryX(categoryPositions, i);
                var x = categoryScale.Transform(catX);
                topPoints.Add(new SeriesPoint(i, i, end, new LayoutPoint(x, valueScale.Transform(end))));
                bottomPoints.Add(new SeriesPoint(i, i, start, new LayoutPoint(x, valueScale.Transform(start))));

                // WPF emits a label for each numeric stacked-area point at the top of its band.
                // Keep the shared layout's Avalonia labels aligned with that anchor and value;
                // blanks still contribute zero to the band but do not get a label.
                if (i < series.Values.Count && series.Values[i] is { } sourceValue)
                {
                    var labelValue = isPercent && ChartDataLabelTextPlanner.ShouldRenderPercentageLabels(chart)
                        ? display / 100
                        : sourceValue;
                    AddCartesianDataLabel(
                        request,
                        dataLabels,
                        series,
                        i,
                        labelValue,
                        new LayoutPoint(x, valueScale.Transform(end)));
                }

                if (display >= 0) posBases[i] = end; else negBases[i] = end;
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

    private static SeriesLayout LayoutLineSeries(
        ChartLayoutRequest request,
        ChartSeriesData series,
        AxisScale categoryScale,
        AxisScale valueScale,
        List<DataLabelBox> dataLabels,
        bool emitGapBreakPoint = true,
        double[]? categoryPositions = null)
    {
        var chart = request.Chart;
        var points = new List<SeriesPoint>();
        for (var i = 0; i < series.Values.Count; i++)
        {
            // R131-render-chart-date-category-axis: x is the date-proportional position when this is
            // a date category axis, otherwise the plain category index i unchanged.
            var x = CategoryX(categoryPositions, i);
            double v;
            if (series.Values[i] is { } actual)
            {
                v = actual;
            }
            else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero)
            {
                v = 0;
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

            var pos = new LayoutPoint(categoryScale.Transform(x), valueScale.Transform(v));
            points.Add(new SeriesPoint(i, i, v, pos));
            AddCartesianDataLabel(request, dataLabels, series, i, v, pos);
        }

        return new SeriesLayout
        {
            SeriesIndex = series.SeriesIndex,
            Name = series.Name,
            Kind = SeriesGeometryKind.Line,
            Points = points,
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
        var line = LayoutLineSeries(request, series, categoryScale, valueScale, dataLabels, emitGapBreakPoint: false, categoryPositions: categoryPositions);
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

        // Category axis on the left; bars sit at integer indices. A trendline's Forward forecast appends
        // extra category slots past the last bar, like Excel.
        var forecastSlots = CategoryForecastSlots(request, betweenTicks: true);
        var categoryScale = AxisScale.CreateIndexAxis(-0.5, Math.Max(0.5, categoryCount - 0.5 + forecastSlots), plot, AxisSide.Left);

        var (dataMin, dataMax) = isStacked
            ? StackedValueRange(request, categoryCount, isPercent)
            : PlainValueRange(request, swapTrendAxes: true);
        var valueScale = CreateXValueAxis(chart, dataMin, dataMax, plot, AxisSide.Bottom, exactDataRange: isPercent);

        var seriesLayouts = new List<SeriesLayout>(request.Series.Count);
        var dataLabels = new List<DataLabelBox>();
        var (posTotals, negTotals) = isStacked ? StackedTotals(request, categoryCount) : ([], []);
        var posBases = new double[categoryCount];
        var negBases = new double[categoryCount];
        var baselineX = valueScale.Transform(Clamp0(valueScale));

        // For clustered (non-stacked) Bar/ThreeDBar each series gets a disjoint sub-slot within
        // the category so the bars sit side by side rather than overdrawing each other, mirroring
        // WPF ClusteredBarOffsets. Stacked bars keep the full slot (half=StackedBarHalfWidth, which
        // also honors the chart's Gap Width setting like the clustered path does).
        var clusteredBarCount = isStacked ? 0 : request.Series.Count;
        var clusteredBarOrdinal = 0;
        var stackedHalfWidth = isStacked ? StackedBarHalfWidth(chart) : 0;

        foreach (var series in request.Series)
        {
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
                var barHalfWidth = ClusteredBarHalfWidth(chart);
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

                double x0;
                double x1;
                if (isStacked)
                {
                    var v = isPercent ? NormalizePercent(raw, i, posTotals, negTotals) : raw;
                    var start = v >= 0 ? posBases[i] : negBases[i];
                    var end = start + v;
                    x0 = valueScale.Transform(start);
                    x1 = valueScale.Transform(end);
                    if (v >= 0) posBases[i] = end; else negBases[i] = end;
                }
                else
                {
                    x0 = valueScale.Transform(Math.Min(0, raw));
                    x1 = valueScale.Transform(Math.Max(0, raw));
                }

                var y0 = categoryScale.Transform(i + ySlotLeft);
                var y1 = categoryScale.Transform(i + ySlotRight);
                var rect = LayoutRect.FromCorners(x0, y0, x1, y1);
                bars.Add(new SeriesBar(i, raw, rect));

                AddCartesianDataLabel(
                    request,
                    dataLabels,
                    series,
                    i,
                    raw,
                    isStacked ? rect.Center : new LayoutPoint(valueScale.Transform(raw), rect.Center.Y),
                    baseAnchor: isStacked ? null : new LayoutPoint(valueScale.Transform(0), rect.Center.Y));
            }

            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = series.SeriesIndex,
                Name = series.Name,
                Kind = SeriesGeometryKind.Bars,
                Bars = bars,
                AreaBaseline = baselineX,
            });
        }

        // F7: the WPF renderer honors ShowLinearTrendline for horizontal Bar charts too
        // (swapTrendlineAxes: true); attach the trendline here so every renderer draws it for
        // Bar/StackedBar/PercentStackedBar/ThreeDBar.
        AttachBarTrendline(request, seriesLayouts, categoryScale, valueScale, plot.ToRect());
        AttachBarErrorBars(request, seriesLayouts, categoryScale, valueScale);

        // R131-render-chart-axis-crosses (Avalonia/PDF twin of the WPF fix in
        // ChartRenderer.Axes.cs ApplyAxisCrossesPosition): the category axis physically sits Left ->
        // YAxisCrosses; the value axis physically sits Bottom -> XAxisCrosses. See the
        // ApplyAxisCrosses doc comment for why ChartAxisCrosses.AutoZero (the default) is a no-op.
        var (categorySide, categoryLine) = ApplyAxisCrosses(AxisSide.Left, baselineX, chart.YAxisCrosses, plot);
        var (valueSide, valueLine) = ApplyAxisCrosses(AxisSide.Bottom, plot.Bottom, chart.XAxisCrosses, plot);

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            CategoryAxis = BuildCategoryAxisLayout(request, categoryScale, categorySide, categoryLine, chart.YAxisLabelAngle),
            ValueAxis = BuildValueAxisLayout(chart, valueScale, valueSide, valueLine, chart.XAxisNumberFormat, chart.XAxisNumberFormatCode, chart.XAxisLabelAngle),
            Series = seriesLayouts,
            Legend = legend,
            DataLabels = dataLabels,
        };
    }

    // ---- Scatter --------------------------------------------------------------------------

    private static ChartLayout LayoutScatter(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        var (xMin, xMax) = ScatterRange(request, useX: true);
        var (yMin, yMax) = ScatterRange(request, useX: false);

        // Scatter has no zero-anchored geometry (just plotted points), so both axes auto-fit tight
        // to the actual data extents rather than being forced to include zero -- matching the WPF
        // renderer's plain LinearAxis (no Minimum/Maximum override) for ChartType.Scatter.
        var xScale = CreateXValueAxis(chart, xMin, xMax, plot, AxisSide.Bottom);
        var yScale = CreateYValueAxis(chart, yMin, yMax, plot, AxisSide.Left);

        var seriesLayouts = new List<SeriesLayout>(request.Series.Count);
        var dataLabels = new List<DataLabelBox>();
        foreach (var series in request.Series)
        {
            var points = new List<SeriesPoint>();
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (series.Values[i] is not { } y)
                    continue;
                var x = series.XValues is { } xs && i < xs.Count ? xs[i] : i;
                var pos = new LayoutPoint(xScale.Transform(x), yScale.Transform(y));
                points.Add(new SeriesPoint(i, x, y, pos));
                AddCartesianDataLabel(request, dataLabels, series, i, y, pos);
            }

            var connect = ChartStylePlanner.ScatterConnectsPoints(chart, series.SeriesIndex);
            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = series.SeriesIndex,
                Name = series.Name,
                Kind = SeriesGeometryKind.ScatterPoints,
                Points = points,
                ConnectPoints = connect,
                CurvePoints = connect && ChartStylePlanner.IsSeriesSmooth(chart, series.SeriesIndex)
                    ? ChartCurveSmoother.Smooth(points)
                    : [],
            });
        }

        AttachScatterTrendline(request, seriesLayouts, xScale, yScale, plot.ToRect());
        AttachScatterErrorBars(request, seriesLayouts, xScale, yScale);

        // R131-render-chart-axis-crosses (Avalonia/PDF twin of the WPF fix in ChartRenderer.Axes.cs
        // ApplyAxisCrossesPosition, reached for Scatter via the shared ApplyAxisBounds call at
        // ChartRenderer.cs:656): the X (value) axis physically sits Bottom -> XAxisCrosses; the Y
        // (value) axis physically sits Left -> YAxisCrosses. See the ApplyAxisCrosses doc comment for
        // why ChartAxisCrosses.AutoZero (the default) is a no-op.
        var (xSide, xLine) = ApplyAxisCrosses(AxisSide.Bottom, plot.Bottom, chart.XAxisCrosses, plot);
        var (ySide, yLine) = ApplyAxisCrosses(AxisSide.Left, plot.Left, chart.YAxisCrosses, plot);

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

    // ---- Bubble ---------------------------------------------------------------------------

    private static ChartLayout LayoutBubble(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        var (xMin, xMax) = ScatterRange(request, useX: true);
        var (yMin, yMax) = ScatterRange(request, useX: false);

        // Bubble has no zero-anchored geometry either (bubble radius encodes size, not a baseline
        // offset), so both axes auto-fit tight to the actual data extents, matching Scatter.
        var xScale = CreateXValueAxis(chart, xMin, xMax, plot, AxisSide.Bottom);
        var yScale = CreateYValueAxis(chart, yMin, yMax, plot, AxisSide.Left);

        var maxSize = MaxBubbleSize(request);
        var scale = Math.Max(0, chart.BubbleScale) / 100.0;

        var seriesLayouts = new List<SeriesLayout>(request.Series.Count);
        var dataLabels = new List<DataLabelBox>();
        var bubbleSizeOverrides = new ChartDataLabelTextPlanner.BubbleSizeOverrideLookup(chart);
        foreach (var series in request.Series)
        {
            var bubbles = new List<SeriesBubble>();
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (series.Values[i] is not { } y)
                    continue;
                var x = series.XValues is { } xs && i < xs.Count ? xs[i] : i;
                var rawSize = series.SizeValues is { } sizes && i < sizes.Count && sizes[i] is { } s ? s : 1;
                if (rawSize < 0 && !chart.ShowNegativeBubbles)
                    continue;

                var center = new LayoutPoint(xScale.Transform(x), yScale.Transform(y));
                var radius = ChartRenderPolicyPlanner.ResolveBubbleRadius(
                    Math.Abs(rawSize),
                    maxSize,
                    chart.BubbleSizeRepresents) * scale;
                bubbles.Add(new SeriesBubble(i, x, y, rawSize, center, radius));
                AddCartesianDataLabel(
                    request,
                    dataLabels,
                    series,
                    i,
                    y,
                    center,
                    bubbleSize: rawSize,
                    showBubbleSizeOverride: bubbleSizeOverrides.Get(series.SeriesIndex, i));
            }

            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = series.SeriesIndex,
                Name = series.Name,
                Kind = SeriesGeometryKind.Bubbles,
                Bubbles = bubbles,
            });
        }

        AttachScatterTrendline(request, seriesLayouts, xScale, yScale, plot.ToRect());
        AttachScatterErrorBars(request, seriesLayouts, xScale, yScale);

        // R131-render-chart-axis-crosses (Avalonia/PDF twin of the WPF fix in ChartRenderer.Axes.cs
        // ApplyAxisCrossesPosition, reached for Bubble via the explicit ApplyAxisBounds call at
        // ChartRenderer.cs:258): the X (value) axis physically sits Bottom -> XAxisCrosses; the Y
        // (value) axis physically sits Left -> YAxisCrosses. See the ApplyAxisCrosses doc comment for
        // why ChartAxisCrosses.AutoZero (the default) is a no-op.
        var (xSide, xLine) = ApplyAxisCrosses(AxisSide.Bottom, plot.Bottom, chart.XAxisCrosses, plot);
        var (ySide, yLine) = ApplyAxisCrosses(AxisSide.Left, plot.Left, chart.YAxisCrosses, plot);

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
            if (series.SizeValues is not { } sizes)
                continue;
            for (var i = 0; i < sizes.Count; i++)
            {
                if (sizes[i] is { } s)
                    max = Math.Max(max, Math.Abs(s));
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
        // The category names sit just outside the outer ring, so the ring gives up a label-sized margin.
        var outerRadius = Math.Max(0, (Math.Min(plot.Width, plot.Height) / 2) - RadarLabelMargin);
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
            });
        }

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            Radar = new RadarLayout
            {
                Center = center,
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
        var categoryCount = ResolveCategoryCount(request);

        var categoryScale = AxisScale.CreateIndexAxis(-0.5, Math.Max(0.5, categoryCount - 0.5), plot, AxisSide.Bottom);
        var (dataMin, dataMax) = StockValueRange(request);
        var valueScale = AxisScale.CreateValueAxis(dataMin, dataMax, plot, AxisSide.Left,
            chart.YAxisMinimum, chart.YAxisMaximum, chart.YAxisMajorUnit);

        var seriesLayouts = new List<SeriesLayout>(request.Series.Count);
        foreach (var series in request.Series)
        {
            var elements = new List<StockElement>();
            var highs = series.HighValues;
            var lows = series.LowValues;
            var opens = series.OpenValues;
            var hasOpen = opens is not null;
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
                if (i >= highs.Count || i >= lows.Count
                    || highs[i] is not { } high || lows[i] is not { } low || series.Values[i] is not { } close)
                    continue;

                var open = hasOpen && i < opens!.Count && opens[i] is { } o ? o : close;
                var x = categoryScale.Transform(i);
                elements.Add(new StockElement(
                    i, x,
                    valueScale.Transform(high), valueScale.Transform(low),
                    valueScale.Transform(open), valueScale.Transform(close),
                    open, high, low, close, hasOpen));
            }

            seriesLayouts.Add(new SeriesLayout
            {
                SeriesIndex = series.SeriesIndex,
                Name = series.Name,
                Kind = SeriesGeometryKind.StockBars,
                StockElements = elements,
            });
        }

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            CategoryAxis = BuildCategoryAxisLayout(request, categoryScale, AxisSide.Bottom, plot.Bottom, chart.XAxisLabelAngle),
            ValueAxis = BuildValueAxisLayout(chart, valueScale, AxisSide.Left, plot.Left, chart.YAxisNumberFormat, chart.YAxisNumberFormatCode, chart.YAxisLabelAngle),
            Series = seriesLayouts,
            Legend = legend,
        };
    }

    private static (double Min, double Max) StockValueRange(ChartLayoutRequest request)
    {
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        foreach (var series in request.Series)
        {
            Extend(series.Values);
            Extend(series.HighValues);
            Extend(series.LowValues);
            Extend(series.OpenValues);
        }

        if (double.IsInfinity(min) || double.IsInfinity(max))
            return (0, 1);
        return (min, max);

        void Extend(IReadOnlyList<double?>? values)
        {
            if (values is null)
                return;
            foreach (var value in values)
            {
                if (value is not { } v || double.IsNaN(v))
                    continue;
                min = Math.Min(min, v);
                max = Math.Max(max, v);
            }
        }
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
        bool secondary = false)
    {
        var isXAxis = side is AxisSide.Bottom or AxisSide.Top;
        var displayUnit = isXAxis ? chart.XAxisDisplayUnit : chart.YAxisDisplayUnit;
        var customDisplayUnit = isXAxis ? chart.XAxisCustomDisplayUnit : chart.YAxisCustomDisplayUnit;
        var divisor = GetAxisDisplayUnitDivisor(displayUnit, customDisplayUnit);

        var ticks = new List<AxisTick>();
        var majorTickValues = scale.IsLogarithmic
            ? BuildLogMajorTickValues(scale)
            : scale.GetMajorTickValues();
        foreach (var value in majorTickValues)
        {
            var scaledValue = divisor is { } d && d > 0 && double.IsFinite(d) ? value / d : value;
            scaledValue = ChartRenderPolicyPlanner.ScalePercentStackedAxisLabelValue(chart, isXAxis, numberFormat, numberFormatCode, scaledValue);
            var label = !string.IsNullOrEmpty(numberFormatCode)
                ? NumberFormatter.Format(new NumberValue(scaledValue), numberFormatCode)
                : ChartDataLabelTextPlanner.FormatAxisValue(numberFormat, scaledValue);
            ticks.Add(new AxisTick(value, scale.Transform(value), label));
        }

        var title = secondary ? chart.SecondaryAxisTitle : isXAxis ? chart.XAxisTitle : chart.YAxisTitle;
        var unitLabel = GetAxisDisplayUnitLabel(displayUnit, customDisplayUnit);
        if (!string.IsNullOrEmpty(unitLabel))
            title = string.IsNullOrEmpty(title) ? unitLabel : $"{title} ({unitLabel})";

        // R87-render-chart-plot-5-4: the desktop renderer draws minor gridlines whenever the chart model
        // asks for them (ApplyGridlineStyle sets axis.MinorGridlineStyle = Dot); the portable layout
        // previously never computed minor-tick positions at all, so the portable-shell renderers
        // silently dropped them. Populate the same data here so the portable-shell renderers can draw them too.
        var showMinorGridlines = isXAxis ? chart.ShowXAxisMinorGridlines : chart.ShowYAxisMinorGridlines;
        var minorTickStyle = isXAxis ? chart.XAxisMinorTickStyle : chart.YAxisMinorTickStyle;
        var minorUnit = isXAxis ? chart.XAxisMinorUnit : chart.YAxisMinorUnit;
        var minorTicks = (showMinorGridlines || minorTickStyle != ChartAxisTickStyle.None)
            ? scale.IsLogarithmic
                ? BuildLogMinorTickValues(scale)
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
        for (var i = firstIndex; i <= lastIndex + 1e-9; i++)
        {
            var value = i * step;
            ticks.Add(new AxisTick(value, scale.Transform(value), ""));
        }

        return ticks;
    }

    /// <summary>
    /// Enumerates the conventional minor positions between powers on a logarithmic axis. For an
    /// integer base, these are the intermediate multiples within each power interval (2..9 for
    /// base 10); for a fractional base, use its geometric midpoint. Explicit linear minor units do
    /// not define subdivisions on a logarithmic axis.
    /// </summary>
    private static List<AxisTick> BuildLogMinorTickValues(AxisScale scale)
    {
        var ticks = new List<AxisTick>();
        var logBase = scale.LogBase;
        if (!double.IsFinite(scale.Minimum) || !double.IsFinite(scale.Maximum) ||
            !double.IsFinite(logBase) || scale.Minimum <= 0 || scale.Maximum <= scale.Minimum || logBase <= 1)
        {
            return ticks;
        }

        var logMinimum = Math.Log(scale.Minimum, logBase);
        var logMaximum = Math.Log(scale.Maximum, logBase);
        if (!double.IsFinite(logMinimum) || !double.IsFinite(logMaximum))
            return ticks;
        // Avoid returning a misleading partial set for bases so close to one that their powers
        // exceed the practical exponent range supported by this bounded layout enumerator.
        if (logMinimum < -1100 || logMaximum > 1024)
            return ticks;

        var logSpan = Math.Abs(logMaximum - logMinimum);
        var axisLength = Math.Abs(scale.ScreenMax - scale.ScreenMin);
        var ticksPerPower = logSpan > 0 && axisLength > 0
            ? axisLength / 60 / logSpan
            : double.PositiveInfinity;
        if (ticksPerPower < 0.75)
        {
            var majorPowerStep = Math.Pow(2, Math.Ceiling(Math.Log(1 / ticksPerPower, 2)));
            var minorPowerStep = Math.Ceiling(majorPowerStep / 8);
            if (!double.IsFinite(minorPowerStep) || minorPowerStep < 1)
                return ticks;

            var firstMinorPower = Math.Ceiling(logMinimum);
            for (var exponent = firstMinorPower; exponent <= logMaximum; exponent += minorPowerStep)
            {
                var isMajor = Math.Abs((exponent - firstMinorPower) % majorPowerStep) < 1e-9;
                if (!isMajor)
                    AddLogMinorTick(ticks, scale, Math.Pow(logBase, exponent));
            }
            return ticks;
        }

        var integerBase = Math.Round(logBase);
        var hasIntegerBase = integerBase >= 2 && integerBase <= 1000 && Math.Abs(logBase - integerBase) < 1e-10;
        if (!hasIntegerBase)
        {
            var majorPowerStep = 1 / Math.Max(1, Math.Floor(ticksPerPower));
            var minorPowerStep = 0.5 * majorPowerStep;
            AddLogPowerTicks(ticks, scale, Math.Ceiling(logMinimum), logMaximum, minorPowerStep, maximumCount: 4096,
                excludedTicks: BuildLogMajorTickValues(scale));
            return ticks;
        }

        if (ticksPerPower < 2)
        {
            for (var exponent = Math.Ceiling(logMinimum); exponent <= logMaximum; exponent++)
            {
                var power = Math.Pow(logBase, exponent);
                for (var multiple = 2; multiple < (int)integerBase; multiple++)
                    AddLogMinorTick(ticks, scale, power * multiple);
            }
            return ticks;
        }

        // OxyPlot's LogarithmicAxis delegates dense integer-base ranges to Axis.GetTickValues.
        // That fallback spaces both major and minor ticks linearly in the original value space.
        if (ticksPerPower > logBase * 1.5 || !TryBuildLogSubdividedCandidates(logBase, logMinimum, logMaximum, out _))
        {
            var majorStep = CalculateOxyLinearTickInterval(scale);
            var minorStep = CalculateOxyMinorTickInterval(majorStep);
            var majorValues = CreateOxyLinearTickValues(scale.Minimum, scale.Maximum, majorStep);
            var minorValues = FilterOxyRedundantMinorTicks(
                majorValues, CreateOxyLinearTickValues(scale.Minimum, scale.Maximum, minorStep));
            foreach (var value in minorValues)
                AddLogMinorTick(ticks, scale, value);
            return ticks;
        }

        if (ticksPerPower <= integerBase * 1.5 && TryBuildLogSubdividedCandidates(logBase, logMinimum, logMaximum, out var candidates))
        {
            var majorValues = BuildLogMajorTickValues(scale);
            var logDesiredStep = 1 / Math.Floor(ticksPerPower);
            const int maximumTicks = 4096;
            for (var index = 1; index < candidates.Count && ticks.Count < maximumTicks; index++)
            {
                var previousLog = candidates[index - 1];
                var currentLog = candidates[index];
                if ((currentLog - previousLog) / logDesiredStep > 2)
                    AddLinearSubdivisionsInLogInterval(ticks, scale, previousLog, currentLog, (int)integerBase, maximumTicks);

                AddLogMinorTick(ticks, scale, Math.Pow(logBase, currentLog));
            }

            if (majorValues.Count > 0)
                ticks.RemoveAll(tick => IsLogMajorValue(tick.Value, majorValues, logBase));
            return ticks;
        }

        return ticks;
    }

    /// <summary>
    /// Matches the WPF logarithmic axis's sparse-range rule: when fewer than 0.75 major intervals
    /// fit in each 60-pixel log unit, keep major powers at increasing power-of-two intervals.
    /// </summary>
    private static IReadOnlyList<double> BuildLogMajorTickValues(AxisScale scale)
    {
        var fallback = scale.GetMajorTickValues();
        var logBase = scale.LogBase;
        var logMinimum = Math.Log(scale.Minimum, logBase);
        var logMaximum = Math.Log(scale.Maximum, logBase);
        var logSpan = Math.Abs(logMaximum - logMinimum);
        var axisLength = Math.Abs(scale.ScreenMax - scale.ScreenMin);
        if (!double.IsFinite(logMinimum) || !double.IsFinite(logMaximum) || logSpan <= 0 || axisLength <= 0)
            return fallback;

        var ticksPerPower = axisLength / 60 / logSpan;
        if (ticksPerPower < 0.75)
        {
            var majorPowerStep = Math.Pow(2, Math.Ceiling(Math.Log(1 / ticksPerPower, 2)));
            return BuildLogPowerValues(scale, Math.Ceiling(logMinimum), logMaximum, majorPowerStep, 4096);
        }

        var integerBase = Math.Round(logBase);
        var isIntegerBase = integerBase >= 2 && integerBase <= 1000 && Math.Abs(logBase - integerBase) < 1e-10;
        if (!isIntegerBase)
        {
            var majorPowerStep = 1 / Math.Max(1, Math.Floor(ticksPerPower));
            return BuildLogPowerValues(scale, Math.Ceiling(logMinimum), logMaximum, majorPowerStep, 4096);
        }

        if (ticksPerPower < 2)
            return fallback;

        if (ticksPerPower > integerBase * 1.5)
            return CreateOxyLinearTickValues(scale.Minimum, scale.Maximum, CalculateOxyLinearTickInterval(scale));

        if (!TryBuildLogSubdividedCandidates(logBase, logMinimum, logMaximum, out var candidates))
            return CreateOxyLinearTickValues(scale.Minimum, scale.Maximum, CalculateOxyLinearTickInterval(scale));

        var desiredStep = 1 / Math.Floor(ticksPerPower);
        var majorCandidates = new List<double>();
        var candidateOffset = 1;
        var previousMajor = double.NaN;
        for (var target = Math.Floor(logMinimum); majorCandidates.Count < 4096; target += desiredStep)
        {
            if (target < logMinimum - desiredStep)
                continue;
            if (target > logMaximum + desiredStep)
                break;

            while (candidateOffset < candidates.Count - 1 && candidates[candidateOffset] < target)
                candidateOffset++;

            var lower = candidates[candidateOffset - 1];
            var upper = candidates[candidateOffset];
            var selected = Math.Abs(upper - target) < Math.Abs(lower - target) ? upper : lower;
            if (selected != previousMajor && selected >= logMinimum && selected <= logMaximum)
                majorCandidates.Add(Math.Pow(logBase, selected));
            previousMajor = selected;
        }

        return majorCandidates.Count > 0 ? majorCandidates : fallback;
    }

    private static IReadOnlyList<double> BuildLogPowerValues(
        AxisScale scale, double firstExponent, double maximumExponent, double exponentStep, int maximumTicks)
    {
        if (!double.IsFinite(exponentStep) || exponentStep <= 0)
            return scale.GetMajorTickValues();

        var values = new List<double>();
        for (var exponent = firstExponent; exponent <= maximumExponent && values.Count < maximumTicks; exponent += exponentStep)
        {
            var value = Math.Pow(scale.LogBase, exponent);
            if (double.IsFinite(value) && value >= scale.Minimum && value <= scale.Maximum)
                values.Add(value);
        }
        return values.Count > 0 ? values : scale.GetMajorTickValues();
    }

    /// <summary>
    /// Mirrors OxyPlot Axis.CalculateActualInterval and CreateTickValues for the dense-range
    /// LogarithmicAxis fallback. OxyPlot chooses a round interval in value space, even though
    /// positions are subsequently transformed logarithmically.
    /// </summary>
    private static double CalculateOxyLinearTickInterval(AxisScale scale)
    {
        var availableSize = Math.Abs(scale.ScreenMax - scale.ScreenMin);
        var range = Math.Abs(scale.Maximum - scale.Minimum);
        if (!double.IsFinite(availableSize) || !double.IsFinite(range) || availableSize <= 0 || range <= 0)
            return 1;

        const double maxIntervalSize = 60;
        const double minIntervalCount = 2;
        var maxIntervalCount = availableSize / maxIntervalSize;
        var interval = Math.Pow(10, Math.Ceiling(Math.Log10(range)));
        var intervalCandidate = interval;
        for (var attempt = 0; attempt < 64; attempt++)
        {
            var exponent = Math.Ceiling(Math.Log10(intervalCandidate));
            var mantissa = intervalCandidate / Math.Pow(10, exponent - 1);
            intervalCandidate = RemoveOxyIntervalNoise(mantissa == 5
                ? intervalCandidate / 2.5
                : intervalCandidate / 2.0);

            if (range / interval >= minIntervalCount && range / intervalCandidate > maxIntervalCount)
                break;
            if (!double.IsFinite(intervalCandidate) || intervalCandidate <= 0)
                break;
            interval = intervalCandidate;
        }

        return double.IsFinite(interval) && interval > 0 ? interval : range;
    }

    private static double RemoveOxyIntervalNoise(double value)
    {
        var text = value.ToString("e14", System.Globalization.CultureInfo.InvariantCulture);
        return double.TryParse(text, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var rounded) ? rounded : value;
    }

    private static double CalculateOxyMinorTickInterval(double majorInterval)
    {
        if (!double.IsFinite(majorInterval) || majorInterval <= 0)
            return 1;

        var logTwo = Math.Log10(2);
        var fractionalLog = (Math.Log10(majorInterval) + 1000) % 1;
        return Math.Abs(fractionalLog - logTwo) < 1e-10 ? majorInterval / 4 : majorInterval / 5;
    }

    private static List<double> CreateOxyLinearTickValues(double from, double to, double step)
    {
        var values = new List<double>();
        if (!double.IsFinite(from) || !double.IsFinite(to) || !double.IsFinite(step) || step <= 0)
            return values;

        const int maximumTicks = 1000;
        var epsilon = step * 1e-3;
        var startValue = Math.Ceiling((from - epsilon) / step) * step;
        for (var index = 0; index < maximumTicks; index++)
        {
            var value = startValue + (index * step);
            if (value > to + epsilon)
                break;
            if (value >= from - epsilon)
                values.Add(value == 0 ? 0 : value);
        }
        return values;
    }

    private static List<double> FilterOxyRedundantMinorTicks(
        IReadOnlyList<double> majorTicks, IReadOnlyList<double> minorTicks)
    {
        if (majorTicks.Count == 0 || minorTicks.Count == 0)
            return [.. minorTicks];

        var filtered = new List<double>();
        var majorIndex = majorTicks.Count > 1 ? 1 : 0;
        var epsilon = minorTicks.Count > 1
            ? Math.Abs(minorTicks[0] - minorTicks[1]) * 1e-3
            : 0;
        for (var index = 0; index < minorTicks.Count; index++)
        {
            var current = minorTicks[index];
            if (index > 0)
                epsilon = Math.Abs(current - minorTicks[index - 1]) * 1e-3;
            while (majorTicks[majorIndex] < current && majorIndex < majorTicks.Count - 1)
                majorIndex++;

            var previousMajor = majorTicks[Math.Max(0, majorIndex - 1)];
            var nextMajor = majorTicks[majorIndex];
            if (Math.Abs(current - nextMajor) > epsilon && Math.Abs(current - previousMajor) > epsilon)
                filtered.Add(current);
        }
        return filtered;
    }

    private static void AddLogPowerTicks(
        List<AxisTick> ticks, AxisScale scale, double firstExponent, double maximumExponent,
        double exponentStep, int maximumCount, IReadOnlyList<double>? excludedTicks = null)
    {
        if (!double.IsFinite(exponentStep) || exponentStep <= 0)
            return;
        for (var exponent = firstExponent; exponent <= maximumExponent && ticks.Count < maximumCount; exponent += exponentStep)
        {
            var value = Math.Pow(scale.LogBase, exponent);
            if (excludedTicks is not null && IsLogMajorValue(value, excludedTicks, scale.LogBase))
                continue;
            AddLogMinorTick(ticks, scale, value);
        }
    }

    private static bool TryBuildLogSubdividedCandidates(
        double logBase, double logMinimum, double logMaximum, out List<double> candidates)
    {
        candidates = [];
        var integerBase = Math.Round(logBase);
        if (integerBase < 2 || integerBase > 1000 || Math.Abs(logBase - integerBase) >= 1e-10)
            return false;

        var firstPower = (int)Math.Floor(logMinimum);
        var lastPower = (int)Math.Ceiling(logMaximum);
        var candidateCount = ((long)lastPower - firstPower + 1) * (long)integerBase;
        if (candidateCount <= 0 || candidateCount > 32768)
            return false;

        for (var exponent = firstPower; exponent <= lastPower; exponent++)
        {
            var power = Math.Pow(logBase, exponent);
            for (var multiple = 1; multiple < (int)integerBase; multiple++)
            {
                var value = power * multiple;
                if (double.IsFinite(value) && value > 0)
                    candidates.Add(Math.Log(value, logBase));
            }
        }
        candidates.Sort();
        return candidates.Count > 1;
    }

    private static void AddLinearSubdivisionsInLogInterval(
        List<AxisTick> ticks, AxisScale scale, double logFrom, double logTo, int requestedSteps, int maximumTicks)
    {
        var actualSteps = GetNiceLogSubdivisionCount(scale.LogBase, requestedSteps);
        if (actualSteps < 2)
            return;

        var from = Math.Pow(scale.LogBase, logFrom);
        var to = Math.Pow(scale.LogBase, logTo);
        if (!double.IsFinite(from) || !double.IsFinite(to) || to <= from)
            return;

        for (var index = 1; index < actualSteps && ticks.Count < maximumTicks; index++)
        {
            var value = from + ((to - from) * index / actualSteps);
            AddLogMinorTick(ticks, scale, value);
        }
    }

    private static int GetNiceLogSubdivisionCount(double logBase, int requestedSteps)
    {
        var integerBase = (int)Math.Round(logBase);
        var actual = 1;
        if (requestedSteps < 2)
            return actual;
        if (Math.Abs(logBase - integerBase) > logBase * 1e-10)
            return requestedSteps;
        if ((integerBase & (integerBase - 1)) == 0)
        {
            while (actual < requestedSteps)
                actual *= 2;
            return actual;
        }
        if (integerBase != 10)
            actual = integerBase;
        while (actual < requestedSteps)
        {
            actual *= 2;
            if (actual >= requestedSteps)
                break;
            actual = (int)Math.Round(actual * 2.5);
        }
        return actual;
    }

    private static bool IsLogMajorValue(double value, IReadOnlyList<double> majorValues, double logBase)
    {
        if (!double.IsFinite(value) || value <= 0)
            return false;
        var logValue = Math.Log(value, logBase);
        foreach (var major in majorValues)
        {
            if (major > 0 && double.IsFinite(major) && Math.Abs(logValue - Math.Log(major, logBase)) < 1e-9)
                return true;
        }
        return false;
    }

    private static void AddLogMinorTick(List<AxisTick> ticks, AxisScale scale, double value)
    {
        if (!double.IsFinite(value) || value <= scale.Minimum || value >= scale.Maximum)
            return;

        ticks.Add(new AxisTick(value, scale.Transform(value), ""));
    }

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
        double[]? categoryPositions = null)
    {
        // R90-render-chart-axis-titles-5-2: honor Excel's Format Axis > Labels "Interval between
        // labels" (<c:tickLblSkip>) and "Interval between tick marks" (<c:tickMarkSkip>), both read
        // into the model by XlsxChartAxisReader. A thinned label becomes an empty label (the tick
        // itself stays, so gridlines and the axis extent are untouched); a thinned tick mark clears
        // DrawTickMark. Both properties live on the X* model fields regardless of which side the
        // category axis sits on (the reader always writes XAxisLabelSkip/XAxisTickMarkSkip), so this
        // builder keys off them for its Bottom and Left callers alike.
        var labelInterval = ChartCategoryAxisSkip.ResolveInterval(request.Chart.XAxisLabelSkip);
        var tickInterval = ChartCategoryAxisSkip.ResolveInterval(request.Chart.XAxisTickMarkSkip);

        // R131-render-chart-date-category-axis: categoryPositions is non-null only for the
        // Column/Line/Area date-axis caller (LayoutColumnLineArea); every other caller passes null,
        // so its tick falls back to the plain category index i exactly as before.
        var ticks = new List<AxisTick>();
        for (var i = 0; i < request.Categories.Count; i++)
        {
            var label = ChartCategoryAxisSkip.IsShown(i, labelInterval) ? request.Categories[i] : "";
            var x = CategoryX(categoryPositions, i);
            ticks.Add(new AxisTick(i, scale.Transform(x), label, ChartCategoryAxisSkip.IsShown(i, tickInterval)));
        }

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

    // ---- Value-range helpers --------------------------------------------------------------

    private static (double Min, double Max) PlainValueRange(
        ChartLayoutRequest request,
        Func<ChartSeriesData, bool>? include = null,
        bool swapTrendAxes = false,
        double[]? categoryPositions = null)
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
                min = Math.Min(min, v);
                max = Math.Max(max, v);
            }
        }

        if (double.IsInfinity(min) || double.IsInfinity(max))
            return (0, 1);

        // Excel's automatic value axis also spans the whisker ends and the trendline (forecast
        // included), so neither pokes out of (or is clipped by) the plot area.
        ExtendRangeForErrorBars(request, include, scatter: false, useX: false, ref min, ref max);
        ExtendRangeForTrendlines(request, include, scatter: false, swapTrendAxes, useX: false, categoryPositions, ref min, ref max);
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
        ref double max)
    {
        var chart = request.Chart;
        if (!chart.HasAnyErrorBars())
            return;

        foreach (var series in request.Series)
        {
            if (include is not null && !include(series))
                continue;
            if (chart.ResolveErrorBars(series.SeriesIndex) is not { } errorChart)
                continue;

            if (scatter && (errorChart.ErrorBarAxisDirection == ChartErrorBarAxisDirection.X) != useX)
                continue;
            if (!scatter && useX)
                continue;

            // Same blank handling as the Attach*ErrorBars builders so amounts index the same point list.
            var values = new List<double>(series.Values.Count);
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (scatter)
                {
                    if (series.Values[i] is not { } y || double.IsNaN(y))
                        continue;
                    values.Add(useX ? (series.XValues is { } xs && i < xs.Count ? xs[i] : i) : y);
                }
                else if (series.Values[i] is { } actual && !double.IsNaN(actual))
                {
                    values.Add(actual);
                }
                else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero)
                {
                    values.Add(0);
                }
            }

            if (values.Count == 0)
                continue;

            var array = values.ToArray();
            var customPlus = ChartRenderPolicyPlanner.ParseErrorBarRangeCache(errorChart.ErrorBarPlusRangeCacheXml);
            var customMinus = ChartRenderPolicyPlanner.ParseErrorBarRangeCache(errorChart.ErrorBarMinusRangeCacheXml) ?? customPlus;
            for (var i = 0; i < array.Length; i++)
            {
                var amounts = ChartRenderPolicyPlanner.ResolveErrorBarAmounts(errorChart, array, i, customPlus, customMinus);
                var center = ChartRenderPolicyPlanner.ResolveErrorBarCenter(errorChart, array, i);
                if (amounts.Plus > 0 && double.IsFinite(amounts.Plus))
                    max = Math.Max(max, center + amounts.Plus);
                if (amounts.Minus > 0 && double.IsFinite(amounts.Minus))
                    min = Math.Min(min, center - amounts.Minus);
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
        ref double max)
    {
        foreach (var series in request.Series)
        {
            if (include is not null && !include(series))
                continue;
            if (PlanSeriesTrendline(request, series, scatter, swapAxes, categoryPositions) is not { } plan)
                continue;

            foreach (var point in plan.Points)
            {
                var value = scatter
                    ? (useX ? point.X : point.Y)
                    : (swapAxes ? point.X : point.Y);
                if (!double.IsFinite(value))
                    continue;
                min = Math.Min(min, value);
                max = Math.Max(max, value);
            }
        }
    }

    private static TrendlineProjectionPlan? PlanSeriesTrendline(
        ChartLayoutRequest request,
        ChartSeriesData series,
        bool scatter,
        bool swapAxes,
        double[]? categoryPositions)
    {
        if (request.Chart.ResolveTrendline(series.SeriesIndex) is not { } trendChart)
            return null;

        // Excel numbers plain (non-date) categories 1, 2, 3, ... when it fits a trendline; scatter and
        // date axes keep their real X (see TrendlineProjectionPlanner.Plan).
        var sourcePoints = new List<TrendPoint>(series.Values.Count);
        for (var i = 0; i < series.Values.Count; i++)
        {
            if (series.Values[i] is not { } v || double.IsNaN(v))
                continue;
            var x = scatter
                ? (series.XValues is { } xs && i < xs.Count ? xs[i] : i)
                : CategoryX(categoryPositions, i);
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
            if (chart.ResolveTrendline(series.SeriesIndex) is not { } trendChart ||
                !trendChart.ShowLinearTrendline ||
                trendChart.TrendlineType == ChartTrendlineType.MovingAverage ||
                trendChart.TrendlineForward is not { } forward ||
                !(forward > 0))
            {
                continue;
            }

            var extra = (int)Math.Ceiling((betweenTicks ? forward - 0.5 : forward) - 1e-9);
            slots = Math.Max(slots, extra);
        }

        return slots;
    }

    private static (double Min, double Max) StackedValueRange(ChartLayoutRequest request, int categoryCount, bool isPercent)
    {
        if (isPercent)
        {
            var (posTotals, negTotals) = StackedTotals(request, categoryCount);
            var hasPos = posTotals.Any(t => t > 0);
            var hasNeg = negTotals.Any(t => t > 0);
            return (hasNeg ? -100 : 0, hasPos || !hasNeg ? 100 : 0);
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
            for (var i = 0; i < series.Values.Count && i < categoryCount; i++)
            {
                if (series.Values[i] is not { } v || double.IsNaN(v))
                    continue;
                var top = v >= 0 ? (posRun[i] += v) : (negRun[i] += v);
                min = Math.Min(min, top);
                max = Math.Max(max, top);
            }
        }

        if (double.IsInfinity(min) || double.IsInfinity(max))
            return (0, 0);

        ExtendRangeForErrorBars(request, null, scatter: false, useX: false, ref min, ref max);
        return (min, max);
    }

    private static (double[] Positive, double[] Negative) StackedTotals(ChartLayoutRequest request, int categoryCount)
    {
        var pos = new double[categoryCount];
        var neg = new double[categoryCount];
        foreach (var series in request.Series)
        {
            for (var i = 0; i < series.Values.Count && i < categoryCount; i++)
            {
                if (series.Values[i] is not { } v)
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

    private static (double Min, double Max) ScatterRange(ChartLayoutRequest request, bool useX)
    {
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        foreach (var series in request.Series)
        {
            for (var i = 0; i < series.Values.Count; i++)
            {
                double value;
                if (useX)
                    value = series.XValues is { } xs && i < xs.Count ? xs[i] : i;
                else if (series.Values[i] is { } y)
                    value = y;
                else
                    continue;

                if (double.IsNaN(value))
                    continue;
                min = Math.Min(min, value);
                max = Math.Max(max, value);
            }
        }

        if (double.IsInfinity(min) || double.IsInfinity(max))
            return (0, 1);

        // Whisker ends and the (forecast) trendline widen the scatter axes like any plotted extent.
        ExtendRangeForErrorBars(request, null, scatter: true, useX, ref min, ref max);
        ExtendRangeForTrendlines(request, null, scatter: true, swapAxes: false, useX, null, ref min, ref max);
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
            categoryPositions);

    // ---- Trendline overlay ----------------------------------------------------------------

    // Computes the trendline overlay for every plotted series that carries one (Excel stores trendlines
    // per series: ChartSeriesAdornmentExtensions.ResolveTrendline) and attaches each to its own series'
    // layout.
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
        var chart = request.Chart;
        for (var s = 0; s < request.Series.Count && s < seriesLayouts.Count; s++)
        {
            var series = request.Series[s];
            if (chart.ResolveTrendline(series.SeriesIndex) is not { } trendChart)
                continue;

            // R131-render-chart-date-category-axis: the trendline regression's X is the same
            // date-proportional position the plotted points use when this is a date category axis,
            // so the fitted line stays consistent with the actual (unevenly spaced) plotted geometry
            // instead of the plain index (see PlanSeriesTrendline).
            var plan = PlanSeriesTrendline(request, series, scatter: false, swapAxes: false, categoryPositions);
            if (plan is null)
                continue;

            var onSecondary = useSecondary && ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, series.SeriesIndex) && secondaryScale is not null;
            var yScale = onSecondary ? secondaryScale! : primaryScale;
            var pixelPoints = new List<LayoutPoint>(plan.Points.Count);
            foreach (var point in plan.Points)
                pixelPoints.Add(new LayoutPoint(xToPixel(point.X), yScale.Transform(point.Y)));

            seriesLayouts[s] = seriesLayouts[s] with
            {
                Trendline = BuildTrendlineLayout(plan, pixelPoints,
                    point => new LayoutPoint(xToPixel(point.X), yScale.Transform(point.Y)), trendChart, clip),
            };
        }
    }

    // Trendline overlay for horizontal Bar/StackedBar/PercentStackedBar/ThreeDBar charts: the category
    // axis is vertical (Y) and the value axis is horizontal (X) — the mirror image of the
    // column/line/area layout. Source points are (category index, value) exactly as in
    // <see cref="AttachTrendline"/>, but pixel mapping swaps which scale drives which screen axis
    // (mirroring the source renderer's swapTrendlineAxes: true for ChartType.Bar).
    private static void AttachBarTrendline(
        ChartLayoutRequest request,
        List<SeriesLayout> seriesLayouts,
        AxisScale categoryScale,
        AxisScale valueScale,
        LayoutRect? clip = null)
    {
        var chart = request.Chart;
        for (var s = 0; s < request.Series.Count && s < seriesLayouts.Count; s++)
        {
            var series = request.Series[s];
            if (chart.ResolveTrendline(series.SeriesIndex) is not { } trendChart)
                continue;

            var plan = PlanSeriesTrendline(request, series, scatter: false, swapAxes: true, categoryPositions: null);
            if (plan is null)
                continue;

            // The portable plan projects bar points to (value, category) display-axis order.
            var pixelPoints = new List<LayoutPoint>(plan.Points.Count);
            foreach (var point in plan.Points)
                pixelPoints.Add(new LayoutPoint(valueScale.Transform(point.X), categoryScale.Transform(point.Y)));

            seriesLayouts[s] = seriesLayouts[s] with
            {
                Trendline = BuildTrendlineLayout(plan, pixelPoints,
                    point => new LayoutPoint(valueScale.Transform(point.X), categoryScale.Transform(point.Y)), trendChart, clip),
            };
        }
    }

    // Trendline overlay for scatter/bubble: x comes from the explicit x value, mapped through the
    // value-axis x scale rather than the category-index scale.
    private static void AttachScatterTrendline(
        ChartLayoutRequest request,
        List<SeriesLayout> seriesLayouts,
        AxisScale xScale,
        AxisScale yScale,
        LayoutRect? clip = null)
    {
        var chart = request.Chart;
        for (var s = 0; s < request.Series.Count && s < seriesLayouts.Count; s++)
        {
            var series = request.Series[s];
            if (chart.ResolveTrendline(series.SeriesIndex) is not { } trendChart)
                continue;

            var sourcePoints = new List<TrendPoint>(series.Values.Count);
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (series.Values[i] is not { } y || double.IsNaN(y))
                    continue;
                var x = series.XValues is { } xs && i < xs.Count ? xs[i] : i;
                sourcePoints.Add(new TrendPoint(x, y));
            }

            var plan = TrendlineProjectionPlanner.Plan(trendChart, sourcePoints, seriesName: SeriesDisplayName(series));
            if (plan is null)
                continue;

            var pixelPoints = new List<LayoutPoint>(plan.Points.Count);
            foreach (var point in plan.Points)
                pixelPoints.Add(new LayoutPoint(xScale.Transform(point.X), yScale.Transform(point.Y)));

            seriesLayouts[s] = seriesLayouts[s] with
            {
                Trendline = BuildTrendlineLayout(plan, pixelPoints,
                    point => new LayoutPoint(xScale.Transform(point.X), yScale.Transform(point.Y)), trendChart, clip),
            };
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
        LayoutRect? clip = null)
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

            var start = new LayoutPoint(a.X + (t0 * dx), a.Y + (t0 * dy));
            var end = new LayoutPoint(a.X + (t1 * dx), a.Y + (t1 * dy));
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

        for (var s = 0; s < seriesLayouts.Count && s < request.Series.Count; s++)
        {
            var series = request.Series[s];
            if (chart.ResolveErrorBars(series.SeriesIndex) is not { } errorChart)
                continue;

            var onSecondary = useSecondary && ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, series.SeriesIndex) && secondaryScale is not null;
            var yScale = onSecondary ? secondaryScale! : primaryScale;

            // Mirrors the same blank-handling every column/line/area layout uses (LayoutColumnSeries/
            // LayoutLineSeries): a blank cell contributes a zero-valued anchor when BlankDisplayMode
            // is Zero, otherwise it is skipped entirely, so the error-bar overlay never draws a
            // whisker at a point the series geometry itself has no marker for.
            Dictionary<int, double>? barCenters = null;
            if (seriesLayouts[s].Bars.Count > 0)
            {
                barCenters = new Dictionary<int, double>(seriesLayouts[s].Bars.Count);
                foreach (var bar in seriesLayouts[s].Bars)
                    barCenters[bar.PointIndex] = bar.Rect.Center.X;
            }

            var anchors = new List<(int Index, double Value, LayoutPoint Pixel)>(series.Values.Count);
            for (var i = 0; i < series.Values.Count; i++)
            {
                double v;
                if (series.Values[i] is { } actual)
                    v = actual;
                else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero)
                    v = 0;
                else
                    continue;

                // R131-render-chart-date-category-axis: the whisker's X anchor uses the same
                // date-proportional position the plotted points use when this is a date category axis.
                // Clustered columns sit side by side: the whisker belongs on the owning bar's centre,
                // not on the category centre (which falls between the bars).
                var x = barCenters is not null && barCenters.TryGetValue(i, out var barCenter)
                    ? barCenter
                    : xToPixel(CategoryX(categoryPositions, i));
                anchors.Add((i, v, new LayoutPoint(x, yScale.Transform(v))));
            }

            var whiskers = BuildErrorBarWhiskers(errorChart, anchors, isHorizontal: false, yScale);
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
        AxisScale valueScale)
    {
        var chart = request.Chart;
        if (!chart.HasAnyErrorBars())
            return;

        for (var s = 0; s < seriesLayouts.Count && s < request.Series.Count; s++)
        {
            var series = request.Series[s];
            if (chart.ResolveErrorBars(series.SeriesIndex) is not { } errorChart)
                continue;

            // Mirrors LayoutBar's own blank-handling (BlankDisplayMode.Zero ⇒ zero-valued anchor,
            // otherwise skipped) so the overlay never draws a whisker at a point with no bar.
            var anchors = new List<(int Index, double Value, LayoutPoint Pixel)>(series.Values.Count);
            for (var i = 0; i < series.Values.Count; i++)
            {
                double v;
                if (series.Values[i] is { } actual)
                    v = actual;
                else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero)
                    v = 0;
                else
                    continue;

                anchors.Add((i, v, new LayoutPoint(valueScale.Transform(v), categoryScale.Transform(i))));
            }

            var whiskers = BuildErrorBarWhiskers(errorChart, anchors, isHorizontal: true, valueScale);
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
        AxisScale yScale)
    {
        var chart = request.Chart;
        if (!chart.HasAnyErrorBars())
            return;

        for (var s = 0; s < seriesLayouts.Count && s < request.Series.Count; s++)
        {
            var series = request.Series[s];
            if (chart.ResolveErrorBars(series.SeriesIndex) is not { } errorChart)
                continue;

            var isHorizontal = errorChart.ErrorBarAxisDirection == ChartErrorBarAxisDirection.X;
            var anchors = new List<(int Index, double Value, LayoutPoint Pixel)>(series.Values.Count);
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (series.Values[i] is not { } y || double.IsNaN(y))
                    continue;
                var x = series.XValues is { } xs && i < xs.Count ? xs[i] : i;
                var pixel = new LayoutPoint(xScale.Transform(x), yScale.Transform(y));
                // The amount kind (Standard Error/Percentage/Fixed) is always computed off the
                // plotted value the whisker direction runs along, mirroring GetErrorBarAnchorPoints'
                // `values[i] = isHorizontal ? points[i].X : points[i].Y`.
                anchors.Add((i, isHorizontal ? x : y, pixel));
            }

            var whiskers = BuildErrorBarWhiskers(errorChart, anchors, isHorizontal, isHorizontal ? xScale : yScale);
            if (whiskers is not null)
                seriesLayouts[s] = seriesLayouts[s] with { ErrorBars = whiskers };
        }
    }

    /// <summary>
    /// Builds the whisker overlay for one series from its plotted (index, value, pixel-anchor)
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
        IReadOnlyList<(int Index, double Value, LayoutPoint Pixel)> anchors,
        bool isHorizontal,
        AxisScale amountScale)
    {
        if (anchors.Count == 0)
            return null;

        var values = new double[anchors.Count];
        for (var i = 0; i < anchors.Count; i++)
            values[i] = anchors[i].Value;

        var customPlus = ChartRenderPolicyPlanner.ParseErrorBarRangeCache(chart.ErrorBarPlusRangeCacheXml);
        var customMinus = ChartRenderPolicyPlanner.ParseErrorBarRangeCache(chart.ErrorBarMinusRangeCacheXml) ?? customPlus;

        // The end-cap tick runs perpendicular to the whisker (i.e. along the *other* screen axis than
        // the whisker itself). A fixed data-space half-width (matching the source renderer's 0.08
        // category-unit tick) has no meaning on the perpendicular axis, so the tick length is instead
        // derived as a small fraction of the whisker axis' own pixel extent — small, visible, and
        // resolution-independent regardless of which concrete axis backs the whisker.
        var capHalfLengthPixels = Math.Max(3.0, Math.Abs(amountScale.ScreenMax - amountScale.ScreenMin) * 0.015);

        var whiskers = new List<ErrorBarWhisker>(anchors.Count);
        var any = false;
        for (var i = 0; i < anchors.Count; i++)
        {
            var amounts = ChartRenderPolicyPlanner.ResolveErrorBarAmounts(
                chart,
                values,
                i,
                customPlus,
                customMinus);
            var plus = amounts.Plus;
            var minus = amounts.Minus;
            if (plus <= 0 && minus <= 0)
                continue;

            any = true;
            var (index, anchorValue, anchorPixel) = anchors[i];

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

            whiskers.Add(new ErrorBarWhisker(
                index,
                pixel,
                plusEnd,
                minusEnd,
                HasPlus: plus > 0,
                HasMinus: minus > 0,
                PlusCapStart: plus > 0 ? PerpendicularAt(plusEnd, -capHalfLengthPixels) : plusEnd,
                PlusCapEnd: plus > 0 ? PerpendicularAt(plusEnd, capHalfLengthPixels) : plusEnd,
                MinusCapStart: minus > 0 ? PerpendicularAt(minusEnd, -capHalfLengthPixels) : minusEnd,
                MinusCapEnd: minus > 0 ? PerpendicularAt(minusEnd, capHalfLengthPixels) : minusEnd));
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
        double outsideDirection = 0,
        double? bubbleSize = null,
        bool? showBubbleSizeOverride = null,
        LayoutPoint? baseAnchor = null)
    {
        var chart = request.Chart;
        if (!ChartDataLabelTextPlanner.ShouldRenderDataLabel(chart, series.SeriesIndex, pointIndex))
            return;

        var category = pointIndex < request.Categories.Count ? request.Categories[pointIndex] : "";
        var seriesFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == series.SeriesIndex);
        var pointFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
            format.SeriesIndex == series.SeriesIndex && format.PointIndex == pointIndex);
        var showLegendKey = ChartDataLabelTextPlanner.ShouldShowLegendKey(chart, series.SeriesIndex, pointIndex);
        var text = ChartDataLabelTextPlanner.FormatDataLabel(
            chart, series.Name ?? "", category, value, bubbleSize, showBubbleSizeOverride, seriesFormat, pointFormat);
        if (string.IsNullOrEmpty(text) && !showLegendKey)
            return;

        var position = pointFormat?.Position ?? seriesFormat?.Position ?? chart.DataLabelPosition;
        var fontSize = pointFormat?.FontSize ?? seriesFormat?.FontSize ?? chart.DataLabelFontSize;
        var dataPointAnchor = anchor;
        var textSize = request.TextMeasurer.Measure(text, null, fontSize, false, false);
        var size = new TextSize(
            textSize.Width + (showLegendKey ? 12 : 0),
            Math.Max(textSize.Height, showLegendKey ? 8 : 0));
        if (position == ChartDataLabelPosition.Center && baseAnchor is { } centerBase)
        {
            anchor = new LayoutPoint((anchor.X + centerBase.X) / 2.0, (anchor.Y + centerBase.Y) / 2.0);
        }
        else if ((position is ChartDataLabelPosition.InsideEnd or ChartDataLabelPosition.OutsideEnd) && baseAnchor is { } endBase)
        {
            var dx = anchor.X - endBase.X;
            var dy = anchor.Y - endBase.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length > 0)
            {
                var horizontal = Math.Abs(dx) >= Math.Abs(dy);
                var halfLabel = horizontal ? size.Width / 2.0 : size.Height / 2.0;
                var outward = position == ChartDataLabelPosition.OutsideEnd ? 1 : -1;
                anchor = new LayoutPoint(
                    anchor.X + (dx / length * (halfLabel + 2.0) * outward),
                    anchor.Y + (dy / length * (halfLabel + 2.0) * outward));
            }
        }
        else if (position == ChartDataLabelPosition.InsideBase && baseAnchor is { } insideBase)
        {
            var dx = anchor.X - insideBase.X;
            var dy = anchor.Y - insideBase.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length > 0)
            {
                var halfLabel = Math.Abs(dx) >= Math.Abs(dy) ? size.Width / 2.0 : size.Height / 2.0;
                anchor = new LayoutPoint(
                    insideBase.X + (dx / length * (halfLabel + 2.0)),
                    insideBase.Y + (dy / length * (halfLabel + 2.0)));
            }
        }
        else if (outsideDirection != 0 && position is ChartDataLabelPosition.BestFit or ChartDataLabelPosition.OutsideEnd or ChartDataLabelPosition.InsideEnd)
        {
            // Excel parks an end label beside the bar end (outside by default, inside for InsideEnd)
            // instead of centring it on the bar's edge.
            var inward = position == ChartDataLabelPosition.InsideEnd ? -1 : 1;
            anchor = new LayoutPoint(anchor.X, anchor.Y + (outsideDirection * inward * ((size.Height / 2.0) + 2.0)));
        }
        else
        {
            var horizontalOffset = (size.Width / 2.0) + 2.0;
            var verticalOffset = (size.Height / 2.0) + 2.0;
            anchor = position switch
            {
                ChartDataLabelPosition.Left => new LayoutPoint(anchor.X - horizontalOffset, anchor.Y),
                ChartDataLabelPosition.Right => new LayoutPoint(anchor.X + horizontalOffset, anchor.Y),
                ChartDataLabelPosition.Top or ChartDataLabelPosition.OutsideEnd => new LayoutPoint(anchor.X, anchor.Y - verticalOffset),
                ChartDataLabelPosition.Bottom => new LayoutPoint(anchor.X, anchor.Y + verticalOffset),
                _ => anchor,
            };
        }

        dataLabels.Add(new DataLabelBox(series.SeriesIndex, pointIndex, text, anchor, CenteredRect(anchor, size), showLegendKey)
        {
            DataPointAnchor = dataPointAnchor,
            RichTextRuns = ChartDataLabelTextPlanner.ReadCustomDataLabelTextRuns(pointFormat),
        });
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
    // Each bar is colored from the palette (per-point, cycling).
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

        if (maxVal <= 0)
            maxVal = 1;

        var n = allValues.Count;

        // Funnel axis: category-Y runs 0..n-1 (top-to-bottom), value-X is symmetric around 0.5
        // mirroring WPF's 0..1 X range. We map to pixel coords directly rather than going through
        // AxisScale because funnel axes are hidden — we just need the plot-rect extents.
        var plotW = plot.Width;
        var plotH = plot.Height;
        var barHeight = n > 0 ? plotH / n : plotH;
        var half = 0.45; // max half-width fraction of plot width

        var bars = new List<SeriesBar>(n);
        var palette = BuildFunnelPalette();
        for (var i = 0; i < n; i++)
        {
            var (index, value, _) = allValues[i];
            var barHalfW = value / maxVal * half * plotW;
            var cx = plot.Left + plotW / 2;
            var yTop = plot.Top + i * barHeight;
            var yBot = yTop + barHeight * 0.9;
            var rect = LayoutRect.FromCorners(cx - barHalfW, yTop, cx + barHalfW, yBot);
            var color = palette[i % palette.Length];
            bars.Add(new SeriesBar(index, value, rect, color));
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
        };
    }

    // Funnel uses a fixed palette of 6 Office-style accent colors (no theme dependency in the engine
    // itself; the renderer overrides per-bar via FillColorOverride from the SeriesBar).
    private static readonly CellColor[] FunnelPaletteColors =
    [
        new CellColor(0x15, 0x60, 0x82), // Accent1-ish
        new CellColor(0xFF, 0x69, 0x1E), // Accent2-ish
        new CellColor(0xA9, 0xD1, 0x8E), // Accent3-ish
        new CellColor(0xFF, 0xC0, 0x00), // Accent4-ish
        new CellColor(0x5B, 0x9B, 0xD5), // Accent5-ish
        new CellColor(0x70, 0xAD, 0x47), // Accent6-ish
    ];

    private static CellColor[] BuildFunnelPalette() => FunnelPaletteColors;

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

        var freqTitle = chart.YAxisTitle; // Excel shows no default value-axis title on a histogram
        var valAxis = new AxisLayout
        {
            Side = AxisSide.Left,
            Title = freqTitle,
            LinePosition = plot.Left,
            Ticks = BuildValueAxisLayout(chart, valueScale, AxisSide.Left, plot.Left, chart.YAxisNumberFormat, chart.YAxisNumberFormatCode, chart.YAxisLabelAngle).Ticks,
            Scale = valueScale,
        };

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

        // Collect values + labels.
        var items = new List<(string Label, double Value)>();
        var total = 0.0;
        if (series is not null)
        {
            for (var i = 0; i < series.Values.Count; i++)
            {
                if (series.Values[i] is not { } v)
                    continue;
                var label = i < request.Categories.Count ? request.Categories[i] : $"Item {i + 1}";
                items.Add((label, v));
                total += v;
            }
        }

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

        var leftTitle = !string.IsNullOrEmpty(chart.YAxisTitle) ? chart.YAxisTitle : "Count";
        var valAxis = new AxisLayout
        {
            Side = AxisSide.Left,
            Title = leftTitle,
            LinePosition = plot.Left,
            Ticks = BuildValueAxisLayout(chart, valueScale, AxisSide.Left, plot.Left, chart.YAxisNumberFormat, chart.YAxisNumberFormatCode, chart.YAxisLabelAngle).Ticks,
            Scale = valueScale,
        };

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
    // follow Excel's inclusive/exclusive median split. IQR-based fences (1.5×IQR) determine whisker
    // extents. Box: Q1→Q3 rect. Median: horizontal line.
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
            var statistics = ChartRenderPolicyPlanner.PlanBoxAndWhisker(series.Values, chart.QuartileMethod);
            if (statistics is null)
                continue;

            var label = si < request.Categories.Count ? request.Categories[si]
                      : (series.Name ?? $"S{si + 1}");
            var visibility = chart.BoxWhiskerSeriesVisibilities.LastOrDefault(option => option.SeriesIndex == series.SeriesIndex);
            boxes.Add(new BoxWhiskerStat(
                series.SeriesIndex,
                label,
                statistics.LowerWhisker,
                statistics.FirstQuartile,
                statistics.Median,
                statistics.ThirdQuartile,
                statistics.UpperWhisker,
                statistics.Outliers,
                statistics.InnerPoints,
                statistics.Mean,
                visibility?.ShowInnerPoints ?? false,
                visibility?.ShowOutliers ?? true,
                visibility?.ShowMeanMarker ?? false,
                visibility?.ShowMeanLine ?? false));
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

        var n = boxes.Count;
        var categoryScale = AxisScale.CreateIndexAxis(-0.5, Math.Max(0.5, n - 0.5), plot, AxisSide.Bottom);
        var valueScale    = AxisScale.CreateValueAxis(yMin, yMax, plot, AxisSide.Left,
            chart.YAxisMinimum, chart.YAxisMaximum, chart.YAxisMajorUnit);

        const double BoxHalfWidth = 0.30;
        // We emit multiple SeriesLayout: index 0 = boxes (Columns), index 1 = whisker/median lines (Line).
        var barsList   = new List<SeriesBar>();
        var linePoints = new List<SeriesPoint>(); // pairs: (lowerWhisker,top) then (UpperWhisker,bottom) then median
        var outlierPts = new List<SeriesPoint>();
        var innerPointPts = new List<SeriesPoint>();
        var meanMarkerPts = new List<SeriesPoint>();
        var meanLinePts = new List<SeriesPoint>();

        for (var i = 0; i < n; i++)
        {
            var b = boxes[i];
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
            if (b.ShowOutliers)
            {
                foreach (var o in b.Outliers)
                    outlierPts.Add(new SeriesPoint(i, i, o, new LayoutPoint(cx, valueScale.Transform(o))));
            }

            if (b.ShowInnerPoints)
            {
                foreach (var value in b.InnerPoints)
                    innerPointPts.Add(new SeriesPoint(i, i, value, new LayoutPoint(cx, valueScale.Transform(value))));
            }

            if (b.ShowMeanMarker || b.ShowMeanLine)
            {
                var meanPoint = new SeriesPoint(i, i, b.Mean, new LayoutPoint(cx, valueScale.Transform(b.Mean)));
                if (b.ShowMeanMarker)
                    meanMarkerPts.Add(meanPoint);
                if (b.ShowMeanLine)
                    meanLinePts.Add(meanPoint);
            }
        }

        // Category ticks.
        var catTicks = new List<AxisTick>(n);
        for (var i = 0; i < n; i++)
            catTicks.Add(new AxisTick(i, categoryScale.Transform(i), boxes[i].Label));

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
        var layouts = new List<SeriesLayout> { boxSeries, whiskerSeries };
        if (outlierPts.Count > 0)
        {
            layouts.Add(new SeriesLayout
            {
                SeriesIndex = -3,
                Name = "Outliers",
                Kind = SeriesGeometryKind.ScatterPoints,
                Points = outlierPts,
            });
        }
        if (innerPointPts.Count > 0)
        {
            layouts.Add(new SeriesLayout
            {
                SeriesIndex = -4,
                Name = "InnerPoints",
                Kind = SeriesGeometryKind.ScatterPoints,
                Points = innerPointPts,
            });
        }
        if (meanLinePts.Count > 1)
        {
            layouts.Add(new SeriesLayout
            {
                SeriesIndex = -6,
                Name = "MeanLine",
                Kind = SeriesGeometryKind.Line,
                Points = meanLinePts,
                ConnectPoints = true,
            });
        }
        if (meanMarkerPts.Count > 0)
        {
            layouts.Add(new SeriesLayout
            {
                SeriesIndex = -5,
                Name = "MeanMarkers",
                Kind = SeriesGeometryKind.ScatterPoints,
                Points = meanMarkerPts,
            });
        }

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plot.ToRect(),
            CategoryAxis = catAxis,
            ValueAxis = valAxis,
            Series = layouts,
            Legend = legend,
        };
    }

    private readonly record struct BoxWhiskerStat(
        int SeriesIndex,
        string Label,
        double LowerWhisker,
        double Q1,
        double Median,
        double Q3,
        double UpperWhisker,
        IReadOnlyList<double> Outliers,
        IReadOnlyList<double> InnerPoints,
        double Mean,
        bool ShowInnerPoints,
        bool ShowOutliers,
        bool ShowMeanMarker,
        bool ShowMeanLine);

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

        var palette = BuildTreemapPalette();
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
            var color = palette[i % palette.Length];
            bars.Add(new SeriesBar(index, value, rect, color));
            curX += tileW;
        }

        // Category labels become data labels centered in each tile.
        var dataLabels = new List<DataLabelBox>(items.Count);
        for (var i = 0; i < items.Count; i++)
        {
            var (pointIndex, value, categoryLabel) = items[i];
            var bar = bars[i];
            var labelSeriesIndex = series?.SeriesIndex ?? 0;
            var pointFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
                format.SeriesIndex == labelSeriesIndex && format.PointIndex == pointIndex);
            if (pointFormat?.IsDeleted == true)
                continue;

            var label = pointFormat is null || string.IsNullOrEmpty(pointFormat.CustomTextXml)
                ? categoryLabel
                : ChartDataLabelTextPlanner.FormatDataLabel(chart, series?.Name ?? "", categoryLabel, value, pointFormat: pointFormat);
            var fontSize = pointFormat?.FontSize ?? chart.DataLabelFontSize;
            var anchor = bar.Rect.Center;
            var size = request.TextMeasurer.Measure(label, null, fontSize, false, false);
            dataLabels.Add(new DataLabelBox(labelSeriesIndex, bar.PointIndex, label, anchor, CenteredRect(anchor, size))
            {
                RichTextRuns = ChartDataLabelTextPlanner.ReadCustomDataLabelTextRuns(pointFormat),
            });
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

    private static readonly CellColor[] TreemapPaletteColors =
    [
        new CellColor(0x44, 0x72, 0xC4), // blue
        new CellColor(0xED, 0x7D, 0x31), // orange
        new CellColor(0xA9, 0xD1, 0x8E), // green
        new CellColor(0xFF, 0xC0, 0x00), // yellow
        new CellColor(0x5B, 0x9B, 0xD5), // light blue
        new CellColor(0x70, 0xAD, 0x47), // dark green
    ];

    private static CellColor[] BuildTreemapPalette() => TreemapPaletteColors;

    // ---- Surface / heatmap ---------------------------------------------------------------

    // Surface: 2D heatmap grid. Rows = series, columns = categories. Each cell is a rect
    // colored by its z-value mapped through a blue (min) → yellow (max) gradient, matching
    // the shell renderer GetSurfaceCellColor logic (ChartRenderer.Surface.cs R:68→255 G:114→192 B:196→0).
    private static ChartLayout LayoutSurface(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        var seriesCount   = request.Series.Count;
        var categoryCount = request.Categories.Count;
        if (seriesCount == 0 || categoryCount == 0)
        {
            return new ChartLayout
            {
                Type = chart.Type,
                PlotArea = plot.ToRect(),
                Series = [],
                Legend = legend,
            };
        }

        // Collect all values to find min/max for the gradient.
        var rawCells = new List<(int SeriesIdx, int CatIdx, double Value)>(seriesCount * categoryCount);
        var minValue = double.PositiveInfinity;
        var maxValue = double.NegativeInfinity;

        for (var si = 0; si < seriesCount; si++)
        {
            var s = request.Series[si];
            for (var ci = 0; ci < s.Values.Count; ci++)
            {
                if (s.Values[ci] is not { } v)
                    continue;
                minValue = Math.Min(minValue, v);
                maxValue = Math.Max(maxValue, v);
                rawCells.Add((si, ci, v));
            }
        }

        if (rawCells.Count == 0)
            minValue = maxValue = 0;
        else if (chart.Type == ChartType.ThreeDSurface && chart.BlankDisplayMode == ChartBlankDisplayMode.Zero &&
                 rawCells.Count < request.Series.Sum(series => series.Values.Count))
        {
            minValue = Math.Min(minValue, 0);
            maxValue = Math.Max(maxValue, 0);
        }

        var isThreeDimensional = chart.Type == ChartType.ThreeDSurface;
        var surfaceValueAxisScale = isThreeDimensional
            ? SurfaceMeshPlanner.BuildValueAxisScale(minValue, maxValue, chart)
            : null;

        // Build pixel-space grid: columns = categories, rows = series for the flat Surface heatmap.
        // Excel's 3-D Surface places categories along depth and data series along the front axis.
        var plotRect = plot.ToRect();
        var cellW = plotRect.Width  / categoryCount;
        var cellH = plotRect.Height / seriesCount;

        var surfaceCells = new List<SurfaceCell>(rawCells.Count);
        if (!isThreeDimensional)
        {
            foreach (var (si, ci, value) in rawCells)
            {
                var left = plotRect.Left + ci * cellW;
                var top  = plotRect.Top  + si * cellH;
                var rect = new LayoutRect(left, top, cellW, cellH);
                var fill = GetSurfaceCellColor(value, minValue, maxValue);
                surfaceCells.Add(new SurfaceCell(si, ci, value, rect, fill));
            }
        }

        var matrix = isThreeDimensional
            ? Enumerable.Range(0, categoryCount)
                .Select(categoryIndex => (IReadOnlyList<double?>)request.Series
                    .Select(series => categoryIndex < series.Values.Count ? series.Values[categoryIndex] : null)
                    .ToArray())
                .ToList()
            : request.Series.Select(s => (IReadOnlyList<double?>)s.Values).ToList();
        IReadOnlyList<SurfaceFacet> surfaceFacets = isThreeDimensional
            ? SurfaceMeshPlanner.Build(
                matrix,
                chart.BlankDisplayMode,
                surfaceValueAxisScale!.Minimum,
                surfaceValueAxisScale.Maximum,
                chart.ThreeDView,
                chart.XAxisReverseOrder,
                chart.YAxisReverseOrder)
            : [];
        IReadOnlyList<ProjectedSurfaceAxisLabel> surfaceSeriesAxisLabels = isThreeDimensional && seriesCount > 0
            ? Enumerable.Range(0, seriesCount)
                .Select(seriesIndex => new ProjectedSurfaceAxisLabel(
                    request.Series[seriesIndex].Name ?? $"Series {seriesIndex + 1}",
                    SurfaceMeshPlanner.ProjectSeriesAxisLabel(
                        seriesCount > 1 ? seriesIndex / (double)(seriesCount - 1) : 0.5,
                        chart.ThreeDView)))
                .ToArray()
            : [];

        // Axis ticks: category axis (X) and series/y axis.
        var catTicks = new List<AxisTick>(categoryCount);
        var surfaceCategoryAxisLabels = new List<ProjectedSurfaceAxisLabel>(isThreeDimensional ? categoryCount : 0);
        for (var ci = 0; ci < categoryCount; ci++)
        {
            var label = ci < request.Categories.Count ? request.Categories[ci] : $"{ci + 1}";
            if (isThreeDimensional)
            {
                var category = categoryCount > 1 ? ci / (double)(categoryCount - 1) : 0.5;
                if (chart.XAxisReverseOrder)
                    category = 1 - category;
                surfaceCategoryAxisLabels.Add(new ProjectedSurfaceAxisLabel(
                    label,
                    SurfaceMeshPlanner.ProjectCategoryAxisLabel(category, chart.ThreeDView)));
                label = string.Empty;
            }
            var x = isThreeDimensional
                ? plotRect.Left + ci / (double)Math.Max(1, categoryCount - 1) * plotRect.Width * 0.82
                : plotRect.Left + (ci + 0.5) * cellW;
            catTicks.Add(new AxisTick(ci, x, label));
        }

        var serTicks = new List<AxisTick>(seriesCount);
        var surfaceValueAxisLabels = new List<ProjectedSurfaceAxisLabel>();
        var surfaceValueTickHeights = new List<double>();
        for (var si = 0; si < seriesCount; si++)
        {
            if (!isThreeDimensional)
            {
                var label = request.Series[si].Name ?? $"S{si + 1}";
                var y = plotRect.Top + (si + 0.5) * cellH;
                serTicks.Add(new AxisTick(si, y, label));
            }
        }

        if (isThreeDimensional)
        {
            foreach (var value in surfaceValueAxisScale!.GetMajorTickValues())
            {
                var fraction = surfaceValueAxisScale.Maximum == surfaceValueAxisScale.Minimum
                    ? 0.5
                    : (value - surfaceValueAxisScale.Minimum) / (surfaceValueAxisScale.Maximum - surfaceValueAxisScale.Minimum);
                fraction = Math.Clamp(fraction, 0, 1);
                if (chart.YAxisReverseOrder)
                    fraction = 1 - fraction;
                var label = !string.IsNullOrEmpty(chart.YAxisNumberFormatCode)
                    ? NumberFormatter.Format(new NumberValue(value), chart.YAxisNumberFormatCode)
                    : ChartDataLabelTextPlanner.FormatAxisValue(chart.YAxisNumberFormat, value);
                surfaceValueTickHeights.Add(fraction);
                surfaceValueAxisLabels.Add(new ProjectedSurfaceAxisLabel(
                    label,
                    SurfaceMeshPlanner.ProjectValueAxisLabel(fraction, chart.ThreeDView)));
                serTicks.Add(new AxisTick(value, plotRect.Bottom - fraction * plotRect.Height, string.Empty));
            }
        }

        IReadOnlyList<SurfaceLineSegment> surfaceCategoryGridLines = isThreeDimensional
            ? SurfaceMeshPlanner.BuildCategoryGridLines(categoryCount, chart)
            : [];
        IReadOnlyList<SurfaceLineSegment> surfaceValueGridLines = isThreeDimensional
            ? SurfaceMeshPlanner.BuildValueGridLines(surfaceValueTickHeights, chart)
            : [];
        IReadOnlyList<SurfaceLineSegment> surfaceAxisLines = isThreeDimensional
            ? SurfaceMeshPlanner.BuildAxisFrame(chart.ThreeDView)
            : [];
        IReadOnlyList<SurfaceWall> surfaceWalls = isThreeDimensional
            ? SurfaceMeshPlanner.BuildWalls(chart.ThreeDView)
            : [];

        var categoryAxis = new AxisLayout
        {
            Side = AxisSide.Bottom,
            LinePosition = plotRect.Bottom,
            Ticks = catTicks,
            Scale = AxisScale.CreateIndexAxis(0, categoryCount, plot, AxisSide.Bottom),
        };
        var seriesAxis = new AxisLayout
        {
            Side = AxisSide.Left,
            LinePosition = plotRect.Left,
            Ticks = serTicks,
            Scale = isThreeDimensional
                ? surfaceValueAxisScale!
                : AxisScale.CreateIndexAxis(0, seriesCount, plot, AxisSide.Left),
        };

        var seriesLayout = new SeriesLayout
        {
            SeriesIndex = 0,
            Kind = SeriesGeometryKind.SurfaceCells,
            SurfaceCells = surfaceCells,
            SurfaceFacets = surfaceFacets,
        };

        return new ChartLayout
        {
            Type = chart.Type,
            PlotArea = plotRect,
            CategoryAxis = categoryAxis,
            ValueAxis = seriesAxis,
            SurfaceSeriesAxisLabels = surfaceSeriesAxisLabels,
            SurfaceCategoryAxisLabels = surfaceCategoryAxisLabels,
            SurfaceValueAxisLabels = surfaceValueAxisLabels,
            SurfaceCategoryGridLines = surfaceCategoryGridLines,
            SurfaceValueGridLines = surfaceValueGridLines,
            SurfaceAxisLines = surfaceAxisLines,
            SurfaceWalls = surfaceWalls,
            Series = [seriesLayout],
            Legend = legend,
        };
    }

    /// <summary>
    /// Maps a z-value to a cell fill color using a blue→yellow gradient that mirrors the desktop
    /// shell renderer's heatmap color scale (R: 68→255, G: 114→192, B: 196→0).
    /// </summary>
    public static CellColor GetSurfaceCellColor(double value, double minValue, double maxValue) =>
        ChartRenderPolicyPlanner.ResolveSurfaceCellColor(value, minValue, maxValue);

    // ---- Sunburst ------------------------------------------------------------------------

    // Sunburst: each category depth is a concentric ring, with parent totals and child spans
    // derived from the same source rows. Flat sources retain the existing doughnut-like single ring.
    private static ChartLayout LayoutSunburst(ChartLayoutRequest request)
    {
        var chart = request.Chart;
        var legend = LegendLayoutBuilder.Build(request, out var plot);

        var series = request.Series.Count > 0 ? request.Series[0] : null;
        var values = series?.Values ?? Array.Empty<double?>();
        var rings = SunburstHierarchyPlanner.BuildRings(values, request.CategoryLevels, request.Categories);
        var total = rings.Count > 0 ? rings[0].Sum(node => node.Value) : 0;
        var center      = plot.ToRect().Center;
        var outerRadius = Math.Max(0, Math.Min(plot.Width, plot.Height) / 2.0);
        var flatInnerRadius = outerRadius * 0.35;
        var hierarchyRingCount = rings.Count;
        var hierarchyRingThickness = hierarchyRingCount > 1
            ? outerRadius / hierarchyRingCount
            : outerRadius - flatInnerRadius;
        var slices     = new List<SeriesSlice>(rings.Sum(ring => ring.Count));
        var dataLabels = new List<DataLabelBox>();
        for (var depth = 0; depth < rings.Count; depth++)
        {
            var innerRadius = hierarchyRingCount > 1
                ? hierarchyRingThickness * depth
                : flatInnerRadius;
            var ringOuterRadius = hierarchyRingCount > 1
                ? hierarchyRingThickness * (depth + 1)
                : outerRadius;
            var angle = 0.0;
            foreach (var node in rings[depth])
            {
                var fraction = total > 0 ? node.Value / total : 0;
                var sweep = fraction * 360.0;
                var arc = new LayoutArc(center, ringOuterRadius, innerRadius, angle, sweep);
                slices.Add(new SeriesSlice(node.PointIndex, node.Value, fraction, node.Label, arc,
                    node.PaletteIndex, depth, node.IsAggregate));

                var labelSeriesIndex = series?.SeriesIndex ?? 0;
                var seriesLabelFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == labelSeriesIndex);
                var pointFormat = node.PointIndex >= 0
                    ? chart.PointDataLabelFormats.LastOrDefault(format =>
                        format.SeriesIndex == labelSeriesIndex && format.PointIndex == node.PointIndex)
                    : null;
                var hasExplicitDeletion = pointFormat?.IsDeleted is not null || seriesLabelFormat?.IsDeleted is not null;
                var shouldRenderLabel = node.PointIndex < 0 || !hasExplicitDeletion ||
                    ChartDataLabelTextPlanner.ShouldRenderDataLabel(chart, labelSeriesIndex, node.PointIndex);
                if (shouldRenderLabel && !string.IsNullOrEmpty(node.Label))
                {
                    var displayText = pointFormat is null || string.IsNullOrEmpty(pointFormat.CustomTextXml)
                        ? node.Label
                        : ChartDataLabelTextPlanner.FormatDataLabel(
                            chart, series?.Name ?? "", node.Label, node.Value, pointFormat: pointFormat);
                    var fontSize = pointFormat?.FontSize ?? seriesLabelFormat?.FontSize ?? chart.DataLabelFontSize;
                    var labelRadius = (ringOuterRadius + innerRadius) / 2.0;
                    var anchor = PolarToPixel(center, angle + sweep / 2, labelRadius);
                    var size = request.TextMeasurer.Measure(displayText, null, fontSize, false, false);
                    var hasRichText = ChartDataLabelTextPlanner.ReadCustomDataLabelTextRuns(pointFormat).Count > 0;
                    // PolarToPixel uses 0° at 12 o'clock, clockwise. The shared label-fit
                    // planner uses screen angles from +X, clockwise, so rotate the slice angle
                    // by -90° before comparing its radial/tangential text extents.
                    if (!hasRichText && pointFormat?.Layout is null &&
                        !SunburstLabelFitPlanner.Fits(
                            sweep, angle + sweep / 2 - 90, innerRadius, ringOuterRadius, size, chart.DataLabelAngle))
                    {
                        angle += sweep;
                        continue;
                    }

                    dataLabels.Add(new DataLabelBox(
                        labelSeriesIndex,
                        node.PointIndex,
                        displayText,
                        anchor,
                        CenteredRect(anchor, size))
                    {
                        RichTextRuns = ChartDataLabelTextPlanner.ReadCustomDataLabelTextRuns(pointFormat),
                    });
                }

                angle += sweep;
            }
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
