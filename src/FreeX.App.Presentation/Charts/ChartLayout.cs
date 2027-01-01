using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>
/// Pure sizing math for fitting a chart title above the plot area without overlapping it. Desktop
/// host renderers measure the title's natural rendered height at the model's
/// configured font size, then call <see cref="ResolveFittingFontSize"/> to find the font size that
/// keeps the title's box within the space already reserved above the plot area.
/// </summary>
public static class ChartTitleFit
{
    /// <summary>Never shrink a title below this font size, even on a very small chart box.</summary>
    public const double MinimumFontSize = 6;

    /// <summary>
    /// Returns <paramref name="naturalFontSize"/> unchanged when a title measured at
    /// <paramref name="naturalHeight"/> already fits within <paramref name="availableHeight"/> (the
    /// vertical space reserved above the plot area, net of any fixed top margin). Otherwise scales
    /// the font size down proportionally so the (re-measured) title height fits, floored at
    /// <see cref="MinimumFontSize"/> so the title is shrunk, never suppressed entirely.
    /// </summary>
    public static double ResolveFittingFontSize(double naturalFontSize, double naturalHeight, double availableHeight)
    {
        if (availableHeight <= 0)
            return MinimumFontSize;

        if (naturalHeight <= 0 || naturalHeight <= availableHeight)
            return naturalFontSize;

        var scale = availableHeight / naturalHeight;
        return Math.Max(MinimumFontSize, naturalFontSize * scale);
    }

    /// <summary>
    /// Fits a title to both its reserved width and height. The natural measurements come from the
    /// host text measurer, keeping selection geometry and rendering aligned when a long title is
    /// reduced to fit a compact chart frame.
    /// </summary>
    public static double ResolveFittingFontSize(
        double naturalFontSize,
        double naturalWidth,
        double availableWidth,
        double naturalHeight,
        double availableHeight)
    {
        var widthFit = ResolveFittingFontSize(naturalFontSize, naturalWidth, availableWidth);
        var heightFit = ResolveFittingFontSize(naturalFontSize, naturalHeight, availableHeight);
        return Math.Min(widthFit, heightFit);
    }
}

/// <summary>
/// A single axis tick: its data value, its pixel position, and its formatted label.
/// <para>
/// R90-render-chart-axis-titles-5-2: <c>DrawTickMark</c> is false for category ticks that
/// Excel's "Interval between tick marks" (<see cref="ChartModel.XAxisTickMarkSkip"/>) thins out -- the
/// tick still exists (so gridlines and the axis extent are unchanged) but the shells draw no tick mark
/// at it. Label thinning ("Interval between labels", <see cref="ChartModel.XAxisLabelSkip"/>) needs no
/// flag: a thinned label is simply emitted as an empty <c>Label</c>.
/// </para>
/// </summary>
public readonly record struct AxisTick(double Value, double Position, string Label, bool DrawTickMark = true);

/// <summary>
/// The laid-out geometry for one chart axis: its side, screen line position, and major ticks. The
/// desktop hosts draw the axis line, tick marks, and labels from this; all positioning math is done.
/// </summary>
public sealed class AxisLayout
{
    public required AxisSide Side { get; init; }
    public string? Title { get; init; }

    /// <summary>The fixed pixel coordinate of the axis line (X for vertical axes, Y for horizontal).</summary>
    public double LinePosition { get; init; }

    public required IReadOnlyList<AxisTick> Ticks { get; init; }

    public IReadOnlyList<AxisGroupLabel> GroupLabels { get; init; } = [];

    /// <summary>
    /// Minor-gridline/tick positions, populated when the chart model requests either minor gridlines or
    /// minor tick marks. Mirrors <see cref="Ticks"/> in shape (unlabeled) so the portable-shell renderers
    /// and the PDF exporter can draw the same geometry as the desktop renderer.
    /// </summary>
    public IReadOnlyList<AxisTick>? MinorTicks { get; init; }

    /// <summary>The underlying scale, exposed so consumers can map extra values if needed.</summary>
    public required AxisScale Scale { get; init; }

    /// <summary>
    /// Clockwise rotation angle (degrees) for tick labels, as set on the chart axis.
    /// 0 = horizontal (default). Negative values rotate counter-clockwise (e.g. -45 for diagonal labels).
    /// The shell renderers apply this to each tick-label element.
    /// </summary>
    public double LabelAngle { get; init; }
}

/// <summary>The kind of geometry a series produced, so consumers can pick the right draw path.</summary>
public enum SeriesGeometryKind
{
    Columns,
    Bars,
    Line,
    Area,
    ScatterPoints,
    PieSlices,
    Bubbles,
    RadarPolyline,
    StockBars,
    /// <summary>Box-and-whisker overlay lines (median + whisker segments). Rendered as paired line segments.</summary>
    BoxWhiskers,
    /// <summary>Treemap tiles: solid colored rectangles with labels centered inside each tile.</summary>
    TreemapTiles,
    /// <summary>
    /// Surface/heatmap cells: a grid of solid colored rectangles where each cell's fill is mapped
    /// from its z-value through a min→max color gradient (blue at minimum, yellow at maximum).
    /// Rows correspond to series, columns to categories. Rendered by the shell renderers.
    /// </summary>
    SurfaceCells,
    /// <summary>
    /// Error-bar whisker overlay: disjoint line segments (one whisker per plotted point, plus
    /// optional perpendicular end-cap ticks). Unlike <see cref="BoxWhiskers"/> (fixed groups of 6
    /// points with box/median/whisker-specific semantics), each <see cref="ErrorBarWhisker"/> is a
    /// self-describing segment list, so consumers do not need to interpret point-count groupings.
    /// Carried on <see cref="SeriesLayout.ErrorBars"/> as an overlay alongside the series' own
    /// <see cref="SeriesLayout.Kind"/> geometry — never the value of <see cref="SeriesLayout.Kind"/>
    /// itself.
    /// </summary>
    ErrorBarWhiskers,
    /// <summary>
    /// Excel surface charts (3-D Surface, Wireframe 3-D Surface, Contour, Wireframe Contour): the
    /// band-coloured pieces of the surface plus the box walls and gridlines, in painting order, on
    /// <see cref="SeriesLayout.SurfacePrimitives"/>. Paint each with
    /// <see cref="SurfaceChartPlanner.ResolvePaint"/>; the axis labels are on <see cref="ChartLayout.FreeLabels"/>.
    /// </summary>
    SurfacePolygons,
}

/// <summary>The fit a trendline overlay was computed with, so consumers can label/style it.</summary>
public enum TrendlineFitKind
{
    Linear,
    Exponential,
    Logarithmic,
    Power,
    MovingAverage,
    Polynomial
}

/// <summary>
/// One laid-out data point of a marker/line/area/scatter series: the data value and its plot-space
/// pixel position. For line/area series the points are in category order.
/// </summary>
public readonly record struct SeriesPoint(int PointIndex, double DataX, double DataY, LayoutPoint Position);

/// <summary>A connector between the first two clustered columns in a category.</summary>
public readonly record struct ChartDeviationBar(LayoutRect Rect, CellColor FillColor, bool IsRising);

/// <summary>A laid-out rectangular bar/column with its source value and category index.</summary>
/// <param name="FillColorOverride">
/// Optional per-bar fill override. When non-null the renderer uses this color instead of the
/// series-level palette fill (used for waterfall increase/decrease/total coloring).
/// </param>
public readonly record struct SeriesBar(int PointIndex, double Value, LayoutRect Rect, CellColor? FillColorOverride = null)
{
    /// <summary>
    /// For waterfall columns, which role the column plays. Hosts that know the workbook theme resolve the
    /// colour from it (Excel: accent 1/2/3) instead of using the default-theme <see cref="FillColorOverride"/>.
    /// </summary>
    public WaterfallBarKind? WaterfallKind { get; init; }
}

/// <summary>A laid-out pie/doughnut slice: its arc geometry, value, and share of the total.</summary>
public readonly record struct SeriesSlice(
    int PointIndex,
    double Value,
    double Fraction,
    string Label,
    LayoutArc Arc,
    int PaletteIndex = -1);

/// <summary>
/// A laid-out bubble: its center in plot space, the source x/y/size values, and the pixel radius the
/// desktop hosts draw the marker at (already scaled from the size dimension).
/// </summary>
public readonly record struct SeriesBubble(int PointIndex, double DataX, double DataY, double SizeValue, LayoutPoint Center, double Radius);

/// <summary>
/// A laid-out stock (high-low-close / open-high-low-close) element for one category: the shared pixel
/// X, the high/low pixel Y of the vertical line, and the open/close pixel Y of the tick/box edges.
/// <see cref="HasOpen"/> is false for plain high-low-close series (no open tick / candle box).
/// </summary>
public readonly record struct StockElement(
    int PointIndex,
    double X,
    double HighY,
    double LowY,
    double OpenY,
    double CloseY,
    double OpenValue,
    double HighValue,
    double LowValue,
    double CloseValue,
    bool HasOpen)
{
    /// <summary>True when the close is above the open, for up/down colouring.</summary>
    public bool IsUp => CloseValue > OpenValue;
}

/// <summary>
/// One radar (spider) axis radiating from the plot center: the category index it represents, the
/// angle in degrees (clockwise from 12 o'clock), and the spoke's outer endpoint at the axis maximum.
/// </summary>
public readonly record struct RadarSpoke(int CategoryIndex, double AngleDegrees, LayoutPoint Outer);

/// <summary>
/// A laid-out trendline overlay for a series: the fit kind and the polyline of plot-space points the
/// desktop hosts stroke. The points are already mapped through the same value/category scales as the
/// series, so consumers draw them directly. Empty when no trendline (or an undefined fit).
/// </summary>
public sealed class TrendlineLayout
{
    public required TrendlineFitKind Fit { get; init; }

    /// <summary>Zero identifies the primary trendline and subsequent values identify preserved trendlines.</summary>
    public int TrendlineIndex { get; init; }
    /// <summary>Plot-space points. A non-finite point separates disconnected visible portions.</summary>
    public required IReadOnlyList<LayoutPoint> Points { get; init; }

    /// <summary>Visible runs separated by non-finite points when the trendline crosses the plot boundary.</summary>
    public IEnumerable<IReadOnlyList<LayoutPoint>> VisibleRuns()
    {
        var run = new List<LayoutPoint>();
        foreach (var point in Points)
        {
            if (double.IsFinite(point.X) && double.IsFinite(point.Y))
                run.Add(point);
            else
            {
                if (run.Count >= 2)
                    yield return run;
                run = [];
            }
        }
        if (run.Count >= 2)
            yield return run;
    }

    /// <summary>The legend text Excel shows for this trendline, e.g. "Linear (Sales)".</summary>
    public string Label { get; init; } = "";

    /// <summary>
    /// The equation and/or R-squared annotation text lines, when
    /// <see cref="ChartModel.ShowTrendlineEquation"/> or <see cref="ChartModel.ShowTrendlineRSquared"/>
    /// is set; otherwise empty. Consumers join these with a newline and draw them near
    /// <see cref="AnnotationAnchor"/>.
    /// </summary>
    public IReadOnlyList<string> AnnotationLines { get; init; } = [];

    /// <summary>
    /// The plot-space anchor point for the annotation text box (top-left corner), already mapped
    /// through the same scales as <see cref="Points"/>. Mirrors the source renderer's placement at
    /// the source data's (min X, max Y). Meaningless when <see cref="AnnotationLines"/> is empty.
    /// </summary>
    public LayoutPoint AnnotationAnchor { get; init; }

    /// <summary>
    /// The per-series projection of the chart (<see cref="ChartSeriesAdornmentExtensions.ResolveTrendline"/>)
    /// whose <c>Trendline*</c> members describe THIS series' trendline line style. Renderers read the
    /// color/thickness/dash from here rather than from the chart so each series keeps its own trendline
    /// formatting. Null falls back to the chart-wide members.
    /// </summary>
    public ChartModel? Style { get; init; }
}

/// <summary>
/// The laid-out geometry for a single series. Only the collections relevant to
/// <see cref="Kind"/> are populated.
/// </summary>
public sealed record SeriesLayout
{
    public required int SeriesIndex { get; init; }
    public string? Name { get; init; }
    public required SeriesGeometryKind Kind { get; init; }

    public IReadOnlyList<SeriesBar> Bars { get; init; } = [];
    public IReadOnlyList<SeriesPoint> Points { get; init; } = [];
    public IReadOnlyList<SeriesSlice> Slices { get; init; } = [];

    /// <summary>
    /// Bar of Pie: the secondary stacked-bar segments of a <see cref="SeriesGeometryKind.PieSlices"/>
    /// series, filled per point exactly like the slices. Empty for every other chart.
    /// </summary>
    public IReadOnlyList<SeriesBar> SecondaryBars { get; init; } = [];

    /// <summary>
    /// Pie of Pie / Bar of Pie: the series lines from the aggregate "Other" slice to the secondary
    /// plot, stroked with the chart's series-line format. Empty for every other chart.
    /// </summary>
    public IReadOnlyList<(LayoutPoint From, LayoutPoint To)> OfPieSeriesLines { get; init; } = [];

    /// <summary>
    /// For a scatter series drawn with connecting lines (Excel "Scatter with Straight Lines" /
    /// "Smooth Lines"), true: the host strokes <see cref="CurvePoints"/> when present, otherwise the
    /// polyline through <see cref="Points"/>, underneath the markers.
    /// </summary>
    public bool ConnectPoints { get; init; }

    /// <summary>
    /// The densely sampled smoothed curve of a smooth line/scatter series (<c>&lt;c:smooth val="1"/&gt;</c>),
    /// in plot space. A point with a NaN Y breaks the stroke (a gap in the data). Empty means "draw the
    /// straight polyline through <see cref="Points"/>".
    /// </summary>
    public IReadOnlyList<LayoutPoint> CurvePoints { get; init; } = [];

    /// <summary>For bubble series, the laid-out bubbles (center + pixel radius). Empty otherwise.</summary>
    public IReadOnlyList<SeriesBubble> Bubbles { get; init; } = [];

    /// <summary>For stock series, the per-category high-low(-open)-close elements. Empty otherwise.</summary>
    public IReadOnlyList<StockElement> StockElements { get; init; } = [];

    /// <summary>True for the volume columns paired with a stock chart's OHLC price series.</summary>
    public bool IsStockVolumeSeries { get; init; }

    /// <summary>Screen offset of the back edge of a 3-D line ribbon.</summary>
    public LayoutPoint LineDepthOffset { get; init; }

    /// <summary>Screen offset of the back edge of a 3-D area.</summary>
    public LayoutPoint AreaDepthOffset { get; init; }

    /// <summary>For area series, the baseline pixel Y the fill drops to (the zero line).</summary>
    public double AreaBaseline { get; init; }

    /// <summary>
    /// For a stacked-area band (<see cref="SeriesGeometryKind.Area"/> produced by the stacked/100%-stacked
    /// area path), the per-category bottom polyline — the cumulative top of the bands below this one —
    /// in the same category order as <see cref="Points"/>. When non-empty the area-fill consumers fill
    /// the ribbon between <see cref="Points"/> (the band's top) and these points (the band's bottom),
    /// giving a true variable-baseline stack that matches the WPF renderer's
    /// <c>AreaSeries.Points</c>/<c>Points2</c>. Empty for a plain (non-stacked) area, which instead
    /// fills down to the flat scalar <see cref="AreaBaseline"/> (the zero line).
    /// </summary>
    public IReadOnlyList<SeriesPoint> BaselinePoints { get; init; } = [];

    /// <summary>For surface/heatmap series, the laid-out grid cells (row × col, each pre-colored). Empty otherwise.</summary>
    public IReadOnlyList<SurfaceCell> SurfaceCells { get; init; } = [];

    /// <summary>For <see cref="SeriesGeometryKind.SurfacePolygons"/>, the surface pieces in painting order.</summary>
    public IReadOnlyList<SurfacePrimitive> SurfacePrimitives { get; init; } = [];

    /// <summary>
    /// The trendline overlay for this series, when the chart requests one and the fit is defined;
    /// otherwise null. Additive: existing series have no trendline.
    /// </summary>
    public TrendlineLayout? Trendline { get; init; }

    /// <summary>Additional trendlines on the same series.</summary>
    public IReadOnlyList<TrendlineLayout> AdditionalTrendlines { get; init; } = [];

    /// <summary>
    /// The error-bar whisker overlay for this series, when the chart has
    /// <see cref="ChartModel.ShowErrorBars"/> enabled and the chart type supports it (see
    /// <c>ChartErrorBarsPlanner.SupportsErrorBars</c>); otherwise null. Additive: existing series
    /// have no error bars.
    /// </summary>
    public ErrorBarLayout? ErrorBars { get; init; }

    /// <summary>Additional error-bar directions on the same series.</summary>
    public IReadOnlyList<ErrorBarLayout> AdditionalErrorBars { get; init; } = [];

    /// <summary>
    /// True when this series is plotted against the chart's secondary value axis (combo charts).
    /// Consumers map the series with <see cref="ChartLayout.SecondaryValueAxis"/> when set.
    /// </summary>
    public bool UsesSecondaryAxis { get; init; }

    /// <summary>
    /// For waterfall series: the horizontal connector lines between adjacent bars. Each entry is a
    /// pair of pixel points forming a short horizontal segment at the running-total level after
    /// bar <em>i</em>. Empty for non-waterfall series.
    /// </summary>
    public IReadOnlyList<(LayoutPoint Left, LayoutPoint Right)> WaterfallConnectors { get; init; } = [];
}

/// <summary>
/// One laid-out surface/heatmap cell: the row (series) index, column (category) index, the source
/// z-value, its pixel rectangle, and the pre-computed gradient fill color.
/// </summary>
public readonly record struct SurfaceCell(int Row, int Col, double Value, LayoutRect Rect, CellColor FillColor);

/// <summary>
/// One laid-out error-bar whisker for a single plotted point: the center line's two pixel endpoints
/// (already clamped to zero-length on the side(s) Excel's Direction/amount suppress — see
/// <see cref="HasPlus"/>/<see cref="HasMinus"/>) plus the optional perpendicular end-cap tick
/// endpoints on each drawn side. Mirrors the source renderer's AddWhisker: <see cref="PlusEnd"/> is
/// the point offset in the positive whisker direction (only meaningful when <see cref="HasPlus"/>),
/// <see cref="MinusEnd"/> the negative direction (only meaningful when <see cref="HasMinus"/>).
/// </summary>
public readonly record struct ErrorBarWhisker(
    int PointIndex,
    LayoutPoint Center,
    LayoutPoint PlusEnd,
    LayoutPoint MinusEnd,
    bool HasPlus,
    bool HasMinus,
    LayoutPoint PlusCapStart,
    LayoutPoint PlusCapEnd,
    LayoutPoint MinusCapStart,
    LayoutPoint MinusCapEnd);

/// <summary>
/// The laid-out error-bar overlay for a series: one <see cref="ErrorBarWhisker"/> per plotted point
/// that has a positive amount on at least one side, plus whether end-cap ticks should be drawn (the
/// per-whisker cap endpoints are always computed; consumers skip drawing them when this is false —
/// mirroring how the source renderer only appends cap segments when <c>chart.ErrorBarEndCaps</c>).
/// Additive: existing series have no error bars (this is null).
/// </summary>
public sealed class ErrorBarLayout
{
    public required IReadOnlyList<ErrorBarWhisker> Whiskers { get; init; }
    public bool EndCaps { get; init; }

    /// <summary>
    /// The per-series projection of the chart (<see cref="ChartSeriesAdornmentExtensions.ResolveErrorBars"/>)
    /// whose <c>ErrorBar*</c> members describe THIS series' whisker line style. Null falls back to the
    /// chart-wide members.
    /// </summary>
    public ChartModel? Style { get; init; }
}

/// <summary>A single laid-out legend entry: its swatch rectangle and its label box.</summary>
public readonly record struct LegendEntry(int SeriesIndex, string Label, LayoutRect SwatchRect, LayoutRect LabelRect)
{
    /// <summary>
    /// True for a trendline legend row. The row carries its owning series index and trendline style.
    /// Its separate legend index identifies formatting and visibility edits.
    /// </summary>
    public bool IsTrendline { get; init; }

    /// <summary>The OOXML legend index for a trendline, which is distinct from its series index.</summary>
    public int? TrendlineLegendIndex { get; init; }

    /// <summary>For the waterfall legend (Increase / Decrease / Total) the role whose colour the swatch shows.</summary>
    public WaterfallBarKind? WaterfallKind { get; init; }

    /// <summary>True when the entry is a bare label with no colour swatch (Excel's stock-chart legend).</summary>
    public bool HideSwatch { get; init; }

    /// <summary>True for the Accent 1 swatch on a volume-stock chart's Volume legend row.</summary>
    public bool IsStockVolume { get; init; }

    /// <summary>The per-series trendline projection (line colour / dash / thickness) for a trendline row.</summary>
    public ChartModel? TrendlineStyle { get; init; }

    /// <summary>
    /// True for a surface chart's value-band row: <see cref="SeriesIndex"/> is then the band index and
    /// the swatch takes that band's colour (<see cref="SurfaceChartPlanner.ResolveBandColor"/>).
    /// </summary>
    public bool IsSurfaceBand { get; init; }
}

/// <summary>The laid-out legend: its bounding box and per-series entries (empty when no legend).</summary>
public sealed class LegendLayout
{
    public ChartLegendPosition Position { get; init; }
    public LayoutRect Bounds { get; init; }
    public IReadOnlyList<LegendEntry> Entries { get; init; } = [];

    public static readonly LegendLayout None = new() { Position = ChartLegendPosition.None };
}

/// <summary>A laid-out data label: its text, anchor point, and bounding box.</summary>
public readonly record struct DataLabelBox(
    int SeriesIndex,
    int PointIndex,
    string Text,
    LayoutPoint Anchor,
    LayoutRect Bounds,
    double? FontSize = null,
    IReadOnlyList<LayoutPoint>? LeaderLinePoints = null,
    double LegendKeyWidth = 0);

/// <summary>
/// The complete portable layout for a chart: the plot rectangle actually used, the axes, the
/// per-series geometry, the legend, and the data-label boxes. A desktop host can render the whole
/// chart from this without re-deriving any positioning math.
/// </summary>
public sealed class ChartLayout
{
    public required ChartType Type { get; init; }

    /// <summary>The plot rectangle the series were laid out inside (after legend gutter).</summary>
    public required LayoutRect PlotArea { get; init; }

    public AxisLayout? CategoryAxis { get; init; }
    public AxisLayout? ValueAxis { get; init; }

    /// <summary>
    /// The secondary value axis for combo charts, when the chart enables one and at least one series
    /// is assigned to it; otherwise null. Series with <see cref="SeriesLayout.UsesSecondaryAxis"/>
    /// are laid out against this axis. Additive: simple charts leave it null.
    /// </summary>
    public AxisLayout? SecondaryValueAxis { get; init; }

    /// <summary>
    /// For radar charts: the laid-out spokes (one per category) plus the plot center and outer radius.
    /// Null for non-radar charts. The series points themselves live on the per-series layouts.
    /// </summary>
    public RadarLayout? Radar { get; init; }

    public required IReadOnlyList<SeriesLayout> Series { get; init; }

    /// <summary>Up/down connectors drawn above the clustered columns.</summary>
    public IReadOnlyList<ChartDeviationBar> DeviationBars { get; init; } = [];

    /// <summary>Series-line segments joining successive available stacked bars in plot coordinates.</summary>
    public IReadOnlyList<(LayoutPoint From, LayoutPoint To)> StackedSeriesLines { get; init; } = [];
    public LegendLayout Legend { get; init; } = LegendLayout.None;
    public IReadOnlyList<DataLabelBox> DataLabels { get; init; } = [];

    /// <summary>
    /// Text placed freely in the chart that no <see cref="AxisLayout"/> carries: the axis labels along
    /// the edges of a projected 3-D surface box and of a contour plot. Draw in the axis label colour.
    /// </summary>
    public IReadOnlyList<ChartFreeLabel> FreeLabels { get; init; } = [];

    /// <summary>For surface charts, the value bands the surface is coloured by (legend order).</summary>
    public IReadOnlyList<SurfaceBand> SurfaceBands { get; init; } = [];
}

/// <summary>
/// The shared geometry of a radar chart's category axes: the plot center, the outer radius at the
/// value-axis maximum, and the per-category spokes. Series polylines are mapped onto these spokes.
/// </summary>
public sealed class RadarLayout
{
    public required LayoutPoint Center { get; init; }
    public LayoutRect PlotBounds { get; init; }
    public required double OuterRadius { get; init; }
    public required IReadOnlyList<RadarSpoke> Spokes { get; init; }

    /// <summary>The value at the outer ring (Excel's automatic radar axis maximum, e.g. 25 for data up to 22).</summary>
    public double ValueMaximum { get; init; }

    /// <summary>The concentric polygon grid, innermost first: each ring's value and its pixel radius.</summary>
    public IReadOnlyList<RadarRing> Rings { get; init; } = [];

    /// <summary>The category name of every spoke, in spoke order (empty when the chart has no categories).</summary>
    public IReadOnlyList<string> CategoryLabels { get; init; } = [];

    /// <summary>True for Excel's "Filled Radar": the series polygons are filled instead of outlined.</summary>
    public bool Filled { get; init; }
}

/// <summary>One concentric polygon of the radar grid: the axis value it marks and its pixel radius.</summary>
public readonly record struct RadarRing(double Value, double Radius);
