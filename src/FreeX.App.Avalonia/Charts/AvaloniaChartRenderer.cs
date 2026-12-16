using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Free.Shared.Drawing;

using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

using AvaloniaPath = Avalonia.Controls.Shapes.Path;
using AvaloniaPoint = Avalonia.Point;
using AvaloniaPolygon = Avalonia.Controls.Shapes.Polygon;
using AvaloniaPolyline = Avalonia.Controls.Shapes.Polyline;
using AvaloniaRectangle = Avalonia.Controls.Shapes.Rectangle;
using AvaloniaVerticalAlignment = Avalonia.Layout.VerticalAlignment;
using ModelChartType = FreeX.Core.Model.ChartType;

namespace FreeX.App.Avalonia.Charts;

/// <summary>
/// Turns a portable <see cref="ChartLayout"/> into Avalonia visuals on a <see cref="Canvas"/>. All
/// positioning math is already done by the layout engine; this class is purely a painter mapping
/// geometry (<see cref="SeriesBar"/>, <see cref="SeriesPoint"/>, <see cref="SeriesSlice"/>, axes,
/// legend, data labels) onto shapes/text. Series colors come from the chart model's
/// <see cref="ChartModel.SeriesFormats"/>, falling back to a theme-derived Excel accent palette that
/// mirrors the WPF renderer's BuildExcelSeriesPalette (Accent1–6 × five tint rounds).
/// </summary>
public sealed class AvaloniaChartRenderer
{
    private const double MarkerRadius = 3.5;

    /// <summary>
    /// Radius (DIP) of a marker whose Excel size (<c>&lt;c:marker&gt;&lt;c:size&gt;</c>, points) is
    /// <paramref name="markerSizePoints"/>: Excel's size is the marker's diameter in points and a point is
    /// 4/3 DIP, so size 5 (the default) is a 6.67 DIP wide marker. Unset keeps the default radius.
    /// </summary>
    internal static double MarkerRadiusFor(double? markerSizePoints) =>
        markerSizePoints is { } size and > 0 ? size * 2.0 / 3.0 : MarkerRadius;
    private const double AxisLabelFontSize = 10;
    private const double DefaultLegendFontSize = 11;
    private const double DefaultDataLabelFontSize = 10;
    private const double TickLength = 4;
    private const double AxisTitleFontSize = 11;

    // F19: fallback stroke thickness for Line/Radar series when the series has no explicit
    // ChartSeriesFormat.StrokeThickness override — matches the renderer's prior hardcoded value.
    private const double DefaultSeriesStrokeThickness = 2;
    private const double TrendlineAnnotationFontSize = 10;

    private static readonly IBrush AxisBrush = SolidBrush(0x59, 0x59, 0x59);
    private static readonly IBrush DefaultAxisLineBrush = SolidBrush(0xD9, 0xD9, 0xD9);
    private static readonly IBrush AxisLabelBrush = SolidBrush(0x40, 0x40, 0x40);
    private static readonly IBrush DefaultPlotBackground = SolidBrush(0xFF, 0xFF, 0xFF);
    private static readonly IBrush DefaultPlotBorderBrush = SolidBrush(0xD9, 0xD9, 0xD9);
    private static readonly IBrush DefaultDataLabelBrush = SolidBrush(0x40, 0x40, 0x40);
    private static readonly IBrush GridlineBrush = SolidBrush(0xDC, 0xDC, 0xDC);
    // R87-render-chart-plot-5-4: matches ChartRenderer.Axes.cs ApplyGridlineStyle's WPF default minor
    // gridline color (235, 235, 235) used when the chart model doesn't override it.
    private static readonly IBrush MinorGridlineBrush = SolidBrush(0xEB, 0xEB, 0xEB);
    private static readonly IBrush TrendlineBrush = SolidBrush(0x80, 0x80, 0x80);

    // Dash arrays for StrokeDashArray — values are in stroke-thickness units.
    // Dash: 4 on, 3 off. Dot: 1.5 on, 1.5 off.
    private static readonly AvaloniaList<double> DashArray = [4, 3];
    private static readonly AvaloniaList<double> DotArray = [1.5, 1.5];

    private readonly ChartModel _chart;
    private readonly WorkbookTheme _theme;

    // Lazily-built theme-derived palette (same algorithm as WPF BuildExcelSeriesPalette).
    private CellColor[]? _themePalette;

    // The chart object's pixel height, kept for manual (dragged) title layouts that are fractions of it.
    private double _canvasWidth = 1;
    private double _canvasHeight = 1;

    public AvaloniaChartRenderer(ChartModel chart, WorkbookTheme theme)
    {
        _chart = chart ?? throw new ArgumentNullException(nameof(chart));
        _theme = theme ?? throw new ArgumentNullException(nameof(theme));
    }

    // ── Public entry point ───────────────────────────────────────────────────

    /// <summary>
    /// Renders <paramref name="layout"/> into a fresh <see cref="Canvas"/> sized to
    /// <paramref name="width"/> x <paramref name="height"/> (the chart object's on-sheet pixel box).
    /// </summary>
    public Canvas Render(ChartLayout layout, double width, double height)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _canvasWidth = Math.Max(1, width);
        _canvasHeight = Math.Max(1, height);

        // Resolve chart-area fill (canvas background).
        // R44-meta-1: "No Fill" is an explicit user choice distinct from "nothing set" -- paint
        // nothing (transparent) instead of falling back to the opaque default white background.
        IBrush canvasBackground;
        if (_chart.IsChartAreaFillSuppressed)
        {
            canvasBackground = Brushes.Transparent;
        }
        else if (_chart.ChartAreaRawFillXml is { Length: > 0 } chartRawFill &&
            ChartSeriesFillPlanner.Plan(chartRawFill, _theme) is { } chartFillPlan &&
            ChartSeriesFillBrush.Build(chartFillPlan) is { } chartComplexFill)
        {
            canvasBackground = chartComplexFill;
        }
        else
        {
            canvasBackground = _chart.ResolveChartAreaFillColor(_theme) is { } chartFill
                ? SolidBrush(chartFill)
                : SolidBrush(0xFF, 0xFF, 0xFF);
        }

        var canvas = new Canvas
        {
            Width = Math.Max(1, width),
            Height = Math.Max(1, height),
            Background = canvasBackground,
            ClipToBounds = true,
            IsHitTestVisible = false,
        };

        // Chart-area border (on top of background, under everything else).
        AddChartAreaBorder(canvas, width, height);

        var isPie = layout.Series.Any(s => s.Kind == SeriesGeometryKind.PieSlices);
        if (!isPie)
            AddPlotBackground(canvas, layout.PlotArea);

        var isThreeDSurface = layout.Type == ModelChartType.ThreeDSurface;
        if (isThreeDSurface)
        {
            RenderSurfaceWalls(canvas, layout);
            RenderSurfaceGridLines(canvas, layout);
        }
        else
        {
            // Fix 1: Gridlines — draw before axes so the axis line draws on top.
            RenderGridlines(canvas, layout.ValueAxis, layout.PlotArea, isValueAxis: true);
            RenderGridlines(canvas, layout.CategoryAxis, layout.PlotArea, isValueAxis: false);

            RenderAxis(canvas, layout.ValueAxis, isValueAxis: true);
            RenderAxis(canvas, layout.CategoryAxis, isValueAxis: false);
        }

        // Fix 3: Secondary axis — render right-side axis when present.
        // CE1: Do NOT draw gridlines for the secondary value axis — only the primary value axis
        // paints major gridlines, matching WPF (AddSecondaryAxisIfRequested sets MajorGridlineStyle=None)
        // and Excel default. The secondary axis still draws its ticks, labels, and axis line.
        if (layout.SecondaryValueAxis is not null && !isThreeDSurface)
        {
            RenderAxis(canvas, layout.SecondaryValueAxis, isValueAxis: true);
        }

        // Fix 2: Axis titles — render after axes so they don't overlap tick labels awkwardly.
        RenderAxisTitle(canvas, layout.ValueAxis, layout.PlotArea);
        RenderAxisTitle(canvas, layout.CategoryAxis, layout.PlotArea);
        if (layout.SecondaryValueAxis is not null)
            RenderAxisTitle(canvas, layout.SecondaryValueAxis, layout.PlotArea, isSecondary: true);

        var isTreemap = layout.Type == ModelChartType.Treemap;
        var stockCategorySpacing = layout.CategoryAxis is { } categoryAxis
            ? Math.Abs(categoryAxis.Scale.Transform(1) - categoryAxis.Scale.Transform(0))
            : 0;
        // Excel only applies "Vary colors by point" (c:varyColors) to bar/column charts when there
        // is exactly one plotted series (see ChartStylePlanner.ResolveVaryColorsPointFill) — count
        // the actual bar/column series in this layout (combo line/scatter overlays are laid out
        // with a different Kind and so are correctly excluded).
        var barSeriesCount = layout.Series.Count(s => s.Kind is SeriesGeometryKind.Columns or SeriesGeometryKind.Bars);
        if (layout.Radar is { } radar)
            RenderRadarGrid(canvas, radar);
        foreach (var series in layout.Series)
            RenderSeries(canvas, series, isTreemap ? layout.DataLabels : [], barSeriesCount, layout.PlotArea, stockCategorySpacing);

        if (isThreeDSurface)
            RenderSurfaceAxisLines(canvas, layout);
        RenderSurfaceAxisLabels(canvas, layout);

        RenderLegend(canvas, layout.Legend);
        // Treemap labels are rendered inline with white text inside RenderTreemapTiles.
        if (!isTreemap)
            RenderDataLabels(canvas, layout.DataLabels, layout.PlotArea);

        // Chart title -- drawn last so a title dragged over the plot area (manual layout) stays on top
        // of the plot background, gridlines and series like Excel, instead of disappearing behind them.
        // Constrained to the space reserved above layout.PlotArea so a large title font (or a small
        // chart box) never overlaps the plot/top axis (see AddChartTitle).
        if (!string.IsNullOrWhiteSpace(_chart.Title))
            AddChartTitle(canvas, width, layout.PlotArea.Top);

        return canvas;
    }

    // ── Chart-area border ────────────────────────────────────────────────────

    private void AddChartAreaBorder(Canvas canvas, double width, double height)
    {
        // R44-meta-1: "No Line" is an explicit user choice -- draw no border at all.
        if (_chart.IsChartAreaLineSuppressed)
            return;

        var borderColor = _chart.ResolveChartAreaBorderColor(_theme);
        var thickness = _chart.ChartAreaBorderThickness ?? 0;
        if (borderColor is null || thickness <= 0)
            return;

        var rect = new AvaloniaRectangle
        {
            Width = Math.Max(1, width),
            Height = Math.Max(1, height),
            Fill = Brushes.Transparent,
            Stroke = SolidBrush(borderColor.Value),
            StrokeThickness = thickness,
        };
        Canvas.SetLeft(rect, 0);
        Canvas.SetTop(rect, 0);
        canvas.Children.Add(rect);
    }

    // ── Chart title ──────────────────────────────────────────────────────────

    /// <summary>
    /// Draws the chart title above the plot, shrinking its font size (never growing it) so the
    /// title's rendered box fits within <paramref name="availableHeight"/> — the vertical space
    /// already reserved above <c>layout.PlotArea</c> by the caller. Without this clamp a large
    /// title font (e.g. 20-24pt "Format Chart Title") or a small chart box renders past the fixed
    /// 4px top margin and overlaps the plot area's top border/gridline and axis, unlike Excel (which
    /// always reserves title space) and the WPF host (OxyPlot auto-manages title spacing).
    /// </summary>
    private void AddChartTitle(Canvas canvas, double canvasWidth, double availableHeight)
    {
        var title = _chart.Title;
        if (string.IsNullOrWhiteSpace(title))
            return;

        var fontSize = _chart.ChartTitleFontSize > 0 ? _chart.ChartTitleFontSize : 16;
        IBrush foreground = _chart.ResolveChartTitleTextColor(_theme) is { } titleColor
            ? SolidBrush(titleColor)
            : SolidBrush(0x26, 0x26, 0x26);

        const double topMargin = 4;

        var tb = new TextBlock
        {
            Text = title,
            FontSize = fontSize,
            FontWeight = _chart.ChartTitleBold == false ? FontWeight.Normal : FontWeight.Bold,
            Foreground = foreground,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap,
        };

        // Measure so we can center it properly even without layout pass.
        tb.Measure(new Size(canvasWidth, double.PositiveInfinity));
        var measuredHeight = tb.DesiredSize.Height > 0 ? tb.DesiredSize.Height : fontSize + 4;

        var maxTitleHeight = Math.Max(0, availableHeight - topMargin);
        var fittedFontSize = ChartTitleFit.ResolveFittingFontSize(fontSize, measuredHeight, maxTitleHeight);
        if (fittedFontSize < fontSize)
        {
            tb.FontSize = fittedFontSize;
            tb.Measure(new Size(canvasWidth, double.PositiveInfinity));
        }

        var labelWidth = tb.DesiredSize.Width > 0 ? tb.DesiredSize.Width : canvasWidth * 0.8;

        var titleLeft = (canvasWidth - labelWidth) / 2;
        var titleTop = topMargin;
        if (ChartManualLayoutGeometry.TryResolveOrigin(_chart.TitleLayout, canvasWidth, _canvasHeight, new LayoutPoint(titleLeft, titleTop), out var manualTitle))
        {
            var moved = ChartManualLayoutGeometry.ClampInside(
                new LayoutRect(manualTitle.X, manualTitle.Y, labelWidth, tb.DesiredSize.Height),
                canvasWidth,
                _canvasHeight);
            titleLeft = moved.Left;
            titleTop = moved.Top;
        }

        Canvas.SetLeft(tb, titleLeft);
        Canvas.SetTop(tb, titleTop);
        canvas.Children.Add(tb);
    }

    // ── Plot-area background + border ────────────────────────────────────────

    private void AddPlotBackground(Canvas canvas, LayoutRect plot)
    {
        if (plot.Width <= 0 || plot.Height <= 0)
            return;

        // R44-meta-1: "No Fill"/"No Line" are explicit user choices distinct from "nothing set" --
        // paint nothing (transparent) instead of falling back to the default plot-area brushes.
        IBrush fill;
        if (_chart.IsPlotAreaFillSuppressed)
        {
            fill = Brushes.Transparent;
        }
        else if (_chart.PlotAreaRawFillXml is { Length: > 0 } plotRawFill &&
            ChartSeriesFillPlanner.Plan(plotRawFill, _theme) is { } plotFillPlan &&
            ChartSeriesFillBrush.Build(plotFillPlan) is { } plotComplexFill)
        {
            fill = plotComplexFill;
        }
        else
        {
            fill = _chart.ResolvePlotAreaFillColor(_theme) is { } plotFill
                ? SolidBrush(plotFill)
                : DefaultPlotBackground;
        }

        IBrush borderBrush = _chart.IsPlotAreaLineSuppressed
            ? Brushes.Transparent
            : _chart.ResolvePlotAreaBorderColor(_theme) is { } plotBorder
                ? SolidBrush(plotBorder)
                : DefaultPlotBorderBrush;

        double borderThickness = _chart.IsPlotAreaLineSuppressed ? 0 : _chart.PlotAreaBorderThickness;

        var rect = new AvaloniaRectangle
        {
            Width = plot.Width,
            Height = plot.Height,
            Fill = fill,
            Stroke = borderBrush,
            StrokeThickness = borderThickness,
        };
        Canvas.SetLeft(rect, plot.Left);
        Canvas.SetTop(rect, plot.Top);
        canvas.Children.Add(rect);
    }

    // ── Series ──────────────────────────────────────────────────────────────

    private void RenderSeries(
        Canvas canvas,
        SeriesLayout series,
        IReadOnlyList<DataLabelBox> extraLabels,
        int barSeriesCount,
        LayoutRect plotArea,
        double stockCategorySpacing)
    {
        switch (series.Kind)
        {
            case SeriesGeometryKind.Columns:
            case SeriesGeometryKind.Bars:
                RenderBars(canvas, series, barSeriesCount);
                break;
            case SeriesGeometryKind.Line:
                RenderLine(canvas, series);
                break;
            case SeriesGeometryKind.Area:
                RenderArea(canvas, series);
                break;
            case SeriesGeometryKind.ScatterPoints:
                RenderScatter(canvas, series);
                break;
            case SeriesGeometryKind.PieSlices:
                RenderPie(canvas, series);
                break;
            case SeriesGeometryKind.Bubbles:
                RenderBubbles(canvas, series);
                break;
            case SeriesGeometryKind.RadarPolyline:
                RenderRadar(canvas, series);
                break;
            case SeriesGeometryKind.StockBars:
                RenderStock(canvas, series, stockCategorySpacing);
                break;
            case SeriesGeometryKind.BoxWhiskers:
                RenderBoxWhiskers(canvas, series);
                break;
            case SeriesGeometryKind.TreemapTiles:
                RenderTreemapTiles(canvas, series, extraLabels);
                break;
            case SeriesGeometryKind.SurfaceCells:
                RenderSurfaceCells(canvas, series, plotArea);
                break;
        }

        // Fix 4: Trendlines — draw trendline overlay after the series geometry.
        if (series.Trendline is { Points.Count: >= 2 } tl)
            RenderTrendline(canvas, tl, series.SeriesIndex);

        // M40: Error bars — draw the whisker overlay after the series geometry (and any trendline),
        // matching the source renderer's AddErrorBarsIfRequested (added in its own pass, after all
        // series are plotted).
        if (series.ErrorBars is { Whiskers.Count: > 0 } errorBars)
            RenderErrorBars(canvas, errorBars);
    }

    private void RenderBars(Canvas canvas, SeriesLayout series, int barSeriesCount = 0)
    {
        // Fix 7: NoFill / NoLine — transparent helper/invisible bars.
        var paint = ChartStylePlanner.ResolveBarPaint(_chart, series.SeriesIndex, _theme, ThemePalette);
        var seriesFormat = ChartStylePlanner.FindSeriesFormat(_chart, series.SeriesIndex);
        var seriesFillBrush = seriesFormat?.NoFill == true
            ? null
            : ChartSeriesFillPlanner.Plan(seriesFormat?.RawFillXml, _theme) is { } fillPlan
                ? ChartSeriesFillBrush.Build(fillPlan)
                : null;
        var stroke = paint.StrokeColor is { } strokeColor ? SolidBrush(strokeColor) : null;
        var barStrokeThickness = paint.StrokeThickness;
        if (_chart.Type == ModelChartType.Waterfall)
        {
            // Excel draws waterfall columns without an outline.
            stroke = null;
            barStrokeThickness = 0;
        }

        if (_chart.Type == ModelChartType.Histogram && stroke is null)
        {
            // Excel separates the edge-to-edge histogram columns with a thin white rule.
            stroke = Brushes.White;
            barStrokeThickness = 1;
        }

        var isThreeD = _chart.Type is ModelChartType.ThreeDColumn or ModelChartType.ThreeDBar;

        foreach (var bar in series.Bars)
        {
            if (bar.Rect.Width <= 0 && bar.Rect.Height <= 0)
                continue;

            var pointFillFormat = ChartStylePlanner.FindPointFillFormat(_chart, series.SeriesIndex, bar.PointIndex);
            var pointFillBrush = BuildPointFillBrush(pointFillFormat);

            // Per-bar fill override: an explicit per-point <c:dPt> fill or (for a single-series
            // chart) "Vary colors by point" takes priority over the series-level fill; waterfall's
            // increase/decrease/total coloring also arrives via FillColorOverride.
            var varyColorsFill = pointFillFormat is null
                ? ChartStylePlanner.ResolveVaryColorsPointFill(
                    _chart, series.SeriesIndex, bar.PointIndex, barSeriesCount, _theme, ThemePalette)
                : null;
            CellColor? waterfallColor = bar.WaterfallKind is { } waterfallKind
                ? ChartRenderPolicyPlanner.ResolveWaterfallBarColor(waterfallKind, ThemePalette)
                : null;
            var explicitBarFill = waterfallColor ?? bar.FillColorOverride ?? varyColorsFill;
            CellColor? barColor = pointFillFormat?.NoFill == true
                ? null
                : pointFillFormat?.ResolveFillColor(_theme) ?? explicitBarFill ?? paint.FillColor;
            IBrush barFill = pointFillFormat?.NoFill == true
                ? Brushes.Transparent
                : pointFillFormat?.RawFillXml is not null
                    ? pointFillBrush ?? Brushes.Transparent
                    : pointFillBrush
                        ?? (explicitBarFill is { } explicitColor
                            ? SolidBrush(explicitColor)
                        : seriesFormat?.RawFillXml is not null
                            ? seriesFillBrush ?? Brushes.Transparent
                            : seriesFillBrush
                                ?? (barColor is { } resolvedColor ? SolidBrush(resolvedColor) : Brushes.Transparent));

            // The shared layout deliberately preserves the ordinary front-face rectangle geometry.
            // Paint only the Office-style depth facets here, in the host that owns pixel geometry,
            // so WPF/Avalonia retain identical values, axes, and hit targets.
            if (isThreeD && barColor is { } threeDFill)
                AddThreeDSideFacet(canvas, bar.Rect, threeDFill);

            var rect = new AvaloniaRectangle
            {
                Width = Math.Max(1, bar.Rect.Width),
                Height = Math.Max(1, bar.Rect.Height),
                Fill = barFill,
                Stroke = stroke,
                StrokeThickness = barStrokeThickness,
            };
            Canvas.SetLeft(rect, bar.Rect.Left);
            Canvas.SetTop(rect, bar.Rect.Top);
            canvas.Children.Add(rect);

            if (isThreeD && barColor is { } topFill)
                AddThreeDTopFacet(canvas, bar.Rect, topFill);
        }

        // Waterfall connector lines between bars.
        if (series.WaterfallConnectors.Count > 0)
            RenderWaterfallConnectors(canvas, series.WaterfallConnectors);
    }

    private void AddThreeDSideFacet(Canvas canvas, LayoutRect rect, CellColor fill)
    {
        var (depthX, depthY) = ResolveThreeDDepth(rect);
        var points = _chart.Type == ModelChartType.ThreeDColumn
            ? new[]
            {
                new AvaloniaPoint(rect.Right, rect.Bottom),
                new AvaloniaPoint(rect.Right, rect.Top),
                new AvaloniaPoint(rect.Right + depthX, rect.Top - depthY),
                new AvaloniaPoint(rect.Right + depthX, rect.Bottom - depthY),
            }
            : new[]
            {
                new AvaloniaPoint(rect.Right, rect.Top),
                new AvaloniaPoint(rect.Right, rect.Bottom),
                new AvaloniaPoint(rect.Right + depthX, rect.Bottom - depthY),
                new AvaloniaPoint(rect.Right + depthX, rect.Top - depthY),
            };
        canvas.Children.Add(CreateThreeDFacet(points, DarkenThreeDFacet(fill, 0.66)));
    }

    private void AddThreeDTopFacet(Canvas canvas, LayoutRect rect, CellColor fill)
    {
        var (depthX, depthY) = ResolveThreeDDepth(rect);
        var points = new[]
        {
            new AvaloniaPoint(rect.Left, rect.Top),
            new AvaloniaPoint(rect.Right, rect.Top),
            new AvaloniaPoint(rect.Right + depthX, rect.Top - depthY),
            new AvaloniaPoint(rect.Left + depthX, rect.Top - depthY),
        };
        canvas.Children.Add(CreateThreeDFacet(points, DarkenThreeDFacet(fill, 0.82)));
    }

    private static (double X, double Y) ResolveThreeDDepth(LayoutRect rect)
    {
        var x = Math.Clamp(rect.Width * 0.25, 4, 12);
        var y = Math.Clamp(x * 0.8, 3, 10);
        return (x, y);
    }

    private static AvaloniaPolygon CreateThreeDFacet(IEnumerable<AvaloniaPoint> points, CellColor fill) =>
        new()
        {
            Points = points.ToList(),
            Fill = SolidBrush(fill),
            Stroke = SolidBrush(DarkenThreeDFacet(fill, 0.8)),
            StrokeThickness = 0.5,
        };

    private static CellColor DarkenThreeDFacet(CellColor color, double factor) =>
        new(
            (byte)Math.Clamp(color.R * factor, 0, 255),
            (byte)Math.Clamp(color.G * factor, 0, 255),
            (byte)Math.Clamp(color.B * factor, 0, 255));

    private static void RenderWaterfallConnectors(
        Canvas canvas,
        IReadOnlyList<(LayoutPoint Left, LayoutPoint Right)> connectors)
    {
        var stroke = SolidBrush(0x59, 0x59, 0x59);
        foreach (var (left, right) in connectors)
        {
            var line = new global::Avalonia.Controls.Shapes.Line
            {
                StartPoint = new AvaloniaPoint(left.X, left.Y),
                EndPoint   = new AvaloniaPoint(right.X, right.Y),
                Stroke = stroke,
                StrokeThickness = 1,
            };
            canvas.Children.Add(line);
        }
    }

    private void RenderLine(Canvas canvas, SeriesLayout series)
    {
        var isBoxMeanLine = _chart.Type == ModelChartType.BoxAndWhisker && series.SeriesIndex == -6;
        var format = FindSeriesFormat(series.SeriesIndex);
        var stroke = isBoxMeanLine ? SolidBrush(0x1F, 0x49, 0x7D) : SeriesStroke(series.SeriesIndex);
        // Fix 6: Line dash style.
        var dashStyle = format?.DashStyle;
        // Fix 5: Marker shapes. Line series show no markers by default (matches WPF/OxyPlot's
        // MarkerType.None default and Excel's plain Line chart), only when explicitly requested.
        var markerStyle = format?.MarkerStyle ?? ChartMarkerStyle.None;
        // F19: honor the series' persisted StrokeThickness, falling back to 2 only when unset.
        var strokeThickness = isBoxMeanLine ? 1.5 : format?.StrokeThickness ?? DefaultSeriesStrokeThickness;
        // An explicit <a:ln><a:noFill/> (Excel "markers only") draws no connecting line at all.
        if (format?.NoLine != true)
            AddSeriesLine(canvas, series, stroke, dashStyle, strokeThickness);
        AddMarkers(canvas, series.Points, series.SeriesIndex, SeriesFill(series.SeriesIndex), stroke, markerStyle);
    }

    // The connecting stroke of a line/scatter series: the smoothed curve when the layout sampled one
    // (<c:smooth val="1"/>), otherwise the straight polyline through the data points.
    private static void AddSeriesLine(
        Canvas canvas,
        SeriesLayout series,
        IBrush stroke,
        ChartLineDashStyle? dashStyle,
        double strokeThickness)
    {
        if (series.CurvePoints.Count < 2)
        {
            AddPolyline(canvas, series.Points, stroke, dashStyle, strokeThickness);
            return;
        }

        AddPolyline(
            canvas,
            series.CurvePoints.Select((p, i) => new SeriesPoint(i, i, p.Y, p)).ToList(),
            stroke,
            dashStyle,
            strokeThickness);
    }

    private void RenderArea(Canvas canvas, SeriesLayout series)
    {
        if (series.Points.Count == 0)
            return;

        var format = FindSeriesFormat(series.SeriesIndex);
        var fill = SeriesFill(series.SeriesIndex);
        var stroke = SeriesStroke(series.SeriesIndex);
        var dashStyle = format?.DashStyle;
        // F19: honor the series' persisted StrokeThickness, falling back to DefaultSeriesStrokeThickness
        // (2) to match WPF/OxyPlot's AreaSeries default when unset.
        var strokeThickness = format?.StrokeThickness ?? DefaultSeriesStrokeThickness;

        var polygon = new AvaloniaPolygon
        {
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = strokeThickness,
            Points = BuildAreaPoints(series),
        };
        canvas.Children.Add(polygon);
        // Area series show no markers by default (matches WPF/OxyPlot's AreaSeries default and Excel).
        AddMarkers(canvas, series.Points, series.SeriesIndex, fill, stroke, format?.MarkerStyle ?? ChartMarkerStyle.None);
    }

    private void RenderScatter(Canvas canvas, SeriesLayout series)
    {
        if (_chart.Type == ModelChartType.BoxAndWhisker && series.SeriesIndex is -3 or -4 or -5)
        {
            var markerStroke = SolidBrush(0x1F, 0x49, 0x7D);
            var markerStyle = series.SeriesIndex == -5 ? ChartMarkerStyle.X : ChartMarkerStyle.Circle;
            var radius = series.SeriesIndex == -5 ? 4.0 : 2.5;
            foreach (var point in series.Points)
            {
                var marker = BuildMarker(markerStyle, point.Position.X, point.Position.Y, Brushes.Transparent, markerStroke, radius);
                if (marker is not null)
                    canvas.Children.Add(marker);
            }
            return;
        }

        var format = FindSeriesFormat(series.SeriesIndex);
        var stroke = SeriesStroke(series.SeriesIndex);
        if (series.ConnectPoints)
        {
            AddSeriesLine(
                canvas,
                series,
                stroke,
                format?.DashStyle,
                format?.StrokeThickness ?? DefaultSeriesStrokeThickness);
        }

        AddMarkers(
            canvas,
            series.Points,
            series.SeriesIndex,
            SeriesFill(series.SeriesIndex),
            stroke,
            format?.MarkerStyle ?? ChartMarkerStyle.Circle);
    }

    private void RenderPie(Canvas canvas, SeriesLayout series)
    {
        var stroke = SolidBrush(0xFF, 0xFF, 0xFF);
        var sunburstRingCount = series.Slices.Count == 0 ? 1 : series.Slices.Max(slice => slice.RingLevel) + 1;
        foreach (var slice in series.Slices)
        {
            if (slice.Arc.SweepAngleDegrees <= 0 || slice.Arc.OuterRadius <= 0)
                continue;

            // Per-slice fill override: an explicit per-point <c:dPt> fill (Format Data Point in
            // Excel) takes priority over the theme-palette-by-index color, matching WPF's
            // ChartRenderer which resolves GetPointFillColor(chart, seriesIndex, pointIndex, theme)
            // before falling back to the palette.
            var pointFillFormat = slice.PointIndex >= 0
                ? ChartStylePlanner.FindPointFillFormat(_chart, series.SeriesIndex, slice.PointIndex)
                : null;
            var paletteIndex = slice.PaletteIndex >= 0 ? slice.PaletteIndex : slice.PointIndex;
            IBrush sliceFill = pointFillFormat?.NoFill == true
                ? Brushes.Transparent
                : pointFillFormat?.RawFillXml is not null
                    ? BuildPointFillBrush(pointFillFormat) ?? Brushes.Transparent
                    : BuildPointFillBrush(pointFillFormat) ??
                        (_chart.Type == ModelChartType.Sunburst && slice.RingLevel > 0
                            ? SunburstPaletteFill(paletteIndex, slice.RingLevel, sunburstRingCount)
                            : PaletteFill(paletteIndex));

            var path = new AvaloniaPath
            {
                Fill = sliceFill,
                Stroke = stroke,
                StrokeThickness = 1,
                Data = BuildSliceGeometry(slice.Arc),
            };
            canvas.Children.Add(path);
        }
    }

    private void RenderBubbles(Canvas canvas, SeriesLayout series)
    {
        // Excel draws bubbles as semi-transparent filled circles sized by the size dimension.
        var fill = SeriesFill(series.SeriesIndex, alpha: 0x99);
        var stroke = SeriesStroke(series.SeriesIndex);
        foreach (var bubble in series.Bubbles)
        {
            var radius = Math.Max(1, bubble.Radius);
            var marker = new Ellipse
            {
                Width = radius * 2,
                Height = radius * 2,
                Fill = fill,
                Stroke = stroke,
                StrokeThickness = 1,
            };
            Canvas.SetLeft(marker, bubble.Center.X - radius);
            Canvas.SetTop(marker, bubble.Center.Y - radius);
            canvas.Children.Add(marker);
        }
    }

    // Excel's radar grid: one polygon per major unit, a spoke per category, the category names just outside the
    // outer ring and the axis values down the first spoke (to its left).
    private void RenderRadarGrid(Canvas canvas, RadarLayout radar)
    {
        var count = radar.Spokes.Count;
        if (count < 3)
            return;

        foreach (var ring in radar.Rings)
        {
            var points = new Points();
            foreach (var spoke in radar.Spokes)
            {
                points.Add(Polar(radar.Center, spoke.AngleDegrees, ring.Radius));
            }

            canvas.Children.Add(new AvaloniaPolygon { Stroke = DefaultAxisLineBrush, StrokeThickness = 1, Points = points });
        }

        foreach (var spoke in radar.Spokes)
        {
            AddLine(canvas, radar.Center.X, radar.Center.Y, spoke.Outer.X, spoke.Outer.Y, DefaultAxisLineBrush, 1);

            var label = spoke.CategoryIndex < radar.CategoryLabels.Count ? radar.CategoryLabels[spoke.CategoryIndex] : "";
            if (string.IsNullOrEmpty(label))
                continue;

            var anchor = Polar(radar.Center, spoke.AngleDegrees, radar.OuterRadius + 10);
            var text = new TextBlock { Text = label, FontSize = AxisLabelFontSize, Foreground = AxisLabelBrush };
            text.Measure(Size.Infinity);
            var width = text.DesiredSize.Width;
            var height = text.DesiredSize.Height;
            // Centre the name on its spoke direction: push it sideways by half its width on the left/right.
            var sin = Math.Sin(spoke.AngleDegrees * Math.PI / 180);
            var cos = Math.Cos(spoke.AngleDegrees * Math.PI / 180);
            Canvas.SetLeft(text, anchor.X - (width / 2) + (sin * width / 2));
            Canvas.SetTop(text, anchor.Y - (height / 2) - (cos * height / 2));
            canvas.Children.Add(text);
        }

        AddRadarAxisLabel(canvas, radar, 0, 0);
        foreach (var ring in radar.Rings)
            AddRadarAxisLabel(canvas, radar, ring.Radius, ring.Value);
    }

    private static void AddRadarAxisLabel(Canvas canvas, RadarLayout radar, double radius, double value)
    {
        var text = new TextBlock
        {
            Text = value.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture),
            FontSize = AxisLabelFontSize,
            Foreground = AxisLabelBrush,
        };
        text.Measure(Size.Infinity);
        Canvas.SetLeft(text, radar.Center.X - text.DesiredSize.Width - 3);
        Canvas.SetTop(text, radar.Center.Y - radius - (text.DesiredSize.Height / 2));
        canvas.Children.Add(text);
    }

    private void RenderRadar(Canvas canvas, SeriesLayout series)
    {
        if (series.Points.Count == 0)
            return;

        var format = FindSeriesFormat(series.SeriesIndex);
        // Only Excel's "Filled Radar" fills the polygons; the default radar is an outline per series.
        var fill = _chart.RadarFilled == true ? SeriesFill(series.SeriesIndex, alpha: 0xFF) : Brushes.Transparent;
        var stroke = SeriesStroke(series.SeriesIndex);
        // F19: honor the series' persisted StrokeThickness, falling back to 2 only when unset.
        var strokeThickness = format?.StrokeThickness ?? DefaultSeriesStrokeThickness;

        // Closed polygon connecting the category points back to the first point, with a light fill.
        var points = new Points();
        foreach (var p in series.Points)
            points.Add(new AvaloniaPoint(p.Position.X, p.Position.Y));

        canvas.Children.Add(new AvaloniaPolygon
        {
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = strokeThickness,
            StrokeJoin = PenLineJoin.Round,
            Points = points,
        });

        AddMarkers(canvas, series.Points, series.SeriesIndex, SeriesFill(series.SeriesIndex), stroke, format?.MarkerStyle ?? ChartMarkerStyle.Circle);
    }

    private void RenderStock(Canvas canvas, SeriesLayout series, double categorySpacing)
    {
        // Excel draws stock charts in neutral greys, not the series colour: up bars white, down bars dark
        // grey, both outlined (and the high-low line drawn) in tx1 65% unless the chart authors its own
        // Up/Down Bars formatting.
        CellColor? Resolve(WorkbookThemeColorReference? themed, CellColor? plain) => themed?.Resolve(_theme) ?? plain;
        var strokeColor = Resolve(_chart.UpBarBorderThemeColor, _chart.UpBarBorderColor)
            ?? Resolve(_chart.DownBarBorderThemeColor, _chart.DownBarBorderColor)
            ?? new CellColor(0x59, 0x59, 0x59);
        var stroke = SolidBrush(strokeColor);
        var upFill = SolidBrush(Resolve(_chart.UpBarFillThemeColor, _chart.UpBarFillColor) ?? new CellColor(0xFF, 0xFF, 0xFF));
        var downFill = SolidBrush(Resolve(_chart.DownBarFillThemeColor, _chart.DownBarFillColor) ?? new CellColor(0x40, 0x40, 0x40));
        const double tickLength = 4;
        var candleWidthRatio = _chart.UpDownBarGapWidth is { } gapWidth
            ? Math.Clamp(100.0 / (100.0 + Math.Max(0, gapWidth)), 0.05, 0.95)
            : 0.55;
        var categorySlotWidth = double.IsFinite(categorySpacing) && categorySpacing > 0
            ? categorySpacing
            : tickLength * 2;
        var maximumCandleWidth = categorySlotWidth * 0.95;
        var minimumCandleWidth = Math.Min(0.5, maximumCandleWidth);
        var candleWidth = Math.Clamp(categorySlotWidth * candleWidthRatio, minimumCandleWidth, maximumCandleWidth);

        foreach (var element in series.StockElements)
        {
            // High-low vertical line for every category.
            canvas.Children.Add(new Line
            {
                StartPoint = new AvaloniaPoint(element.X, element.HighY),
                EndPoint = new AvaloniaPoint(element.X, element.LowY),
                Stroke = stroke,
                StrokeThickness = 1,
            });

            if (element.HasOpen)
            {
                // Candlestick: a box spanning open..close, white when up and filled when down.
                var top = Math.Min(element.OpenY, element.CloseY);
                var bottom = Math.Max(element.OpenY, element.CloseY);
                var box = new AvaloniaRectangle
                {
                    Width = candleWidth,
                    Height = Math.Max(1, bottom - top),
                    Fill = element.IsUp ? upFill : downFill,
                    Stroke = stroke,
                    StrokeThickness = 1,
                };
                Canvas.SetLeft(box, element.X - (candleWidth / 2));
                Canvas.SetTop(box, top);
                canvas.Children.Add(box);
            }
            else
            {
                // High-low-close: a left open tick and a right close tick on the vertical line.
                canvas.Children.Add(new Line
                {
                    StartPoint = new AvaloniaPoint(element.X - tickLength, element.OpenY),
                    EndPoint = new AvaloniaPoint(element.X, element.OpenY),
                    Stroke = stroke,
                    StrokeThickness = 1,
                });
                canvas.Children.Add(new Line
                {
                    StartPoint = new AvaloniaPoint(element.X, element.CloseY),
                    EndPoint = new AvaloniaPoint(element.X + tickLength, element.CloseY),
                    Stroke = stroke,
                    StrokeThickness = 1,
                });
            }
        }
    }

    // Box-and-whisker overlay — paired SeriesPoints encode whisker/median segments.
    // Layout: groups of 6 points per box: [medianL, medianR, lowerW, Q1, Q3, upperW].
    // medianL/medianR → horizontal median line; lowerW/Q1 → lower whisker; Q3/upperW → upper whisker.
    private void RenderBoxWhiskers(Canvas canvas, SeriesLayout series)
    {
        var pts = series.Points;
        if (pts.Count == 0)
            return;

        IBrush stroke = SolidBrush(0x1F, 0x49, 0x7D); // dark blue, matches WPF Stroke
        const double thickness = 1.5;

        // Points arrive in groups of 6 per box: [0]=medL, [1]=medR, [2]=lowW, [3]=Q1, [4]=Q3, [5]=upW
        var i = 0;
        while (i + 5 < pts.Count)
        {
            var medL  = pts[i + 0].Position;
            var medR  = pts[i + 1].Position;
            var lowW  = pts[i + 2].Position;
            var q1Pt  = pts[i + 3].Position;
            var q3Pt  = pts[i + 4].Position;
            var upW   = pts[i + 5].Position;

            // Median line (horizontal).
            canvas.Children.Add(new Line
            {
                StartPoint = new AvaloniaPoint(medL.X, medL.Y),
                EndPoint   = new AvaloniaPoint(medR.X, medR.Y),
                Stroke = stroke,
                StrokeThickness = thickness + 0.5,
            });

            // Lower whisker: vertical center line down from Q1 to lowerWhisker.
            canvas.Children.Add(new Line
            {
                StartPoint = new AvaloniaPoint(lowW.X, lowW.Y),
                EndPoint   = new AvaloniaPoint(q1Pt.X, q1Pt.Y),
                Stroke = stroke,
                StrokeThickness = thickness,
            });

            // Upper whisker: vertical center line up from Q3 to upperWhisker.
            canvas.Children.Add(new Line
            {
                StartPoint = new AvaloniaPoint(q3Pt.X, q3Pt.Y),
                EndPoint   = new AvaloniaPoint(upW.X,  upW.Y),
                Stroke = stroke,
                StrokeThickness = thickness,
            });

            // Whisker caps (short horizontal ticks at the ends).
            var cx      = (medL.X + medR.X) / 2.0;
            var capHalf = (medR.X - medL.X) * 0.25;
            canvas.Children.Add(new Line
            {
                StartPoint = new AvaloniaPoint(cx - capHalf, lowW.Y),
                EndPoint   = new AvaloniaPoint(cx + capHalf, lowW.Y),
                Stroke = stroke,
                StrokeThickness = thickness,
            });
            canvas.Children.Add(new Line
            {
                StartPoint = new AvaloniaPoint(cx - capHalf, upW.Y),
                EndPoint   = new AvaloniaPoint(cx + capHalf, upW.Y),
                Stroke = stroke,
                StrokeThickness = thickness,
            });

            i += 6;
        }
    }

    // M40: Error-bar whiskers (Std Error / Percentage / Fixed Value / Custom) — draws one disjoint
    // line segment per plotted point (mirroring the source (WPF) renderer's AddWhisker), plus
    // optional perpendicular end-cap ticks, in the chart's configured error-bar color/thickness/dash
    // style. The layout engine has already resolved which side(s) (plus/minus) are drawn and where
    // every endpoint sits in pixel space; this method is purely a painter, matching the pattern of
    // every other Render* method in this class.
    private void RenderErrorBars(Canvas canvas, ErrorBarLayout errorBars)
    {
        // Each series carries its own error-bar formatting (errorBars.Style = that series' projection).
        var style = errorBars.Style ?? _chart;
        var barColor = style.ErrorBarThemeColor?.Resolve(_theme) ?? style.ErrorBarColor;
        IBrush stroke = barColor is { } color ? SolidBrush(color) : Brushes.Black;
        var strokeThickness = style.ErrorBarThickness > 0 ? style.ErrorBarThickness : 1;
        var dashArray = ToAvaloniaStrokeDashArray(style.ErrorBarDashStyle);

        Line NewLine(LayoutPoint start, LayoutPoint end)
        {
            var line = new Line
            {
                StartPoint = new AvaloniaPoint(start.X, start.Y),
                EndPoint = new AvaloniaPoint(end.X, end.Y),
                Stroke = stroke,
                StrokeThickness = strokeThickness,
            };
            if (dashArray is not null)
                line.StrokeDashArray = dashArray;
            return line;
        }

        foreach (var whisker in errorBars.Whiskers)
        {
            if (whisker.HasPlus)
            {
                canvas.Children.Add(NewLine(whisker.Center, whisker.PlusEnd));
                if (errorBars.EndCaps)
                    canvas.Children.Add(NewLine(whisker.PlusCapStart, whisker.PlusCapEnd));
            }

            if (whisker.HasMinus)
            {
                canvas.Children.Add(NewLine(whisker.Center, whisker.MinusEnd));
                if (errorBars.EndCaps)
                    canvas.Children.Add(NewLine(whisker.MinusCapStart, whisker.MinusCapEnd));
            }
        }
    }

    // Treemap tiles — SeriesBars carry per-bar FillColorOverride (palette color). White stroke between tiles.
    // Labels are drawn inline with white text centered in each tile (WPF uses white TextAnnotations).
    private void RenderTreemapTiles(Canvas canvas, SeriesLayout series, IReadOnlyList<DataLabelBox> dataLabels)
    {
        foreach (var bar in series.Bars)
        {
            if (bar.Rect.Width <= 0 || bar.Rect.Height <= 0)
                continue;

            var fillColor = bar.FillColorOverride ?? ThemePaletteColor(bar.PointIndex);
            var fill      = SolidBrush(fillColor.R, fillColor.G, fillColor.B, 0xDC);

            var rect = new AvaloniaRectangle
            {
                Width  = bar.Rect.Width,
                Height = bar.Rect.Height,
                Fill   = fill,
                Stroke = Brushes.White,
                StrokeThickness = 2,
            };
            Canvas.SetLeft(rect, bar.Rect.Left);
            Canvas.SetTop(rect,  bar.Rect.Top);
            canvas.Children.Add(rect);
        }

        // Draw tile labels in white, centered in each tile (always shown, regardless of ShowDataLabels).
        foreach (var box in dataLabels)
        {
            if (string.IsNullOrEmpty(box.Text))
                continue;

            var label = new TextBlock
            {
                Text      = box.Text,
                FontSize  = 10,
                Foreground = Brushes.White,
                TextAlignment = TextAlignment.Center,
            };
            // Center the label in the tile's bounds.
            Canvas.SetLeft(label, box.Bounds.Left);
            Canvas.SetTop(label,  box.Bounds.Top);
            canvas.Children.Add(label);
        }
    }

    // Fix 4: Trendline rendering — dashed polyline in a muted gray (or chart trendline color).
    private void RenderTrendline(Canvas canvas, TrendlineLayout tl, int seriesIndex)
    {
        if (tl.Points.Count < 2)
            return;

        // Each series carries its own trendline formatting (tl.Style = that series' projection).
        var style = tl.Style ?? _chart;
        IBrush brush = style.ResolveTrendlineColor(_theme) is { } tlColor
            ? SolidBrush(tlColor)
            : TrendlineBrush;

        var dashArray = ToAvaloniaStrokeDashArray(style.TrendlineDashStyle);

        var points = new Points();
        foreach (var pt in tl.Points)
            points.Add(new AvaloniaPoint(pt.X, pt.Y));

        var polyline = new AvaloniaPolyline
        {
            Stroke = brush,
            StrokeThickness = style.TrendlineThickness > 0 ? style.TrendlineThickness : 1.5,
            StrokeJoin = PenLineJoin.Round,
            Points = points,
        };

        if (dashArray is not null)
            polyline.StrokeDashArray = dashArray;

        canvas.Children.Add(polyline);

        // F18: equation / R-squared annotation text, mirroring the WPF TextAnnotation placed at the
        // trendline's data anchor (top-left = source data's min X, max Y) with a light background box.
        if (tl.AnnotationLines.Count > 0)
            RenderTrendlineAnnotation(canvas, tl);
    }

    // F18: draws the trendline equation / R² text lines as a small background box with border,
    // mirroring the WPF renderer's TextAnnotation (light background, gray border, dark text,
    // left/top-anchored at the annotation's data-space anchor point).
    private void RenderTrendlineAnnotation(Canvas canvas, TrendlineLayout tl)
    {
        var text = string.Join(Environment.NewLine, tl.AnnotationLines);
        if (string.IsNullOrEmpty(text))
            return;

        var textBlock = new TextBlock
        {
            Text = text,
            FontSize = TrendlineAnnotationFontSize,
            Foreground = AxisLabelBrush,
        };

        const double padding = 4;
        textBlock.Measure(Size.Infinity);
        var width = (textBlock.DesiredSize.Width > 0 ? textBlock.DesiredSize.Width : 40) + (padding * 2);
        var height = (textBlock.DesiredSize.Height > 0 ? textBlock.DesiredSize.Height : TrendlineAnnotationFontSize + 4) + (padding * 2);

        var background = new AvaloniaRectangle
        {
            Width = width,
            Height = height,
            Fill = SolidBrush(0xFF, 0xFF, 0xFF, 0xDC),
            Stroke = GridlineBrush,
            StrokeThickness = 1,
        };
        Canvas.SetLeft(background, tl.AnnotationAnchor.X);
        Canvas.SetTop(background, tl.AnnotationAnchor.Y);
        canvas.Children.Add(background);

        Canvas.SetLeft(textBlock, tl.AnnotationAnchor.X + padding);
        Canvas.SetTop(textBlock, tl.AnnotationAnchor.Y + padding);
        canvas.Children.Add(textBlock);
    }

    private static Points BuildAreaPoints(SeriesLayout series)
    {
        var points = new Points();
        foreach (var p in series.Points)
            points.Add(new AvaloniaPoint(p.Position.X, p.Position.Y));

        if (series.BaselinePoints.Count > 0)
        {
            // Stacked-area band: close the ring back along the per-category bottom baseline (the
            // cumulative top of the bands below), walked in reverse so the polygon fills exactly the
            // ribbon between this band's top and its variable baseline — the shell analogue of
            // WPF/OxyPlot's AreaSeries.Points/Points2. Matches the WPF stacked-area render.
            for (var i = series.BaselinePoints.Count - 1; i >= 0; i--)
            {
                var b = series.BaselinePoints[i].Position;
                points.Add(new AvaloniaPoint(b.X, b.Y));
            }
        }
        else
        {
            // Plain (non-stacked) area: close the polygon down to the flat scalar baseline (zero line).
            var last = series.Points[^1].Position;
            var first = series.Points[0].Position;
            points.Add(new AvaloniaPoint(last.X, series.AreaBaseline));
            points.Add(new AvaloniaPoint(first.X, series.AreaBaseline));
        }

        return points;
    }

    // Fix 6: dash style parameter for polyline stroke.
    // F19: strokeThickness parameter — callers pass the series' persisted StrokeThickness, falling
    // back to DefaultSeriesStrokeThickness (2) only when the series has no explicit override.
    private static void AddPolyline(
        Canvas canvas,
        IReadOnlyList<SeriesPoint> seriesPoints,
        IBrush stroke,
        ChartLineDashStyle? dashStyle = null,
        double strokeThickness = DefaultSeriesStrokeThickness)
    {
        if (seriesPoints.Count < 2)
            return;

        var points = new Points();
        foreach (var p in seriesPoints)
            points.Add(new AvaloniaPoint(p.Position.X, p.Position.Y));

        var polyline = new AvaloniaPolyline
        {
            Stroke = stroke,
            StrokeThickness = strokeThickness,
            StrokeJoin = PenLineJoin.Round,
            Points = points,
        };

        var dashArray = ToAvaloniaStrokeDashArray(dashStyle);
        if (dashArray is not null)
            polyline.StrokeDashArray = dashArray;

        canvas.Children.Add(polyline);
    }

    // Fix 5: marker shapes — honor ChartMarkerStyle to produce non-circle geometries.
    // R91-render-chart-series-format-5-3: per-point overrides (symbol/size/fill/border) from a
    // <c:dPt>'s <c:marker> — read into ChartModel.PointMarkerFormats by
    // XlsxChartSeriesFormatReader.ApplyPointMarkerOverride — take priority over the series-level
    // style/fill/stroke for that one point, matching Excel's Format Data Point > Marker Options. A
    // per-point style override can turn markers on for a single point even when the series itself
    // shows none; a point with no override simply falls back to the series-level style/fill/stroke.
    private void AddMarkers(
        Canvas canvas,
        IReadOnlyList<SeriesPoint> seriesPoints,
        int seriesIndex,
        IBrush fill,
        IBrush stroke,
        ChartMarkerStyle markerStyle = ChartMarkerStyle.Circle)
    {
        var seriesMarkerSize = FindSeriesFormat(seriesIndex)?.MarkerSize;
        foreach (var p in seriesPoints)
        {
            var pointFormat = FindPointMarkerFormat(seriesIndex, p.PointIndex);
            var style = pointFormat?.MarkerStyle ?? markerStyle;
            if (style == ChartMarkerStyle.None)
                continue;

            var pointFill = pointFormat?.NoFill == true
                ? Brushes.Transparent
                : pointFormat?.RawFillXml is { } rawFillXml
                    ? ChartSeriesFillPlanner.Plan(rawFillXml, _theme) is { } fillPlan
                        ? ChartSeriesFillBrush.Build(fillPlan) ?? Brushes.Transparent
                        : Brushes.Transparent
                    : pointFormat?.ResolveFillColor(_theme) is { } fillOverride
                        ? SolidBrush(fillOverride)
                        : fill;
            var pointStroke = pointFormat?.ResolveBorderColor(_theme) is { } borderOverride
                ? SolidBrush(borderOverride)
                : stroke;
            var radius = MarkerRadiusFor(pointFormat?.MarkerSize ?? seriesMarkerSize);

            var cx = p.Position.X;
            var cy = p.Position.Y;
            var control = BuildMarker(style, cx, cy, pointFill, pointStroke, radius);
            if (control is not null)
                canvas.Children.Add(control);
        }
    }

    /// <summary>
    /// Finds the per-point marker override (<see cref="ChartModel.PointMarkerFormats"/>) for a series
    /// index/point index pair, last-match-wins like <see cref="ChartStylePlanner.FindSeriesFormat"/>.
    /// </summary>
    private ChartPointMarkerFormat? FindPointMarkerFormat(int seriesIndex, int pointIndex)
    {
        var formats = _chart.PointMarkerFormats;
        for (var i = formats.Count - 1; i >= 0; i--)
        {
            var format = formats[i];
            if (format.SeriesIndex == seriesIndex && format.PointIndex == pointIndex)
                return format;
        }

        return null;
    }

    /// <summary>
    /// Builds a single marker control at (cx, cy). Returns null for <see cref="ChartMarkerStyle.None"/>.
    /// Circle is an Ellipse; Square is a Rectangle; Diamond/Triangle/X/Plus/Star use a Path.
    /// </summary>
    internal static Control? BuildMarker(ChartMarkerStyle style, double cx, double cy, IBrush fill, IBrush stroke, double radius = MarkerRadius)
    {
        var r = radius;
        switch (style)
        {
            case ChartMarkerStyle.None:
                return null;

            case ChartMarkerStyle.X:
            {
                // "X": two crossing diagonal lines, open (unfilled) path.
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(new AvaloniaPoint(cx - r, cy - r), isFilled: false);
                    ctx.LineTo(new AvaloniaPoint(cx + r, cy + r));
                    ctx.EndFigure(isClosed: false);
                    ctx.BeginFigure(new AvaloniaPoint(cx - r, cy + r), isFilled: false);
                    ctx.LineTo(new AvaloniaPoint(cx + r, cy - r));
                    ctx.EndFigure(isClosed: false);
                }
                return new AvaloniaPath { Data = geo, Stroke = stroke, StrokeThickness = 1.5 };
            }

            case ChartMarkerStyle.Plus:
            {
                // "+": horizontal and vertical lines, open (unfilled) path.
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(new AvaloniaPoint(cx - r, cy), isFilled: false);
                    ctx.LineTo(new AvaloniaPoint(cx + r, cy));
                    ctx.EndFigure(isClosed: false);
                    ctx.BeginFigure(new AvaloniaPoint(cx, cy - r), isFilled: false);
                    ctx.LineTo(new AvaloniaPoint(cx, cy + r));
                    ctx.EndFigure(isClosed: false);
                }
                return new AvaloniaPath { Data = geo, Stroke = stroke, StrokeThickness = 1.5 };
            }

            case ChartMarkerStyle.Star:
            {
                // Asterisk: horizontal + vertical + both diagonals (8-point star), open path.
                var d = r * 0.7071067811865476; // r * cos(45deg): keeps diagonal arm length == r.
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(new AvaloniaPoint(cx - r, cy), isFilled: false);
                    ctx.LineTo(new AvaloniaPoint(cx + r, cy));
                    ctx.EndFigure(isClosed: false);
                    ctx.BeginFigure(new AvaloniaPoint(cx, cy - r), isFilled: false);
                    ctx.LineTo(new AvaloniaPoint(cx, cy + r));
                    ctx.EndFigure(isClosed: false);
                    ctx.BeginFigure(new AvaloniaPoint(cx - d, cy - d), isFilled: false);
                    ctx.LineTo(new AvaloniaPoint(cx + d, cy + d));
                    ctx.EndFigure(isClosed: false);
                    ctx.BeginFigure(new AvaloniaPoint(cx - d, cy + d), isFilled: false);
                    ctx.LineTo(new AvaloniaPoint(cx + d, cy - d));
                    ctx.EndFigure(isClosed: false);
                }
                return new AvaloniaPath { Data = geo, Stroke = stroke, StrokeThickness = 1.5 };
            }

            case ChartMarkerStyle.Dot:
            {
                // Dot: a smaller filled circle than the default Circle marker.
                var dotR = r * 0.45;
                var ellipse = new Ellipse
                {
                    Width = dotR * 2,
                    Height = dotR * 2,
                    Fill = fill,
                    Stroke = stroke,
                    StrokeThickness = 1,
                };
                Canvas.SetLeft(ellipse, cx - dotR);
                Canvas.SetTop(ellipse, cy - dotR);
                return ellipse;
            }

            case ChartMarkerStyle.Dash:
            {
                // Dash: a single horizontal line segment, open (unfilled) path.
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(new AvaloniaPoint(cx - r, cy), isFilled: false);
                    ctx.LineTo(new AvaloniaPoint(cx + r, cy));
                    ctx.EndFigure(isClosed: false);
                }
                return new AvaloniaPath { Data = geo, Stroke = stroke, StrokeThickness = 1.5 };
            }

            case ChartMarkerStyle.Square:
            {
                var rect = new AvaloniaRectangle
                {
                    Width = r * 2,
                    Height = r * 2,
                    Fill = fill,
                    Stroke = stroke,
                    StrokeThickness = 1,
                };
                Canvas.SetLeft(rect, cx - r);
                Canvas.SetTop(rect, cy - r);
                return rect;
            }

            case ChartMarkerStyle.Diamond:
            {
                // Diamond: rotated square — four points at top/right/bottom/left.
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(new AvaloniaPoint(cx, cy - r), isFilled: true);
                    ctx.LineTo(new AvaloniaPoint(cx + r, cy));
                    ctx.LineTo(new AvaloniaPoint(cx, cy + r));
                    ctx.LineTo(new AvaloniaPoint(cx - r, cy));
                    ctx.EndFigure(isClosed: true);
                }
                return new AvaloniaPath { Data = geo, Fill = fill, Stroke = stroke, StrokeThickness = 1 };
            }

            case ChartMarkerStyle.Triangle:
            {
                // Upward-pointing equilateral triangle.
                var h = r * 1.732; // r * sqrt(3) ≈ height of equilateral triangle with half-base r.
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(new AvaloniaPoint(cx, cy - r), isFilled: true);
                    ctx.LineTo(new AvaloniaPoint(cx + r, cy + h / 2));
                    ctx.LineTo(new AvaloniaPoint(cx - r, cy + h / 2));
                    ctx.EndFigure(isClosed: true);
                }
                return new AvaloniaPath { Data = geo, Fill = fill, Stroke = stroke, StrokeThickness = 1 };
            }

            case ChartMarkerStyle.Auto: // Auto uses the automatic/default marker (Circle).
            default: // Circle fallback for Circle and any unrecognized value.
            {
                var ellipse = new Ellipse
                {
                    Width = r * 2,
                    Height = r * 2,
                    Fill = fill,
                    Stroke = stroke,
                    StrokeThickness = 1,
                };
                Canvas.SetLeft(ellipse, cx - r);
                Canvas.SetTop(ellipse, cy - r);
                return ellipse;
            }
        }
    }

    private static Geometry BuildSliceGeometry(LayoutArc arc)
    {
        var geometry = new StreamGeometry();
        using var ctx = geometry.Open();

        var outerStart = Polar(arc.Center, arc.StartAngleDegrees, arc.OuterRadius);
        var outerEnd = Polar(arc.Center, arc.EndAngleDegrees, arc.OuterRadius);
        var isLargeArc = arc.SweepAngleDegrees > 180;
        var outerSize = new Size(arc.OuterRadius, arc.OuterRadius);

        if (arc.InnerRadius > 0)
        {
            // Doughnut: outer arc clockwise, then inner arc counter-clockwise back to the start.
            var innerStart = Polar(arc.Center, arc.StartAngleDegrees, arc.InnerRadius);
            var innerEnd = Polar(arc.Center, arc.EndAngleDegrees, arc.InnerRadius);
            var innerSize = new Size(arc.InnerRadius, arc.InnerRadius);

            ctx.BeginFigure(outerStart, isFilled: true);
            ctx.ArcTo(outerEnd, outerSize, 0, isLargeArc, SweepDirection.Clockwise);
            ctx.LineTo(innerEnd);
            ctx.ArcTo(innerStart, innerSize, 0, isLargeArc, SweepDirection.CounterClockwise);
            ctx.EndFigure(isClosed: true);
        }
        else
        {
            // Pie wedge: center -> outer start -> arc -> back to center.
            ctx.BeginFigure(new AvaloniaPoint(arc.Center.X, arc.Center.Y), isFilled: true);
            ctx.LineTo(outerStart);
            ctx.ArcTo(outerEnd, outerSize, 0, isLargeArc, SweepDirection.Clockwise);
            ctx.EndFigure(isClosed: true);
        }

        return geometry;
    }

    /// <summary>
    /// Maps a polar angle (degrees, clockwise from 12 o'clock — the engine's pie convention) plus a
    /// radius to a pixel point. Mirrors <c>ChartLayoutEngine.PolarToPixel</c>.
    /// </summary>
    private static AvaloniaPoint Polar(LayoutPoint center, double angleDegrees, double radius)
    {
        var radians = Math.PI / 180.0 * angleDegrees;
        return new AvaloniaPoint(
            center.X + (radius * Math.Sin(radians)),
            center.Y - (radius * Math.Cos(radians)));
    }

    // ── Gridlines (Fix 1) ─────────────────────────────────────────────────────

    /// <summary>
    /// Draws major gridlines across the plot area at the axis tick positions.
    /// For a value axis (vertical) the gridlines run horizontally across the plot.
    /// For a category axis (horizontal) they run vertically.
    /// </summary>
    private void RenderGridlines(Canvas canvas, AxisLayout? axis, LayoutRect plot, bool isValueAxis)
    {
        if (axis is null || plot.Width <= 0 || plot.Height <= 0)
            return;

        var horizontal = axis.Side is AxisSide.Bottom or AxisSide.Top;

        // Determine which model gridline settings apply.
        bool showMajor;
        CellColor? majorColor;
        double thickness;
        CellColor? minorColor;

        if (horizontal)
        {
            showMajor = _chart.ShowXAxisMajorGridlines;
            majorColor = _chart.XAxisMajorGridlineColor;
            thickness = Math.Max(0.5, _chart.XAxisGridlineThickness);
            minorColor = _chart.XAxisMinorGridlineColor;
        }
        else
        {
            showMajor = _chart.ShowYAxisMajorGridlines;
            majorColor = _chart.YAxisMajorGridlineColor;
            thickness = Math.Max(0.5, _chart.YAxisGridlineThickness);
            minorColor = _chart.YAxisMinorGridlineColor;
        }

        // R87-render-chart-plot-5-4: minor gridlines are an independent setting from major ones (the
        // WPF renderer draws them via axis.MinorGridlineStyle regardless of the major setting), so
        // draw them here from AxisLayout.MinorTicks before the early-return that gates only the
        // major gridlines below.
        if (axis.MinorTicks is { Count: > 0 } minorTicks)
        {
            IBrush minorBrush = minorColor is { } mnc
                ? SolidBrush(mnc)
                : MinorGridlineBrush;
            var minorThickness = Math.Max(0.25, thickness * 0.75);
            foreach (var tick in minorTicks)
            {
                if (horizontal)
                {
                    canvas.Children.Add(new Line
                    {
                        StartPoint = new AvaloniaPoint(tick.Position, plot.Top),
                        EndPoint = new AvaloniaPoint(tick.Position, plot.Bottom),
                        Stroke = minorBrush,
                        StrokeThickness = minorThickness,
                        StrokeDashArray = DotArray,
                    });
                }
                else
                {
                    canvas.Children.Add(new Line
                    {
                        StartPoint = new AvaloniaPoint(plot.Left, tick.Position),
                        EndPoint = new AvaloniaPoint(plot.Right, tick.Position),
                        Stroke = minorBrush,
                        StrokeThickness = minorThickness,
                        StrokeDashArray = DotArray,
                    });
                }
            }
        }

        if (!showMajor)
            return;

        IBrush gridBrush = majorColor is { } mc
            ? SolidBrush(mc)
            : GridlineBrush;

        foreach (var tick in axis.Ticks)
        {
            if (horizontal)
            {
                // Vertical gridline at this category tick position.
                canvas.Children.Add(new Line
                {
                    StartPoint = new AvaloniaPoint(tick.Position, plot.Top),
                    EndPoint = new AvaloniaPoint(tick.Position, plot.Bottom),
                    Stroke = gridBrush,
                    StrokeThickness = thickness,
                });
            }
            else
            {
                // Horizontal gridline at this value tick position.
                canvas.Children.Add(new Line
                {
                    StartPoint = new AvaloniaPoint(plot.Left, tick.Position),
                    EndPoint = new AvaloniaPoint(plot.Right, tick.Position),
                    Stroke = gridBrush,
                    StrokeThickness = thickness,
                });
            }
        }
    }

    // ── Axes ────────────────────────────────────────────────────────────────

    /// <summary>Length (px) used for minor tick marks -- shorter than <see cref="TickLength"/>, matching the
    /// visual convention that minor ticks are subordinate to major ones (mirrors OxyPlot's smaller
    /// MinorTickSize relative to MajorTickSize on the WPF renderer).</summary>
    private const double MinorTickLength = TickLength * 0.6;

    private void RenderAxis(Canvas canvas, AxisLayout? axis, bool isValueAxis)
    {
        if (axis is null)
            return;

        var horizontal = axis.Side is AxisSide.Bottom or AxisSide.Top;
        // Excel's default axis lines: the category axis a light grey rule, the value axis none (XY charts have
        // two value axes). Ticks keep the grey so a chart that asks for tick marks still gets them.
        var authoredLine = horizontal ? _chart.XAxisLineColor : _chart.YAxisLineColor;
        var drawsAxisLine = authoredLine is not null || (!isValueAxis && _chart.Type is not (ChartType.Scatter or ChartType.Bubble));
        var axisLineBrush = authoredLine is { } lineColor ? SolidBrush(lineColor) : DefaultAxisLineBrush;
        var axisLineThickness = horizontal
            ? PositiveOrDefault(_chart.XAxisLineThickness, 1)
            : PositiveOrDefault(_chart.YAxisLineThickness, 1);
        var labelBrush = horizontal
            ? _chart.ResolveXAxisLabelTextColor(_theme) is { } xLabelColor ? SolidBrush(xLabelColor) : AxisLabelBrush
            : _chart.ResolveYAxisLabelTextColor(_theme) is { } yLabelColor ? SolidBrush(yLabelColor) : AxisLabelBrush;
        var labelFontSize = horizontal
            ? PositiveOrDefault(_chart.XAxisLabelFontSize, AxisLabelFontSize)
            : PositiveOrDefault(_chart.YAxisLabelFontSize, AxisLabelFontSize);
        var showLabels = horizontal ? _chart.ShowXAxisLabels : _chart.ShowYAxisLabels;

        if (!drawsAxisLine)
        {
            // No axis rule to draw.
        }
        else if (horizontal)
            AddLine(canvas, FirstTickPos(axis), axis.LinePosition, LastTickPos(axis), axis.LinePosition,
                axisLineBrush, axisLineThickness);
        else
            AddLine(canvas, axis.LinePosition, FirstTickPos(axis), axis.LinePosition, LastTickPos(axis),
                axisLineBrush, axisLineThickness);

        var labelAngle = axis.LabelAngle;

        // R90-render-chart-axis-titles-5-1: honor the chart's configured major tick-mark type
        // (None/Inside/Outside/Cross) instead of always drawing an outside tick at every position.
        // Keys the X/Y model properties off axis position exactly the way RenderGridlines already
        // does (Bottom/Top -> XAxis*, Left/Right -> YAxis*), and matches the WPF/OxyPlot renderer's
        // ApplyTickAndLabelStyle (ChartRenderer.Axes.cs), which keys off axis.Position the same way.
        var majorTickStyle = horizontal ? _chart.XAxisMajorTickStyle : _chart.YAxisMajorTickStyle;
        var minorTickStyle = horizontal ? _chart.XAxisMinorTickStyle : _chart.YAxisMinorTickStyle;

        foreach (var tick in axis.Ticks)
        {
            // R90-render-chart-axis-titles-5-2: AxisTick.DrawTickMark is false for the category ticks
            // Excel's "Interval between tick marks" (<c:tickMarkSkip>) thins out. Label thinning
            // ("Interval between labels") arrives as an empty tick.Label, which needs no gate here.
            if (tick.DrawTickMark)
                RenderTickMark(canvas, axis, horizontal, tick.Position, majorTickStyle, TickLength, axisLineBrush);

            if (showLabels && horizontal)
            {
                AddTickLabel(canvas, tick.Label, tick.Position, axis.LinePosition + TickLength + 1,
                    centerHorizontally: true, angle: labelAngle, fontSize: labelFontSize, foreground: labelBrush);
            }
            else if (showLabels)
            {
                if (axis.Side == AxisSide.Right)
                    AddTickLabel(canvas, tick.Label, axis.LinePosition + TickLength + 1, tick.Position,
                        centerHorizontally: false, rightAligned: false, angle: labelAngle,
                        fontSize: labelFontSize, foreground: labelBrush);
                else
                    AddTickLabel(canvas, tick.Label, axis.LinePosition - TickLength - 1, tick.Position,
                        centerHorizontally: false, angle: labelAngle,
                        fontSize: labelFontSize, foreground: labelBrush);
            }
        }

        // R90-render-chart-axis-titles-5-1: minor tick marks. Shared layout supplies positions when
        // either minor gridlines or minor ticks are requested, including logarithmic-axis subdivisions.
        // Keep tick rendering independent of the minor-gridline visibility setting.
        if (axis.MinorTicks is { Count: > 0 } minorTicks)
        {
            foreach (var tick in minorTicks)
                RenderTickMark(canvas, axis, horizontal, tick.Position, minorTickStyle, MinorTickLength, axisLineBrush);
        }
    }

    /// <summary>
    /// Draws a single tick mark at <paramref name="tickPos"/> along <paramref name="axis"/>, oriented
    /// per <paramref name="style"/>: None draws nothing, Outside extends away from the plot area (the
    /// prior unconditional behavior), Inside extends toward the plot area, and Cross extends both ways.
    /// </summary>
    private static void RenderTickMark(
        Canvas canvas,
        AxisLayout axis,
        bool horizontal,
        double tickPos,
        ChartAxisTickStyle style,
        double length,
        IBrush stroke)
    {
        var (outerLen, innerLen) = style switch
        {
            ChartAxisTickStyle.None => (0.0, 0.0),
            ChartAxisTickStyle.Inside => (0.0, length),
            ChartAxisTickStyle.Cross => (length, length),
            _ => (length, 0.0), // Outside (default)
        };

        if (outerLen <= 0 && innerLen <= 0)
            return;

        if (horizontal)
        {
            // Bottom axis: outward (away from the plot area above it) is +Y. Top axis: outward is -Y.
            var sign = axis.Side == AxisSide.Top ? -1 : 1;
            AddLine(canvas, tickPos, axis.LinePosition - sign * innerLen, tickPos,
                axis.LinePosition + sign * outerLen, stroke);
        }
        else
        {
            // Right axis: outward (away from the plot area to its left) is +X. Left axis: outward is -X.
            var sign = axis.Side == AxisSide.Right ? 1 : -1;
            AddLine(canvas, axis.LinePosition - sign * innerLen, tickPos,
                axis.LinePosition + sign * outerLen, tickPos, stroke);
        }
    }

    // Fix 2: Axis title rendering.
    private void RenderAxisTitle(Canvas canvas, AxisLayout? axis, LayoutRect plot, bool isSecondary = false)
    {
        if (axis is null || string.IsNullOrWhiteSpace(axis.Title))
            return;

        var fontSize = _chart.AxisTitleFontSize > 0 ? _chart.AxisTitleFontSize : AxisTitleFontSize;
        IBrush foreground = _chart.ResolveAxisTitleTextColor(_theme) is { } titleColor
            ? SolidBrush(titleColor)
            : AxisLabelBrush;

        var horizontal = axis.Side is AxisSide.Bottom or AxisSide.Top;

        if (horizontal)
        {
            // X axis title: centered below the tick labels (below the axis line + ticks + labels).
            var tb = new TextBlock
            {
                Text = axis.Title,
                FontSize = fontSize,
                FontWeight = FontWeight.SemiBold,
                Foreground = foreground,
                TextAlignment = TextAlignment.Center,
            };
            tb.Measure(Size.Infinity);
            var labelW = tb.DesiredSize.Width > 0 ? tb.DesiredSize.Width : 60;
            var centerX = (plot.Left + plot.Right) / 2;
            // Place below the axis line + tick (TickLength) + label height (~14) + 2px gap.
            var top = axis.LinePosition + TickLength + 14 + 2;
            var left = centerX - labelW / 2;
            if (!isSecondary &&
                ChartManualLayoutGeometry.TryResolveOrigin(_chart.XAxisTitleLayout, _canvasWidth, _canvasHeight, new LayoutPoint(left, top), out var manualX))
            {
                var movedX = ChartManualLayoutGeometry.ClampInside(
                    new LayoutRect(manualX.X, manualX.Y, labelW, tb.DesiredSize.Height), _canvasWidth, _canvasHeight);
                left = movedX.Left;
                top = movedX.Top;
            }

            Canvas.SetLeft(tb, left);
            Canvas.SetTop(tb, top);
            canvas.Children.Add(tb);
        }
        else
        {
            // Y axis title: rotated 90° counter-clockwise, centered along the plot height.
            var tb = new TextBlock
            {
                Text = axis.Title,
                FontSize = fontSize,
                FontWeight = FontWeight.SemiBold,
                Foreground = foreground,
                TextAlignment = TextAlignment.Center,
                RenderTransformOrigin = RelativePoint.TopLeft,
            };
            tb.Measure(Size.Infinity);
            var textW = tb.DesiredSize.Width > 0 ? tb.DesiredSize.Width : 60;
            var textH = tb.DesiredSize.Height > 0 ? tb.DesiredSize.Height : fontSize + 4;
            var centerY = (plot.Top + plot.Bottom) / 2;

            if (axis.Side == AxisSide.Right)
            {
                // Right axis title: rotated 90° clockwise, to the right of the right axis.
                tb.RenderTransform = new RotateTransform(90);
                // A 90 degree clockwise turn about the top-left corner extends the text box to the LEFT of its anchor
                // by the text height, so the anchor sits a text height beyond the labels (else it overprints them).
                Canvas.SetLeft(tb, axis.LinePosition + TickLength + 18 + textH);
                Canvas.SetTop(tb, centerY - textW / 2);
            }
            else
            {
                // Left axis title: rotated 90° counter-clockwise (upward reading).
                tb.RenderTransform = new RotateTransform(-90);
                // After -90° rotation the text's left edge becomes its top, so offset accordingly.
                var leftX = axis.LinePosition - TickLength - 18 - textH;
                var topY = centerY + textW / 2;
                if (!isSecondary &&
                    ChartManualLayoutGeometry.TryResolveOrigin(_chart.YAxisTitleLayout, _canvasWidth, _canvasHeight, new LayoutPoint(leftX, topY - textW), out var manualY))
                {
                    var movedY = ChartManualLayoutGeometry.ClampInside(
                        new LayoutRect(manualY.X, manualY.Y, textH, textW), _canvasWidth, _canvasHeight);
                    leftX = movedY.Left;
                    topY = movedY.Top + textW;
                }

                Canvas.SetLeft(tb, leftX);
                Canvas.SetTop(tb, topY);
            }
            canvas.Children.Add(tb);
        }
    }

    private static double FirstTickPos(AxisLayout axis)
    {
        var min = double.PositiveInfinity;
        foreach (var tick in axis.Ticks)
            min = Math.Min(min, tick.Position);
        return double.IsInfinity(min) ? axis.LinePosition : min;
    }

    private static double LastTickPos(AxisLayout axis)
    {
        var max = double.NegativeInfinity;
        foreach (var tick in axis.Ticks)
            max = Math.Max(max, tick.Position);
        return double.IsInfinity(max) ? axis.LinePosition : max;
    }

    private static void AddTickLabel(
        Canvas canvas,
        string text,
        double x,
        double y,
        bool centerHorizontally,
        bool rightAligned = true,
        double angle = 0,
        double fontSize = AxisLabelFontSize,
        IBrush? foreground = null)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var label = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            Foreground = foreground ?? AxisLabelBrush,
        };

        label.Measure(Size.Infinity);
        var w = label.DesiredSize.Width > 0 ? label.DesiredSize.Width : 40;
        var h = label.DesiredSize.Height > 0 ? label.DesiredSize.Height : fontSize + 4;

        if (Math.Abs(angle) < 0.5)
        {
            // No rotation — fast path (matches existing behaviour exactly).
            if (centerHorizontally)
            {
                label.TextAlignment = TextAlignment.Center;
                Canvas.SetLeft(label, x - w / 2);
                Canvas.SetTop(label, y);
            }
            else
            {
                Canvas.SetLeft(label, rightAligned ? x - w : x);
                Canvas.SetTop(label, y - h / 2);
            }
        }
        else
        {
            // Rotated label: anchor the rotation at the label's top-center (horizontal axis) or
            // right-center (vertical axis), matching the source renderer's pivot convention.
            // The label's Canvas position is its unrotated top-left; the transform rotates in place
            // around the chosen anchor offset within the element.
            label.RenderTransformOrigin = RelativePoint.TopLeft;
            label.RenderTransform = new RotateTransform(angle);

            if (centerHorizontally)
            {
                // Horizontal axis (bottom/top): pivot at the label's top-center so it fans out
                // below the axis tick mark regardless of the rotation direction.
                double pivotX = w / 2;   // offset from top-left to top-center
                double pivotY = 0;
                label.RenderTransformOrigin = new RelativePoint(pivotX / w, pivotY / h, RelativeUnit.Absolute);
                Canvas.SetLeft(label, x - pivotX);
                Canvas.SetTop(label, y);
            }
            else
            {
                // Vertical axis: pivot at the right-center of the label (the point closest to the axis).
                double pivotX = rightAligned ? w : 0;
                double pivotY = h / 2;
                label.RenderTransformOrigin = new RelativePoint(pivotX / w, pivotY / h, RelativeUnit.Absolute);
                Canvas.SetLeft(label, rightAligned ? x - w : x);
                Canvas.SetTop(label, y - h / 2);
            }
        }

        canvas.Children.Add(label);
    }

    private static void AddLine(
        Canvas canvas,
        double x1,
        double y1,
        double x2,
        double y2,
        IBrush? stroke = null,
        double thickness = 1)
    {
        canvas.Children.Add(new Line
        {
            StartPoint = new AvaloniaPoint(x1, y1),
            EndPoint = new AvaloniaPoint(x2, y2),
            Stroke = stroke ?? AxisBrush,
            StrokeThickness = PositiveOrDefault(thickness, 1),
        });
    }

    private static double PositiveOrDefault(double value, double fallback) =>
        double.IsFinite(value) && value > 0 ? value : fallback;

    // ── Legend ──────────────────────────────────────────────────────────────

    private void RenderLegend(Canvas canvas, LegendLayout legend)
    {
        if (legend.Position == ChartLegendPosition.None || legend.Entries.Count == 0)
            return;

        // Legend background + border (when set).
        var legendBounds = legend.Bounds;
        if (legendBounds.Width > 0 && legendBounds.Height > 0)
        {
            IBrush? legendFill = _chart.ResolveLegendFillColor(_theme) is { } lFill
                ? SolidBrush(lFill)
                : null;
            IBrush? legendBorder = _chart.ResolveLegendBorderColor(_theme) is { } lBorder
                ? SolidBrush(lBorder)
                : null;
            double legendBorderThickness = _chart.LegendBorderThickness;

            if (legendFill is not null || (legendBorder is not null && legendBorderThickness > 0))
            {
                var bg = new AvaloniaRectangle
                {
                    Width = legendBounds.Width,
                    Height = legendBounds.Height,
                    Fill = legendFill ?? Brushes.Transparent,
                    Stroke = legendBorder,
                    StrokeThickness = legendBorder is not null ? legendBorderThickness : 0,
                };
                Canvas.SetLeft(bg, legendBounds.Left);
                Canvas.SetTop(bg, legendBounds.Top);
                canvas.Children.Add(bg);
            }
        }

        var fontSize = _chart.LegendFontSize > 0 ? _chart.LegendFontSize : DefaultLegendFontSize;
        IBrush legendTextBrush = _chart.ResolveLegendTextColor(_theme) is { } lTextColor
            ? SolidBrush(lTextColor)
            : AxisLabelBrush;

        var isPie = _chart.Type is ModelChartType.Pie or ModelChartType.ThreeDPie or ModelChartType.Doughnut;
        foreach (var entry in legend.Entries)
        {
            // CE2: When the series has NoFill, its legend swatch must also be transparent so the
            // legend doesn't show a solid colored rectangle for an invisible helper/spacer series.
            // Mirroring RenderBars which honors NoFill via Brushes.Transparent.
            if (entry.IsTrendline)
            {
                // Trendline rows show a short stroke in the trendline's own colour/dash, like Excel.
                var trendStyle = entry.TrendlineStyle ?? _chart;
                var trendLine = new global::Avalonia.Controls.Shapes.Line
                {
                    StartPoint = new AvaloniaPoint(entry.SwatchRect.Left, entry.SwatchRect.Top + (entry.SwatchRect.Height / 2)),
                    EndPoint = new AvaloniaPoint(entry.SwatchRect.Right, entry.SwatchRect.Top + (entry.SwatchRect.Height / 2)),
                    Stroke = trendStyle.ResolveTrendlineColor(_theme) is { } legendTrendColor
                        ? SolidBrush(legendTrendColor)
                        : TrendlineBrush,
                    StrokeThickness = trendStyle.TrendlineThickness > 0 ? trendStyle.TrendlineThickness : 1.5,
                };
                if (ToAvaloniaStrokeDashArray(trendStyle.TrendlineDashStyle) is { } legendDash)
                    trendLine.StrokeDashArray = legendDash;
                canvas.Children.Add(trendLine);
                AddLegendLabel(canvas, entry, fontSize, legendTextBrush);
                continue;
            }

            if (entry.HideSwatch)
            {
                AddLegendLabel(canvas, entry, fontSize, legendTextBrush);
                continue;
            }

            var entryFormat = isPie || entry.WaterfallKind is not null ? null : FindSeriesFormat(entry.SeriesIndex);
            var complexSeriesFill = !isPie && entry.WaterfallKind is null && _chart.VaryColorsByPoint != true &&
                entryFormat?.NoFill != true &&
                ChartSeriesFillPlanner.Plan(entryFormat?.RawFillXml, _theme) is { } legendFillPlan
                    ? ChartSeriesFillBrush.Build(legendFillPlan)
                    : null;
            IBrush swatchFill = entry.WaterfallKind is { } legendWaterfallKind
                ? SolidBrush(ChartRenderPolicyPlanner.ResolveWaterfallBarColor(legendWaterfallKind, ThemePalette))
                : entryFormat?.NoFill == true
                    ? Brushes.Transparent
                    : complexSeriesFill ?? (isPie ? PaletteFill(entry.SeriesIndex) : SeriesFill(entry.SeriesIndex));

            var swatch = new AvaloniaRectangle
            {
                Width = Math.Max(1, entry.SwatchRect.Width),
                Height = Math.Max(1, entry.SwatchRect.Height),
                Fill = swatchFill,
            };
            Canvas.SetLeft(swatch, entry.SwatchRect.Left);
            Canvas.SetTop(swatch, entry.SwatchRect.Top);
            canvas.Children.Add(swatch);

            AddLegendLabel(canvas, entry, fontSize, legendTextBrush);
        }
    }

    private static void AddLegendLabel(Canvas canvas, LegendEntry entry, double fontSize, IBrush legendTextBrush)
    {
        if (string.IsNullOrEmpty(entry.Label))
            return;

        var label = new TextBlock
        {
            Text = entry.Label,
            FontSize = fontSize,
            Foreground = legendTextBrush,
            VerticalAlignment = AvaloniaVerticalAlignment.Center,
        };
        Canvas.SetLeft(label, entry.LabelRect.Left);
        Canvas.SetTop(label, entry.LabelRect.Top);
        canvas.Children.Add(label);
    }

    // ── Surface / heatmap cells ──────────────────────────────────────────────

    private void RenderSurfaceWalls(Canvas canvas, ChartLayout layout)
    {
        foreach (var wall in layout.SurfaceWalls)
        {
            var format = wall.Kind switch
            {
                SurfaceWallKind.Floor => _chart.FloorFormat,
                SurfaceWallKind.Side => _chart.SideWallFormat,
                SurfaceWallKind.Back => _chart.BackWallFormat,
                _ => null,
            };
            if (format is null)
                continue;

            var fillColor = format.FillThemeColor?.Resolve(_theme) ?? format.FillColor;
            var borderColor = format.BorderThemeColor?.Resolve(_theme) ?? format.BorderColor;
            var polygon = new AvaloniaPolygon
            {
                Fill = fillColor is { } fill ? SolidBrush(fill) : Brushes.Transparent,
                Stroke = borderColor is { } border ? SolidBrush(border) : null,
                StrokeThickness = borderColor is not null ? Math.Max(0, format.BorderThickness ?? 1) : 0,
                Points = new Points
                {
                    Project(wall.A),
                    Project(wall.B),
                    Project(wall.C),
                    Project(wall.D),
                },
            };
            canvas.Children.Add(polygon);

            AvaloniaPoint Project(LayoutPoint point) => new(
                layout.PlotArea.Left + point.X * layout.PlotArea.Width,
                layout.PlotArea.Top + point.Y * layout.PlotArea.Height);
        }
    }

    private void RenderSurfaceGridLines(Canvas canvas, ChartLayout layout)
    {
        var categoryColor = _chart.XAxisMajorGridlineColor ?? new CellColor(0xDC, 0xDC, 0xDC);
        var valueColor = _chart.YAxisMajorGridlineColor ?? new CellColor(0xDC, 0xDC, 0xDC);
        AddSurfaceLines(canvas, layout.SurfaceCategoryGridLines, layout.PlotArea, SolidBrush(categoryColor), _chart.XAxisGridlineThickness);
        AddSurfaceLines(canvas, layout.SurfaceValueGridLines, layout.PlotArea, SolidBrush(valueColor), _chart.YAxisGridlineThickness);
    }

    private static void RenderSurfaceAxisLines(Canvas canvas, ChartLayout layout) =>
        AddSurfaceLines(canvas, layout.SurfaceAxisLines, layout.PlotArea, AxisBrush, 1);

    private static void AddSurfaceLines(
        Canvas canvas,
        IReadOnlyList<SurfaceLineSegment> segments,
        LayoutRect plotArea,
        IBrush stroke,
        double thickness)
    {
        if (thickness <= 0)
            return;

        foreach (var segment in segments)
        {
            canvas.Children.Add(new Line
            {
                StartPoint = new AvaloniaPoint(plotArea.Left + segment.Start.X * plotArea.Width, plotArea.Top + segment.Start.Y * plotArea.Height),
                EndPoint = new AvaloniaPoint(plotArea.Left + segment.End.X * plotArea.Width, plotArea.Top + segment.End.Y * plotArea.Height),
                Stroke = stroke,
                StrokeThickness = thickness,
            });
        }
    }

    private static void RenderSurfaceAxisLabels(Canvas canvas, ChartLayout layout)
    {
        if (layout.SurfaceSeriesAxisLabels.Count == 0 &&
            layout.SurfaceCategoryAxisLabels.Count == 0 &&
            layout.SurfaceValueAxisLabels.Count == 0)
            return;

        foreach (var axisLabel in layout.SurfaceCategoryAxisLabels
                     .Concat(layout.SurfaceValueAxisLabels)
                     .Concat(layout.SurfaceSeriesAxisLabels))
        {
            var label = new TextBlock
            {
                Text = axisLabel.Text,
                FontSize = AxisLabelFontSize,
                Foreground = AxisLabelBrush,
                TextAlignment = TextAlignment.Center,
                VerticalAlignment = AvaloniaVerticalAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
            };
            label.Measure(Size.Infinity);
            var width = label.DesiredSize.Width;
            var height = label.DesiredSize.Height;
            var x = layout.PlotArea.Left + axisLabel.Position.X * layout.PlotArea.Width;
            var y = layout.PlotArea.Top + axisLabel.Position.Y * layout.PlotArea.Height;
            Canvas.SetLeft(label, x - width / 2);
            Canvas.SetTop(label, y - height / 2);
            canvas.Children.Add(label);
        }
    }

    private static void RenderSurfaceCells(Canvas canvas, SeriesLayout series, LayoutRect plotArea)
    {
        foreach (var facet in series.SurfaceFacets)
        {
            var polygon = new AvaloniaPolygon
            {
                Fill = SolidBrush(facet.FillColor),
                Stroke = SolidBrush(0x88, 0x88, 0x88),
                StrokeThickness = 0.5,
                Points = new Points
                {
                    new(plotArea.Left + facet.A.X * plotArea.Width, plotArea.Top + facet.A.Y * plotArea.Height),
                    new(plotArea.Left + facet.B.X * plotArea.Width, plotArea.Top + facet.B.Y * plotArea.Height),
                    new(plotArea.Left + facet.C.X * plotArea.Width, plotArea.Top + facet.C.Y * plotArea.Height),
                    new(plotArea.Left + facet.D.X * plotArea.Width, plotArea.Top + facet.D.Y * plotArea.Height),
                }
            };
            canvas.Children.Add(polygon);
        }

        foreach (var cell in series.SurfaceCells)
        {
            if (cell.Rect.Width <= 0 || cell.Rect.Height <= 0)
                continue;

            var rect = new AvaloniaRectangle
            {
                Width  = cell.Rect.Width,
                Height = cell.Rect.Height,
                Fill   = SolidBrush(cell.FillColor),
                Stroke = null,
            };
            Canvas.SetLeft(rect, cell.Rect.Left);
            Canvas.SetTop(rect, cell.Rect.Top);
            canvas.Children.Add(rect);
        }
    }

    // ── Data labels ───────────────────────────────────────────────────────────

    private void RenderDataLabels(Canvas canvas, IReadOnlyList<DataLabelBox> labels, LayoutRect plotArea)
    {
        if (labels.Count == 0)
            return;

        foreach (var box in labels)
        {
            if (!_chart.ShowDataLabelsOverMaximum && IsOutsideValueAxis(box.DataPointAnchor, plotArea))
                continue;

            if (string.IsNullOrEmpty(box.Text) && !box.ShowLegendKey)
                continue;

            var pointFormat = _chart.PointDataLabelFormats.LastOrDefault(format =>
                format.SeriesIndex == box.SeriesIndex && format.PointIndex == box.PointIndex);
            var seriesFormat = _chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == box.SeriesIndex);
            var fontSize = pointFormat?.FontSize ?? seriesFormat?.FontSize ?? _chart.DataLabelFontSize;
            if (!(fontSize > 0))
                fontSize = DefaultDataLabelFontSize;
            IBrush textBrush = pointFormat?.ResolveTextColor(_theme) is { } pointTextColor
                ? SolidBrush(pointTextColor)
                : seriesFormat?.ResolveTextColor(_theme) is { } seriesTextColor
                    ? SolidBrush(seriesTextColor)
                    : _chart.ResolveDataLabelTextColor(_theme) is { } dlTextColor
                        ? SolidBrush(dlTextColor)
                        : DefaultDataLabelBrush;

            // Resolve optional fill/border from the most specific authored label scope.
            var fillColor = pointFormat?.ResolveFillColor(_theme)
                ?? seriesFormat?.ResolveFillColor(_theme)
                ?? _chart.ResolveDataLabelFillColor(_theme);
            var borderColor = pointFormat?.ResolveBorderColor(_theme)
                ?? seriesFormat?.ResolveBorderColor(_theme)
                ?? _chart.ResolveDataLabelBorderColor(_theme);
            IBrush? dlFill = fillColor is { } resolvedFill ? SolidBrush(resolvedFill) : null;
            IBrush? dlBorder = borderColor is { } resolvedBorder ? SolidBrush(resolvedBorder) : null;
            var dlBorderThickness = pointFormat?.BorderThickness
                ?? seriesFormat?.BorderThickness
                ?? (_chart.DataLabelBorderThickness > 0
                    ? _chart.DataLabelBorderThickness
                    : _chart.ShowDataLabelCallouts ? _chart.DataLabelLeaderLineThickness : 0);
            var labelPadding = _chart.ShowDataLabelCallouts
                ? 4.0
                : _chart.Type == ChartType.Sunburst ? 0.0 : 2.0;
            var calloutBorder = _chart.ResolveDataLabelLeaderLineColor(_theme) ?? new CellColor(0x80, 0x80, 0x80);
            dlBorder ??= _chart.ShowDataLabelCallouts ? SolidBrush(calloutBorder) : null;
            dlFill ??= _chart.ShowDataLabelCallouts ? SolidBrush(0xFF, 0xFF, 0xFF, 235) : null;

            var legendKeyWidth = box.ShowLegendKey ? 12.0 : 0.0;
            if (box.ShowLegendKey)
            {
                var isPieSlice = _chart.Type is ChartType.Pie or ChartType.ThreeDPie or ChartType.Doughnut;
                var lineLike = _chart.Type is ChartType.Line or ChartType.Scatter or ChartType.Bubble or ChartType.Radar or ChartType.Stock or ChartType.ThreeDLine
                    || ChartRenderPolicyPlanner.IsComboLineSeries(_chart, box.SeriesIndex)
                    || ChartRenderPolicyPlanner.IsComboScatterSeries(_chart, box.SeriesIndex);
                var legendKey = isPieSlice
                    ? PieSliceFill(box.SeriesIndex, box.PointIndex)
                    : lineLike ? SeriesStroke(box.SeriesIndex) : SeriesFill(box.SeriesIndex);
                var key = new AvaloniaRectangle
                {
                    Width = 6,
                    Height = 6,
                    Fill = legendKey,
                    Stroke = legendKey,
                    StrokeThickness = 0.5,
                };
                Canvas.SetLeft(key, box.Bounds.Left + 2);
                Canvas.SetTop(key, box.Bounds.Top + Math.Max(0, (box.Bounds.Height - 6) / 2));
                canvas.Children.Add(key);
            }

            // Draw label background box when fill or border is set.
            if (dlFill is not null || (dlBorder is not null && dlBorderThickness > 0))
            {
                var backgroundBounds = new LayoutRect(
                    box.Bounds.Left - labelPadding,
                    box.Bounds.Top - labelPadding,
                    box.Bounds.Width + labelPadding * 2,
                    box.Bounds.Height + labelPadding * 2);
                var bg = new AvaloniaRectangle
                {
                    Width = Math.Max(1, backgroundBounds.Width),
                    Height = Math.Max(1, backgroundBounds.Height),
                    Fill = dlFill ?? Brushes.Transparent,
                    Stroke = dlBorder,
                    StrokeThickness = dlBorder is not null ? dlBorderThickness : 0,
                };
                Canvas.SetLeft(bg, backgroundBounds.Left);
                Canvas.SetTop(bg, backgroundBounds.Top);
                canvas.Children.Add(bg);
            }

            if (!string.IsNullOrEmpty(box.Text))
            {
                var label = new TextBlock
                {
                    Text = box.RichTextRuns is { Count: > 0 } ? null : box.Text,
                    FontSize = fontSize,
                    Foreground = textBrush,
                    TextAlignment = TextAlignment.Center,
                    Width = Math.Max(0, box.Bounds.Width - legendKeyWidth),
                };
                if (Math.Abs(_chart.DataLabelAngle) > 0.001)
                {
                    label.RenderTransformOrigin = RelativePoint.Center;
                    label.RenderTransform = new RotateTransform(_chart.DataLabelAngle);
                }

                if (box.RichTextRuns is { Count: > 0 } richRuns)
                {
                    foreach (var richRun in richRuns)
                    {
                        var runFontSize = richRun.FontSize ?? fontSize;
                        if (richRun.Baseline is > 0 or < 0)
                            runFontSize *= 0.67;
                        var run = new Run(richRun.Text)
                        {
                            FontSize = runFontSize,
                            FontWeight = richRun.Bold == true ? FontWeight.Bold : FontWeight.Normal,
                            FontStyle = richRun.Italic == true ? FontStyle.Italic : FontStyle.Normal,
                            Foreground = (richRun.Color ?? richRun.ThemeColor?.Resolve(_theme)) is { } color
                                ? SolidBrush(
                                    color.R,
                                    color.G,
                                    color.B,
                                    (byte)Math.Clamp(Math.Round((richRun.ColorOpacity ?? 1) * 255), 0, 255))
                                : textBrush,
                            BaselineAlignment = richRun.Baseline switch
                            {
                                > 0 => BaselineAlignment.Superscript,
                                < 0 => BaselineAlignment.Subscript,
                                _ => BaselineAlignment.Baseline,
                            },
                        };
                        if (richRun.FontName is { Length: > 0 } fontName)
                            run.FontFamily = new FontFamily(fontName);

                        if (richRun.Underline == true || richRun.Strikethrough == true)
                        {
                            var decorations = new TextDecorationCollection();
                            if (richRun.Underline == true)
                                decorations.Add(new TextDecoration { Location = TextDecorationLocation.Underline });
                            if (richRun.Strikethrough == true)
                                decorations.Add(new TextDecoration { Location = TextDecorationLocation.Strikethrough });
                            run.TextDecorations = decorations;
                        }

                        label.Inlines!.Add(run);
                    }
                }
                Canvas.SetLeft(label, box.Bounds.Left + legendKeyWidth);
                Canvas.SetTop(label, box.Bounds.Top);
                canvas.Children.Add(label);
            }
        }
    }

    private bool IsOutsideValueAxis(LayoutPoint? dataPoint, LayoutRect plotArea)
    {
        if (dataPoint is not { } point || _chart.Type is
            ChartType.ThreeDBar or ChartType.ThreeDColumn or ChartType.ThreeDArea or ChartType.ThreeDLine or
            ChartType.ThreeDSurface or ChartType.ThreeDPie or ChartType.Pie or ChartType.Doughnut or
            ChartType.Treemap or ChartType.Sunburst or ChartType.Funnel or ChartType.Map or ChartType.Surface)
        {
            return false;
        }

        var outsideX = point.X < plotArea.Left || point.X > plotArea.Right;
        var outsideY = point.Y < plotArea.Top || point.Y > plotArea.Bottom;
        return _chart.Type switch
        {
            ChartType.Bar or ChartType.StackedBar or ChartType.PercentStackedBar => outsideX,
            ChartType.Scatter or ChartType.Bubble => outsideX || outsideY,
            _ => outsideY,
        };
    }

    // ── Colors ──────────────────────────────────────────────────────────────

    private IBrush SeriesFill(int seriesIndex, byte alpha = 0xFF)
    {
        var format = FindSeriesFormat(seriesIndex);
        if (format?.NoFill == true)
            return Brushes.Transparent;

        if (format?.RawFillXml is { } rawFillXml)
        {
            var fillPlan = ChartSeriesFillPlanner.Plan(rawFillXml, _theme);
            return fillPlan is not null
                ? ChartSeriesFillBrush.Build(fillPlan, alpha / (double)byte.MaxValue) ?? Brushes.Transparent
                : Brushes.Transparent;
        }

        var color = ChartStylePlanner.ResolveSeriesPaint(_chart, seriesIndex, _theme, ThemePalette).FillColor;
        return SolidBrush(color.R, color.G, color.B, alpha);
    }

    private IBrush? BuildPointFillBrush(ChartPointFillFormat? format)
    {
        if (format is null || format.NoFill)
            return null;

        if (ChartSeriesFillPlanner.Plan(format.RawFillXml, _theme) is { } fillPlan &&
            ChartSeriesFillBrush.Build(fillPlan) is { } complexFill)
        {
            return complexFill;
        }

        return format.ResolveFillColor(_theme) is { } color
            ? SolidBrush(color)
            : null;
    }

    private IBrush SeriesStroke(int seriesIndex)
    {
        var color = ChartStylePlanner.ResolveSeriesPaint(_chart, seriesIndex, _theme, ThemePalette).StrokeColor;
        return SolidBrush(color.R, color.G, color.B);
    }

    private IBrush PaletteFill(int index) => SolidBrush(ThemePaletteColor(index));

    private IBrush SunburstPaletteFill(int index, int depth, int ringCount)
    {
        var color = ThemePaletteColor(index);
        if (ringCount <= 1 || depth <= 0)
            return SolidBrush(color);

        var tint = Math.Min(0.55, depth * 0.16);
        return SolidBrush(new CellColor(
            (byte)Math.Round(color.R + (255 - color.R) * tint),
            (byte)Math.Round(color.G + (255 - color.G) * tint),
            (byte)Math.Round(color.B + (255 - color.B) * tint)));
    }

    private IBrush PieSliceFill(int seriesIndex, int pointIndex)
    {
        var format = ChartStylePlanner.FindPointFillFormat(_chart, seriesIndex, pointIndex);
        if (format?.NoFill == true)
            return Brushes.Transparent;
        if (format?.RawFillXml is not null)
            return BuildPointFillBrush(format) ?? Brushes.Transparent;
        return BuildPointFillBrush(format) ?? PaletteFill(pointIndex);
    }

    private ChartSeriesFormat? FindSeriesFormat(int seriesIndex) =>
        ChartStylePlanner.FindSeriesFormat(_chart, seriesIndex);

    /// <summary>
    /// Returns a color from the theme-derived Excel series palette. The palette is built once per
    /// renderer instance from Accent1–6 × five tint rounds (30 entries), mirroring the WPF
    /// ChartRenderer.BuildExcelSeriesPalette algorithm. Index wraps within the palette.
    /// </summary>
    private CellColor ThemePaletteColor(int index)
    {
        return ChartStylePlanner.GetPaletteColor(ThemePalette, index);
    }

    /// <summary>
    /// Builds a 30-entry palette: Accent1–6 base colors (tint 0), then four more tint rounds
    /// (+0.4, -0.25, +0.6, -0.5), exactly as WPF's BuildExcelSeriesPalette.
    /// </summary>
    internal static CellColor[] BuildThemePalette(WorkbookTheme theme) =>
        ChartStylePlanner.BuildExcelSeriesPalette(theme);

    private IReadOnlyList<CellColor> ThemePalette => _themePalette ??= BuildThemePalette(_theme);

    // ── Dash style helpers (Fix 6) ───────────────────────────────────────────

    /// <summary>
    /// Returns an Avalonia StrokeDashArray for the given dash style, or null for solid (no dash array needed).
    /// Values are in stroke-thickness units (Avalonia convention).
    /// </summary>
    internal static AvaloniaList<double>? ToAvaloniaStrokeDashArray(ChartLineDashStyle? dashStyle) =>
        dashStyle switch
        {
            ChartLineDashStyle.Dash => DashArray,
            ChartLineDashStyle.Dot => DotArray,
            _ => null, // Solid or null → no dash array
        };

    private static IBrush SolidBrush(CellColor color) => SolidBrush(color.R, color.G, color.B);

    private static IBrush SolidBrush(byte r, byte g, byte b, byte a = 0xFF) =>
        new ImmutableSolidColorBrush(Color.FromArgb(a, r, g, b));
}
