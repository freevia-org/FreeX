using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.UI;

public static partial class ChartRenderer
{
    private const string PieAnnotationXAxisKey = "PieAnnotationX";
    private const string PieAnnotationYAxisKey = "PieAnnotationY";
    private const int PointDataLabelFormatLookupThreshold = 16;

    /// <summary>
    /// The "Dot" marker style maps to the same <see cref="MarkerType.Circle"/> glyph as "Auto"/"Circle" --
    /// OxyPlot has no smaller dedicated dot marker type -- so it is distinguished by size instead, mirroring
    /// the Avalonia chart renderer's own Dot marker (<c>dotR = r * 0.45</c>, a filled circle at 45% of the
    /// full marker radius).
    /// </summary>
    private const double DotMarkerSizeScale = 0.45;

    private sealed record PieDataLabelPoint(
        int PointIndex,
        string CategoryName,
        double Value,
        OxyColor Fill,
        ChartSeriesFillPlan? FillPlan);

    private readonly struct ChartPointDataLabelFormatLookup
    {
        private readonly IReadOnlyList<ChartPointDataLabelFormat>? _formats;
        private readonly Dictionary<(int SeriesIndex, int PointIndex), ChartPointDataLabelFormat>? _indexedFormats;

        public ChartPointDataLabelFormatLookup(IReadOnlyList<ChartPointDataLabelFormat> formats)
        {
            _formats = formats;
            if (formats.Count <= PointDataLabelFormatLookupThreshold)
            {
                _indexedFormats = null;
                return;
            }

            _indexedFormats = new Dictionary<(int SeriesIndex, int PointIndex), ChartPointDataLabelFormat>(formats.Count);
            for (var i = 0; i < formats.Count; i++)
            {
                var format = formats[i];
                _indexedFormats[(format.SeriesIndex, format.PointIndex)] = format;
            }
        }

        public ChartPointDataLabelFormat? Get(int seriesIndex, int pointIndex)
        {
            if (_indexedFormats is not null)
                return _indexedFormats.TryGetValue((seriesIndex, pointIndex), out var format) ? format : null;

            if (_formats is null)
                return null;

            for (var i = _formats.Count - 1; i >= 0; i--)
            {
                var format = _formats[i];
                if (format.SeriesIndex == seriesIndex && format.PointIndex == pointIndex)
                    return format;
            }

            return null;
        }
    }

    private static double ColumnBarHalfWidth(ChartModel chart) =>
        ChartRenderPolicyPlanner.ResolveBarHalfWidth(chart);

    /// <summary>
    /// Counts the clustered (grouped) bar/column series that share a single category slot —
    /// i.e. the Column/Bar series that are NOT promoted to a combo line or combo scatter overlay.
    /// A clustered chart with N such series draws N bars SIDE BY SIDE within each category.
    /// Stacked variants are handled separately and never reach this path.
    /// </summary>
    private static int CountClusteredBarSeries(
        ChartModel chart,
        uint dataStartCol,
        uint endCol)
    {
        return ChartRenderPolicyPlanner.CountClusteredSourceSeries(chart, dataStartCol, endCol);
    }

    /// <summary>
    /// Returns the left/right x-offsets (relative to the category centre) for the bar of the
    /// <paramref name="clusterOrdinal"/>-th clustered series, given the full category half-width,
    /// the total clustered-series count, and Excel's Series Overlap percentage (-100..100, Format
    /// Data Series' "Overlap" slider; <see cref="ChartModel.BarOverlap"/>). With one series the bar
    /// fills the whole slot regardless of overlap (there's nothing to overlap/space against). With
    /// N series each bar has a fixed width <c>unitWidth</c> chosen so the whole cluster of N bars —
    /// spaced <c>unitWidth * (1 - overlap/100)</c> apart center-to-center — exactly fills
    /// <c>[-halfWidth, halfWidth]</c>: overlap=0 reproduces the previous disjoint side-by-side tiling,
    /// overlap=100 collapses every bar onto the same full-width position (Excel's fully-overlapping
    /// look), and overlap=-100 spreads the bars out with equal gaps between them.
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

    private static bool ShouldSkipScatterXColumn(ChartModel chart, uint col, uint dataStartCol) =>
        ChartRenderPolicyPlanner.ShouldSkipSourceColumn(chart, col, dataStartCol);

    /// <summary>
    /// True when the chart carries an authoritative series-to-column mapping (every series'
    /// value column is known and lies within the rendered data-column span). When this holds the
    /// renderer plots exactly those columns — using each series' chart-XML idx for format / combo /
    /// legend lookups — and skips any column that is not a mapped series (e.g. a worksheet column
    /// that falls inside the union data range but is not actually plotted, such as a "Target" helper
    /// column the chart does not reference).
    /// </summary>
    private static bool HasAuthoritativeSeriesColumns(ChartModel chart, uint dataStartCol, uint endCol)
    {
        return ChartRenderPolicyPlanner.HasAuthoritativeSeriesColumns(chart, dataStartCol, endCol);
    }

    /// <summary>
    /// True when <paramref name="col"/> should be rendered as a data series. With an authoritative
    /// mapping only mapped value columns render; otherwise every column in the span renders (legacy).
    /// </summary>
    private static bool ShouldRenderColumnAsSeries(ChartModel chart, uint col, uint dataStartCol, uint endCol)
    {
        return ChartRenderPolicyPlanner.ShouldRenderSourceColumn(chart, col, dataStartCol, endCol);
    }

    private static int GetSeriesIndex(ChartModel chart, uint col, uint dataStartCol) =>
        ChartRenderPolicyPlanner.ResolveSeriesIndex(chart, col, dataStartCol);

    private static int GetSeriesIndex(ChartModel chart, uint col, uint dataStartCol, uint endCol)
    {
        return ChartRenderPolicyPlanner.ResolveSeriesIndex(chart, col, dataStartCol, endCol);
    }

    private static ChartSeriesFormat? GetSeriesFormat(ChartModel chart, int seriesIndex) =>
        ChartStylePlanner.FindSeriesFormat(chart, seriesIndex);

    /// <summary>
    /// Returns true when the series with chart-XML index <paramref name="seriesIndex"/> has its
    /// legend entry marked deleted (Excel's way to hide helper series from the legend).
    /// <para>
    /// The OOXML <c>&lt;c:legendEntry&gt;&lt;c:idx&gt;</c> is a <em>legend-position</em> index — the
    /// order the series are DECLARED in the chart XML — NOT the series' own <c>&lt;c:idx&gt;</c>.
    /// Excel can declare series out of idx order (e.g. a "shaded target band" combo chart whose
    /// line series has idx 0 but is declared last, so legend position 0 is actually the first
    /// declared helper series). When <see cref="ChartModel.SeriesPlotOrder"/> is populated the
    /// legend-entry idx is resolved through it to the matching series idx; when empty (the legacy
    /// single-plot-group case where declaration order equals idx order, e.g. bullet-chart helper
    /// series) the legend-entry idx is matched against the series idx directly.
    /// </para>
    /// </summary>
    private static bool IsLegendEntryDeleted(ChartModel chart, int seriesIndex)
    {
        return ChartRenderPolicyPlanner.IsLegendEntryDeleted(chart, seriesIndex);
    }

    /// <summary>
    /// Returns the per-point fill color for a given series/point pair,
    /// resolved against the workbook theme. Returns null when no per-point
    /// override exists (caller should fall back to series-level or palette color).
    /// </summary>
    private static CellColor? GetPointFillColor(ChartModel chart, int seriesIndex, int pointIndex, WorkbookTheme theme) =>
        ChartStylePlanner.ResolvePointFillColor(chart, seriesIndex, pointIndex, theme);

    private static void ApplyLineFormat(LineSeries series, ChartSeriesFormat? format, WorkbookTheme theme)
    {
        if (format is null)
            return;
        if (format.ResolveStrokeColor(theme) is { } stroke)
            series.Color = OxyColor.FromRgb(stroke.R, stroke.G, stroke.B);
        else if (format.ResolveFillColor(theme) is { } fill)
            series.Color = ApplyFillAlpha(OxyColor.FromRgb(fill.R, fill.G, fill.B), format.FillAlpha);
        if (format.StrokeThickness is { } thickness)
            series.StrokeThickness = thickness;
        if (format.DashStyle is { } dashStyle)
            series.LineStyle = ToOxyLineStyle(dashStyle);
        // <a:ln><a:noFill/> is Excel's "markers only": no connecting line at all.
        if (format.NoLine)
            series.LineStyle = LineStyle.None;
        if (format.Smooth == true)
            series.InterpolationAlgorithm = InterpolationAlgorithms.CanonicalSpline;
        if (format.MarkerStyle is { } markerStyle)
            series.MarkerType = ToOxyMarkerType(markerStyle);
        series.MarkerSize = ToOxyMarkerSize(format.MarkerSize);
        if (format.MarkerStyle == ChartMarkerStyle.Dot)
            series.MarkerSize *= DotMarkerSizeScale;
        if (format.ResolveFillColor(theme) is { } markerFill)
            series.MarkerFill = ApplyFillAlpha(OxyColor.FromRgb(markerFill.R, markerFill.G, markerFill.B), format.FillAlpha);
        if (format.ResolveStrokeColor(theme) is { } markerStroke)
            series.MarkerStroke = OxyColor.FromRgb(markerStroke.R, markerStroke.G, markerStroke.B);
        if (format.StrokeThickness is { } markerStrokeThickness)
            series.MarkerStrokeThickness = markerStrokeThickness;
    }

    private static void ApplyRectangleBarFormat(RectangleBarSeries series, ChartSeriesFormat? format, WorkbookTheme theme)
    {
        if (format is null)
            return;
        if (format.NoFill)
        {
            // Explicit <a:noFill/> — render the bar body fully transparent so helper
            // series (e.g. "Max Invisible" bullet-chart scaffolding) do not paint over
            // the real data series beneath them.
            series.FillColor = OxyColors.Transparent;
        }
        else if (format.ResolveFillColor(theme) is { } fill)
        {
            series.FillColor = ApplyFillAlpha(OxyColor.FromRgb(fill.R, fill.G, fill.B), format.FillAlpha);
        }
        if (format.NoLine)
        {
            // Explicit <a:ln><a:noFill/> — suppress the bar outline entirely (transparent spacer).
            series.StrokeColor = OxyColors.Transparent;
            series.StrokeThickness = 0;
        }
        else if (format.ResolveStrokeColor(theme) is { } stroke)
        {
            series.StrokeColor = OxyColor.FromRgb(stroke.R, stroke.G, stroke.B);
        }
        if (!format.NoLine && format.StrokeThickness is { } thickness)
            series.StrokeThickness = thickness;
        // Note: RectangleBarSeries does not support dash-style strokes; the dash
        // pattern on outline-only helper series (e.g. "Max Outline") is a best-effort
        // approximation via stroke color + thickness only.
    }

    private static void ApplyBarFormat(BarSeries series, ChartSeriesFormat? format, WorkbookTheme theme)
    {
        if (format is null)
            return;
        if (format.NoFill)
        {
            // Explicit <a:noFill/> — render the bar body fully transparent.
            series.FillColor = OxyColors.Transparent;
        }
        else if (format.ResolveFillColor(theme) is { } fill)
        {
            series.FillColor = ApplyFillAlpha(OxyColor.FromRgb(fill.R, fill.G, fill.B), format.FillAlpha);
        }
        if (format.NoLine)
        {
            series.StrokeColor = OxyColors.Transparent;
            series.StrokeThickness = 0;
        }
        else if (format.ResolveStrokeColor(theme) is { } stroke)
        {
            series.StrokeColor = OxyColor.FromRgb(stroke.R, stroke.G, stroke.B);
        }
        if (!format.NoLine && format.StrokeThickness is { } thickness)
            series.StrokeThickness = thickness;
        // R91-render-chart-series-format-5-2: "Invert if negative" (<c:invertIfNegative>) was parsed
        // and re-serialized but never consumed at render time. BarSeries (the horizontal Bar/ThreeDBar
        // renderer) has a built-in NegativeFillColor OxyPlot honors per-item against BaseValue, so
        // wiring it here is the single choke point for both the cell-lookup and embedded-data render
        // paths that call ApplyBarFormat. No distinct "invert color" is modeled/round-tripped
        // separately from the flag, so this mirrors Excel's own default alternate fill (white) for a
        // freshly-checked "Invert if negative" box with no further customization.
        series.NegativeFillColor = format.InvertIfNegative == true && !format.NoFill
            ? OxyColors.White
            : OxyColors.Automatic;
    }

    /// <summary>
    /// Returns the fill color a single bar/column ITEM should use when Excel's "Invert if negative"
    /// (<see cref="ChartSeriesFormat.InvertIfNegative"/>) applies to it -- i.e. the item's own value
    /// is negative and the series has the flag set -- or null when the normal series/point fill
    /// should be used instead (value non-negative, flag unset/false, or the series is fully
    /// transparent via NoFill). Used for <see cref="RectangleBarSeries"/> (Column/ThreeDColumn),
    /// which -- unlike <see cref="BarSeries"/> -- has no built-in negative-fill property, so the
    /// inversion must be applied per <c>RectangleBarItem.Color</c> at the point the item is created.
    /// See R91-render-chart-series-format-5-2.
    /// </summary>
    internal static OxyColor? ResolveInvertIfNegativeItemColor(ChartSeriesFormat? format, double value) =>
        format?.InvertIfNegative == true && value < 0 && !format.NoFill
            ? OxyColors.White
            : null;

    private static void ApplyPieFormat(PieSeries series, ChartSeriesFormat? format, WorkbookTheme theme)
    {
        if (format is null)
            return;
        if (format.ResolveStrokeColor(theme) is { } stroke)
            series.Stroke = OxyColor.FromRgb(stroke.R, stroke.G, stroke.B);
        if (format.StrokeThickness is { } thickness)
            series.StrokeThickness = thickness;
    }

    private static void ApplyPieDataLabelStyle(PieSeries series, ChartModel chart, WorkbookTheme theme)
    {
        series.FontSize = chart.DataLabelFontSize;
        if (chart.ResolveDataLabelTextColor(theme) is not { } color)
            return;

        var oxyColor = OxyColor.FromRgb(color.R, color.G, color.B);
        series.TextColor = oxyColor;
        series.InsideLabelColor = oxyColor;
    }

    private static bool ShouldUseNativePieLabels(ChartModel chart) =>
        chart.ShowDataLabels
            && chart.SeriesDataLabelFormats.Count == 0
            && chart.PointDataLabelFormats.Count == 0
            && !chart.ShowDataLabelLegendKey
            && !chart.SeriesDataLabelFormats.Any(format => format.SeriesIndex == 0 && format.ShowLegendKey == true)
            && !chart.PointDataLabelFormats.Any(format => format.SeriesIndex == 0 && format.ShowLegendKey == true)
            && chart.DataLabelFillColor is null
            && chart.DataLabelFillThemeColor is null
            && chart.DataLabelBorderColor is null
            && chart.DataLabelBorderThemeColor is null
            && chart.DataLabelBorderThickness <= 0
            && !chart.ShowDataLabelCallouts
            && Math.Abs(chart.DataLabelAngle) <= 0.5;

    private static void AddPieDataLabelAnnotations(
        PlotModel model,
        ChartModel chart,
        WorkbookTheme theme,
        string seriesName,
        IReadOnlyList<PieDataLabelPoint> points)
    {
        if (ShouldUseNativePieLabels(chart) || points.Count == 0)
            return;

        var total = 0d;
        for (var i = 0; i < points.Count; i++)
            total += Math.Max(0, points[i].Value);

        if (total <= 0)
            return;

        AddPieAnnotationAxes(model);

        var textColor = chart.ResolveDataLabelTextColor(theme);
        var borderColor = chart.ResolveDataLabelBorderColor(theme);
        var fillColor = chart.ResolveDataLabelFillColor(theme);
        // R88-render-chart-labels-legend-5-3: when the callout affordance is showing (a moved
        // label's border) and no explicit label border was set, fall back to the leader-line
        // color/thickness parsed from XLSX instead of a hardcoded gray/1pt -- otherwise those
        // parsed values are never actually consumed by rendering.
        var leaderLineColor = chart.ResolveDataLabelLeaderLineColor(theme);
        var accumulatedAngle = chart.FirstSliceAngle;
        for (var i = 0; i < points.Count; i++)
        {
            var point = points[i];
            var positiveValue = Math.Max(0, point.Value);
            var sweep = positiveValue / total * 360.0;
            var midAngle = accumulatedAngle + sweep / 2.0;
            accumulatedAngle += sweep;

            if (!ChartDataLabelTextPlanner.ShouldRenderDataLabel(chart, 0, point.PointIndex))
                continue;

            var seriesFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == 0);
            var pointFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
                format.SeriesIndex == 0 && format.PointIndex == point.PointIndex);
            var showLegendKey = ChartDataLabelTextPlanner.ShouldShowLegendKey(chart, 0, point.PointIndex);
            var labelPosition = pointFormat?.Position ?? seriesFormat?.Position ?? chart.DataLabelPosition;
            var position = GetPieDataLabelPosition(labelPosition, midAngle);
            var labelText = ChartDataLabelTextPlanner.FormatPieDataLabel(
                chart,
                seriesName,
                point.CategoryName,
                point.Value,
                positiveValue / total,
                seriesFormat,
                pointFormat);
            var richTextRuns = ChartDataLabelTextPlanner.ReadCustomDataLabelTextRuns(pointFormat);
            var fontSize = pointFormat?.FontSize ?? seriesFormat?.FontSize ?? chart.DataLabelFontSize;
            var textOffset = showLegendKey ? new ScreenVector(8, 0) : default;
            // Shared pie-label bounds are centered on the slice anchor; the separate text/key
            // offsets below affect painting, not the origin used to resolve a saved layout.
            var manualLayout = new DataLabelManualLayoutContext(
                pointFormat?.Layout,
                chart.Width,
                chart.Height,
                labelText,
                null,
                fontSize,
                400,
                showLegendKey,
                default,
                richTextRuns);

            if (showLegendKey)
            {
                model.Annotations.Add(new ChartDataLabelLegendKeyAnnotation
                {
                    XAxisKey = PieAnnotationXAxisKey,
                    YAxisKey = PieAnnotationYAxisKey,
                    TextPosition = position,
                    Color = point.Fill,
                    FillPlan = point.FillPlan,
                    OffsetX = labelText.Length == 0 ? 0 : -5,
                    ManualLayout = manualLayout,
                });
            }

            if (labelText.Length == 0)
                continue;

            model.Annotations.Add(new ManualLayoutTextAnnotation
            {
                XAxisKey = PieAnnotationXAxisKey,
                YAxisKey = PieAnnotationYAxisKey,
                Text = labelText,
                RichTextRuns = richTextRuns,
                WorkbookTheme = theme,
                TextPosition = position,
                TextHorizontalAlignment = showLegendKey ? OxyPlot.HorizontalAlignment.Left : OxyPlot.HorizontalAlignment.Center,
                TextVerticalAlignment = OxyPlot.VerticalAlignment.Middle,
                Offset = textOffset,
                TextColor = ToOxyColor(pointFormat?.ResolveTextColor(theme) ?? seriesFormat?.ResolveTextColor(theme) ?? textColor) ?? OxyColors.Automatic,
                FontSize = fontSize,
                ManualLayout = manualLayout,
                Stroke = ToOxyColor(pointFormat?.ResolveBorderColor(theme) ?? seriesFormat?.ResolveBorderColor(theme) ?? borderColor)
                    ?? (chart.ShowDataLabelCallouts ? ToOxyColor(leaderLineColor) ?? OxyColors.Gray : OxyColors.Transparent),
                StrokeThickness = pointFormat?.BorderThickness ?? seriesFormat?.BorderThickness ?? (chart.DataLabelBorderThickness > 0
                    ? chart.DataLabelBorderThickness
                    : chart.ShowDataLabelCallouts ? chart.DataLabelLeaderLineThickness : 0),
                Background = ToOxyColor(pointFormat?.ResolveFillColor(theme) ?? seriesFormat?.ResolveFillColor(theme) ?? fillColor)
                    ?? (chart.ShowDataLabelCallouts ? OxyColor.FromAColor(235, OxyColors.White) : OxyColors.Transparent),
                TextRotation = chart.DataLabelAngle,
                Padding = new OxyThickness(chart.ShowDataLabelCallouts ? 4 : 2)
            });
        }
    }

    /// <summary>
    /// Gives a pie/doughnut its legend (one swatch + category label per slice). OxyPlot's PieSeries contributes no
    /// per-slice entries to the built-in legend, so every slice gets an empty marker-only helper series whose
    /// square marker carries the slice colour: the real OxyPlot legend then lays the entries out in a gutter
    /// outside the pie (below it for the default bottom legend, as in Excel) instead of drawing over it. The
    /// helper series live on the hidden pie annotation axes, so they plot nothing and shift no scale.
    /// </summary>
    private static void AddPieLegendAnnotations(PlotModel model, ChartModel chart, WorkbookTheme theme, PieSeries pieSeries)
    {
        if (!chart.ShowLegend || chart.LegendPosition == ChartLegendPosition.None || pieSeries.Slices.Count == 0)
            return;

        AddPieAnnotationAxes(model);
        for (var pointIndex = 0; pointIndex < pieSeries.Slices.Count; pointIndex++)
        {
            var slice = pieSeries.Slices[pointIndex];
            var fillPlan = pieSeries is ComplexFillPieSeries complexFillPieSeries
                ? complexFillPieSeries.GetPointFillPlan(pointIndex)
                : null;
            var series = fillPlan is null
                ? new ScatterSeries()
                : new ComplexFillPieLegendSeries(fillPlan);
            series.Title = slice.Label;
            series.XAxisKey = PieAnnotationXAxisKey;
            series.YAxisKey = PieAnnotationYAxisKey;
            series.MarkerType = MarkerType.Square;
            series.MarkerSize = PieLegendMarkerHalfSize;
            series.MarkerFill = slice.Fill;
            series.MarkerStroke = OxyColors.Transparent;
            series.MarkerStrokeThickness = 0;
            model.Series.Add(series);
        }
    }

    /// <summary>Half the side of a pie legend swatch (DIP): Excel draws a 6 pt (8 DIP) square key.</summary>
    private const double PieLegendMarkerHalfSize = 4;

    private static void AddPieAnnotationAxes(PlotModel model)
    {
        if (model.Axes.Any(axis => axis.Key == PieAnnotationXAxisKey))
            return;

        model.Axes.Add(new LinearAxis
        {
            Key = PieAnnotationXAxisKey,
            Position = AxisPosition.Bottom,
            IsAxisVisible = false,
            Minimum = -1.3,
            Maximum = 1.3
        });
        model.Axes.Add(new LinearAxis
        {
            Key = PieAnnotationYAxisKey,
            Position = AxisPosition.Left,
            IsAxisVisible = false,
            Minimum = -1.3,
            Maximum = 1.3
        });
    }

    private static DataPoint GetPieDataLabelPosition(ChartDataLabelPosition labelPosition, double angle)
    {
        var radius = ChartRenderPolicyPlanner.ResolvePieLabelRadiusFraction(
            labelPosition,
            center: 0.48,
            insideEnd: 0.78,
            outsideEnd: 1.12);
        var radians = Math.PI * angle / 180.0;
        return new DataPoint(Math.Cos(radians) * radius, Math.Sin(radians) * radius);
    }

    private static void ApplyAreaFormat(AreaSeries series, ChartSeriesFormat? format, WorkbookTheme theme)
    {
        if (format is null)
            return;
        if (format.ResolveStrokeColor(theme) is { } stroke)
            series.Color = OxyColor.FromRgb(stroke.R, stroke.G, stroke.B);
        if (format.ResolveFillColor(theme) is { } fill)
            series.Fill = ApplyFillAlpha(OxyColor.FromRgb(fill.R, fill.G, fill.B), format.FillAlpha);
        if (format.StrokeThickness is { } thickness)
            series.StrokeThickness = thickness;
        if (format.DashStyle is { } dashStyle)
            series.LineStyle = ToOxyLineStyle(dashStyle);
    }

    /// <summary>
    /// OxyPlot's marker size is the marker's radius in device-independent pixels, while Excel's
    /// <c>&lt;c:marker&gt;&lt;c:size&gt;</c> is its diameter in points (default 5) and a point is 4/3 pixel, so
    /// the radius is size * 2/3. Without the conversion every marker is drawn about twice as large as in Excel.
    /// </summary>
    internal static double ToOxyMarkerSize(double? excelMarkerSizePoints) =>
        Math.Clamp(excelMarkerSizePoints ?? ExcelDefaultMarkerSizePoints, 1, 30) * 2.0 / 3.0;

    private const double ExcelDefaultMarkerSizePoints = 5;

    /// <summary>
    /// Excel's "Scatter with Straight Lines" / "Smooth Lines" family: strokes the polyline (or spline) through a
    /// scatter series' points underneath its markers. OxyPlot's ScatterSeries only draws markers, and a helper
    /// LineSeries would shift the palette colours of every later series, so the line is a below-series annotation.
    /// </summary>
    private static void AddScatterConnectingLine(PlotModel model, ChartModel chart, int seriesIndex, ScatterSeries source, WorkbookTheme theme)
    {
        if (source.Points.Count < 2 || !ChartStylePlanner.ScatterConnectsPoints(chart, seriesIndex))
            return;

        if (GetSeriesFormat(chart, seriesIndex) is not { } format || format.ResolveStrokeColor(theme) is not { } stroke)
            return;

        // Excel's legend swatch for a scatter-with-lines series is a short line through the marker.
        if (source is ConnectedScatterSeries connected)
        {
            connected.LegendLineColor = OxyColor.FromRgb(stroke.R, stroke.G, stroke.B);
            connected.LegendLineThickness = format.StrokeThickness ?? 2;
        }

        var line = new PolylineAnnotation
        {
            Layer = AnnotationLayer.BelowSeries,
            Color = OxyColor.FromRgb(stroke.R, stroke.G, stroke.B),
            StrokeThickness = format.StrokeThickness ?? 2,
            LineStyle = format.DashStyle is { } dash ? ToOxyLineStyle(dash) : LineStyle.Solid,
            LineJoin = LineJoin.Round,
            YAxisKey = source.YAxisKey,
            InterpolationAlgorithm = ChartStylePlanner.IsSeriesSmooth(chart, seriesIndex)
                ? InterpolationAlgorithms.CanonicalSpline
                : null,
        };
        foreach (var point in source.Points)
            line.Points.Add(new DataPoint(point.X, point.Y));
        model.Annotations.Add(line);
    }

    /// <summary>
    /// A scatter series whose legend swatch also shows the connecting line (a short stroke through the
    /// marker, like Excel's "Scatter with Straight Lines and Markers") — the line itself is drawn by a
    /// polyline annotation, which OxyPlot does not include in the legend.
    /// </summary>
    private sealed class ConnectedScatterSeries : PerPointMarkerScatterSeries
    {
        public ConnectedScatterSeries(ChartModel chart, int seriesIndex, ChartSeriesFormat? format, WorkbookTheme theme)
            : base(chart, seriesIndex, format, theme)
        {
        }

        public OxyColor? LegendLineColor { get; set; }

        public double LegendLineThickness { get; set; } = 2;

        public override void RenderLegend(IRenderContext rc, OxyRect legendBox)
        {
            if (LegendLineColor is { } color)
            {
                var midY = (legendBox.Top + legendBox.Bottom) / 2;
                rc.DrawLine(
                    [new ScreenPoint(legendBox.Left, midY), new ScreenPoint(legendBox.Right, midY)],
                    color,
                    LegendLineThickness,
                    EdgeRenderingMode.Automatic,
                    null,
                    LineJoin.Round);
            }

            base.RenderLegend(rc, legendBox);
        }
    }

    private static void ApplyScatterFormat(ScatterSeries series, ChartSeriesFormat? format, WorkbookTheme theme)
    {
        series.MarkerSize = ToOxyMarkerSize(format?.MarkerSize);
        if (format is null)
            return;
        if (format.ResolveFillColor(theme) is { } fill)
            series.MarkerFill = ApplyFillAlpha(OxyColor.FromRgb(fill.R, fill.G, fill.B), format.FillAlpha);
        if (format.ResolveStrokeColor(theme) is { } stroke)
            series.MarkerStroke = OxyColor.FromRgb(stroke.R, stroke.G, stroke.B);
        if (format.StrokeThickness is { } thickness)
            series.MarkerStrokeThickness = thickness;
        if (format.MarkerStyle is { } markerStyle)
            series.MarkerType = ToOxyMarkerType(markerStyle);
        if (format.MarkerStyle == ChartMarkerStyle.Dot)
            series.MarkerSize *= DotMarkerSizeScale;
    }

    private static bool ShouldUseNativeValueLabels(ChartModel chart) =>
        ChartDataLabelFormatter.ShouldUseNativeValueLabels(chart);

    private static void ApplyNativeDataLabelStyle(PlotElement element, ChartModel chart, WorkbookTheme theme)
    {
        if (!ShouldUseNativeValueLabels(chart))
            return;

        element.FontSize = chart.DataLabelFontSize;
        if (chart.ResolveDataLabelTextColor(theme) is { } color)
            element.TextColor = OxyColor.FromRgb(color.R, color.G, color.B);
    }

    private static bool ShouldUseAnnotationLabels(ChartModel chart) =>
        ChartDataLabelFormatter.ShouldUseAnnotationLabels(chart);

    private static void AddDataLabelAnnotation(
        PlotModel model,
        ChartModel chart,
        WorkbookTheme theme,
        ChartPointDataLabelFormatLookup pointDataLabelFormats,
        string seriesName,
        int seriesIndex,
        int pointIndex,
        string categoryName,
        double x,
        double y,
        double value,
        OxyPlot.VerticalAlignment? verticalAlignmentOverride = null,
        double? bubbleSize = null)
    {
        var (clipByXAxis, clipByYAxis) = ResolveDataLabelAxisClipping(chart);
        var pointFormat = pointDataLabelFormats.Get(seriesIndex, pointIndex);
        var seriesFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == seriesIndex);
        if (!ChartDataLabelTextPlanner.ShouldRenderDataLabel(chart, seriesIndex, pointIndex))
            return;
        var seriesBubbleSizeOverride = chart.SeriesDataLabelFormats
            .LastOrDefault(format => format.SeriesIndex == seriesIndex && format.ShowBubbleSize is not null)
            ?.ShowBubbleSize;
        var showBubbleSize = pointFormat?.ShowBubbleSize ?? seriesBubbleSizeOverride;
        var textColor = pointFormat?.ResolveTextColor(theme) ?? seriesFormat?.ResolveTextColor(theme) ?? chart.ResolveDataLabelTextColor(theme);
        var borderColor = pointFormat?.ResolveBorderColor(theme) ?? seriesFormat?.ResolveBorderColor(theme) ?? chart.ResolveDataLabelBorderColor(theme);
        var fillColor = pointFormat?.ResolveFillColor(theme) ?? seriesFormat?.ResolveFillColor(theme) ?? chart.ResolveDataLabelFillColor(theme);
        var labelPosition = pointFormat?.Position ?? seriesFormat?.Position ?? chart.DataLabelPosition;
        var showLegendKey = ChartDataLabelTextPlanner.ShouldShowLegendKey(chart, seriesIndex, pointIndex);
        var labelText = ChartDataLabelTextPlanner.FormatDataLabel(chart, seriesName, categoryName, value, bubbleSize, showBubbleSize, seriesFormat, pointFormat);
        var richTextRuns = ChartDataLabelTextPlanner.ReadCustomDataLabelTextRuns(pointFormat);
        var fontSize = pointFormat?.FontSize ?? seriesFormat?.FontSize ?? chart.DataLabelFontSize;
        var labelHorizontalOffset = labelPosition switch
        {
            ChartDataLabelPosition.Left => -10,
            _ => 10,
        };
        var keyHorizontalOffset = labelPosition switch
        {
            ChartDataLabelPosition.Left => -17,
            ChartDataLabelPosition.Right => 3,
            _ => 0,
        };
        var textOffset = showLegendKey ? new ScreenVector(labelHorizontalOffset, 0) : default;
        var manualLayout = new DataLabelManualLayoutContext(
            pointFormat?.Layout,
            chart.Width,
            chart.Height,
            labelText,
            null,
            fontSize,
            400,
            showLegendKey,
            textOffset,
            richTextRuns);
        if (showLegendKey)
        {
            var palette = ChartStylePlanner.BuildExcelSeriesPalette(theme);
            var seriesPaint = ChartStylePlanner.ResolveSeriesPaint(chart, seriesIndex, theme, palette);
            var lineLike = chart.Type is ChartType.Line or ChartType.Scatter or ChartType.Bubble or ChartType.Radar or ChartType.Stock or ChartType.ThreeDLine
                || ChartRenderPolicyPlanner.IsComboLineSeries(chart, seriesIndex)
                || ChartRenderPolicyPlanner.IsComboScatterSeries(chart, seriesIndex);
            var keyColor = ToOxyColor(lineLike ? seriesPaint.StrokeColor : seriesPaint.FillColor) ?? OxyColors.Gray;
            var keyVerticalOffset = labelText.Length == 0 ? 0 : labelPosition switch
            {
                ChartDataLabelPosition.Top or ChartDataLabelPosition.OutsideEnd => -Math.Max(3, (pointFormat?.FontSize ?? seriesFormat?.FontSize ?? chart.DataLabelFontSize) * 0.4),
                ChartDataLabelPosition.Bottom => Math.Max(3, (pointFormat?.FontSize ?? seriesFormat?.FontSize ?? chart.DataLabelFontSize) * 0.4),
                _ => 0,
            };
            model.Annotations.Add(new ChartDataLabelLegendKeyAnnotation
            {
                TextPosition = new DataPoint(x, y),
                XAxisKey = null,
                YAxisKey = UsesSecondaryAxis(chart, seriesIndex) ? SecondaryYAxisKey : null,
                ClipByXAxis = clipByXAxis,
                ClipByYAxis = clipByYAxis,
                Color = keyColor,
                OffsetX = labelText.Length == 0 ? 0 : keyHorizontalOffset,
                OffsetY = keyVerticalOffset,
                ManualLayout = manualLayout,
            });
        }

        if (labelText.Length == 0)
            return;
        // R88-render-chart-labels-legend-5-3: same leader-line fallback as the pie annotation path
        // -- consume the parsed leader-line color/thickness instead of a hardcoded gray/1pt.
        var leaderLineColor = chart.ResolveDataLabelLeaderLineColor(theme);
        model.Annotations.Add(new ManualLayoutTextAnnotation
        {
            // Combo series on the secondary value axis store raw secondary-axis coordinates.
            // Without the matching annotation axis key, OxyPlot projects the label through the
            // primary scale even though the series itself is plotted against SecondaryY.
            YAxisKey = UsesSecondaryAxis(chart, seriesIndex) ? SecondaryYAxisKey : null,
            Text = labelText,
            RichTextRuns = richTextRuns,
            WorkbookTheme = theme,
            EnforceAxisClipForRichText = true,
            TextPosition = new DataPoint(x, y),
            ClipByXAxis = clipByXAxis,
            ClipByYAxis = clipByYAxis,
            TextHorizontalAlignment = showLegendKey
                ? labelPosition == ChartDataLabelPosition.Left ? OxyPlot.HorizontalAlignment.Right : OxyPlot.HorizontalAlignment.Left
                : labelPosition switch
                {
                    ChartDataLabelPosition.Left => OxyPlot.HorizontalAlignment.Right,
                    ChartDataLabelPosition.Right => OxyPlot.HorizontalAlignment.Left,
                    _ => OxyPlot.HorizontalAlignment.Center,
                },
            // Outside/above labels sit beyond the end of the value: above a positive point, below a negative one.
            TextVerticalAlignment = verticalAlignmentOverride
                ?? (labelPosition switch
                {
                    ChartDataLabelPosition.Center => OxyPlot.VerticalAlignment.Middle,
                    ChartDataLabelPosition.Top or ChartDataLabelPosition.OutsideEnd => OxyPlot.VerticalAlignment.Bottom,
                    ChartDataLabelPosition.Bottom => OxyPlot.VerticalAlignment.Top,
                    _ => (labelPosition == ChartDataLabelPosition.InsideEnd) == (value >= 0 || chart.Type != ChartType.Column)
                        ? OxyPlot.VerticalAlignment.Top
                        : OxyPlot.VerticalAlignment.Bottom
                }),
            TextColor = ToOxyColor(textColor) ?? OxyColors.Automatic,
            Offset = textOffset,
            FontSize = fontSize,
            ManualLayout = manualLayout,
            Stroke = ToOxyColor(borderColor)
                ?? (chart.ShowDataLabelCallouts ? ToOxyColor(leaderLineColor) ?? OxyColors.Gray : OxyColors.Transparent),
            StrokeThickness = pointFormat?.BorderThickness
                ?? seriesFormat?.BorderThickness
                ?? (chart.DataLabelBorderThickness > 0 ? chart.DataLabelBorderThickness : chart.ShowDataLabelCallouts ? chart.DataLabelLeaderLineThickness : 0),
            Background = ToOxyColor(fillColor) ?? (chart.ShowDataLabelCallouts ? OxyColor.FromAColor(235, OxyColors.White) : OxyColors.Transparent),
            TextRotation = chart.DataLabelAngle,
            Padding = new OxyThickness(chart.ShowDataLabelCallouts ? 4 : 2)
        });
    }

    private static (bool ClipByXAxis, bool ClipByYAxis) ResolveDataLabelAxisClipping(ChartModel chart)
    {
        if (!chart.ShowDataLabelsOverMaximum || chart.Type is
            ChartType.ThreeDBar or ChartType.ThreeDColumn or ChartType.ThreeDArea or ChartType.ThreeDLine or
            ChartType.ThreeDSurface or ChartType.ThreeDPie)
        {
            return (true, true);
        }

        return chart.Type switch
        {
            ChartType.Bar or ChartType.StackedBar or ChartType.PercentStackedBar => (false, true),
            ChartType.Scatter or ChartType.Bubble => (false, false),
            _ => (true, false),
        };
    }

    private sealed class ChartDataLabelLegendKeyAnnotation : Annotation
    {
        public DataPoint TextPosition { get; init; }
        public OxyColor Color { get; init; }
        public ChartSeriesFillPlan? FillPlan { get; init; }
        public DataLabelManualLayoutContext? ManualLayout { get; init; }
        public double OffsetX { get; init; }
        public double OffsetY { get; init; }

        public override void Render(IRenderContext rc)
        {
            var anchor = Transform(TextPosition);
            var delta = ResolveDataLabelManualLayoutOffset(ManualLayout, rc, anchor);
            const double size = 6;
            var rectangle = new OxyRect(anchor.X + delta.X + OffsetX - size / 2, anchor.Y + delta.Y + OffsetY - size / 2, size, size);
            var context = FillPlan is null ? rc : new PieFillRenderContext(rc, [], FillPlan);
            context.DrawRectangle(rectangle, Color, OxyColors.Undefined, 0, EdgeRenderingMode.Automatic);
        }
    }

    private static OxyColor? ToOxyColor(CellColor? color) =>
        color is { } value ? OxyColor.FromRgb(value.R, value.G, value.B) : null;

    /// <summary>
    /// Applies a series' authored fill transparency (<see cref="ChartSeriesFormat.FillAlpha"/> --
    /// the &lt;a:alpha&gt; child of the series fill's &lt;a:srgbClr&gt;/&lt;a:schemeClr&gt;, a 0..1
    /// opacity fraction) to an already-resolved fill <see cref="OxyColor"/>. R91 wired this value
    /// through the reader and writer so it round-trips on save, but no renderer ever consumed it --
    /// a semi-transparent series fill always drew fully opaque. Null (no authored &lt;a:alpha&gt;,
    /// the common case) leaves the color untouched.
    /// </summary>
    private static OxyColor ApplyFillAlpha(OxyColor color, double? fillAlpha) =>
        fillAlpha is { } alpha
            ? OxyColor.FromAColor((byte)Math.Clamp(Math.Round(alpha * 255.0), 0, 255), color)
            : color;

    private static void AddLineDataLabelAnnotations(
        PlotModel model,
        ChartModel chart,
        WorkbookTheme theme,
        ChartPointDataLabelFormatLookup pointDataLabelFormats,
        LineSeries series,
        string seriesName,
        int seriesIndex,
        IReadOnlyList<string> categories)
    {
        if (!ShouldUseAnnotationLabels(chart))
            return;

        for (var pointIndex = 0; pointIndex < series.Points.Count; pointIndex++)
        {
            var point = series.Points[pointIndex];
            AddDataLabelAnnotation(
                model,
                chart,
                theme,
                pointDataLabelFormats,
                seriesName,
                seriesIndex,
                pointIndex,
                // R131-render-chart-date-category-axis: look up the category by the LOOP index, not
                // by rounding point.X -- a date category axis's X is now a large proportional day
                // value (DateTimeAxis.ToDouble), not a small 0,1,2… index, so rounding it would look
                // up entirely the wrong (usually out-of-range, blank) category label.
                ChartDataLabelTextPlanner.GetCategory(categories, pointIndex),
                point.X,
                point.Y,
                point.Y);
        }
    }

    private static bool UsesSecondaryAxis(ChartModel chart, int seriesIndex)
    {
        // Secondary-axis membership is authoritative for ANY series, including index 0 — Excel's
        // Format Data Series > Secondary Axis works on the first series just as on any other
        // (R25-chart-axis-series-deep-1). Only the empty-list default legitimately excludes the first
        // series (below): an explicit assignment list that contains 0 must move series 0 to secondary.
        return ChartRenderPolicyPlanner.UsesSecondaryAxis(chart, seriesIndex);
    }

    private static bool IsComboLineSeries(ChartModel chart, int seriesIndex)
    {
        // Membership in ComboLineSeriesIndexes is authoritative (populated from the chart's
        // <c:lineChart> element), so honor it even at series index 0 — Excel commonly draws the
        // line series first over bar helper series (shaded target-band charts). An empty list still
        // means "no combo lines", so a plain stacked/clustered chart is unaffected.
        return ChartRenderPolicyPlanner.IsComboLineSeries(chart, seriesIndex);
    }

    private static bool IsComboAreaSeries(ChartModel chart, int seriesIndex) =>
        ChartRenderPolicyPlanner.IsComboAreaSeries(chart, seriesIndex);

    private static bool IsComboScatterSeries(ChartModel chart, int seriesIndex)
    {
        return ChartRenderPolicyPlanner.IsComboScatterSeries(chart, seriesIndex);
    }

    private static LabelPlacement ToOxyLabelPlacement(ChartDataLabelPosition position) =>
        position switch
        {
            ChartDataLabelPosition.Center => LabelPlacement.Middle,
            ChartDataLabelPosition.InsideEnd => LabelPlacement.Inside,
            ChartDataLabelPosition.OutsideEnd => LabelPlacement.Outside,
            _ => LabelPlacement.Outside
        };

    private static double ToLabelMargin(ChartDataLabelPosition position) =>
        position switch
        {
            ChartDataLabelPosition.Center => -8,
            ChartDataLabelPosition.InsideEnd => -4,
            ChartDataLabelPosition.OutsideEnd => 8,
            _ => 4
        };

    private static void AddLinePoints(
        LineSeries series,
        ChartModel chart,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> cellLookup,
        uint dataStartRow,
        uint endRow,
        uint col,
        List<DataPoint>? trendPoints,
        out List<DataPoint>? capturedTrendPoints,
        // R131-render-chart-date-category-axis: per-category date-proportional X positions (see
        // ChartRenderer.Axes.cs's TryBuildDateCategoryAxis), null for every plain (non-date)
        // category axis -- in which case x falls back to the plain 0,1,2… index exactly as before.
        double[]? xPositions = null)
    {
        var i = 0;
        for (uint r = dataStartRow; r <= endRow; r++, i++)
        {
            double x = xPositions is not null && i < xPositions.Length ? xPositions[i] : i;
            if (!cellLookup.TryGetValue((r, col), out var cell))
                continue;

            if (TryGetChartNumericValue(cell, out var v))
            {
                var point = new DataPoint(x, v);
                AddLinePoint(series, point, i);
                trendPoints?.Add(point);
                continue;
            }

            // Blank cell OR any other non-numeric cell that isn't "blank" either -- most notably a
            // formula error such as #DIV/0!/#N/A/#VALUE! -- both mean "no plotted value here" and
            // must follow the chart's BlankDisplayMode the same way. Previously an error-valued cell
            // matched neither branch, so no point (not even a NaN gap point) was added for its index
            // and OxyPlot silently interpolated a straight line across it -- the same "omitted index
            // lets the line jump straight across the gap" hazard round R29
            // (R29-chart-render-pixel-deep-2) already fixed for the portable/Avalonia layout engine's
            // ChartLayoutEngine.LayoutLineSeries, which treats any "no value" uniformly regardless of
            // blank vs error.
            if (chart.BlankDisplayMode == ChartBlankDisplayMode.Zero)
            {
                var point = new DataPoint(x, 0);
                AddLinePoint(series, point, i);
                trendPoints?.Add(point);
            }
            else if (chart.BlankDisplayMode == ChartBlankDisplayMode.Gap)
            {
                AddLinePoint(series, new DataPoint(x, double.NaN), i);
            }
        }

        capturedTrendPoints = trendPoints;
    }

    private static void AddLinePoint(LineSeries series, DataPoint point, int sourcePointIndex)
    {
        if (series is PerPointMarkerLineSeries pointMarkerSeries)
            pointMarkerSeries.AddPoint(point, sourcePointIndex);
        else
            series.Points.Add(point);
    }

    private static void AddSecondaryAxisIfRequested(PlotModel model, ChartModel chart)
    {
        if (!chart.ShowSecondaryAxis || !ChartTypeSupport.SupportsSecondaryAxis(chart.Type))
            return;

        if (!HasAnySecondaryAxisSeries(chart))
            return;

        if (model.Axes.Any(axis => axis.Key == SecondaryYAxisKey))
            return;

        model.Axes.Add(new LinearAxis
        {
            Key = SecondaryYAxisKey,
            Position = AxisPosition.Right,
            // Was hardcoded to the literal "Secondary" -- ChartModel.SecondaryAxisTitle carries the
            // workbook's own authored secondary-axis title (round-tripped by
            // XlsxChartAxisReader.cs/XlsxChartXmlWriter.Axes.cs), mirroring how every primary-axis
            // call site in this file passes chart.XAxisTitle/YAxisTitle straight through (null just
            // leaves the axis untitled, matching OxyPlot's default for those calls).
            Title = chart.SecondaryAxisTitle
        });
    }

    private static bool HasAnySecondaryAxisSeries(ChartModel chart)
    {
        var seriesCount = ChartTypeSupport.GetDataSeriesCount(chart);
        return ChartRenderPolicyPlanner.HasAnySecondaryAxisSeries(
            chart,
            Enumerable.Range(0, Math.Max(0, seriesCount)));
    }

    private static void ConfigureLegend(PlotModel model, ChartModel chart, WorkbookTheme theme)
    {
        if (!chart.ShowLegend || chart.LegendPosition == ChartLegendPosition.None)
            return;

        var legend = new Legend
        {
            LegendPlacement = chart.LegendOverlay ? LegendPlacement.Inside : LegendPlacement.Outside,
            LegendTextColor = ToOxyColor(chart.ResolveLegendTextColor(theme)) ?? OxyColors.Automatic,
            LegendFontSize = chart.LegendFontSize,
            LegendBackground = ToOxyColor(chart.ResolveLegendFillColor(theme)) ?? OxyColors.Undefined,
            LegendBorder = ToOxyColor(chart.ResolveLegendBorderColor(theme)) ?? OxyColors.Undefined,
            LegendBorderThickness = chart.LegendBorderThickness,
            LegendPosition = GetLegendPosition(chart.LegendPosition, chart.LegendOverlay),
            // Excel lays a top/bottom legend out as one horizontal row.
            LegendOrientation = chart.LegendPosition is ChartLegendPosition.Top or ChartLegendPosition.Bottom
                ? LegendOrientation.Horizontal
                : LegendOrientation.Vertical,
            // A stacked column/area stack reads bottom-up, so Excel lists a side legend last series first.
            LegendItemOrder = chart.LegendPosition is ChartLegendPosition.Left or ChartLegendPosition.Right or ChartLegendPosition.TopRight &&
                chart.Type is ChartType.StackedColumn or ChartType.PercentStackedColumn or ChartType.StackedArea or ChartType.PercentStackedArea
                    ? LegendItemOrder.Reverse
                    : LegendItemOrder.Normal,
        };
        model.Legends.Add(legend);
    }

    private static OxyPlot.Legends.LegendPosition GetLegendPosition(ChartLegendPosition position, bool overlay) =>
        position switch
        {
            ChartLegendPosition.Left => overlay ? OxyPlot.Legends.LegendPosition.LeftTop : OxyPlot.Legends.LegendPosition.LeftMiddle,
            ChartLegendPosition.Top => OxyPlot.Legends.LegendPosition.TopCenter,
            ChartLegendPosition.Bottom => OxyPlot.Legends.LegendPosition.BottomCenter,
            // Distinct from the plain-Right fallback below -- OxyPlot has a dedicated corner
            // placement so TopRight actually renders top-right instead of collapsing to Right.
            ChartLegendPosition.TopRight => OxyPlot.Legends.LegendPosition.TopRight,
            _ => overlay ? OxyPlot.Legends.LegendPosition.RightTop : OxyPlot.Legends.LegendPosition.RightMiddle
        };

    /// <summary>
    /// Draws Excel-style error-bar whiskers for every plotted series that supports them
    /// (column/bar/line/scatter/bubble/area — the same set <see cref="ChartTypeSupport.SupportsTrendlines"/>
    /// covers, mirroring <c>ChartErrorBarsPlanner.SupportsErrorBars</c>). Reads the already-built series
    /// out of <paramref name="model"/> (added earlier in the same render pass) rather than requiring a
    /// second pass over the worksheet. Each whisker is drawn as a disjoint line segment (plus optional
    /// end-cap ticks) in a single marker-less <see cref="LineSeries"/> per plotted series — rather than
    /// OxyPlot's built-in <see cref="ScatterErrorSeries"/>, whose <see cref="ScatterErrorPoint"/> can only
    /// express one symmetric magnitude per axis — so Excel's Plus-only/Minus-only directions and
    /// asymmetric Custom plus/minus amounts render correctly as one-sided or unequal whiskers.
    /// </summary>
    private static void AddErrorBarsIfRequested(PlotModel model, ChartModel chart, WorkbookTheme theme)
    {
        if (!chart.HasAnyErrorBars())
            return;

        // Excel stores error bars per series, so every plotted series resolves its own settings
        // (ChartSeriesAdornmentExtensions.ResolveErrorBars): only series that carry error bars are
        // annotated, each in its own kind/direction/format. Series are matched by the chart series index
        // tagged on them while the model was built; untagged series (builders that do not tag) fall back
        // to their position among the plotted series.
        var customApplied = false;

        // Snapshot first: we're about to append whisker LineSeries entries to model.Series and must
        // not walk into those while iterating the series this pass is meant to annotate.
        var targets = model.Series.ToArray();
        var ordinal = 0;
        foreach (var series in targets)
        {
            var points = GetErrorBarAnchorPoints(series, out var isBarOrientedHorizontal);
            if (points is null || points.Count == 0)
                continue;

            var seriesIndex = series.Tag is int tagged && tagged >= 0 ? tagged : ordinal;
            ordinal++;
            if (chart.ResolveErrorBars(seriesIndex) is not { } errorChart)
                continue;

            var barColor = errorChart.ErrorBarThemeColor?.Resolve(theme) ?? errorChart.ErrorBarColor;
            var oxyColor = barColor is { } color ? OxyColor.FromRgb(color.R, color.G, color.B) : OxyColors.Black;
            var customPlus = ChartRenderPolicyPlanner.ParseErrorBarRangeCache(errorChart.ErrorBarPlusRangeCacheXml);
            var customMinus = ChartRenderPolicyPlanner.ParseErrorBarRangeCache(errorChart.ErrorBarMinusRangeCacheXml) ?? customPlus;

            // A Custom-kind amount is a specific cached plus/minus value PER POINT. With per-series
            // settings the cache belongs to exactly this series, so it is applied here without the old
            // "guess which series owns the cache" heuristic; chart-wide (legacy) custom error bars still
            // fall back to the single series whose point count matches the cached range.
            var isCustomKind = errorChart.ErrorBarKind == ChartErrorBarKind.Custom;
            if (isCustomKind && ReferenceEquals(errorChart, chart))
            {
                var customLength = customPlus?.Count ?? customMinus?.Count ?? 0;
                if (customApplied || points.Count != customLength)
                    continue;
            }

            // A horizontal Bar chart always whiskers along its value axis (X). Everything else
            // whiskers along Y unless the chart XML explicitly requested X-direction error bars
            // (errDir="x" — only meaningful, and only ever set by Excel, for Scatter/Bubble, whose
            // X axis carries real values rather than a category index).
            var isHorizontal = isBarOrientedHorizontal || errorChart.ErrorBarAxisDirection == ChartErrorBarAxisDirection.X;
            var values = new double[points.Count];
            for (var i = 0; i < points.Count; i++)
                values[i] = isHorizontal ? points[i].X : points[i].Y;

            // A small tick perpendicular to the whisker at half a category-slot wide; consistent with
            // the 0.05..0.5 half-width range ColumnBarHalfWidth uses for real bar geometry.
            const double endCapHalfWidth = 0.08;
            var whiskers = new LineSeries
            {
                LineStyle = ToOxyLineStyle(errorChart.ErrorBarDashStyle),
                StrokeThickness = errorChart.ErrorBarThickness,
                Color = oxyColor,
                MarkerType = MarkerType.None,
                YAxisKey = (series as XYAxisSeries)?.YAxisKey
            };

            var any = false;
            for (var i = 0; i < points.Count; i++)
            {
                var amounts = ChartRenderPolicyPlanner.ResolveErrorBarAmounts(
                    errorChart,
                    values,
                    i,
                    customPlus,
                    customMinus);
                var plus = amounts.Plus;
                var minus = amounts.Minus;
                if (plus <= 0 && minus <= 0)
                    continue;

                any = true;
                var point = points[i];
                // Standard Deviation whiskers hang off the series mean, not the point (Excel measured).
                var center = ChartRenderPolicyPlanner.ResolveErrorBarCenter(errorChart, values, i);
                if (center != values[i])
                    point = isHorizontal ? new DataPoint(center, point.Y) : new DataPoint(point.X, center);
                AddWhisker(whiskers, point, plus, minus, isHorizontal, errorChart.ErrorBarEndCaps, endCapHalfWidth);
            }

            if (any)
            {
                model.Series.Add(whiskers);
                if (isCustomKind)
                    customApplied = true;
            }
        }
    }

    /// <summary>
    /// Appends one error-bar whisker (and its optional end-cap ticks) for a single data point to
    /// <paramref name="whiskers"/>, using <c>NaN</c> point separators so each whisker/cap renders as its
    /// own disjoint segment within the shared <see cref="LineSeries"/> (the same idiom
    /// <see cref="AddLinePoints"/> uses for gapped blank cells).
    /// </summary>
    private static void AddWhisker(
        LineSeries whiskers,
        DataPoint point,
        double plus,
        double minus,
        bool isHorizontal,
        bool endCaps,
        double endCapHalfWidth)
    {
        DataPoint AtOffset(double offset) =>
            isHorizontal ? new DataPoint(point.X + offset, point.Y) : new DataPoint(point.X, point.Y + offset);

        DataPoint CapPoint(double offset, double perpendicular) =>
            isHorizontal
                ? new DataPoint(point.X + offset, point.Y + perpendicular)
                : new DataPoint(point.X + perpendicular, point.Y + offset);

        if (whiskers.Points.Count > 0)
            whiskers.Points.Add(DataPoint.Undefined);

        whiskers.Points.Add(plus > 0 ? AtOffset(plus) : point);
        whiskers.Points.Add(minus > 0 ? AtOffset(-minus) : point);

        if (!endCaps)
            return;

        if (plus > 0)
        {
            whiskers.Points.Add(DataPoint.Undefined);
            whiskers.Points.Add(CapPoint(plus, -endCapHalfWidth));
            whiskers.Points.Add(CapPoint(plus, endCapHalfWidth));
        }

        if (minus > 0)
        {
            whiskers.Points.Add(DataPoint.Undefined);
            whiskers.Points.Add(CapPoint(-minus, -endCapHalfWidth));
            whiskers.Points.Add(CapPoint(-minus, endCapHalfWidth));
        }
    }

    /// <summary>
    /// Extracts the (category/value) anchor points to hang error-bar whiskers off, for each renderer
    /// series type that supports error bars. <paramref name="isHorizontal"/> reports true for the
    /// horizontal Bar chart orientation (value on the X axis), so the caller knows which axis the
    /// whisker error amount applies to.
    /// </summary>
    private static IReadOnlyList<DataPoint>? GetErrorBarAnchorPoints(OxyPlot.Series.Series series, out bool isHorizontal)
    {
        isHorizontal = false;
        switch (series)
        {
            case LineSeries lineSeries:
                return lineSeries.Points;
            case ScatterSeries scatterSeries:
                return scatterSeries.Points.Select(p => new DataPoint(p.X, p.Y)).ToArray();
            case RectangleBarSeries rectangleBarSeries:
                return rectangleBarSeries.Items
                    .Select(item => new DataPoint((item.X0 + item.X1) / 2.0, item.Y1 >= 0 ? item.Y1 : item.Y0))
                    .ToArray();
            case BarSeries barSeries:
                isHorizontal = true;
                return barSeries.Items
                    .Select((item, index) => new DataPoint(item.Value, index))
                    .ToArray();
            default:
                return null;
        }
    }

}
