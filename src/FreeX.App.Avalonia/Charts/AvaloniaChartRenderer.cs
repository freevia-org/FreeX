using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Free.Shared.Drawing;
using Free.Shared.Shell.Avalonia;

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
    private const double MarkerRadius = ChartMarkerSizing.DefaultSizePoints * 2.0 / 3.0;

    /// <summary>
    /// Radius (DIP) of a marker whose Excel size (<c>&lt;c:marker&gt;&lt;c:size&gt;</c>, points) is
    /// <paramref name="markerSizePoints"/>: Excel's size is the marker's diameter in points and a point is
    /// 4/3 DIP, so size 5 (the default) is a 6.67 DIP wide marker. Match WPF's 1–30 point clamp.
    /// </summary>
    internal static double MarkerRadiusFor(double? markerSizePoints) =>
        ChartMarkerSizing.RadiusInDips(markerSizePoints);
    private const double AxisLabelFontSize = 10;
    private const double DefaultDataLabelFontSize = 10;
    private const double TickLength = 4;

    // F19: fallback stroke thickness for Line/Radar series when the series has no explicit
    // ChartSeriesFormat.StrokeThickness override — matches the renderer's prior hardcoded value.
    private const double DefaultSeriesStrokeThickness = 2;
    private const double TrendlineAnnotationFontSize = 10;

    internal static readonly FontFamily ChartUiFontFamily =
        AvaloniaCompactDialogChrome.ResolveUiFontFamily("Segoe UI, Arial, Helvetica Neue, Helvetica, sans-serif");

    private static readonly IBrush AxisBrush = SolidBrush(0x59, 0x59, 0x59);
    private static readonly IBrush DefaultAxisLineBrush = SolidBrush(0xD9, 0xD9, 0xD9);
    private static readonly IBrush RadarGridBrush = SolidBrush(0x40, 0, 0, 0);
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

    // The plot rectangle of the layout being painted ("to max" column shapes run up to its edge).
    private LayoutRect _plotArea;
    private LayoutPoint? _threeDBarDepth;
    private AxisScale? _categoryAxisScale;
    private AxisScale? _stockPriceScale;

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
    public Canvas Render(ChartLayout layout, double width, double height) =>
        Render(layout, width, height, dataTable: null);

    internal Canvas Render(
        ChartLayout layout,
        double width,
        double height,
        AvaloniaChartDataTablePlan? dataTable)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _canvasWidth = Math.Max(1, width);
        _canvasHeight = Math.Max(1, height);
        _plotArea = layout.PlotArea;
        _threeDBarDepth = _chart.Type is ModelChartType.ThreeDColumn or ModelChartType.ThreeDBar
            ? ChartBarShapeGeometry.ResolveChartDepth(layout, _chart.Type == ModelChartType.ThreeDBar, _chart.ThreeDView)
            : null;
        _categoryAxisScale = layout.CategoryAxis?.Scale;
        _stockPriceScale = layout.SecondaryValueAxis?.Scale ?? layout.ValueAxis?.Scale;

        // Resolve chart-area fill (canvas background).
        // R44-meta-1: "No Fill" is an explicit user choice distinct from "nothing set" -- paint
        // nothing (transparent) instead of falling back to the opaque default white background.
        IBrush canvasBackground = _chart.IsChartAreaFillSuppressed
            ? Brushes.Transparent
            : _chart.ResolveChartAreaFillColor(_theme) is { } chartFill
                ? SolidBrush(chartFill)
                : SolidBrush(0xFF, 0xFF, 0xFF);

        var canvas = new Canvas
        {
            Width = Math.Max(1, width),
            Height = Math.Max(1, height),
            Background = canvasBackground,
            ClipToBounds = true,
            IsHitTestVisible = false,
        };
        // Chart text is printed/exported content: draw it with grayscale antialiasing so its
        // glyph colors match the PDF and the macOS host instead of picking up subpixel (LCD)
        // color fringes that differ by platform and dilute thin, colored labels.
        TextOptions.SetTextRenderingMode(canvas, TextRenderingMode.Antialias);

        var isPie = layout.Series.Any(s => s.Kind == SeriesGeometryKind.PieSlices);
        // Surface charts draw their own walls/plot border (SurfacePrimitiveRole.Wall).
        if (!isPie && !SurfaceChartPlanner.IsSurface(layout.Type))
            AddPlotBackground(canvas, layout.PlotArea);

        // Fix 1: Gridlines — draw before axes so the axis line draws on top.
        RenderGridlines(canvas, layout.ValueAxis, layout.PlotArea, isValueAxis: true);
        RenderGridlines(canvas, layout.CategoryAxis, layout.PlotArea, isValueAxis: false);

        RenderAxis(canvas, layout.ValueAxis, isValueAxis: true);
        RenderAxis(canvas, layout.CategoryAxis, isValueAxis: false);

        // Fix 3: Secondary axis — render right-side axis when present.
        // CE1: Do NOT draw gridlines for the secondary value axis — only the primary value axis
        // paints major gridlines, matching WPF (AddSecondaryAxisIfRequested sets MajorGridlineStyle=None)
        // and Excel default. The secondary axis still draws its ticks, labels, and axis line.
        if (layout.SecondaryValueAxis is not null)
        {
            RenderAxis(canvas, layout.SecondaryValueAxis, isValueAxis: true, isSecondary: true);
        }

        // Fix 2: Axis titles — render after axes so they don't overlap tick labels awkwardly.
        var titleBelowTable = dataTable is null ? null : AvaloniaChartDataTablePlan.FindAutomaticBottomTitle(_chart, layout);
        if (!ReferenceEquals(layout.ValueAxis, titleBelowTable))
            RenderAxisTitle(canvas, layout.ValueAxis, layout.PlotArea);
        if (!ReferenceEquals(layout.CategoryAxis, titleBelowTable))
            RenderAxisTitle(canvas, layout.CategoryAxis, layout.PlotArea, categoryAxis: true);
        if (layout.SecondaryValueAxis is not null && !ReferenceEquals(layout.SecondaryValueAxis, titleBelowTable))
            RenderAxisTitle(canvas, layout.SecondaryValueAxis, layout.PlotArea, isSecondary: true);

        var isTreemap = layout.Type == ModelChartType.Treemap;
        // Excel only applies "Vary colors by point" (c:varyColors) to bar/column charts when there
        // is exactly one plotted series (see ChartStylePlanner.ResolveVaryColorsPointFill) — count
        // the actual bar/column series in this layout (combo line/scatter overlays are laid out
        // with a different Kind and so are correctly excluded).
        var barSeriesCount = layout.Series.Count(s => s.Kind is SeriesGeometryKind.Columns or SeriesGeometryKind.Bars);
        if (layout.Radar is { } radar)
            RenderRadarGrid(canvas, radar);
        // Paint combo overlays after the underlying stack, regardless of XML series order.
        foreach (var series in layout.Series.OrderBy(s =>
                     ChartRenderPolicyPlanner.IsComboScatterSeries(_chart, s.SeriesIndex) ||
                     ChartRenderPolicyPlanner.IsComboLineSeries(_chart, s.SeriesIndex) ? 1 : 0))
            RenderSeries(canvas, series, isTreemap ? layout.DataLabels : [], barSeriesCount);

        if (layout.StackedSeriesLines.Count > 0)
        {
            var lineInkStart = canvas.Children.Count;
            RenderSeriesLineConnectors(canvas, layout.StackedSeriesLines);
            ClipPlotInk(canvas, lineInkStart);
        }

        var deviationInkStart = canvas.Children.Count;
        foreach (var bar in layout.DeviationBars)
        {
            var color = (bar.IsRising ? _chart.UpBarFillThemeColor : _chart.DownBarFillThemeColor)
                ?.Resolve(_theme) ?? bar.FillColor;
            var rect = new AvaloniaRectangle
            {
                Width = bar.Rect.Width,
                Height = bar.Rect.Height,
                Fill = SolidBrush(color),
            };
            Canvas.SetLeft(rect, bar.Rect.Left);
            Canvas.SetTop(rect, bar.Rect.Top);
            canvas.Children.Add(rect);
        }

        ClipPlotInk(canvas, deviationInkStart);

        // Trendlines overlay the complete plot, including later opaque series.
        foreach (var series in layout.Series)
        {
            if (series.Trendline is { Points.Count: >= 2 } trendline)
                RenderTrendline(canvas, trendline, series.SeriesIndex);
            foreach (var additional in series.AdditionalTrendlines)
                RenderTrendline(canvas, additional, series.SeriesIndex);
        }

        // Whiskers overlay all series, including later stacked or overlapping bars.
        var errorInkStart = canvas.Children.Count;
        foreach (var series in layout.Series)
        {
            if (series.ErrorBars is { Whiskers.Count: > 0 } errorBars)
                RenderErrorBars(canvas, errorBars);
            foreach (var additional in series.AdditionalErrorBars)
                RenderErrorBars(canvas, additional);
        }

        ClipPlotInk(canvas, errorInkStart);

        RenderLegend(canvas, layout.Legend, layout.Series);
        RenderFreeLabels(canvas, layout.FreeLabels);
        // Treemap labels are rendered inline with white text inside RenderTreemapTiles.
        if (!isTreemap)
            RenderDataLabels(canvas, layout.DataLabels, layout.Series, layout.PlotArea);

        // Draw the object outline over plot content, while keeping manually positioned titles above it.
        AddChartAreaBorder(canvas, width, height);

        // Chart title -- drawn last so a title dragged over the plot area (manual layout) stays on top
        // of the plot background, gridlines and series like Excel, instead of disappearing behind them.
        // Constrained to the space reserved above layout.PlotArea so a large title font (or a small
        // chart box) never overlaps the plot/top axis (see AddChartTitle).
        if (!string.IsNullOrWhiteSpace(_chart.Title))
            AddChartTitle(canvas, width, layout.PlotArea.Top);

        dataTable?.Render(canvas, (index, bounds) => RenderDataTableLegendKey(canvas, index, bounds, layout.Series));
        if (dataTable is not null && titleBelowTable is not null)
            RenderAxisTitle(canvas, titleBelowTable, layout.PlotArea,
                isSecondary: ReferenceEquals(titleBelowTable, layout.SecondaryValueAxis),
                categoryAxis: ReferenceEquals(titleBelowTable, layout.CategoryAxis),
                positionOverride: dataTable.Top + dataTable.Height + 2);

        return canvas;
    }

    private void RenderDataTableLegendKey(Canvas canvas, int index, LayoutRect bounds, IReadOnlyList<SeriesLayout> series)
    {
        if (index >= 0)
        {
            var key = ChartDataLabelLegendKeyPlanner.Resolve(_chart, index, -1, series, _theme, ThemePalette);
            if (key.IsSymbol)
            {
                var symbol = new Canvas { Width = bounds.Width, Height = bounds.Height, ClipToBounds = true };
                Canvas.SetLeft(symbol, bounds.Left);
                Canvas.SetTop(symbol, bounds.Top);
                canvas.Children.Add(symbol);
                var centerY = bounds.Height / 2;
                if (key.DrawLine)
                    symbol.Children.Add(new Line
                    {
                        StartPoint = new AvaloniaPoint(0, centerY),
                        EndPoint = new AvaloniaPoint(bounds.Width, centerY),
                        Stroke = SolidBrush(key.Stroke, AlphaByte(key.StrokeOpacity, 255)),
                        StrokeThickness = Math.Min(bounds.Height / 2, key.StrokeWidth),
                        StrokeDashArray = ToAvaloniaStrokeDashArray(key.Dash)
                    });
                var radius = Math.Min(bounds.Width / 2, MarkerRadiusFor(key.MarkerSize));
                var marker = BuildMarker(key.Marker, radius, radius,
                    SolidBrush(key.MarkerFill, AlphaByte(key.MarkerFillOpacity, 255)),
                    SolidBrush(key.MarkerStroke, AlphaByte(key.MarkerStrokeOpacity, 255)),
                    radius, key.MarkerStrokeWidth);
                if (marker is not null)
                {
                    Canvas.SetLeft(marker, bounds.Width / 2 - radius);
                    Canvas.SetTop(marker, centerY - radius);
                    symbol.Children.Add(marker);
                }
                return;
            }
            if (key.Fill is not { } fill)
                return;
            AddKeyRectangle(SolidBrush(fill, AlphaByte(key.FillOpacity, 255)));
            return;
        }

        AddKeyRectangle(index == ChartDataTableLegendKeyPlanner.StockVolume ? PaletteFill(0) : SolidBrush(0x59, 0x59, 0x59));

        void AddKeyRectangle(IBrush fill) => canvas.Children.Add(new AvaloniaRectangle
        {
            Width = bounds.Width, Height = bounds.Height, Fill = fill, IsHitTestVisible = false
        }.Place(bounds.Left, bounds.Top));
    }

    // ── Chart-area border ────────────────────────────────────────────────────

    private void AddChartAreaBorder(Canvas canvas, double width, double height)
    {
        // R44-meta-1: "No Line" is an explicit user choice -- draw no border at all.
        if (_chart.IsChartAreaLineSuppressed)
            return;

        var borderColor = _chart.ResolveChartAreaBorderColor(_theme) ?? new CellColor(166, 166, 166);
        var thickness = _chart.ChartAreaBorderThickness is { } value && double.IsFinite(value) && value > 0
            ? value
            : 1;
        thickness = Math.Min(thickness, Math.Min(Math.Max(1, width), Math.Max(1, height)));

        var rect = new AvaloniaRectangle
        {
            Width = Math.Max(0, width - thickness),
            Height = Math.Max(0, height - thickness),
            Fill = Brushes.Transparent,
            Stroke = SolidBrush(borderColor),
            StrokeThickness = thickness,
        };
        Canvas.SetLeft(rect, thickness / 2);
        Canvas.SetTop(rect, thickness / 2);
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
        IBrush foreground = (_chart.ResolveChartTitleTextColor(_theme) ?? _chart.ResolveChartDefaultTextColor(_theme)) is { } titleColor
            ? SolidBrush(titleColor)
            : SolidBrush(0x26, 0x26, 0x26);

        const double topMargin = 4;

        var runs = ChartAxisTitleRuns.Read(_chart.TitleVerbatimXml, title, _theme);
        TextBlock CreateTitle(double size)
        {
            var block = new TextBlock
            {
                Text = runs is null ? title : null,
                FontFamily = ChartUiFontFamily,
                FontSize = size,
                FontWeight = _chart.ChartTitleBold == false ? FontWeight.Normal : FontWeight.Bold,
                Foreground = foreground,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Center,
                TextWrapping = TextWrapping.NoWrap,
            };
            if (runs is not null)
                ChartAxisTitleRunRenderer.Apply(block, runs, size / fontSize);
            return block;
        }
        var tb = CreateTitle(fontSize);

        // Measure so we can center it properly even without layout pass.
        // Measure the natural no-wrap width as well as height. Measuring against the canvas width
        // can hide an overlong title in DesiredSize, leaving the text to paint outside the chart
        // frame on small charts. Keep a small inset on both sides, then shrink proportionally if
        // either the reserved title height or the available chart width is the limiting dimension.
        tb.Measure(Size.Infinity);
        var measuredWidth = tb.DesiredSize.Width;
        var measuredHeight = tb.DesiredSize.Height > 0 ? tb.DesiredSize.Height : fontSize + 4;

        // A manually positioned title can occupy the chart body, including over the plot.
        var maxTitleHeight = Math.Max(0, (_chart.TitleOverlay || ChartManualLayoutGeometry.HasVerticalPosition(_chart.TitleLayout)
            ? _canvasHeight : availableHeight) - topMargin);
        var maxTitleWidth = Math.Max(0, canvasWidth - (topMargin * 2));
        if (ChartTitleLayoutGeometry.HasSize(_chart.TitleLayout) && canvasWidth > 0 && _canvasHeight > 0)
        {
            var box = ChartTitleLayoutGeometry.Resolve(_chart.TitleLayout!, canvasWidth, _canvasHeight,
                Math.Min(measuredWidth, maxTitleWidth), Math.Min(measuredHeight, _canvasHeight), topMargin);
            maxTitleWidth = Math.Min(maxTitleWidth, box.Width);
            maxTitleHeight = Math.Min(maxTitleHeight, box.Height);
        }
        var fittedFontSize = ChartTitleFit.ResolveFittingFontSize(
            fontSize, measuredWidth, maxTitleWidth, measuredHeight, maxTitleHeight);
        if (fittedFontSize < fontSize)
        {
            // This TextBlock is measured while detached; changing FontSize can leave Avalonia's
            // detached measure cache at the original size. Create the fitted block afresh so its
            // DesiredSize and the position used below reflect the smaller font.
            tb = CreateTitle(fittedFontSize);
            tb.Measure(Size.Infinity);
        }

        // The six-point readability floor can still leave exceptionally long titles wider than a
        // thumbnail chart. Keep the rendered title within its frame and expose that the remaining
        // tail was omitted instead of centering clipped text beyond both edges.
        if (tb.DesiredSize.Width > maxTitleWidth + 0.5)
        {
            tb.Width = maxTitleWidth;
            tb.TextTrimming = TextTrimming.CharacterEllipsis;
            tb.Measure(new Size(maxTitleWidth, double.PositiveInfinity));
        }

        var labelWidth = tb.DesiredSize.Width > 0 ? tb.DesiredSize.Width : canvasWidth * 0.8;

        var titleLeft = (canvasWidth - labelWidth) / 2;
        var titleTop = topMargin;
        if (ChartTitleLayoutGeometry.HasSize(_chart.TitleLayout) && canvasWidth > 0 && _canvasHeight > 0)
        {
            var box = ChartTitleLayoutGeometry.Resolve(_chart.TitleLayout!, canvasWidth, _canvasHeight,
                Math.Min(labelWidth, maxTitleWidth), tb.DesiredSize.Height, topMargin);
            titleLeft = box.Left;
            titleTop = box.Top;
            if (_chart.TitleLayout!.Width is { } w && double.IsFinite(w) && w > 0)
            {
                tb.Width = box.Width;
                tb.TextTrimming = TextTrimming.CharacterEllipsis;
                tb.ClipToBounds = true;
            }
            if (_chart.TitleLayout.Height is { } h && double.IsFinite(h) && h > 0)
            {
                tb.Height = box.Height;
                tb.Padding = new Thickness(0, Math.Max(0, (box.Height - tb.DesiredSize.Height) / 2), 0, 0);
                tb.ClipToBounds = true;
            }
        }
        else if (ChartManualLayoutGeometry.TryResolveOrigin(_chart.TitleLayout, canvasWidth, _canvasHeight, new LayoutPoint(titleLeft, titleTop), out var manualTitle))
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
        IBrush fill = _chart.IsPlotAreaFillSuppressed
            ? Brushes.Transparent
            : _chart.ResolvePlotAreaFillColor(_theme) is { } plotFill
                ? SolidBrush(plotFill)
                : DefaultPlotBackground;

        var suppressBorder = ChartStylePlanner.IsPlotAreaBorderSuppressed(_chart);
        IBrush borderBrush = suppressBorder
            ? Brushes.Transparent
            : _chart.ResolvePlotAreaBorderColor(_theme) is { } plotBorder
                ? SolidBrush(plotBorder)
                : DefaultPlotBorderBrush;

        double borderThickness = suppressBorder ? 0 : _chart.PlotAreaBorderThickness;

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

    private void RenderSeries(Canvas canvas, SeriesLayout series, IReadOnlyList<DataLabelBox> extraLabels, int barSeriesCount = 0)
    {
        var inkStart = canvas.Children.Count;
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
                RenderStock(canvas, series);
                break;
            case SeriesGeometryKind.BoxWhiskers:
                RenderBoxWhiskers(canvas, series);
                break;
            case SeriesGeometryKind.TreemapTiles:
                RenderTreemapTiles(canvas, series, extraLabels);
                break;
            case SeriesGeometryKind.SurfaceCells:
                RenderSurfaceCells(canvas, series);
                break;
            case SeriesGeometryKind.SurfacePolygons:
                RenderSurfacePrimitives(canvas, series);
                break;
        }

        ClipPlotInk(canvas, inkStart);
    }

    // Keep ink in its original parent and paint order. Geometry is already expressed in chart
    // coordinates; positioned rectangles/markers need the plot clip translated into local space.
    // Do not clamp data points: an out-of-range segment can still cross the visible plot.
    private void ClipPlotInk(Canvas canvas, int firstChild)
    {
        if (!ChartPlotClipPolicy.ShouldClip(_chart.Type))
            return;

        for (var index = firstChild; index < canvas.Children.Count; index++)
        {
            var child = canvas.Children[index];
            var left = Canvas.GetLeft(child);
            var top = Canvas.GetTop(child);
            child.Clip = new RectangleGeometry(new Rect(
                _plotArea.Left - (double.IsFinite(left) ? left : 0),
                _plotArea.Top - (double.IsFinite(top) ? top : 0),
                Math.Max(0, _plotArea.Width),
                Math.Max(0, _plotArea.Height)));
        }
    }

    private void RenderBars(Canvas canvas, SeriesLayout series, int barSeriesCount = 0)
    {
        // Fix 7: NoFill / NoLine — transparent helper/invisible bars.
        var isBoxPlot = _chart.Type == ModelChartType.BoxAndWhisker;
        var isFunnel = _chart.Type == ModelChartType.Funnel;
        var isParetoBars = _chart.Type == ModelChartType.Pareto && series.SeriesIndex != -1;
        var paint = isBoxPlot
            ? new ChartBarPaint(new CellColor(0x5B, 0x9B, 0xD5), new CellColor(0x1F, 0x49, 0x7D), 1.5)
            : isFunnel
                ? new ChartBarPaint(ThemePaletteColor(0), new CellColor(0xFF, 0xFF, 0xFF), 1.5)
            : isParetoBars
                ? new ChartBarPaint(new CellColor(0x44, 0x72, 0xC4), null, 0)
            : series.IsStockVolumeSeries
                ? new ChartBarPaint(ThemePaletteColor(0), null, 0)
                : ChartStylePlanner.ResolveBarPaint(_chart, series.SeriesIndex, _theme, ThemePalette);
        var stroke = paint.StrokeColor is { } strokeColor
            ? isBoxPlot || isFunnel ? SolidBrush(strokeColor) : SeriesStroke(series.SeriesIndex)
            : null;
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

        var funnelPaletteIndex = 0;
        foreach (var bar in series.Bars)
        {
            var funnelPointIndex = funnelPaletteIndex++;
            if (isFunnel ? bar.Rect.Width <= 0 || bar.Rect.Height <= 0 : bar.Rect.Width <= 0 && bar.Rect.Height <= 0)
                continue;

            // Per-bar fill override: an explicit per-point <c:dPt> fill or (for a single-series
            // chart) "Vary colors by point" takes priority over the series-level fill; waterfall's
            // increase/decrease/total coloring also arrives via FillColorOverride.
            var varyColorsFill = series.IsStockVolumeSeries
                ? null
                : ChartStylePlanner.ResolveVaryColorsPointFill(
                    _chart, series.SeriesIndex, bar.PointIndex, barSeriesCount, _theme, ThemePalette);
            CellColor? waterfallColor = bar.WaterfallKind is { } waterfallKind
                ? ChartRenderPolicyPlanner.ResolveWaterfallBarColor(waterfallKind, ThemePalette)
                : null;
            // Excel's inverted negative fill takes precedence over point and palette colors.
            var invertNegative = !isBoxPlot && !isFunnel && !isParetoBars && !series.IsStockVolumeSeries &&
                                 waterfallColor is null && bar.Value < 0 &&
                                 FindSeriesFormat(series.SeriesIndex) is { InvertIfNegative: true, NoFill: false };
            CellColor? barColor = invertNegative
                ? new CellColor(0xFF, 0xFF, 0xFF)
                : isParetoBars
                ? new CellColor(0x44, 0x72, 0xC4)
                : isFunnel
                ? ThemePaletteColor(funnelPointIndex)
                : series.IsStockVolumeSeries
                ? ThemePaletteColor(0)
                : (waterfallColor
                ?? bar.FillColorOverride
                ?? varyColorsFill
                ?? paint.FillColor);
            var usesSeriesFill = !isBoxPlot && !series.IsStockVolumeSeries && waterfallColor is null &&
                                 bar.FillColorOverride is null && varyColorsFill is null;
            var pointFillAlpha = ChartStylePlanner.FindPointFillFormat(_chart, series.SeriesIndex, bar.PointIndex)?.FillAlpha;
            var fillAlpha = invertNegative ? byte.MaxValue
                : isFunnel
                ? (byte)210
                : isParetoBars ? byte.MaxValue
                : usesSeriesFill
                    ? ResolveSeriesFillAlpha(series.SeriesIndex, byte.MaxValue)
                    : AlphaByte(pointFillAlpha, byte.MaxValue);
            IBrush barFill = barColor is { } resolvedColor
                ? SolidBrush(resolvedColor, fillAlpha)
                : Brushes.Transparent;

            // Cylinder / cone / pyramid columns replace the box (front face plus facets) entirely.
            var horizontal = _chart.Type == ModelChartType.ThreeDBar;
            var depth = ChartBarShapeGeometry.ResolveBarDepth(_threeDBarDepth, horizontal, bar.Value);
            var shape = isThreeD ? _chart.ResolveBarShape(series.SeriesIndex) : ChartBarShape.Box;
            if (shape != ChartBarShape.Box)
            {
                var faces = ChartBarShapeGeometry.BuildPixelFaces(
                    shape, horizontal, bar.Rect, bar.Value, _plotArea, _threeDBarDepth);
                if (barColor is { } shapeFill)
                {
                    foreach (var face in faces)
                    {
                        var faceColor = ChartBarShapeGeometry.Shade(shapeFill, face.Shade);
                        canvas.Children.Add(new AvaloniaPolygon
                        {
                            Points = face.Points.Select(p => new AvaloniaPoint(p.X, p.Y)).ToList(),
                            Fill = SolidBrush(faceColor, fillAlpha),
                            Stroke = SolidBrush(faceColor, fillAlpha),
                            StrokeThickness = 0.5,
                        });
                    }
                }
                var (outline, thickness) = PointOutline(series.SeriesIndex, bar.PointIndex, stroke, barStrokeThickness);
                var seriesFormat = FindSeriesFormat(series.SeriesIndex);
                var pointFormat = ChartStylePlanner.FindPointFillFormat(_chart, series.SeriesIndex, bar.PointIndex);
                var hasAuthoredOutline = seriesFormat?.ResolveStrokeColor(_theme) is not null ||
                    seriesFormat?.StrokeThickness is not null || pointFormat?.ResolveStrokeColor(_theme) is not null ||
                    pointFormat?.StrokeThickness is not null;
                var silhouette = ChartBarShapeGeometry.Outline(faces);
                if (hasAuthoredOutline && outline is not null && thickness > 0 && silhouette.Count >= 3)
                    canvas.Children.Add(new AvaloniaPolygon
                    {
                        Points = silhouette.Select(p => new AvaloniaPoint(p.X, p.Y)).ToList(),
                        Stroke = outline,
                        StrokeThickness = thickness,
                        StrokeDashArray = ToAvaloniaStrokeDashArray(seriesFormat?.DashStyle)
                    });

                continue;
            }

            // The shared layout deliberately preserves the ordinary front-face rectangle geometry.
            // Paint only the Office-style depth facets here, in the host that owns pixel geometry,
            // so WPF/Avalonia retain identical values, axes, and hit targets.
            if (isThreeD && barColor is { } threeDFill)
                AddThreeDSideFacet(canvas, bar.Rect, threeDFill, fillAlpha, depth);

            var (pointStroke, pointThickness) = PointOutline(series.SeriesIndex, bar.PointIndex, stroke, barStrokeThickness);
            var rect = new AvaloniaRectangle
            {
                Width = Math.Max(1, bar.Rect.Width),
                Height = Math.Max(1, bar.Rect.Height),
                Fill = barFill,
                Stroke = pointStroke,
                StrokeThickness = pointThickness,
            };
            Canvas.SetLeft(rect, bar.Rect.Left);
            Canvas.SetTop(rect, bar.Rect.Top);
            canvas.Children.Add(rect);

            if (isThreeD && barColor is { } topFill)
                AddThreeDTopFacet(canvas, bar.Rect, topFill, fillAlpha, depth);
        }

        // Waterfall connector lines are the Excel "Series Lines" option and are off by default.
        if (_chart.ShowSeriesLines && series.WaterfallConnectors.Count > 0)
            RenderSeriesLineConnectors(canvas, series.WaterfallConnectors);
    }

    private void AddThreeDSideFacet(Canvas canvas, LayoutRect rect, CellColor fill, byte alpha, LayoutPoint? depth)
    {
        var (side, _) = depth is { } d ? ChartBarShapeGeometry.BuildBoxPixelFacets(rect, d) : ChartBarShapeGeometry.BuildBoxPixelFacets(rect);
        canvas.Children.Add(CreateThreeDFacet(side.Select(p => new AvaloniaPoint(p.X, p.Y)),
            ChartBarShapeGeometry.ShadePixelFacet(fill, 0.66), alpha));
    }

    private void AddThreeDTopFacet(Canvas canvas, LayoutRect rect, CellColor fill, byte alpha, LayoutPoint? depth)
    {
        var (_, top) = depth is { } d ? ChartBarShapeGeometry.BuildBoxPixelFacets(rect, d) : ChartBarShapeGeometry.BuildBoxPixelFacets(rect);
        canvas.Children.Add(CreateThreeDFacet(top.Select(p => new AvaloniaPoint(p.X, p.Y)),
            ChartBarShapeGeometry.ShadePixelFacet(fill, 0.82), alpha));
    }

    private static AvaloniaPolygon CreateThreeDFacet(IEnumerable<AvaloniaPoint> points, CellColor fill, byte alpha) =>
        new()
        {
            Points = points.ToList(),
            Fill = SolidBrush(fill, alpha),
            Stroke = SolidBrush(ChartBarShapeGeometry.ShadePixelFacet(fill, 0.8), alpha),
            StrokeThickness = 0.5,
        };

    private void RenderSeriesLineConnectors(
        Canvas canvas,
        IReadOnlyList<(LayoutPoint Left, LayoutPoint Right)> connectors)
    {
        var (color, thickness, dashStyle) = ChartStylePlanner.ResolveSeriesLineStroke(_chart, _theme);
        var stroke = SolidBrush(color);
        var dashArray = ToAvaloniaStrokeDashArray(dashStyle);
        foreach (var (left, right) in connectors)
        {
            var line = new global::Avalonia.Controls.Shapes.Line
            {
                StartPoint = new AvaloniaPoint(left.X, left.Y),
                EndPoint   = new AvaloniaPoint(right.X, right.Y),
                Stroke = stroke,
                StrokeThickness = thickness,
            };
            if (dashArray is not null)
                line.StrokeDashArray = dashArray;
            canvas.Children.Add(line);
        }
    }

    private void RenderLine(Canvas canvas, SeriesLayout series)
    {
        if (_chart.Type == ModelChartType.Pareto && series.SeriesIndex == -1)
        {
            var paretoStroke = SolidBrush(0xFF, 0x45, 0x00);
            AddSeriesLine(canvas, series, paretoStroke, dashStyle: null, strokeThickness: 2);
            foreach (var point in series.Points)
            {
                var marker = BuildMarker(
                    ChartMarkerStyle.Circle,
                    point.Position.X,
                    point.Position.Y,
                    paretoStroke,
                    paretoStroke,
                    radius: 4);
                if (marker is Shape shape)
                    shape.StrokeThickness = 2;
                if (marker is not null)
                    canvas.Children.Add(marker);
            }
            return;
        }

        var format = FindSeriesFormat(series.SeriesIndex);
        var stroke = SeriesStroke(series.SeriesIndex);
        // Fix 6: Line dash style.
        var dashStyle = format?.DashStyle;
        // Fix 5: Marker shapes. Line series show no markers by default (matches WPF/OxyPlot's
        // MarkerType.None default and Excel's plain Line chart), only when explicitly requested.
        var markerStyle = format?.MarkerStyle ?? ChartMarkerStyle.None;
        // F19: honor the series' persisted StrokeThickness, falling back to 2 only when unset.
        var strokeThickness = format?.StrokeThickness ?? DefaultSeriesStrokeThickness;
        if (format?.NoLine != true && stroke is ISolidColorBrush solid)
        {
            var c = solid.Color;
            var fill = new SolidColorBrush(Color.FromArgb(c.A, (byte)(c.R * 0.8), (byte)(c.G * 0.8), (byte)(c.B * 0.8)));
            foreach (var ribbon in ThreeDLineProjection.Ribbons(series))
            {
                var points = new Points();
                foreach (var point in ribbon)
                    points.Add(new AvaloniaPoint(point.X, point.Y));
                canvas.Children.Add(new AvaloniaPolygon { Points = points, Fill = fill });
            }
        }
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
        // OxyPlot's AreaSeries.ActualFill defaults to alpha 100. Keep the Avalonia area and
        // stacked-area default visually consistent with the WPF renderer; an authored FillAlpha
        // still takes precedence through SeriesFill's ResolveSeriesFillAlpha path.
        var fill = format?.NoFill == true ? Brushes.Transparent : SeriesFill(series.SeriesIndex, alpha: 0x64);
        var stroke = format?.NoLine == true ? null : SeriesStroke(series.SeriesIndex);
        var strokeThickness = stroke is null ? 0 : format?.StrokeThickness ?? DefaultSeriesStrokeThickness;
        var dashArray = ToAvaloniaStrokeDashArray(format?.DashStyle);

        if (format?.NoFill != true && fill is ISolidColorBrush solid)
        {
            var c = solid.Color;
            foreach (var face in ThreeDAreaProjection.Faces(series))
            {
                var shade = face.EndFace ? 0.66 : 0.85;
                canvas.Children.Add(new AvaloniaPolygon
                {
                    Fill = new SolidColorBrush(Color.FromArgb(c.A, (byte)(c.R * shade), (byte)(c.G * shade), (byte)(c.B * shade))),
                    Points = new Points(face.Points.Select(p => new AvaloniaPoint(p.X, p.Y)))
                });
            }
        }

        AvaloniaPolygon AreaPolygon(Points points)
        {
            var polygon = new AvaloniaPolygon
            {
                Fill = fill,
                Stroke = stroke,
                StrokeThickness = strokeThickness,
                Points = points,
            };
            if (stroke is not null && dashArray is not null)
                polygon.StrokeDashArray = dashArray;
            return polygon;
        }

        if (series.BaselinePoints.Count > 0)
        {
            // Close each finite band against its matching baseline, preserving gaps on log axes.
            bool Valid(int index)
            {
                if (index >= series.BaselinePoints.Count) return false;
                var top = series.Points[index].Position;
                var bottom = series.BaselinePoints[index].Position;
                return double.IsFinite(top.X) && double.IsFinite(top.Y) &&
                    double.IsFinite(bottom.X) && double.IsFinite(bottom.Y);
            }
            var start = 0;
            while (start < series.Points.Count)
            {
                while (start < series.Points.Count && !Valid(start)) start++;
                var end = start;
                while (end < series.Points.Count && Valid(end)) end++;
                if (end - start >= 2)
                {
                    var points = new Points();
                    for (var i = start; i < end; i++)
                    {
                        var p = series.Points[i].Position;
                        points.Add(new AvaloniaPoint(p.X, p.Y));
                    }
                    for (var i = end - 1; i >= start; i--)
                    {
                        var p = series.BaselinePoints[i].Position;
                        points.Add(new AvaloniaPoint(p.X, p.Y));
                    }
                    canvas.Children.Add(AreaPolygon(points));
                }
                start = end + 1;
            }
        }
        else
        {
            // Avalonia Polygon cannot represent a NaN break. Split plain areas into finite runs,
            // closing each run to the value-axis baseline so a blank cell leaves a real gap instead
            // of invalidating the whole polygon or connecting across the gap.
            foreach (var run in FiniteRuns(series.Points))
            {
                if (run.Count < 2)
                    continue;

                var points = new Points();
                foreach (var point in run)
                    points.Add(new AvaloniaPoint(point.Position.X, point.Position.Y));
                points.Add(new AvaloniaPoint(run[^1].Position.X, series.AreaBaseline));
                points.Add(new AvaloniaPoint(run[0].Position.X, series.AreaBaseline));
                canvas.Children.Add(AreaPolygon(points));
            }
        }
        // Area series show no markers by default (matches WPF/OxyPlot's AreaSeries default and Excel).
        AddMarkers(canvas, series.Points, series.SeriesIndex, SeriesFill(series.SeriesIndex), SeriesStroke(series.SeriesIndex), format?.MarkerStyle ?? ChartMarkerStyle.None);
    }

    private void RenderScatter(Canvas canvas, SeriesLayout series)
    {
        if (_chart.Type == ModelChartType.BoxAndWhisker && series.SeriesIndex == -3)
        {
            var fill = SolidBrush(0x5B, 0x9B, 0xD5);
            var outlierStroke = SolidBrush(0x1F, 0x49, 0x7D);
            foreach (var point in series.Points)
            {
                var marker = BuildMarker(
                    ChartMarkerStyle.Circle,
                    point.Position.X,
                    point.Position.Y,
                    fill,
                    outlierStroke,
                    MarkerRadiusFor(2));
                if (marker is Shape shape)
                    shape.StrokeThickness = 1.5;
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
            format?.MarkerStyle ?? ChartMarkerStyle.Circle,
            defaultMarkerStrokeThickness: 1);
    }

    private void RenderPie(Canvas canvas, SeriesLayout series)
    {
        var format = FindSeriesFormat(series.SeriesIndex);
        IBrush? stroke = format?.NoLine == true
            ? null
            : format?.ResolveStrokeColor(_theme) is not null
                ? SeriesStroke(series.SeriesIndex)
                : SolidBrush(0xFF, 0xFF, 0xFF);
        var strokeThickness = format?.StrokeThickness ?? (_chart.Type == ModelChartType.Sunburst ? 1.5 : 1);
        // Paint the front walls before the top faces so adjoining slices share a clean edge.
        foreach (var slice in series.Slices)
        {
            if (slice.Arc.Depth <= 0 || slice.Arc.OuterRadius <= 0)
                continue;
            var fill = PieSliceFill(series.SeriesIndex, slice.PointIndex,
                slice.PaletteIndex >= 0 ? slice.PaletteIndex : slice.PointIndex);
            if (fill is not ISolidColorBrush solid || solid.Color.A == 0)
                continue;
            var color = solid.Color;
            var shade = new SolidColorBrush(Color.FromArgb(color.A, (byte)(color.R * 0.66),
                (byte)(color.G * 0.66), (byte)(color.B * 0.66)));
            foreach (var (start, end) in slice.Arc.FrontEdges())
                canvas.Children.Add(new AvaloniaPath { Fill = shade, Data = BuildPieWallGeometry(slice.Arc, start, end) });
        }

        foreach (var slice in series.Slices)
        {
            if (slice.Arc.SweepAngleDegrees <= 0 || slice.Arc.OuterRadius <= 0)
                continue;

            // Per-slice fill override: an explicit per-point <c:dPt> fill (Format Data Point in
            // Excel) takes priority over the theme-palette-by-index color, matching WPF's
            // ChartRenderer which resolves GetPointFillColor(chart, seriesIndex, pointIndex, theme)
            // before falling back to the palette.
            var sliceFill = PieSliceFill(series.SeriesIndex, slice.PointIndex,
                slice.PaletteIndex >= 0 ? slice.PaletteIndex : slice.PointIndex);

            var (pointStroke, pointThickness) = PointOutline(series.SeriesIndex, slice.PointIndex, stroke, strokeThickness);
            var path = new AvaloniaPath
            {
                Fill = sliceFill,
                Stroke = pointStroke,
                StrokeThickness = pointThickness,
                Data = BuildSliceGeometry(slice.Arc),
            };
            canvas.Children.Add(path);
        }

        // Bar of Pie: the secondary stacked bar, coloured per point like the slices.
        foreach (var bar in series.SecondaryBars)
        {
            if (bar.Rect.Width <= 0 || bar.Rect.Height <= 0)
                continue;

            var barFill = PieSliceFill(series.SeriesIndex, bar.PointIndex, bar.PointIndex);
            var (pointStroke, pointThickness) = PointOutline(series.SeriesIndex, bar.PointIndex, stroke, strokeThickness);
            var rect = new AvaloniaRectangle
            {
                Width = bar.Rect.Width,
                Height = bar.Rect.Height,
                Fill = barFill,
                Stroke = pointStroke,
                StrokeThickness = pointThickness,
            };
            Canvas.SetLeft(rect, bar.Rect.Left);
            Canvas.SetTop(rect, bar.Rect.Top);
            canvas.Children.Add(rect);
        }

        if (series.OfPieSeriesLines.Count > 0)
        {
            var (lineColor, thickness, dashStyle) = ChartStylePlanner.ResolveSeriesLineStroke(_chart, _theme);
            var dashArray = ToAvaloniaStrokeDashArray(dashStyle);
            foreach (var (from, to) in series.OfPieSeriesLines)
            {
                var line = new Line
                {
                    StartPoint = new AvaloniaPoint(from.X, from.Y),
                    EndPoint = new AvaloniaPoint(to.X, to.Y),
                    Stroke = SolidBrush(lineColor),
                    StrokeThickness = thickness,
                };
                if (dashArray is not null)
                    line.StrokeDashArray = dashArray;
                canvas.Children.Add(line);
            }
        }
    }

    private IBrush PieSliceFill(int seriesIndex, int pointIndex, int paletteIndex)
    {
        var pointFormat = ChartStylePlanner.FindPointFillFormat(_chart, seriesIndex, pointIndex);
        if (pointFormat?.ResolveFillColor(_theme) is { } pointFill)
            return SolidBrush(pointFill, AlphaByte(pointFormat.FillAlpha, byte.MaxValue));

        var seriesFormat = FindSeriesFormat(seriesIndex);
        if (seriesFormat?.NoFill == true)
            return Brushes.Transparent;
        return seriesFormat?.ResolveFillColor(_theme) is { } seriesFill
            ? SolidBrush(seriesFill, ResolveSeriesFillAlpha(seriesIndex, byte.MaxValue))
            : PaletteFill(paletteIndex);
    }

    private void RenderBubbles(Canvas canvas, SeriesLayout series)
    {
        // Bubble size comes from the data dimension, while symbol, authored fill opacity, and
        // outline thickness come from the same series marker format used by the WPF renderer.
        var format = FindSeriesFormat(series.SeriesIndex);
        var fillAlpha = format?.FillAlpha is { } opacity
            ? (byte)Math.Clamp(Math.Round(opacity * byte.MaxValue), byte.MinValue, byte.MaxValue)
            : (byte)0x99;
        var fill = SeriesFill(series.SeriesIndex, alpha: fillAlpha);
        var stroke = ChartStylePlanner.ResolveMarkerBorderColor(format, _theme) is { } border
            ? SolidBrush(border)
            : SeriesStroke(series.SeriesIndex);
        var markerStyle = format?.MarkerStyle ?? ChartMarkerStyle.Circle;
        var strokeThickness = format?.MarkerBorderThickness ?? format?.StrokeThickness ?? 1;
        foreach (var bubble in series.Bubbles)
        {
            var pointFormat = FindPointMarkerFormat(series.SeriesIndex, bubble.PointIndex);
            var pointFill = PointMarkerBrush(pointFormat?.ResolveFillColor(_theme), pointFormat?.FillAlpha, fill);
            var pointStroke = PointMarkerBrush(pointFormat?.ResolveBorderColor(_theme), pointFormat?.BorderAlpha, stroke);
            var radius = Math.Max(1, bubble.Radius);
            var marker = BuildMarker(pointFormat?.MarkerStyle ?? markerStyle,
                bubble.Center.X, bubble.Center.Y, pointFill, pointStroke, radius,
                pointFormat?.BorderThickness ?? strokeThickness);
            if (marker is Shape shape)
                shape.StrokeThickness = pointFormat?.BorderThickness ?? strokeThickness;
            if (marker is not null)
                canvas.Children.Add(marker);
        }
    }

    // Excel's radar grid: one polygon per major unit, a spoke per category, the category names just outside the
    // outer ring and the axis values down the first spoke (to its left).
    private void RenderRadarGrid(Canvas canvas, RadarLayout radar)
    {
        var count = radar.Spokes.Count;
        if (count == 0)
            return;

        foreach (var ring in radar.Rings)
        {
            var diameter = Math.Max(0, ring.Radius * 2);
            var ellipse = new Ellipse
            {
                Width = diameter,
                Height = diameter,
                Fill = Brushes.Transparent,
                Stroke = RadarGridBrush,
                StrokeThickness = 1,
            };
            Canvas.SetLeft(ellipse, radar.Center.X - ring.Radius);
            Canvas.SetTop(ellipse, radar.Center.Y - ring.Radius);
            canvas.Children.Add(ellipse);

        }

        foreach (var spoke in radar.Spokes)
        {
            AddLine(canvas, radar.Center.X, radar.Center.Y, spoke.Outer.X, spoke.Outer.Y, RadarGridBrush, 1);

            var label = spoke.CategoryIndex < radar.CategoryLabels.Count ? radar.CategoryLabels[spoke.CategoryIndex] : "";
            if (string.IsNullOrEmpty(label) || _chart.HideXAxis || !_chart.ShowXAxisLabels)
                continue;

            var text = new TextBlock
            {
                Text = label,
                FontFamily = ChartUiFontFamily,
                FontSize = ChartAxisLabelStyle.FontSize(_chart, horizontal: true),
                MaxWidth = Math.Max(1, radar.PlotBounds.Width),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = ChartAxisLabelStyle.Color(_chart, _theme, horizontal: true) is { } color
                    ? SolidBrush(color) : AxisLabelBrush,
            };
            text.Measure(Size.Infinity);
            var rotation = RadarLabelPlacement.Rotation(_chart.XAxisLabelAngle);
            ApplyRadarLabelRotation(text, rotation);
            var origin = RadarLabelPlacement.CategoryOrigin(radar, spoke.AngleDegrees,
                new FreeX.App.Presentation.Text.TextSize(text.DesiredSize.Width, text.DesiredSize.Height), rotation);
            Canvas.SetLeft(text, origin.X);
            Canvas.SetTop(text, origin.Y);
            canvas.Children.Add(text);
        }

        if (!_chart.HideYAxis && _chart.ShowYAxisLabels)
        {
            AddRadarAxisLabel(canvas, radar, 0, 0);
            foreach (var ring in radar.Rings)
                AddRadarAxisLabel(canvas, radar, ring.Radius, ring.Value);
        }
    }

    private void AddRadarAxisLabel(Canvas canvas, RadarLayout radar, double radius, double value)
    {
        var formatCode = _chart.YAxisNumberFormatCode;
        var text = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(formatCode) && _chart.YAxisNumberFormat == ChartDataLabelNumberFormat.General
                ? value.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture)
                : ChartDataLabelTextPlanner.FormatAxisValue(_chart.YAxisNumberFormat, value, formatCode),
            FontFamily = ChartUiFontFamily,
            MaxWidth = Math.Max(1, RadarLabelPlacement.ValueLabelWidth(radar)),
            TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = ChartAxisLabelStyle.FontSize(_chart, horizontal: false),
            Foreground = ChartAxisLabelStyle.Color(_chart, _theme, horizontal: false) is { } color
                ? SolidBrush(color) : AxisLabelBrush,
        };
        text.Measure(Size.Infinity);
        var rotation = RadarLabelPlacement.Rotation(_chart.YAxisLabelAngle);
        ApplyRadarLabelRotation(text, rotation);
        var origin = RadarLabelPlacement.ValueOrigin(radar, radius,
            new FreeX.App.Presentation.Text.TextSize(text.DesiredSize.Width, text.DesiredSize.Height), rotation);
        Canvas.SetLeft(text, origin.X);
        Canvas.SetTop(text, origin.Y);
        canvas.Children.Add(text);
    }

    private static void ApplyRadarLabelRotation(TextBlock label, double angle)
    {
        if (Math.Abs(angle) < 0.5)
            return;
        label.RenderTransformOrigin = RelativePoint.Center;
        label.RenderTransform = new RotateTransform(angle);
    }

    private void RenderRadar(Canvas canvas, SeriesLayout series)
    {
        if (series.Points.Count == 0)
            return;

        var format = FindSeriesFormat(series.SeriesIndex);
        // Only Excel's "Filled Radar" fills the polygons; the default radar is an outline per series.
        // FillAlpha is the authored OOXML opacity fraction. WPF applies it to Filled Radar's area;
        // retain opaque output only when the workbook has no explicit alpha value.
        var isFilledRadar = _chart.RadarFilled == true;
        var fillAlpha = format?.FillAlpha is { } opacity
            ? (byte)Math.Clamp(Math.Round(opacity * byte.MaxValue), byte.MinValue, byte.MaxValue)
            : byte.MaxValue;
        var fill = isFilledRadar ? SeriesFill(series.SeriesIndex, alpha: fillAlpha) : Brushes.Transparent;
        var stroke = SeriesStroke(series.SeriesIndex);
        // F19: honor the series' persisted StrokeThickness, falling back to 2 only when unset.
        var strokeThickness = format?.StrokeThickness ?? DefaultSeriesStrokeThickness;
        // WPF's line-series format suppresses the outline for regular Radar when <a:noFill/> is
        // authored, while Filled Radar forces a solid outline after applying the format.
        var drawOutline = isFilledRadar || format?.NoLine != true;

        // Filled Radar's WPF renderer fills the straight polygon through the source vertices, even
        // when the visible outline is smoothed. Keep that fill separate from the outline path.
        var sourcePoints = new Points();
        foreach (var p in series.Points)
            sourcePoints.Add(new AvaloniaPoint(p.Position.X, p.Position.Y));

        if (isFilledRadar && format?.NoFill != true)
        {
            canvas.Children.Add(new AvaloniaPolygon
            {
                Fill = fill,
                Stroke = null,
                StrokeThickness = 0,
                Points = sourcePoints,
            });
        }

        var outlinePoints = new Points();
        if (series.CurvePoints.Count >= 2)
        {
            foreach (var point in series.CurvePoints)
                outlinePoints.Add(new AvaloniaPoint(point.X, point.Y));
        }
        else
        {
            foreach (var point in sourcePoints)
                outlinePoints.Add(point);
        }

        var outline = new AvaloniaPolyline
        {
            Stroke = drawOutline ? stroke : null,
            StrokeThickness = drawOutline ? strokeThickness : 0,
            StrokeJoin = PenLineJoin.Round,
            Points = outlinePoints,
        };
        if (drawOutline && ToAvaloniaStrokeDashArray(format?.DashStyle) is { } dashArray)
            outline.StrokeDashArray = dashArray;
        canvas.Children.Add(outline);

        // Excel's Filled Radar format paints a solid polygon without point markers. The shared
        // WPF renderer represents that format as a LineSeries with MarkerType.None; mirror that
        // here instead of drawing the default circle markers over each vertex.
        if (!isFilledRadar)
        {
            // The final vertex closes the outline by repeating the first point. It has no
            // corresponding data point and must not paint a second marker at that location.
            var markerPoints = series.Points.Count > 1 && series.Points[0].Position == series.Points[^1].Position
                ? series.Points.Take(series.Points.Count - 1).ToArray()
                : series.Points;
            AddMarkers(canvas, markerPoints, series.SeriesIndex, SeriesFill(series.SeriesIndex), stroke, format?.MarkerStyle ?? ChartMarkerStyle.Circle);
        }
    }

    private void RenderStock(Canvas canvas, SeriesLayout series)
    {
        // Excel draws ordinary High-Low-Close wicks in tx1 65% gray. Candlesticks have a separate
        // default black outline and use authored Up/Down Bar border colors when present.
        CellColor? Resolve(WorkbookThemeColorReference? themed, CellColor? plain) => themed?.Resolve(_theme) ?? plain;
        var wickStroke = SolidBrush(0x59, 0x59, 0x59);
        var upBorder = SolidBrush(Resolve(_chart.UpBarBorderThemeColor, _chart.UpBarBorderColor) ?? CellColor.Black);
        var downBorder = SolidBrush(Resolve(_chart.DownBarBorderThemeColor, _chart.DownBarBorderColor) ?? CellColor.Black);
        static double BorderThickness(double? value) =>
            value is { } thickness && double.IsFinite(thickness) ? Math.Clamp(thickness, 1, 20) : 1.5;
        var upBorderThickness = BorderThickness(_chart.UpBarBorderThickness);
        var downBorderThickness = BorderThickness(_chart.DownBarBorderThickness);
        var upFill = SolidBrush(Resolve(_chart.UpBarFillThemeColor, _chart.UpBarFillColor) ?? new CellColor(0xFF, 0xFF, 0xFF));
        var downFill = SolidBrush(Resolve(_chart.DownBarFillThemeColor, _chart.DownBarFillColor) ?? new CellColor(0, 0, 0));
        const double tickLength = 4;
        var candleWidthRatio = _chart.UpDownBarGapWidth is { } gapWidth
            ? Math.Clamp(100d / (100d + Math.Max(0, gapWidth)), 0.05, 0.95)
            : 0.55;
        // WPF's CandleStickSeries.CandleWidth is expressed in category-axis units. Convert that
        // width through the actual axis scale instead of using the nearest plotted-point gap:
        // missing rows and irregular date categories must not widen the candle bodies.
        var categoryScale = _categoryAxisScale;
        var categorySpan = categoryScale is null ? 0 : categoryScale.Maximum - categoryScale.Minimum;
        var plotSpan = categoryScale is null ? 0 : categoryScale.ScreenMax - categoryScale.ScreenMin;
        var candleHalfWidth = categorySpan > 0 && double.IsFinite(categorySpan) && double.IsFinite(plotSpan)
            ? Math.Max(0.5, Math.Abs(plotSpan / categorySpan) * candleWidthRatio / 2)
            : Math.Max(0.5, _plotArea.Width * candleWidthRatio / Math.Max(1, series.StockElements.Count - 1) / 2);
        if (_chart.ShowDropLines && _stockPriceScale is { } priceScale)
        {
            var thickness = double.IsFinite(_chart.DropLineThickness)
                ? Math.Clamp(_chart.DropLineThickness, 0, 20) : 1;
            var color = Resolve(_chart.DropLineThemeColor, _chart.DropLineColor) ?? CellColor.Black;
            var baseline = ChartRenderPolicyPlanner.StockDropLineBaseline(priceScale);
            if (thickness > 0)
            {
                foreach (var element in series.StockElements)
                {
                    var line = new Line
                    {
                        StartPoint = new AvaloniaPoint(element.X, baseline),
                        EndPoint = new AvaloniaPoint(element.X, element.CloseY),
                        Stroke = SolidBrush(color),
                        StrokeThickness = thickness,
                        StrokeDashArray = ToAvaloniaStrokeDashArray(_chart.DropLineDashStyle),
                    };
                    canvas.Children.Add(line);
                }
            }
        }

        foreach (var element in series.StockElements)
        {
            var candle = _chart.ShowUpDownBars && element.HasOpen;
            var stroke = candle ? (element.IsUp ? upBorder : downBorder) : wickStroke;
            var candleBorderThickness = element.IsUp ? upBorderThickness : downBorderThickness;
            // High-low vertical line for every category.
            canvas.Children.Add(new Line
            {
                StartPoint = new AvaloniaPoint(element.X, element.HighY),
                EndPoint = new AvaloniaPoint(element.X, element.LowY),
                Stroke = stroke,
                StrokeThickness = _chart.ShowUpDownBars && element.HasOpen ? candleBorderThickness : 1,
            });

            if (_chart.ShowUpDownBars && element.HasOpen)
            {
                // Candlestick: a box spanning open..close, white when up and filled when down.
                var top = Math.Min(element.OpenY, element.CloseY);
                var bottom = Math.Max(element.OpenY, element.CloseY);
                var box = new AvaloniaRectangle
                {
                    Width = candleHalfWidth * 2,
                    Height = Math.Max(1, bottom - top),
                    Fill = element.IsUp ? upFill : downFill,
                    Stroke = stroke,
                    StrokeThickness = candleBorderThickness,
                };
                Canvas.SetLeft(box, element.X - candleHalfWidth);
                Canvas.SetTop(box, top);
                canvas.Children.Add(box);
            }
            else
            {
                // Only OHLC points have an open tick; HLC points have a close tick alone.
                if (element.HasOpen)
                {
                    canvas.Children.Add(new Line
                    {
                        StartPoint = new AvaloniaPoint(element.X - tickLength, element.OpenY),
                        EndPoint = new AvaloniaPoint(element.X, element.OpenY),
                        Stroke = stroke,
                        StrokeThickness = 1,
                    });
                }
                canvas.Children.Add(new Line
                {
                    StartPoint = new AvaloniaPoint(element.X, element.CloseY),
                    EndPoint = new AvaloniaPoint(element.X + tickLength, element.CloseY),
                    Stroke = stroke,
                    StrokeThickness = 1,
                });
            }
        }

        // The WPF renderer applies the chart's optional High-Low Lines as a separate styled
        // overlay. Keep the default stock wick above, then paint this authored line on top so
        // its color, thickness, and dash style remain visible without changing the open/close
        // ticks or candlestick body.
        if (_chart.ShowHighLowLines)
        {
            var highLowColor = _chart.HighLowLineThemeColor?.Resolve(_theme) ?? _chart.HighLowLineColor;
            var highLowStroke = highLowColor is { } color ? SolidBrush(color) : SolidBrush(0, 0, 0);
            var highLowThickness = double.IsFinite(_chart.HighLowLineThickness)
                ? Math.Clamp(_chart.HighLowLineThickness, 0, 20)
                : 1;
            foreach (var element in series.StockElements)
            {
                var line = new Line
                {
                    StartPoint = new AvaloniaPoint(element.X, element.HighY),
                    EndPoint = new AvaloniaPoint(element.X, element.LowY),
                    Stroke = highLowStroke,
                    StrokeThickness = highLowThickness,
                };
                if (ToAvaloniaStrokeDashArray(_chart.HighLowLineDashStyle) is { } dashArray)
                    line.StrokeDashArray = dashArray;
                canvas.Children.Add(line);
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

    // Treemap tiles use the theme Accent palette in positive-item order, matching WPF. White stroke
    // separates tiles; labels are centered in each tile (WPF uses white TextAnnotations).
    private void RenderTreemapTiles(Canvas canvas, SeriesLayout series, IReadOnlyList<DataLabelBox> dataLabels)
    {
        var paletteIndex = 0;
        foreach (var bar in series.Bars)
        {
            if (bar.Rect.Width <= 0 || bar.Rect.Height <= 0)
                continue;

            var fillColor = ThemePaletteColor(paletteIndex++);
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
                FontFamily = ChartUiFontFamily,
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

        var inkStart = canvas.Children.Count;
        foreach (var run in tl.VisibleRuns())
        {
            var points = new Points();
            foreach (var pt in run)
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
        }
        ClipPlotInk(canvas, inkStart);

        // F18: equation / R-squared annotation text, mirroring the WPF TextAnnotation placed at the
        // trendline's data anchor (top-left = source data's min X, max Y) with a light background box.
        if (tl.AnnotationLines.Count > 0)
            RenderTrendlineAnnotation(canvas, tl);
    }

    // The label belongs to the series' trendline, including its manual layout and formatting.
    private void RenderTrendlineAnnotation(Canvas canvas, TrendlineLayout tl)
    {
        var text = string.Join(Environment.NewLine, tl.AnnotationLines);
        if (string.IsNullOrEmpty(text))
            return;

        var style = tl.Style ?? _chart;
        var fontSize = style.TrendlineLabelFontSize is { } size && double.IsFinite(size) && size > 0
            ? Math.Clamp(size, 6, 72)
            : TrendlineAnnotationFontSize;
        var textColor = style.TrendlineLabelTextThemeColor?.Resolve(_theme) ?? style.TrendlineLabelTextColor;
        var fillColor = style.TrendlineLabelFillThemeColor?.Resolve(_theme) ?? style.TrendlineLabelFillColor;
        var borderColor = style.TrendlineLabelBorderThemeColor?.Resolve(_theme) ?? style.TrendlineLabelBorderColor;
        var textBlock = new TextBlock
        {
            Text = text,
            FontFamily = ChartUiFontFamily,
            FontSize = fontSize,
            Foreground = textColor is { } tc ? SolidBrush(tc) : AxisLabelBrush,
            IsHitTestVisible = false,
        };

        const double padding = 4;
        textBlock.Measure(Size.Infinity);
        var width = (textBlock.DesiredSize.Width > 0 ? textBlock.DesiredSize.Width : 40) + padding * 2;
        var height = (textBlock.DesiredSize.Height > 0 ? textBlock.DesiredSize.Height : fontSize + 4) + padding * 2;
        var bounds = new LayoutRect(tl.AnnotationAnchor.X, tl.AnnotationAnchor.Y, width, height);
        if (ChartManualLayoutGeometry.TryResolveRect(style.TrendlineLabelLayout, _canvasWidth, _canvasHeight, bounds, out var manual)
            && manual.Width > 0 && manual.Height > 0)
            bounds = manual;

        var thickness = style.TrendlineLabelBorderThickness is { } requested && double.IsFinite(requested)
            ? Math.Clamp(requested, 0, 10)
            : 1;
        var background = new AvaloniaRectangle
        {
            Width = bounds.Width,
            Height = bounds.Height,
            Fill = fillColor is { } fc ? SolidBrush(fc) : SolidBrush(0xFF, 0xFF, 0xFF, 0xDC),
            Stroke = borderColor is { } bc ? SolidBrush(bc) : GridlineBrush,
            StrokeThickness = thickness,
            IsHitTestVisible = false,
        };

        var angle = style.TrendlineLabelAngle is { } rotation && double.IsFinite(rotation)
            ? Math.Clamp(rotation, -90, 90)
            : 0;
        if (Math.Abs(angle) > 0.5)
        {
            var group = new Canvas
            {
                Width = bounds.Width,
                Height = bounds.Height,
                RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative),
                RenderTransform = new RotateTransform(angle),
                IsHitTestVisible = false,
            };
            group.Children.Add(background);
            Canvas.SetLeft(textBlock, padding);
            Canvas.SetTop(textBlock, padding);
            group.Children.Add(textBlock);
            Canvas.SetLeft(group, bounds.Left);
            Canvas.SetTop(group, bounds.Top);
            canvas.Children.Add(group);
            return;
        }

        Canvas.SetLeft(background, bounds.Left);
        Canvas.SetTop(background, bounds.Top);
        canvas.Children.Add(background);
        Canvas.SetLeft(textBlock, bounds.Left + padding);
        Canvas.SetTop(textBlock, bounds.Top + padding);
        canvas.Children.Add(textBlock);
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
        foreach (var run in FiniteRuns(seriesPoints))
        {
            if (run.Count < 2)
                continue;

            var points = new Points();
            foreach (var point in run)
                points.Add(new AvaloniaPoint(point.Position.X, point.Position.Y));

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
    }

    private static IReadOnlyList<List<SeriesPoint>> FiniteRuns(IReadOnlyList<SeriesPoint> points)
    {
        var runs = new List<List<SeriesPoint>>();
        List<SeriesPoint>? current = null;
        foreach (var point in points)
        {
            if (!double.IsFinite(point.Position.X) || !double.IsFinite(point.Position.Y))
            {
                current = null;
                continue;
            }

            if (current is null)
            {
                current = [];
                runs.Add(current);
            }

            current.Add(point);
        }

        return runs;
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
        ChartMarkerStyle markerStyle = ChartMarkerStyle.Circle,
        double defaultMarkerStrokeThickness = 2)
    {
        var seriesFormat = FindSeriesFormat(seriesIndex);
        var seriesMarkerSize = seriesFormat?.MarkerSize;
        var markerBorder = ChartStylePlanner.ResolveMarkerBorderColor(seriesFormat, _theme) is { } border
            ? SolidBrush(border)
            : stroke;
        // LineSeries defaults to 2 and ScatterSeries to 1, including combo overlays.
        foreach (var p in seriesPoints)
        {
            if (!double.IsFinite(p.Position.X) || !double.IsFinite(p.Position.Y))
                continue;

            var pointFormat = FindPointMarkerFormat(seriesIndex, p.PointIndex);
            var style = pointFormat?.MarkerStyle ?? markerStyle;
            if (style == ChartMarkerStyle.None)
                continue;

            var pointFill = PointMarkerBrush(pointFormat?.ResolveFillColor(_theme), pointFormat?.FillAlpha, fill);
            var pointStroke = PointMarkerBrush(pointFormat?.ResolveBorderColor(_theme), pointFormat?.BorderAlpha, markerBorder);
            var radius = MarkerRadiusFor(pointFormat?.MarkerSize ?? seriesMarkerSize);
            var strokeThickness = pointFormat?.BorderThickness ??
                                  seriesFormat?.MarkerBorderThickness ??
                                  seriesFormat?.StrokeThickness ??
                                  defaultMarkerStrokeThickness;

            var cx = p.Position.X;
            var cy = p.Position.Y;
            var control = BuildMarker(style, cx, cy, pointFill, pointStroke, radius, strokeThickness);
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
    internal static Control? BuildMarker(
        ChartMarkerStyle style,
        double cx,
        double cy,
        IBrush fill,
        IBrush stroke,
        double radius = MarkerRadius,
        double strokeThickness = 1)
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
                return new AvaloniaPath { Data = geo, Stroke = stroke, StrokeThickness = strokeThickness };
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
                return new AvaloniaPath { Data = geo, Stroke = stroke, StrokeThickness = strokeThickness };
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
                return new AvaloniaPath { Data = geo, Stroke = stroke, StrokeThickness = strokeThickness };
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
                    StrokeThickness = strokeThickness,
                };
                Canvas.SetLeft(ellipse, cx - dotR);
                Canvas.SetTop(ellipse, cy - dotR);
                return ellipse;
            }

            // WPF's OxyPlot marker mapping resolves Excel's Dash style to Square.
            case ChartMarkerStyle.Dash:
            case ChartMarkerStyle.Square:
            {
                var rect = new AvaloniaRectangle
                {
                    Width = r * 2,
                    Height = r * 2,
                    Fill = fill,
                    Stroke = stroke,
                    StrokeThickness = strokeThickness,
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
                return new AvaloniaPath { Data = geo, Fill = fill, Stroke = stroke, StrokeThickness = strokeThickness };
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
                return new AvaloniaPath { Data = geo, Fill = fill, Stroke = stroke, StrokeThickness = strokeThickness };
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
                    StrokeThickness = strokeThickness,
                };
                Canvas.SetLeft(ellipse, cx - r);
                Canvas.SetTop(ellipse, cy - r);
                return ellipse;
            }
        }
    }

    private static Geometry BuildSliceGeometry(LayoutArc arc)
    {
        AvaloniaPoint PointAt(double angle, double radius)
        {
            var point = arc.Project(angle, radius);
            return new AvaloniaPoint(point.X, point.Y);
        }
        var geometry = new StreamGeometry();
        using var ctx = geometry.Open();

        var outerStart = PointAt(arc.StartAngleDegrees, arc.OuterRadius);
        // A single arc with coincident endpoints is empty in the platform path API.
        // Two semicircles also avoid drawing a radial seam through a full pie or ring.
        if (arc.SweepAngleDegrees >= 360 - 1e-9)
        {
            var halfAngle = arc.StartAngleDegrees + 180;
            var circleSize = new Size(arc.OuterRadius, arc.OuterRadius * arc.VerticalScale);
            ctx.BeginFigure(outerStart, isFilled: true);
            ctx.ArcTo(PointAt(halfAngle, arc.OuterRadius), circleSize, 0, false, SweepDirection.Clockwise);
            ctx.ArcTo(outerStart, circleSize, 0, false, SweepDirection.Clockwise);
            ctx.EndFigure(isClosed: true);
            if (arc.InnerRadius > 0)
            {
                var innerStart = PointAt(arc.StartAngleDegrees, arc.InnerRadius);
                var innerSize = new Size(arc.InnerRadius, arc.InnerRadius * arc.VerticalScale);
                ctx.BeginFigure(innerStart, isFilled: true);
                ctx.ArcTo(PointAt(halfAngle, arc.InnerRadius), innerSize, 0, false, SweepDirection.CounterClockwise);
                ctx.ArcTo(innerStart, innerSize, 0, false, SweepDirection.CounterClockwise);
                ctx.EndFigure(isClosed: true);
            }
            return geometry;
        }

        var outerEnd = PointAt(arc.EndAngleDegrees, arc.OuterRadius);
        var isLargeArc = arc.SweepAngleDegrees > 180;
        var outerSize = new Size(arc.OuterRadius, arc.OuterRadius * arc.VerticalScale);

        if (arc.InnerRadius > 0)
        {
            // Doughnut: outer arc clockwise, then inner arc counter-clockwise back to the start.
            var innerStart = PointAt(arc.StartAngleDegrees, arc.InnerRadius);
            var innerEnd = PointAt(arc.EndAngleDegrees, arc.InnerRadius);
            var innerSize = new Size(arc.InnerRadius, arc.InnerRadius * arc.VerticalScale);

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

    private static Geometry BuildPieWallGeometry(LayoutArc arc, double start, double end)
    {
        AvaloniaPoint PointAt(double angle, double depth = 0)
        {
            var point = arc.Project(angle, arc.OuterRadius);
            return new AvaloniaPoint(point.X, point.Y + depth);
        }
        var geometry = new StreamGeometry();
        using var ctx = geometry.Open();
        var size = new Size(arc.OuterRadius, arc.OuterRadius * arc.VerticalScale);
        ctx.BeginFigure(PointAt(start), isFilled: true);
        ctx.ArcTo(PointAt(end), size, 0, false, SweepDirection.Clockwise);
        ctx.LineTo(PointAt(end, arc.Depth));
        ctx.ArcTo(PointAt(start, arc.Depth), size, 0, false, SweepDirection.CounterClockwise);
        ctx.EndFigure(isClosed: true);
        return geometry;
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
            thickness = Math.Max(0.25, _chart.XAxisGridlineThickness);
            minorColor = _chart.XAxisMinorGridlineColor;
        }
        else
        {
            showMajor = _chart.ShowYAxisMajorGridlines;
            majorColor = _chart.YAxisMajorGridlineColor;
            thickness = Math.Max(0.25, _chart.YAxisGridlineThickness);
            minorColor = _chart.YAxisMinorGridlineColor;
        }

        // Minor tick positions can exist for tick marks alone. Gridlines are independently enabled.
        var showMinor = horizontal ? _chart.ShowXAxisMinorGridlines : _chart.ShowYAxisMinorGridlines;
        if (showMinor && axis.MinorTicks is { Count: > 0 } minorTicks)
        {
            IBrush minorBrush = minorColor is { } mnc
                ? SolidBrush(mnc)
                : MinorGridlineBrush;
            var authoredMinorThickness = horizontal ? _chart.XAxisMinorGridlineThickness : _chart.YAxisMinorGridlineThickness;
            var minorThickness = authoredMinorThickness is { } width && double.IsFinite(width)
                ? Math.Clamp(width, 0.25, 10)
                : Math.Max(0.25, thickness * 0.75);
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

    private void RenderAxis(Canvas canvas, AxisLayout? axis, bool isValueAxis, bool isSecondary = false)
    {
        if (axis is null)
            return;

        var horizontal = axis.Side is AxisSide.Bottom or AxisSide.Top;
        // Excel's default axis lines: the category axis a light grey rule, the value axis none (XY charts have
        // two value axes). Ticks keep the grey so a chart that asks for tick marks still gets them.
        var authoredLine = ChartAxisLabelPlacement.LineColor(_chart, horizontal, isSecondary);
        var drawsAxisLine = !ChartAxisLabelPlacement.LineSuppressed(_chart, horizontal, isSecondary) &&
            (authoredLine is not null || (!isValueAxis && _chart.Type is not (ChartType.Scatter or ChartType.Bubble)));
        var axisLineBrush = authoredLine is { } lineColor ? SolidBrush(lineColor) : DefaultAxisLineBrush;
        var axisLineThickness = PositiveOrDefault(ChartAxisLabelPlacement.LineThickness(_chart, horizontal, isSecondary), 1);
        var labelBrush = ChartAxisLabelStyle.Color(_chart, _theme, horizontal, isSecondary) is { } labelColor
            ? SolidBrush(labelColor) : AxisLabelBrush;
        var labelFontSize = ChartAxisLabelStyle.FontSize(_chart, horizontal, isSecondary);
        var showLabels = ChartAxisLabelPlacement.ShowLabels(_chart, horizontal, isSecondary);

        if (drawsAxisLine)
        {
            // The rule spans the scale, including the half-category slots beyond the outer ticks.
            if (horizontal)
                AddLine(canvas, axis.Scale.ScreenMin, axis.LinePosition, axis.Scale.ScreenMax, axis.LinePosition,
                    axisLineBrush, axisLineThickness);
            else
                AddLine(canvas, axis.LinePosition, axis.Scale.ScreenMin, axis.LinePosition, axis.Scale.ScreenMax,
                    axisLineBrush, axisLineThickness);
        }

        var labelAngle = axis.LabelAngle;
        var labelGap = isValueAxis || _chart.Type is ChartType.Scatter or ChartType.Bubble ? TickLength + 1 :
            ChartAxisLabelPlacement.CategoryGap(labelFontSize, _chart.XAxisLabelOffset);
        var alignment = !isValueAxis && !_chart.XAxisIsDateAxis && _chart.Type is not (ChartType.Scatter or ChartType.Bubble)
            ? _chart.XAxisLabelAlignment : ChartAxisLabelAlignment.Center;
        var categoryColumnWidth = !horizontal && alignment != ChartAxisLabelAlignment.Center
            ? axis.Ticks.Where(tick => tick.Label.Length > 0).Select(tick =>
            {
                var probe = new TextBlock { Text = tick.Label, FontFamily = ChartUiFontFamily, FontSize = labelFontSize };
                probe.Measure(Size.Infinity);
                return probe.DesiredSize.Width;
            }).DefaultIfEmpty(0).Max()
            : 0;
        var labelPosition = ChartAxisLabelPlacement.GetPosition(_chart, axis.Side, isSecondary);
        var labelSide = ChartAxisLabelPlacement.ResolveSide(axis.Side, labelPosition);
        var labelLine = labelPosition == ChartAxisTickLabelPosition.NextTo ? axis.LinePosition : labelSide switch
        {
            AxisSide.Bottom => _plotArea.Bottom,
            AxisSide.Top => _plotArea.Top,
            AxisSide.Left => _plotArea.Left,
            _ => _plotArea.Right
        };

        // R90-render-chart-axis-titles-5-1: honor the chart's configured major tick-mark type
        // (None/Inside/Outside/Cross) instead of always drawing an outside tick at every position.
        // Keys the X/Y model properties off axis position exactly the way RenderGridlines already
        // does (Bottom/Top -> XAxis*, Left/Right -> YAxis*), and matches the WPF/OxyPlot renderer's
        // ApplyTickAndLabelStyle (ChartRenderer.Axes.cs), which keys off axis.Position the same way.
        var majorTickStyle = isSecondary
            ? _chart.SecondaryAxisMajorTickStyle ?? _chart.YAxisMajorTickStyle
            : horizontal ? _chart.XAxisMajorTickStyle : _chart.YAxisMajorTickStyle;
        var minorTickStyle = isSecondary
            ? _chart.SecondaryAxisMinorTickStyle ?? _chart.YAxisMinorTickStyle
            : horizontal ? _chart.XAxisMinorTickStyle : _chart.YAxisMinorTickStyle;

        for (var tickIndex = 0; tickIndex < axis.Ticks.Count; tickIndex++)
        {
            var tick = axis.Ticks[tickIndex];
            // R90-render-chart-axis-titles-5-2: AxisTick.DrawTickMark is false for the category ticks
            // Excel's "Interval between tick marks" (<c:tickMarkSkip>) thins out. Label thinning
            // ("Interval between labels") arrives as an empty tick.Label, which needs no gate here.
            if (tick.DrawTickMark)
                RenderTickMark(canvas, axis, horizontal, tick.Position, majorTickStyle, TickLength, axisLineBrush);

            if (showLabels && horizontal)
            {
                var topAxis = labelSide == AxisSide.Top;
                var labelY = topAxis ? labelLine - labelGap : labelLine + labelGap;
                var bounds = ChartAxisLabelPlacement.CategoryBounds(axis.Ticks, tickIndex, tickIndex, axis.Scale);
                var anchor = alignment == ChartAxisLabelAlignment.Center ? tick.Position :
                    ChartAxisLabelPlacement.CategoryAnchor(tick.Position, bounds.Start, bounds.End, alignment);
                AddTickLabel(canvas, tick.Label, anchor, labelY,
                    centerHorizontally: true, angle: labelAngle, fontSize: labelFontSize,
                    foreground: labelBrush, horizontalAxisTop: topAxis, alignment: alignment);
            }
            else if (showLabels)
            {
                var rightAxis = labelSide == AxisSide.Right;
                var textRightAligned = alignment == ChartAxisLabelAlignment.Center ? !rightAxis : alignment == ChartAxisLabelAlignment.Right;
                var labelX = rightAxis ? labelLine + labelGap : labelLine - labelGap;
                if (alignment != ChartAxisLabelAlignment.Center)
                {
                    if (rightAxis && textRightAligned) labelX += categoryColumnWidth;
                    if (!rightAxis && !textRightAligned) labelX -= categoryColumnWidth;
                }
                AddTickLabel(canvas, tick.Label, labelX,
                    tick.Position, centerHorizontally: false, rightAligned: textRightAligned, angle: labelAngle,
                    fontSize: labelFontSize, foreground: labelBrush, alignment: alignment);
            }
        }

        if (showLabels && axis.GroupLabels.Count > 0)
        {
            foreach (var group in axis.GroupLabels)
            {
                if (horizontal)
                {
                    var top = labelSide == AxisSide.Top;
                    var anchor = ChartAxisLabelPlacement.CategoryAnchor(group.Position, group.Start, group.End, alignment);
                    AddTickLabel(canvas, group.Text, anchor, top ? labelLine - group.OutwardOffset : labelLine + group.OutwardOffset,
                        centerHorizontally: true, fontSize: labelFontSize, foreground: labelBrush, horizontalAxisTop: top, alignment: alignment);
                }
                else
                {
                    var right = labelSide == AxisSide.Right;
                    AddTickLabel(canvas, group.Text, right ? labelLine + group.OutwardOffset : labelLine - group.OutwardOffset,
                        group.Position, centerHorizontally: false, rightAligned: !right, fontSize: labelFontSize, foreground: labelBrush, alignment: alignment);
                }
            }
        }

        // Minor tick positions are independent of minor gridline visibility. Honor the configured
        // style whenever the shared layout supplies positions, including logarithmic subdivisions.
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
    private void RenderAxisTitle(Canvas canvas, AxisLayout? axis, LayoutRect plot, bool isSecondary = false, bool categoryAxis = false, double? positionOverride = null)
    {
        if (axis is null || string.IsNullOrWhiteSpace(axis.Title))
            return;

        var horizontal = axis.Side is AxisSide.Bottom or AxisSide.Top;
        var fontSize = ChartAxisTitleStyle.FontSize(_chart, horizontal, isSecondary);
        IBrush foreground = ChartAxisTitleStyle.Color(_chart, _theme, horizontal, isSecondary) is { } titleColor
            ? SolidBrush(titleColor)
            : AxisLabelBrush;
        var authoredRotation = ChartAxisTitleStyle.Rotation(_chart, horizontal, isSecondary);
        var rotation = authoredRotation ?? (horizontal ? 0 : axis.Side == AxisSide.Right ? 90 : -90);
        var titleXml = isSecondary ? _chart.SecondaryAxisTitleVerbatimXml
            : horizontal ? _chart.XAxisTitleVerbatimXml : _chart.YAxisTitleVerbatimXml;
        var runs = ChartAxisTitleRuns.Read(titleXml, axis.Title, _theme);
        TextBlock CreateTitle(double size)
        {
            var block = new TextBlock
            {
                Text = runs is null ? axis.Title : null,
                FontFamily = ChartUiFontFamily,
                FontSize = size,
                FontWeight = FontWeight.Normal,
                Foreground = foreground,
                TextAlignment = TextAlignment.Center,
                RenderTransformOrigin = RelativePoint.Center,
                RenderTransform = authoredRotation is not null || !horizontal ? new RotateTransform(rotation) : null,
            };
            if (runs is not null)
                ChartAxisTitleRunRenderer.Apply(block, runs, size / fontSize);
            return block;
        }
        var title = CreateTitle(fontSize);
        title.Measure(Size.Infinity);
        var gap = positionOverride.HasValue ? 0 : ChartAxisTitleStyle.OutwardGap(_chart, axis, new AvaloniaTextMeasurer(), isSecondary, categoryAxis);
        var manual = isSecondary ? _chart.SecondaryAxisTitleLayout : horizontal ? _chart.XAxisTitleLayout : _chart.YAxisTitleLayout;
        var position = positionOverride ?? axis.LinePosition;
        var fitted = ChartAxisTitleStyle.FitFontSize(axis.Side, plot, position, fontSize,
            title.DesiredSize.Width, title.DesiredSize.Height, rotation, gap, manual, _canvasWidth, _canvasHeight);
        if (fitted < fontSize)
        {
            title = CreateTitle(fitted);
            title.Measure(Size.Infinity);
        }
        var bounds = ChartAxisTitleStyle.Place(axis.Side, plot, position,
            title.DesiredSize.Width, title.DesiredSize.Height, rotation, gap, manual, _canvasWidth, _canvasHeight);
        Canvas.SetLeft(title, bounds.Left);
        Canvas.SetTop(title, bounds.Top);
        canvas.Children.Add(title);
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
        IBrush? foreground = null,
        bool horizontalAxisTop = false,
        ChartAxisLabelAlignment alignment = ChartAxisLabelAlignment.Center)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var label = new TextBlock
        {
            Text = text,
            FontFamily = ChartUiFontFamily,
            FontSize = fontSize,
            Foreground = foreground ?? AxisLabelBrush,
            TextAlignment = alignment switch
            {
                ChartAxisLabelAlignment.Left => TextAlignment.Left,
                ChartAxisLabelAlignment.Right => TextAlignment.Right,
                _ => TextAlignment.Center
            },
        };

        label.Measure(Size.Infinity);
        var w = label.DesiredSize.Width > 0 ? label.DesiredSize.Width : 40;
        var h = label.DesiredSize.Height > 0 ? label.DesiredSize.Height : fontSize + 4;

        if (Math.Abs(angle) < 0.5)
        {
            // No rotation — fast path (matches existing behaviour exactly).
            if (centerHorizontally)
            {
                Canvas.SetLeft(label, ChartAxisLabelPlacement.AlignedLeft(x, w, alignment));
                Canvas.SetTop(label, horizontalAxisTop ? y - h : y);
            }
            else
            {
                Canvas.SetLeft(label, rightAligned ? x - w : x);
                Canvas.SetTop(label, y - h / 2);
            }
        }
        else
        {
            // Rotated labels fan out from the outward edge of the axis: top-center for a bottom
            // axis, bottom-center for a top axis, and right-center for a vertical axis.
            // The label's Canvas position is its unrotated top-left; the transform rotates in place
            // around the chosen anchor offset within the element.
            label.RenderTransformOrigin = RelativePoint.TopLeft;
            label.RenderTransform = new RotateTransform(angle);

            if (centerHorizontally)
            {
                double pivotX = w * ChartAxisLabelPlacement.AlignmentFraction(alignment);
                double pivotY = horizontalAxisTop ? h : 0;
                label.RenderTransformOrigin = new RelativePoint(pivotX / w, pivotY / h, RelativeUnit.Relative);
                Canvas.SetLeft(label, x - pivotX);
                Canvas.SetTop(label, horizontalAxisTop ? y - h : y);
            }
            else
            {
                // Vertical axis: pivot at the right-center of the label (the point closest to the axis).
                double pivotX = rightAligned ? w : 0;
                double pivotY = h / 2;
                label.RenderTransformOrigin = new RelativePoint(pivotX / w, pivotY / h, RelativeUnit.Relative);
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

    private void RenderLegend(Canvas canvas, LegendLayout legend, IReadOnlyList<SeriesLayout> seriesLayouts)
    {
        if (legend.Position == ChartLegendPosition.None)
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

        var isPie = ChartTypeSupport.IsPieFamily(_chart.Type);
        var pieSeriesIndex = isPie
            ? seriesLayouts.FirstOrDefault(series => series.Kind == SeriesGeometryKind.PieSlices)?.SeriesIndex ?? 0
            : 0;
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
                AddLegendLabel(canvas, entry);
                continue;
            }

            if (entry.HideSwatch)
            {
                AddLegendLabel(canvas, entry);
                continue;
            }

            var entryFormat = isPie || entry.WaterfallKind is not null || entry.IsSurfaceBand || entry.IsStockVolume ? null : FindSeriesFormat(entry.SeriesIndex);
            IBrush swatchFill = entry.IsStockVolume
                ? PaletteFill(0)
                : entry.IsSurfaceBand
                ? SurfaceChartPlanner.ResolveBandFillColor(ThemePalette, entry.SeriesIndex, _chart, _theme) is { } surfaceBandFill
                    ? SolidBrush(surfaceBandFill)
                    : Brushes.Transparent
                : entry.WaterfallKind is { } legendWaterfallKind
                ? SolidBrush(ChartRenderPolicyPlanner.ResolveWaterfallBarColor(legendWaterfallKind, ThemePalette))
                : entryFormat?.NoFill == true
                    ? Brushes.Transparent
                    : isPie ? PieSliceFill(pieSeriesIndex, entry.SeriesIndex, entry.SeriesIndex) : SeriesFill(entry.SeriesIndex);

            RenderLegendSwatch(canvas, entry, swatchFill, entryFormat, seriesLayouts);

            AddLegendLabel(canvas, entry);
        }
    }

    private void RenderLegendSwatch(
        Canvas canvas,
        LegendEntry entry,
        IBrush fill,
        ChartSeriesFormat? format,
        IReadOnlyList<SeriesLayout> seriesLayouts)
    {
        var bounds = entry.SwatchRect;
        var centerX = bounds.Left + bounds.Width / 2;
        var centerY = bounds.Top + bounds.Height / 2;
        var stroke = SeriesStroke(entry.SeriesIndex);
        // Combo charts have one chart-level type (usually Column) but mix geometry kinds by
        // series. Resolve the legend glyph from the same laid-out series that the plot paints so
        // line and scatter overlays do not get column-shaped legend swatches.
        var seriesKind = seriesLayouts.FirstOrDefault(series => series.SeriesIndex == entry.SeriesIndex)?.Kind;
        var isLine = seriesKind is SeriesGeometryKind.Line or SeriesGeometryKind.RadarPolyline ||
            seriesKind is null && _chart.Type is (ModelChartType.Line or ModelChartType.ThreeDLine or ModelChartType.Radar);
        var isRadar = _chart.Type == ModelChartType.Radar;
        var isScatter = seriesKind == SeriesGeometryKind.ScatterPoints ||
            seriesKind is null && _chart.Type == ModelChartType.Scatter;
        var isBubble = seriesKind == SeriesGeometryKind.Bubbles ||
            seriesKind is null && _chart.Type == ModelChartType.Bubble;
        var connectsScatter = isScatter && ChartStylePlanner.ScatterConnectsPoints(_chart, entry.SeriesIndex);

        if (!isLine && !isScatter && !isBubble)
        {
            // Column and bar legend keys use the same outline as the plotted series.
            // Special chart families have their own colors and outlines.
            var useBarPaint = seriesKind is SeriesGeometryKind.Columns or SeriesGeometryKind.Bars &&
                _chart.Type is not (ModelChartType.BoxAndWhisker or ModelChartType.Funnel or
                    ModelChartType.Pareto or ModelChartType.Waterfall or ModelChartType.Histogram) &&
                !entry.IsStockVolume;
            ChartBarPaint? barPaint = useBarPaint
                ? ChartStylePlanner.ResolveBarPaint(_chart, entry.SeriesIndex, _theme, ThemePalette)
                : null;
            var swatch = new AvaloniaRectangle
            {
                Width = Math.Max(1, bounds.Width),
                Height = Math.Max(1, bounds.Height),
                Fill = fill,
                Stroke = barPaint?.StrokeColor is not null ? stroke : null,
                StrokeThickness = barPaint?.StrokeThickness ?? 0,
            };
            Canvas.SetLeft(swatch, bounds.Left);
            Canvas.SetTop(swatch, bounds.Top);
            canvas.Children.Add(swatch);
            return;
        }

        var drawsLine = isLine || connectsScatter;
        if (drawsLine && format?.NoLine != true)
        {
            var line = new Line
            {
                StartPoint = new AvaloniaPoint(bounds.Left, centerY),
                EndPoint = new AvaloniaPoint(bounds.Right, centerY),
                Stroke = stroke,
                StrokeThickness = format?.StrokeThickness ?? (isScatter ? 1 : DefaultSeriesStrokeThickness),
            };
            if (ToAvaloniaStrokeDashArray(format?.DashStyle) is { } dashArray)
                line.StrokeDashArray = dashArray;
            canvas.Children.Add(line);
        }

        var markerStyle = format?.MarkerStyle ?? (isRadar && _chart.RadarFilled != true
            ? ChartMarkerStyle.Circle
            : isLine ? ChartMarkerStyle.None : ChartMarkerStyle.Circle);
        if (isRadar && _chart.RadarFilled == true)
            markerStyle = ChartMarkerStyle.None;
        if (markerStyle == ChartMarkerStyle.None)
            return;

        var markerFill = fill;
        if (isBubble)
        {
            var opacity = format?.FillAlpha is { } fillAlpha
                ? (byte)Math.Clamp(Math.Round(fillAlpha * byte.MaxValue), byte.MinValue, byte.MaxValue)
                : (byte)0x99;
            markerFill = SeriesFill(entry.SeriesIndex, alpha: opacity);
        }

        var radius = isBubble ? 3.5 : MarkerRadiusFor(format?.MarkerSize);
        var markerStroke = ChartStylePlanner.ResolveMarkerBorderColor(format, _theme) is { } border
            ? SolidBrush(border)
            : stroke;
        var markerStrokeThickness = format?.MarkerBorderThickness ?? format?.StrokeThickness ?? (isLine ? 2 : 1);
        var marker = BuildMarker(markerStyle, centerX, centerY, markerFill, markerStroke, radius, markerStrokeThickness);
        if (marker is Shape shape)
            shape.StrokeThickness = markerStrokeThickness;
        if (marker is not null)
            canvas.Children.Add(marker);
    }


    private void AddLegendLabel(Canvas canvas, LegendEntry entry)
    {
        if (string.IsNullOrEmpty(entry.Label))
            return;

        var format = ChartLegendTextStyle.Entry(_chart, entry);
        var label = new TextBlock
        {
            Text = entry.Label,
            FontFamily = ChartLegendTextStyle.FontFamily(_chart, format, _theme) is { } family
                ? new FontFamily(family) : ChartUiFontFamily,
            FontSize = ChartLegendTextStyle.FontSize(_chart, format),
            FontWeight = ChartLegendTextStyle.Bold(_chart, format) ? FontWeight.Bold : FontWeight.Normal,
            FontStyle = ChartLegendTextStyle.Italic(_chart, format) ? FontStyle.Italic : FontStyle.Normal,
            Foreground = ChartLegendTextStyle.Color(_chart, _theme, format) is { } color ? SolidBrush(color) : AxisLabelBrush,
            VerticalAlignment = AvaloniaVerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Width = Math.Max(0, entry.LabelRect.Width),
            ClipToBounds = true,
        };
        Canvas.SetLeft(label, entry.LabelRect.Left);
        Canvas.SetTop(label, entry.LabelRect.Top);
        canvas.Children.Add(label);
    }

    // ── Surface charts ───────────────────────────────────────────────────────

    private void RenderSurfacePrimitives(Canvas canvas, SeriesLayout series)
    {
        foreach (var primitive in series.SurfacePrimitives)
        {
            if (primitive.Points.Count < 2)
                continue;

            var paint = SurfaceChartPlanner.ResolvePaint(primitive, ThemePalette, _chart, _theme);
            var points = primitive.Points.Select(p => new AvaloniaPoint(p.X, p.Y)).ToList();
            if (primitive.Closed)
            {
                canvas.Children.Add(new AvaloniaPolygon
                {
                    Points = points,
                    Fill = paint.Fill is { } fill ? SolidBrush(fill) : null,
                    Stroke = paint.Stroke is { } stroke ? SolidBrush(stroke) : null,
                    StrokeThickness = paint.StrokeThickness,
                });
            }
            else
            {
                canvas.Children.Add(new AvaloniaPolyline
                {
                    Points = points,
                    Stroke = paint.Stroke is { } stroke ? SolidBrush(stroke) : null,
                    StrokeThickness = paint.StrokeThickness,
                });
            }
        }
    }

    private void RenderFreeLabels(Canvas canvas, IReadOnlyList<ChartFreeLabel> labels)
    {
        if (labels.Count == 0)
            return;

        var foreground = (_chart.ResolveYAxisLabelTextColor(_theme) ?? _chart.ResolveChartDefaultTextColor(_theme)) is { } labelColor ? SolidBrush(labelColor) : AxisLabelBrush;
        foreach (var label in labels)
        {
            var text = new TextBlock
            {
                Text = label.Text,
                FontFamily = ChartUiFontFamily,
                FontSize = label.FontSize,
                Foreground = foreground,
            };
            text.Measure(Size.Infinity);
            var size = text.DesiredSize;
            Canvas.SetLeft(text, label.Anchor.X - (size.Width * label.AlignX));
            Canvas.SetTop(text, label.Anchor.Y - (size.Height * label.AlignY));
            canvas.Children.Add(text);
        }
    }

    // ── Surface / heatmap cells ──────────────────────────────────────────────

    private static void RenderSurfaceCells(Canvas canvas, SeriesLayout series)
    {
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

    private void RenderDataLabels(Canvas canvas, IReadOnlyList<DataLabelBox> labels, IReadOnlyList<SeriesLayout> series, LayoutRect plot)
    {
        if (labels.Count == 0)
            return;

        var isFunnel = _chart.Type == ModelChartType.Funnel;
        var clipToPlot = ChartDataLabelTextPlanner.SupportsAxisBoundedLabels(_chart.Type) && !_chart.ShowDataLabelsOverMaximum;
        var defaultFontSize = isFunnel ? 10 : _chart.DataLabelFontSize > 0 ? _chart.DataLabelFontSize : DefaultDataLabelFontSize;
        var seriesFormats = _chart.SeriesDataLabelFormats
            .GroupBy(format => format.SeriesIndex)
            .ToDictionary(group => group.Key, group => group.Last());
        var pointFormats = _chart.PointDataLabelFormats
            .GroupBy(format => (format.SeriesIndex, format.PointIndex))
            .ToDictionary(group => group.Key, group => group.Last());

        foreach (var box in labels)
        {
            if (string.IsNullOrEmpty(box.Text) && box.LegendKeyWidth <= 0)
                continue;

            seriesFormats.TryGetValue(box.SeriesIndex, out var seriesFormat);
            pointFormats.TryGetValue((box.SeriesIndex, box.PointIndex), out var pointFormat);
            if (pointFormat?.IsDeleted == true)
                continue;
            if (seriesFormat?.IsDeleted == true && pointFormat?.IsDeleted != false)
                continue;

            var requestedFontSize = pointFormat?.FontSize ?? seriesFormat?.FontSize;
            var fontSize = isFunnel
                ? 10
                : box.FontSize ?? (requestedFontSize is { } pointFontSize && double.IsFinite(pointFontSize) && pointFontSize > 0
                    ? Math.Clamp(pointFontSize, 6, 72)
                    : defaultFontSize);
            IBrush textBrush = isFunnel
                ? Brushes.White
                : pointFormat?.ResolveTextColor(_theme) is { } pointTextColor
                    ? SolidBrush(pointTextColor)
                    : seriesFormat?.ResolveTextColor(_theme) is { } seriesTextColor
                        ? SolidBrush(seriesTextColor)
                        : (_chart.ResolveDataLabelTextColor(_theme) ?? _chart.ResolveChartDefaultTextColor(_theme)) is { } dlTextColor
                        ? SolidBrush(dlTextColor)
                        : DefaultDataLabelBrush;

            if (box.LeaderLinePoints is { Count: > 1 } leaderPoints)
            {
                var points = new AvaloniaList<AvaloniaPoint>();
                foreach (var point in leaderPoints)
                    points.Add(new AvaloniaPoint(point.X, point.Y));
                var leader = new AvaloniaPolyline
                {
                    Points = points,
                    Stroke = SolidBrush(_chart.ResolveDataLabelLeaderLineColor(_theme) ?? new CellColor(0x80, 0x80, 0x80)),
                    StrokeThickness = double.IsFinite(_chart.DataLabelLeaderLineThickness) && _chart.DataLabelLeaderLineThickness > 0
                        ? _chart.DataLabelLeaderLineThickness : 1,
                    StrokeDashArray = ToAvaloniaStrokeDashArray(_chart.DataLabelLeaderLineDashStyle),
                    IsHitTestVisible = false,
                };
                if (clipToPlot)
                    leader.Clip = new RectangleGeometry(new Rect(plot.Left, plot.Top, plot.Width, plot.Height));
                canvas.Children.Add(leader);
            }

            var labelFill = pointFormat?.ResolveFillColor(_theme)
                ?? seriesFormat?.ResolveFillColor(_theme)
                ?? _chart.ResolveDataLabelFillColor(_theme);
            var labelBorder = pointFormat?.ResolveBorderColor(_theme)
                ?? seriesFormat?.ResolveBorderColor(_theme)
                ?? _chart.ResolveDataLabelBorderColor(_theme);
            var labelFillBrush = !isFunnel && labelFill is { } fillColor
                ? SolidBrush(fillColor)
                : !isFunnel && _chart.ShowDataLabelCallouts
                    ? SolidBrush(0xFF, 0xFF, 0xFF, 235)
                    : null;
            var labelBorderBrush = !isFunnel && labelBorder is { } borderColor
                ? SolidBrush(borderColor)
                : !isFunnel && _chart.ShowDataLabelCallouts
                    ? SolidBrush(_chart.ResolveDataLabelLeaderLineColor(_theme) ?? new CellColor(0x80, 0x80, 0x80))
                    : null;
            var labelBorderThickness = isFunnel
                ? 0
                : pointFormat?.BorderThickness
                  ?? seriesFormat?.BorderThickness
                  ?? (_chart.DataLabelBorderThickness > 0
                      ? _chart.DataLabelBorderThickness
                      : _chart.ShowDataLabelCallouts ? _chart.DataLabelLeaderLineThickness : 0);

            // Point formats can use a larger font than the chart-wide setting. Recenter the label
            // around its layout anchor so the override grows in both directions instead of drifting.
            var labelRuns = isFunnel ? null :
                ChartAxisTitleRuns.ReadStyledDataLabel(pointFormat?.CustomTextXml, box.Text, _theme);
            var labelText = new TextBlock
            {
                Text = labelRuns is null ? box.Text : null,
                FontFamily = ChartUiFontFamily,
                FontSize = fontSize,
                Foreground = textBrush,
                TextAlignment = TextAlignment.Center,
            };
            if (labelRuns is not null)
                ChartAxisTitleRunRenderer.Apply(labelText, labelRuns, 1);
            // Chart layout already measured this label using the chart-wide font. Scale that
            // measured box for the point override instead of asking Avalonia's platform font
            // manager here; renderers also run in headless/capture contexts without one.
            var fontScale = box.FontSize.HasValue ? 1 : defaultFontSize > 0 ? fontSize / defaultFontSize : 1;
            var labelWidth = Math.Max(1, box.Bounds.Width * fontScale);
            var labelHeight = Math.Max(1, box.Bounds.Height * fontScale);
            var labelBounds = new LayoutRect(
                box.Anchor.X - (labelWidth / 2),
                box.Anchor.Y - (labelHeight / 2),
                labelWidth,
                labelHeight);
            var labelVisual = new Canvas
            {
                Width = labelWidth,
                Height = labelHeight,
                IsHitTestVisible = false,
            };
            var labelAngle = !isFunnel && double.IsFinite(_chart.DataLabelAngle)
                ? _chart.DataLabelAngle
                : 0;
            if (Math.Abs(labelAngle) > 0.5)
            {
                // Rotate text and its optional callout box together around the shared label anchor,
                // matching WPF's TextAnnotation.TextRotation for Cartesian labels.
                labelVisual.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
                labelVisual.RenderTransform = new RotateTransform(labelAngle);
            }
            if (clipToPlot)
                labelVisual.Clip = DataLabelPlotClip(plot, labelBounds, labelAngle);

            // Draw label background box when fill or border is set.
            if (labelFillBrush is not null || (labelBorderBrush is not null && labelBorderThickness > 0))
            {
                var bg = new AvaloniaRectangle
                {
                    Width = labelWidth,
                    Height = labelHeight,
                    Fill = labelFillBrush ?? Brushes.Transparent,
                    Stroke = labelBorderBrush,
                    StrokeThickness = labelBorderBrush is not null ? labelBorderThickness : 0,
                };
                labelVisual.Children.Add(bg);
            }

            var keyGutter = box.LegendKeyWidth * fontScale;
            if (keyGutter > 0)
            {
                var keySize = Math.Min(labelHeight, Math.Max(1, keyGutter - (string.IsNullOrEmpty(box.Text) ? 0 : 3 * fontScale)));
                var key = ChartDataLabelLegendKeyPlanner.Resolve(_chart, box.SeriesIndex, box.PointIndex, series, _theme, ThemePalette);
                var centerY = labelHeight / 2;
                if (key.IsSymbol)
                {
                    if (key.DrawLine)
                    {
                        var line = new Line
                        {
                            StartPoint = new AvaloniaPoint(0, centerY), EndPoint = new AvaloniaPoint(keySize, centerY),
                            Stroke = SolidBrush(key.Stroke, AlphaByte(key.StrokeOpacity, 255)),
                            StrokeThickness = Math.Min(keySize / 2, key.StrokeWidth),
                            StrokeDashArray = ToAvaloniaStrokeDashArray(key.Dash)
                        };
                        labelVisual.Children.Add(line);
                    }
                    var marker = BuildMarker(key.Marker, keySize / 2, centerY,
                        SolidBrush(key.MarkerFill, AlphaByte(key.MarkerFillOpacity, 255)),
                        SolidBrush(key.MarkerStroke, AlphaByte(key.MarkerStrokeOpacity, 255)),
                        Math.Min(keySize / 2, MarkerRadiusFor(key.MarkerSize)), key.MarkerStrokeWidth);
                    if (marker is not null)
                        labelVisual.Children.Add(marker);
                }
                else if (key.Fill is { } color)
                {
                    var swatch = new AvaloniaRectangle
                    {
                        Width = keySize, Height = keySize, Fill = SolidBrush(color, AlphaByte(key.FillOpacity, 255))
                    };
                    Canvas.SetLeft(swatch, 0);
                    Canvas.SetTop(swatch, (labelHeight - keySize) / 2);
                    labelVisual.Children.Add(swatch);
                }
            }
            labelText.Width = Math.Max(0, labelWidth - keyGutter);
            labelText.Height = labelHeight;
            labelText.VerticalAlignment = AvaloniaVerticalAlignment.Center;
            Canvas.SetLeft(labelText, keyGutter);
            labelVisual.Children.Add(labelText);
            Canvas.SetLeft(labelVisual, labelBounds.Left);
            Canvas.SetTop(labelVisual, labelBounds.Top);
            canvas.Children.Add(labelVisual);
        }
    }

    // Clip geometry is in the label's local coordinates, before its rotation is applied.
    private static Geometry DataLabelPlotClip(LayoutRect plot, LayoutRect label, double angle)
    {
        if (Math.Abs(angle) <= 0.5)
            return new RectangleGeometry(new Rect(plot.Left - label.Left, plot.Top - label.Top, plot.Width, plot.Height));

        var radians = -angle * Math.PI / 180;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        var cx = label.Width / 2;
        var cy = label.Height / 2;
        AvaloniaPoint Local(double x, double y)
        {
            var dx = x - label.Left - cx;
            var dy = y - label.Top - cy;
            return new AvaloniaPoint(cx + dx * cos - dy * sin, cy + dx * sin + dy * cos);
        }

        var figure = new PathFigure { StartPoint = Local(plot.Left, plot.Top), IsClosed = true, Segments = new PathSegments() };
        figure.Segments!.Add(new LineSegment { Point = Local(plot.Right, plot.Top) });
        figure.Segments.Add(new LineSegment { Point = Local(plot.Right, plot.Bottom) });
        figure.Segments.Add(new LineSegment { Point = Local(plot.Left, plot.Bottom) });
        return new PathGeometry { Figures = new PathFigures { figure } };
    }

    // ── Colors ──────────────────────────────────────────────────────────────

    private IBrush SeriesFill(int seriesIndex, byte? alpha = null)
    {
        var color = ChartStylePlanner.ResolveSeriesPaint(_chart, seriesIndex, _theme, ThemePalette).FillColor;
        return SolidBrush(color, ResolveSeriesFillAlpha(seriesIndex, alpha ?? byte.MaxValue));
    }

    private IBrush SeriesStroke(int seriesIndex)
    {
        var color = ChartStylePlanner.ResolveSeriesPaint(_chart, seriesIndex, _theme, ThemePalette).StrokeColor;
        var format = FindSeriesFormat(seriesIndex);
        var alpha = format?.StrokeAlpha is { } strokeOpacity
            ? (byte)Math.Clamp(Math.Round(strokeOpacity * byte.MaxValue), byte.MinValue, byte.MaxValue)
            : format?.ResolveStrokeColor(_theme) is null && format?.ResolveFillColor(_theme) is not null
                ? ResolveSeriesFillAlpha(seriesIndex, byte.MaxValue)
                : byte.MaxValue;
        return SolidBrush(color, alpha);
    }

    private IBrush PaletteFill(int index, byte alpha = 0xFF) => SolidBrush(ThemePaletteColor(index), alpha);

    private byte ResolveSeriesFillAlpha(int seriesIndex, byte fallback) =>
        FindSeriesFormat(seriesIndex)?.FillAlpha is { } opacity
            ? (byte)Math.Clamp(Math.Round(opacity * byte.MaxValue), byte.MinValue, byte.MaxValue)
            : fallback;

    private (IBrush? Stroke, double Thickness) PointOutline(int series, int point, IBrush? fallback, double thickness)
    {
        var format = ChartStylePlanner.FindPointFillFormat(_chart, series, point);
        if (format?.NoLine == true)
            return (null, 0);
        var color = format?.ResolveStrokeColor(_theme);
        var stroke = color is not null || format?.StrokeAlpha is not null
            ? PointMarkerBrush(color, format?.StrokeAlpha, fallback ?? Brushes.Black)
            : fallback ?? (format?.StrokeThickness is not null ? Brushes.Black : null);
        return (stroke, format?.StrokeThickness ?? (thickness > 0 ? thickness : color is not null ? 0.75 : 0));
    }

    private static IBrush PointMarkerBrush(CellColor? color, double? opacity, IBrush fallback)
    {
        if (color is { } explicitColor)
            return SolidBrush(explicitColor, AlphaByte(opacity, 255));
        if (opacity is not null && fallback is ISolidColorBrush solid)
            return SolidBrush(solid.Color.R, solid.Color.G, solid.Color.B, AlphaByte(opacity, 255));
        return fallback;
    }

    private static byte AlphaByte(double? opacity, byte fallback) =>
        opacity is { } value && double.IsFinite(value)
            ? (byte)Math.Clamp(Math.Round(value * byte.MaxValue), byte.MinValue, byte.MaxValue)
            : fallback;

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

    private static IBrush SolidBrush(CellColor color, byte alpha = 0xFF) => SolidBrush(color.R, color.G, color.B, alpha);

    private static IBrush SolidBrush(byte r, byte g, byte b, byte a = 0xFF) =>
        new ImmutableSolidColorBrush(Color.FromArgb(a, r, g, b));
}
