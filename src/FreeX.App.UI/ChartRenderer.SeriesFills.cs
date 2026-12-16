using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Runtime.CompilerServices;
using Free.Shared.Drawing;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.Rendering;
using FreeX.Core.Model;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Annotations;
using OxyPlot.Series;

namespace FreeX.App.UI;

public static partial class ChartRenderer
{
    private static readonly ConditionalWeakTable<WorkbookTheme, SurfaceFillBrushCache> SurfaceFillBrushCaches = new();

    /// <summary>
    /// Adds image-backed series fills for rectangular chart families.
    /// The annotation is below the OxyPlot series; the series itself still supplies its authored
    /// outline and any item-specific fill. The same PlotModel is used by the PNG/export path.
    /// </summary>
    private static void ApplySeriesImageFills(PlotModel model, ChartModel chart, WorkbookTheme theme)
    {
        if (chart.Type is not (ChartType.Column or ChartType.ThreeDColumn or ChartType.Bar or ChartType.ThreeDBar or
            ChartType.StackedColumn or ChartType.PercentStackedColumn or
            ChartType.StackedBar or ChartType.PercentStackedBar) ||
            // Image annotations are below every series; an area overlay can otherwise cover a
            // bar's image regardless of the authored combo-series z-order.
            chart.ComboAreaSeriesIndexes.Count != 0)
        {
            return;
        }

        if (chart.Type is ChartType.Column or ChartType.ThreeDColumn or ChartType.StackedColumn or ChartType.PercentStackedColumn or
            ChartType.StackedBar or ChartType.PercentStackedBar)
        {
            // RectangleBarItems carry their exact grouped, stacked, or date-category bounds, so
            // both orientations can use the same fill path without guessing category geometry.
            var series = model.Series.OfType<RectangleBarSeries>().ToArray();
            var mappedSeriesCount = series.OfType<SeriesFillRectangleBarSeries>().Count(candidate => candidate.ChartSeriesIndex >= 0);
            for (var seriesPosition = 0; seriesPosition < series.Length; seriesPosition++)
            {
                var rectangles = series[seriesPosition];
                var seriesIndex = rectangles is SeriesFillRectangleBarSeries mapped && mapped.ChartSeriesIndex >= 0
                    ? mapped.ChartSeriesIndex
                    : mappedSeriesCount == 0 && chart.Type == ChartType.Column
                        ? seriesPosition
                        : -1;
                if (seriesIndex < 0)
                    continue;

                var seriesFormat = GetSeriesFormat(chart, seriesIndex);
                var fillImage = chart.VaryColorsByPoint != true && seriesFormat?.NoFill != true &&
                    ChartSeriesFillPlanner.Plan(seriesFormat?.RawFillXml, theme) is { } fillPlan
                        ? CreateSeriesFillImage(fillPlan)
                        : null;

                if (fillImage is not null && rectangles is SeriesFillRectangleBarSeries legendSeries)
                {
                    legendSeries.LegendFillImage = fillImage;
                    rectangles.FillColor = OxyColors.Transparent;
                }
                for (var pointIndex = 0; pointIndex < rectangles.Items.Count; pointIndex++)
                {
                    var item = rectangles.Items[pointIndex];
                    if (!item.Color.IsAutomatic() || item.X1 == item.X0 || item.Y1 == item.Y0)
                        continue;

                    var sourcePointIndex = rectangles is SeriesFillRectangleBarSeries sourceMapped &&
                        pointIndex < sourceMapped.SourcePointIndexes.Count
                            ? sourceMapped.SourcePointIndexes[pointIndex]
                            : pointIndex;
                    var pointFormat = ChartStylePlanner.FindPointFillFormat(chart, seriesIndex, sourcePointIndex);
                    if (pointFormat?.NoFill == true)
                    {
                        item.Color = OxyColors.Transparent;
                        continue;
                    }
                    if (pointFormat?.RawFillXml is { Length: > 0 } pointRawFill)
                    {
                        var pointPlan = ChartSeriesFillPlanner.Plan(pointRawFill, theme);
                        var pointImage = pointPlan is null ? null : CreateSeriesFillImage(pointPlan);
                        if (pointImage is not null)
                        {
                            model.Annotations.Add(new SeriesFillImageAnnotation(
                                pointImage.Image,
                                pointImage.Width,
                                pointImage.Height,
                                pointImage.Tile,
                                item.X0,
                                item.Y0,
                                item.X1,
                                item.Y1,
                                rectangles.XAxisKey,
                                rectangles.YAxisKey));
                        }
                        // Keep an unsupported or unresolved authored point fill from falling
                        // through to the series image or the renderer's palette color.
                        item.Color = OxyColors.Transparent;
                        continue;
                    }
                    if (fillImage is null)
                        continue;

                    model.Annotations.Add(new SeriesFillImageAnnotation(
                        fillImage.Image,
                        fillImage.Width,
                        fillImage.Height,
                        fillImage.Tile,
                        item.X0,
                        item.Y0,
                        item.X1,
                        item.Y1,
                        rectangles.XAxisKey,
                        rectangles.YAxisKey));
                    // Set only the individual item paint transparent. Keeping the series fill color
                    // intact preserves OxyPlot's legend swatch and leaves unrelated items unchanged.
                    item.Color = OxyColors.Transparent;
                }
            }
            return;
        }

        ApplyHorizontalBarImageFills(model, chart, theme);
    }

    private static void ApplyHorizontalBarImageFills(PlotModel model, ChartModel chart, WorkbookTheme theme)
    {
        // OxyPlot builds each BarSeriesManager from visible series only.
        var barSeries = model.Series.OfType<BarSeries>().Where(series => series.IsVisible).ToArray();
        if (barSeries.Length == 0)
            return;

        // OxyPlot's BarSeriesManager places clustered bars using category-specific widths and
        // offsets. Reproduce that layout for unstacked groups so image annotations occupy the
        // actual bar rectangles, including when a series omits a category.
        foreach (var axisGroup in barSeries.GroupBy(series =>
                     (Category: ResolveBarAxis(model, series.YAxisKey, AxisPosition.Left),
                      Value: ResolveBarAxis(model, series.XAxisKey, AxisPosition.Bottom))))
        {
            if (axisGroup.Key.Category is not CategoryAxis categoryAxis || axisGroup.Key.Value is null ||
                axisGroup.Any(series => series.IsStacked))
            {
                continue;
            }

            var group = axisGroup.ToArray();
            // BarSeriesManager.UpdateLabels uses explicit axis labels when present, otherwise the
            // largest series item count; it does not infer a longer axis from explicit indices.
            var categoryCount = categoryAxis.Labels.Count > 0
                ? categoryAxis.Labels.Count
                : group.Max(series => series.Items.Count);
            if (categoryCount == 0 || !double.IsFinite(categoryAxis.GapWidth) || categoryAxis.GapWidth <= -1)
                continue;

            var totalWidthPerCategory = new double[categoryCount];
            foreach (var series in group)
            for (var itemIndex = 0; itemIndex < series.Items.Count; itemIndex++)
            {
                var item = series.Items[itemIndex];
                var categoryIndex = item.CategoryIndex >= 0 ? item.CategoryIndex : itemIndex;
                if (categoryIndex >= 0 && categoryIndex < categoryCount)
                    totalWidthPerCategory[categoryIndex] += series.BarWidth;
            }

            var maxWidth = totalWidthPerCategory.Max();
            if (maxWidth <= 0 || !double.IsFinite(maxWidth))
                continue;

            var widthScale = 1 / (1 + categoryAxis.GapWidth) / maxWidth;
            var actualWidths = group.ToDictionary(series => series, series => series.BarWidth * widthScale);
            var offsets = totalWidthPerCategory
                .Select(width => 0.5 - (width * widthScale * 0.5))
                .ToArray();

            foreach (var bars in group)
            {
                var seriesIndex = bars is SeriesFillBarSeries mappedBars ? mappedBars.ChartSeriesIndex : 0;
                var format = GetSeriesFormat(chart, seriesIndex);
                var fillImage = chart.VaryColorsByPoint == true || format is null || format.NoFill ||
                    ChartSeriesFillPlanner.Plan(format.RawFillXml, theme) is not { } fillPlan
                        ? null
                        : CreateSeriesFillImage(fillPlan);
                if (fillImage is not null && bars is SeriesFillBarSeries legendBarSeries)
                {
                    legendBarSeries.LegendFillImage = fillImage;
                    bars.FillColor = OxyColors.Transparent;
                }

                var actualBarWidth = actualWidths[bars];
                for (var itemIndex = 0; itemIndex < bars.Items.Count; itemIndex++)
                {
                    var item = bars.Items[itemIndex];
                    var categoryIndex = item.CategoryIndex >= 0 ? item.CategoryIndex : itemIndex;
                    if (categoryIndex < 0 || categoryIndex >= categoryCount)
                        continue;

                    // Invalid values remain part of the manager's slot-width calculation, but
                    // OxyPlot skips them before consuming a render offset.
                    if (!bars.XAxis.IsValidValue(item.Value))
                        continue;

                    var categoryValue = categoryIndex - 0.5 + offsets[categoryIndex];
                    var pointFormat = ChartStylePlanner.FindPointFillFormat(chart, seriesIndex, categoryIndex);
                    if (item.Color.IsAutomatic() && pointFormat?.NoFill == true)
                    {
                        item.Color = OxyColors.Transparent;
                    }
                    else if (item.Color.IsAutomatic() && pointFormat?.RawFillXml is { Length: > 0 } pointRawFill)
                    {
                        var pointPlan = ChartSeriesFillPlanner.Plan(pointRawFill, theme);
                        var pointImage = pointPlan is null ? null : CreateSeriesFillImage(pointPlan);
                        if (pointImage is not null && item.Value != bars.BaseValue)
                        {
                            model.Annotations.Add(new SeriesFillImageAnnotation(
                                pointImage.Image,
                                pointImage.Width,
                                pointImage.Height,
                                pointImage.Tile,
                                bars.BaseValue,
                                categoryValue,
                                item.Value,
                                categoryValue + actualBarWidth,
                                bars.XAxisKey,
                                bars.YAxisKey));
                        }
                        item.Color = OxyColors.Transparent;
                    }
                    else if (fillImage is not null && item.Color.IsAutomatic() && item.Value != bars.BaseValue &&
                        !(format?.InvertIfNegative == true && item.Value < bars.BaseValue))
                    {
                        model.Annotations.Add(new SeriesFillImageAnnotation(
                            fillImage.Image,
                            fillImage.Width,
                            fillImage.Height,
                            fillImage.Tile,
                            bars.BaseValue,
                            categoryValue,
                            item.Value,
                            categoryValue + actualBarWidth,
                            bars.XAxisKey,
                            bars.YAxisKey));
                        // Keep the native series outline and reveal only this point's image fill.
                        item.Color = OxyColors.Transparent;
                    }

                    offsets[categoryIndex] += actualBarWidth;
                }
            }
        }
    }

    private static Axis? ResolveBarAxis(PlotModel model, string? key, AxisPosition defaultPosition)
    {
        var defaultAxis = model.Axes.FirstOrDefault(axis => axis.Position == defaultPosition);
        if (!string.IsNullOrEmpty(key))
            return model.Axes.FirstOrDefault(axis => string.Equals(axis.Key, key, StringComparison.Ordinal)) ?? defaultAxis;

        return defaultAxis;
    }

    private static SeriesFillImage? CreateSeriesFillImage(ChartSeriesFillPlan plan)
    {
        if (plan.Gradient is { } gradient)
        {
            const int size = 128;
            if (gradient.Type == CellGradientFillType.Path)
            {
                const int stride = size * 4;
                var bitmap = new WriteableBitmap(size, size, 96, 96, PixelFormats.Pbgra32, null);
                bitmap.WritePixels(
                    new Int32Rect(0, 0, size, size),
                    ChartSeriesPathGradientRasterizer.RasterizePbgra32(gradient, size, size, stride),
                    stride,
                    0);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var stream = new System.IO.MemoryStream();
                encoder.Save(stream);
                return new SeriesFillImage(new OxyImage(stream.ToArray()), size, size, false);
            }

            var brush = CreateGradientBrush(gradient);
            if (brush is null)
                return null;
            return new SeriesFillImage(EncodeDrawing(size, size, dc => dc.DrawRectangle(brush, null, new Rect(0, 0, size, size))), size, size, false);
        }

        if (plan.Pattern is { } pattern)
        {
            var width = Math.Clamp((int)Math.Ceiling(pattern.Recipe.TileWidth), 1, 128);
            var height = Math.Clamp((int)Math.Ceiling(pattern.Recipe.TileHeight), 1, 128);
            return new SeriesFillImage(EncodeDrawing(width, height, dc => DrawPatternTile(dc, pattern, width, height)), width, height, true);
        }

        return null;
    }

    internal static Brush? CreateSurfaceFillBrush(string? rawFillXml, WorkbookTheme theme)
    {
        if (string.IsNullOrWhiteSpace(rawFillXml))
            return null;

        var cache = SurfaceFillBrushCaches.GetValue(theme, static _ => new SurfaceFillBrushCache());
        lock (cache.Gate)
        {
            if (cache.Brushes.TryGetValue(rawFillXml, out var cached))
                return cached;
        }

        var plan = ChartSeriesFillPlanner.Plan(rawFillXml, theme);
        if (plan is null)
            return null;

        Brush? brush;
        if (plan.Gradient is { Type: not CellGradientFillType.Path } gradient &&
            CreateGradientBrush(gradient) is { } gradientBrush)
        {
            gradientBrush.Freeze();
            brush = gradientBrush;
        }
        else
        {
            if (CreateSeriesFillImage(plan) is not { } image)
                return null;

            var bitmap = new BitmapImage();
            using (var stream = new System.IO.MemoryStream(image.Image.GetData(), writable: false))
            {
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
            }

            brush = new ImageBrush(bitmap)
            {
                Stretch = image.Tile ? Stretch.None : Stretch.Fill,
                TileMode = image.Tile ? TileMode.Tile : TileMode.None,
                Viewbox = image.Tile ? new Rect(0, 0, image.Width, image.Height) : new Rect(0, 0, 1, 1),
                ViewboxUnits = image.Tile ? BrushMappingMode.Absolute : BrushMappingMode.RelativeToBoundingBox,
                Viewport = image.Tile ? new Rect(0, 0, image.Width, image.Height) : new Rect(0, 0, 1, 1),
                ViewportUnits = image.Tile ? BrushMappingMode.Absolute : BrushMappingMode.RelativeToBoundingBox,
            };
            brush.Freeze();
        }

        lock (cache.Gate)
        {
            if (cache.Brushes.TryGetValue(rawFillXml, out var cached))
                return cached;

            if (cache.Brushes.Count == SurfaceFillBrushCache.Capacity)
                cache.Brushes.Remove(cache.InsertionOrder.Dequeue());
            cache.Brushes.Add(rawFillXml, brush);
            cache.InsertionOrder.Enqueue(rawFillXml);
        }
        return brush;
    }

    private sealed class SurfaceFillBrushCache
    {
        internal const int Capacity = 64;
        internal object Gate { get; } = new();
        internal Dictionary<string, Brush> Brushes { get; } = new(StringComparer.Ordinal);
        internal Queue<string> InsertionOrder { get; } = new();
    }

    private static bool TryCreatePlotAreaFillAnnotation(
        PlotModel model,
        string? rawFillXml,
        WorkbookTheme theme)
    {
        var plan = ChartSeriesFillPlanner.Plan(rawFillXml, theme);
        if (plan is null || CreateSeriesFillImage(plan) is not { } image)
            return false;

        model.Annotations.Add(new PlotAreaFillImageAnnotation(image));
        return true;
    }

    private static Brush? CreateGradientBrush(ChartSeriesGradientFill gradient)
    {
        if (gradient.Stops.Count == 0)
            return null;

        var materialized = CellFillMaterializationPlanner.PlanGradient(
            new CellGradientFill
            {
                Type = gradient.Type,
                Degree = gradient.Degree,
                Left = gradient.Left,
                Right = gradient.Right,
                Top = gradient.Top,
                Bottom = gradient.Bottom,
                Stops = gradient.Stops.Select(stop => new CellGradientStop(stop.Offset, stop.Color)).ToArray(),
            },
            EmptyCellGradientBehavior.Materialize);
        if (materialized is null)
            return null;

        GradientBrush brush;
        if (materialized.Kind == CellFillBackgroundKind.RadialGradient)
        {
            brush = new RadialGradientBrush
            {
                MappingMode = BrushMappingMode.RelativeToBoundingBox,
                Center = new Point(materialized.Center.X, materialized.Center.Y),
                GradientOrigin = new Point(materialized.Origin.X, materialized.Origin.Y),
                RadiusX = materialized.RadiusX,
                RadiusY = materialized.RadiusY,
                SpreadMethod = GradientSpreadMethod.Pad,
            };
        }
        else
        {
            brush = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.RelativeToBoundingBox,
                StartPoint = new Point(materialized.Start.X, materialized.Start.Y),
                EndPoint = new Point(materialized.End.X, materialized.End.Y),
                SpreadMethod = GradientSpreadMethod.Pad,
            };
        }

        foreach (var stop in gradient.Stops.OrderBy(stop => stop.Offset))
            brush.GradientStops.Add(new GradientStop(ToWpfColor(stop.Color, stop.Opacity), Math.Clamp(stop.Offset, 0, 1)));
        return brush;
    }

    private static void DrawPatternTile(DrawingContext dc, ChartSeriesPatternFill pattern, int width, int height)
    {
        foreach (var primitive in pattern.Recipe.Primitives)
        {
            var (color, opacity) = primitive.ColorRole == DrawingMlPatternFillColorRole.Foreground
                ? (pattern.Foreground, pattern.ForegroundOpacity)
                : (pattern.Background, pattern.BackgroundOpacity);
            if (color is not { } resolvedColor || opacity <= 0)
                continue;

            var brush = new SolidColorBrush(ToWpfColor(resolvedColor, opacity));
            switch (primitive)
            {
                case DrawingMlPatternFillRectangle rectangle:
                    dc.DrawRectangle(brush, null, new Rect(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height));
                    break;
                case DrawingMlPatternFillLine line:
                    dc.DrawLine(new Pen(brush, Math.Max(0.1, line.StrokeWidth)),
                        new Point(line.Start.X, line.Start.Y), new Point(line.End.X, line.End.Y));
                    break;
                case DrawingMlPatternFillEllipse ellipse:
                    dc.DrawEllipse(brush, null, new Point(ellipse.CenterX, ellipse.CenterY), ellipse.RadiusX, ellipse.RadiusY);
                    break;
            }
        }
    }

    private static OxyImage EncodeDrawing(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
            draw(context);

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new System.IO.MemoryStream();
        encoder.Save(stream);
        return new OxyImage(stream.ToArray());
    }

    private sealed class PlotAreaFillImageAnnotation : Annotation
    {
        private readonly SeriesFillImage _image;

        public PlotAreaFillImageAnnotation(SeriesFillImage image)
        {
            _image = image;
            Layer = AnnotationLayer.BelowSeries;
        }

        public override void Render(IRenderContext rc)
        {
            if (PlotModel is null)
                return;

            var plotArea = PlotModel.PlotArea;
            if (plotArea.Width <= 0 || plotArea.Height <= 0)
                return;

            rc.PushClip(plotArea);
            try
            {
                if (!_image.Tile)
                {
                    rc.DrawImage(_image.Image, 0, 0, _image.Width, _image.Height,
                        plotArea.Left, plotArea.Top, plotArea.Width, plotArea.Height, 1, true);
                    return;
                }

                for (var y = plotArea.Top; y < plotArea.Bottom; y += _image.Height)
                {
                    var drawHeight = Math.Min(_image.Height, plotArea.Bottom - y);
                    for (var x = plotArea.Left; x < plotArea.Right; x += _image.Width)
                    {
                        var drawWidth = Math.Min(_image.Width, plotArea.Right - x);
                        rc.DrawImage(_image.Image, 0, 0, drawWidth, drawHeight,
                            x, y, drawWidth, drawHeight, 1, true);
                    }
                }
            }
            finally
            {
                rc.PopClip();
            }
        }
    }

    private static Color ToWpfColor(CellColor color, double opacity) =>
        Color.FromArgb((byte)Math.Clamp(Math.Round(Math.Clamp(opacity, 0, 1) * byte.MaxValue), 0, byte.MaxValue), color.R, color.G, color.B);

    private sealed record SeriesFillImage(OxyImage Image, int Width, int Height, bool Tile);

    private sealed class SeriesFillRectangleBarSeries : RectangleBarSeries
    {
        public int ChartSeriesIndex { get; init; } = -1;

        public List<int> SourcePointIndexes { get; } = [];

        public SeriesFillImage? LegendFillImage { get; set; }

        public override void RenderLegend(IRenderContext rc, OxyRect legendBox)
        {
            if (LegendFillImage is null)
            {
                base.RenderLegend(rc, legendBox);
                return;
            }

            base.RenderLegend(rc, legendBox);
            DrawLegendImage(rc, legendBox, LegendFillImage);
            if (!StrokeColor.IsAutomatic() && !StrokeColor.IsUndefined() && StrokeThickness > 0)
                rc.DrawRectangle(legendBox, OxyColors.Transparent, StrokeColor, StrokeThickness, EdgeRenderingMode.Automatic);
        }
    }

    private sealed class SeriesFillBarSeries : BarSeries
    {
        public int ChartSeriesIndex { get; init; } = -1;

        public SeriesFillImage? LegendFillImage { get; set; }

        public override void RenderLegend(IRenderContext rc, OxyRect legendBox)
        {
            if (LegendFillImage is null)
            {
                base.RenderLegend(rc, legendBox);
                return;
            }

            base.RenderLegend(rc, legendBox);
            DrawLegendImage(rc, legendBox, LegendFillImage);
            if (!StrokeColor.IsAutomatic() && !StrokeColor.IsUndefined() && StrokeThickness > 0)
                rc.DrawRectangle(legendBox, OxyColors.Transparent, StrokeColor, StrokeThickness, EdgeRenderingMode.Automatic);
        }
    }

    private static void DrawLegendImage(IRenderContext rc, OxyRect legendBox, SeriesFillImage fill)
    {
        rc.PushClip(legendBox);
        try
        {
            if (!fill.Tile)
            {
                rc.DrawImage(fill.Image, 0, 0, fill.Width, fill.Height,
                    legendBox.Left, legendBox.Top, legendBox.Width, legendBox.Height, 1, true);
                return;
            }

            for (var y = legendBox.Top; y < legendBox.Bottom; y += fill.Height)
            {
                var drawHeight = Math.Min(fill.Height, legendBox.Bottom - y);
                for (var x = legendBox.Left; x < legendBox.Right; x += fill.Width)
                {
                    var drawWidth = Math.Min(fill.Width, legendBox.Right - x);
                    rc.DrawImage(fill.Image, 0, 0, drawWidth, drawHeight,
                        x, y, drawWidth, drawHeight, 1, true);
                }
            }
        }
        finally
        {
            rc.PopClip();
        }
    }

    private sealed class SeriesFillImageAnnotation : Annotation
    {
        private readonly OxyImage _image;
        private readonly int _imageWidth;
        private readonly int _imageHeight;
        private readonly bool _tile;
        private readonly double _x0;
        private readonly double _y0;
        private readonly double _x1;
        private readonly double _y1;

        public SeriesFillImageAnnotation(
            OxyImage image,
            int imageWidth,
            int imageHeight,
            bool tile,
            double x0,
            double y0,
            double x1,
            double y1,
            string? xAxisKey,
            string? yAxisKey)
        {
            _image = image;
            _imageWidth = imageWidth;
            _imageHeight = imageHeight;
            _tile = tile;
            _x0 = x0;
            _y0 = y0;
            _x1 = x1;
            _y1 = y1;
            XAxisKey = xAxisKey;
            YAxisKey = yAxisKey;
            ClipByXAxis = true;
            ClipByYAxis = true;
            Layer = AnnotationLayer.BelowSeries;
        }

        public override void Render(IRenderContext rc)
        {
            if (XAxis is null || YAxis is null)
                return;

            var first = Transform(new DataPoint(_x0, _y0));
            var last = Transform(new DataPoint(_x1, _y1));
            if (!double.IsFinite(first.X) || !double.IsFinite(first.Y) || !double.IsFinite(last.X) || !double.IsFinite(last.Y))
                return;

            var left = Math.Min(first.X, last.X);
            var top = Math.Min(first.Y, last.Y);
            var width = Math.Abs(last.X - first.X);
            var height = Math.Abs(last.Y - first.Y);
            if (width <= 0 || height <= 0)
                return;

            var plotArea = PlotModel?.PlotArea ?? new OxyRect(left, top, width, height);
            rc.PushClip(plotArea);
            try
            {
                if (!_tile)
                {
                    rc.DrawImage(_image, 0, 0, _imageWidth, _imageHeight, left, top, width, height, 1, true);
                    return;
                }

                for (var y = top; y < top + height; y += _imageHeight)
                {
                    var drawHeight = Math.Min(_imageHeight, top + height - y);
                    var sourceHeight = _imageHeight * drawHeight / _imageHeight;
                    for (var x = left; x < left + width; x += _imageWidth)
                    {
                        var drawWidth = Math.Min(_imageWidth, left + width - x);
                        var sourceWidth = _imageWidth * drawWidth / _imageWidth;
                        rc.DrawImage(_image, 0, 0, sourceWidth, sourceHeight, x, y, drawWidth, drawHeight, 1, true);
                    }
                }
            }
            finally
            {
                rc.PopClip();
            }
        }
    }

    /// <summary>
    /// PieSeries has color-only slice fills. This adapter lets OxyPlot keep ownership of slice
    /// geometry, labels, explosion, and hit testing while complex point fills are drawn as clipped
    /// images in the exact polygon OxyPlot generated for each slice.
    /// </summary>
    private sealed class ComplexFillPieSeries : PieSeries
    {
        private readonly List<ChartSeriesFillPlan?> _pointFillPlans = [];

        public void AddPointFillPlan(ChartSeriesFillPlan? plan) => _pointFillPlans.Add(plan);

        public ChartSeriesFillPlan? GetPointFillPlan(int pointIndex) =>
            pointIndex >= 0 && pointIndex < _pointFillPlans.Count ? _pointFillPlans[pointIndex] : null;

        public override void Render(IRenderContext rc) =>
            base.Render(new PieFillRenderContext(rc, _pointFillPlans));
    }

    private sealed class ComplexFillPieLegendSeries(ChartSeriesFillPlan fillPlan) : ScatterSeries
    {
        public override void RenderLegend(IRenderContext rc, OxyRect legendBox) =>
            base.RenderLegend(new PieFillRenderContext(rc, [], fillPlan), legendBox);
    }

    private sealed class PieFillRenderContext : IRenderContext
    {
        private readonly IRenderContext _inner;
        private readonly IReadOnlyList<ChartSeriesFillPlan?> _pointFillPlans;
        private readonly ChartSeriesFillPlan? _legendFillPlan;
        private int _polygonIndex;
        private int _ellipseIndex;
        private bool _legendFillConsumed;

        public PieFillRenderContext(
            IRenderContext inner,
            IReadOnlyList<ChartSeriesFillPlan?> pointFillPlans,
            ChartSeriesFillPlan? legendFillPlan = null)
        {
            _inner = inner;
            _pointFillPlans = pointFillPlans;
            _legendFillPlan = legendFillPlan;
        }

        public bool RendersToScreen => _inner.RendersToScreen;
        public int ClipCount => _inner.ClipCount;

        public void DrawEllipse(OxyRect extents, OxyColor fill, OxyColor stroke, double thickness, EdgeRenderingMode edgeRenderingMode)
        {
            var ellipseIndex = _ellipseIndex++;
            var fillPlan = ellipseIndex < _pointFillPlans.Count ? _pointFillPlans[ellipseIndex] : null;
            var isLegendFill = false;
            if (fillPlan is null && !_legendFillConsumed && _legendFillPlan is { } legendPlan)
            {
                fillPlan = legendPlan;
                isLegendFill = true;
            }

            if (fillPlan is null || !TryDrawPointFillPolygon(EllipsePolygon(extents), fillPlan))
            {
                _inner.DrawEllipse(extents, fill, stroke, thickness, edgeRenderingMode);
                return;
            }

            if (isLegendFill)
                _legendFillConsumed = true;
            _inner.DrawEllipse(extents, OxyColors.Undefined, stroke, thickness, edgeRenderingMode);
        }

        public void DrawEllipses(IList<OxyRect> extents, OxyColor fill, OxyColor stroke, double thickness, EdgeRenderingMode edgeRenderingMode) =>
            _inner.DrawEllipses(extents, fill, stroke, thickness, edgeRenderingMode);

        public void DrawLine(IList<ScreenPoint> points, OxyColor stroke, double thickness, EdgeRenderingMode edgeRenderingMode, double[]? dashArray, LineJoin lineJoin) =>
            _inner.DrawLine(points, stroke, thickness, edgeRenderingMode, dashArray, lineJoin);

        public void DrawLineSegments(IList<ScreenPoint> points, OxyColor stroke, double thickness, EdgeRenderingMode edgeRenderingMode, double[]? dashArray, LineJoin lineJoin) =>
            _inner.DrawLineSegments(points, stroke, thickness, edgeRenderingMode, dashArray, lineJoin);

        public void DrawPolygon(
            IList<ScreenPoint> points,
            OxyColor fill,
            OxyColor stroke,
            double thickness,
            EdgeRenderingMode edgeRenderingMode,
            double[]? dashArray,
            LineJoin lineJoin)
        {
            var pointIndex = _polygonIndex++;
            var fillPlan = pointIndex < _pointFillPlans.Count ? _pointFillPlans[pointIndex] : null;
            var isLegendFill = false;
            if (fillPlan is null && !_legendFillConsumed && _legendFillPlan is { } legendPlan)
            {
                fillPlan = legendPlan;
                isLegendFill = true;
            }
            if (fillPlan is null || !TryDrawPointFillPolygon(points, fillPlan))
            {
                _inner.DrawPolygon(points, fill, stroke, thickness, edgeRenderingMode, dashArray, lineJoin);
                return;
            }
            if (isLegendFill)
                _legendFillConsumed = true;

            // The clipped fill image replaces only the polygon body. Keep OxyPlot's exact outline
            // and its own polygon points for the tracker/hit-test path.
            _inner.DrawPolygon(points, OxyColors.Undefined, stroke, thickness, edgeRenderingMode, dashArray, lineJoin);
        }

        public void DrawPolygons(IList<IList<ScreenPoint>> polygons, OxyColor fill, OxyColor stroke, double thickness, EdgeRenderingMode edgeRenderingMode, double[]? dashArray, LineJoin lineJoin) =>
            _inner.DrawPolygons(polygons, fill, stroke, thickness, edgeRenderingMode, dashArray, lineJoin);

        public void DrawRectangle(OxyRect rectangle, OxyColor fill, OxyColor stroke, double thickness, EdgeRenderingMode edgeRenderingMode)
        {
            if (!_legendFillConsumed && _legendFillPlan is { } legendPlan &&
                TryDrawPointFillPolygon(
                    [
                        new ScreenPoint(rectangle.Left, rectangle.Top),
                        new ScreenPoint(rectangle.Right, rectangle.Top),
                        new ScreenPoint(rectangle.Right, rectangle.Bottom),
                        new ScreenPoint(rectangle.Left, rectangle.Bottom),
                    ],
                    legendPlan))
            {
                _legendFillConsumed = true;
                _inner.DrawRectangle(rectangle, OxyColors.Undefined, stroke, thickness, edgeRenderingMode);
                return;
            }

            _inner.DrawRectangle(rectangle, fill, stroke, thickness, edgeRenderingMode);
        }

        public void DrawRectangles(IList<OxyRect> rectangles, OxyColor fill, OxyColor stroke, double thickness, EdgeRenderingMode edgeRenderingMode) =>
            _inner.DrawRectangles(rectangles, fill, stroke, thickness, edgeRenderingMode);

        public void DrawText(ScreenPoint p, string text, OxyColor fill, string? fontFamily, double fontSize, double fontWeight, double rotation, OxyPlot.HorizontalAlignment horizontalAlignment, OxyPlot.VerticalAlignment verticalAlignment, OxySize? maxSize = null) =>
            _inner.DrawText(p, text, fill, fontFamily, fontSize, fontWeight, rotation, horizontalAlignment, verticalAlignment, maxSize);

        public OxySize MeasureText(string text, string? fontFamily, double fontSize, double fontWeight) =>
            _inner.MeasureText(text, fontFamily, fontSize, fontWeight);

        public void SetToolTip(string text) => _inner.SetToolTip(text);
        public void CleanUp() => _inner.CleanUp();

        public void DrawImage(OxyImage source, double srcX, double srcY, double srcWidth, double srcHeight, double destX, double destY, double destWidth, double destHeight, double opacity, bool interpolate) =>
            _inner.DrawImage(source, srcX, srcY, srcWidth, srcHeight, destX, destY, destWidth, destHeight, opacity, interpolate);

        public void PushClip(OxyRect clippingRectangle) => _inner.PushClip(clippingRectangle);
        public void PopClip() => _inner.PopClip();

        private bool TryDrawPointFillPolygon(IList<ScreenPoint> points, ChartSeriesFillPlan fillPlan)
        {
            if (points.Count < 3 || points.Any(point => !double.IsFinite(point.X) || !double.IsFinite(point.Y)))
                return false;

            var left = points.Min(point => point.X);
            var top = points.Min(point => point.Y);
            var right = points.Max(point => point.X);
            var bottom = points.Max(point => point.Y);
            var width = right - left;
            var height = bottom - top;
            if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
                return false;

            var fillImage = CreateSeriesFillImage(fillPlan);
            if (fillImage is null)
                return false;

            var imageSource = new BitmapImage();
            using (var stream = new System.IO.MemoryStream(fillImage.Image.GetData(), writable: false))
            {
                imageSource.BeginInit();
                imageSource.StreamSource = stream;
                imageSource.CacheOption = BitmapCacheOption.OnLoad;
                imageSource.EndInit();
            }
            imageSource.Freeze();

            var imageBrush = new ImageBrush(imageSource) { Stretch = Stretch.Fill };
            if (fillImage.Tile)
            {
                imageBrush.TileMode = TileMode.Tile;
                imageBrush.Viewport = new Rect(0, 0, fillImage.Width, fillImage.Height);
                imageBrush.ViewportUnits = BrushMappingMode.Absolute;
                imageBrush.Viewbox = new Rect(0, 0, 1, 1);
                imageBrush.ViewboxUnits = BrushMappingMode.RelativeToBoundingBox;
            }

            var mask = new StreamGeometry();
            using (var context = mask.Open())
            {
                context.BeginFigure(new Point(points[0].X - left, points[0].Y - top), isFilled: true, isClosed: true);
                for (var index = 1; index < points.Count; index++)
                    context.LineTo(new Point(points[index].X - left, points[index].Y - top), isStroked: true, isSmoothJoin: false);
            }

            var pixelWidth = Math.Clamp((int)Math.Ceiling(width * 2), 1, 8192);
            var pixelHeight = Math.Clamp((int)Math.Ceiling(height * 2), 1, 8192);
            var visual = new DrawingVisual();
            using (var drawing = visual.RenderOpen())
            {
                drawing.PushClip(mask);
                drawing.DrawRectangle(imageBrush, null, new Rect(0, 0, width, height));
                drawing.Pop();
            }

            var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var png = new System.IO.MemoryStream();
            encoder.Save(png);
            var image = new OxyImage(png.ToArray());
            _inner.DrawImage(image, 0, 0, image.Width, image.Height, left, top, width, height, 1, interpolate: true);
            return true;
        }

        private static IList<ScreenPoint> EllipsePolygon(OxyRect extents)
        {
            const int segmentCount = 32;
            var centerX = (extents.Left + extents.Right) / 2;
            var centerY = (extents.Top + extents.Bottom) / 2;
            var radiusX = extents.Width / 2;
            var radiusY = extents.Height / 2;
            return Enumerable.Range(0, segmentCount)
                .Select(index =>
                {
                    var angle = (2 * Math.PI * index) / segmentCount;
                    return new ScreenPoint(centerX + radiusX * Math.Cos(angle), centerY + radiusY * Math.Sin(angle));
                })
                .ToArray();
        }
    }
}
