using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.UI;

public static partial class ChartRenderer
{
    private static readonly OxyColor SurfaceAxisLabelColor = OxyColor.FromRgb(0x40, 0x40, 0x40);

    /// <summary>
    /// Excel's surface family (3-D Surface, Wireframe 3-D Surface, Contour, Wireframe Contour). OxyPlot
    /// has no 3-D primitives, so the chart is drawn from the shared portable layout
    /// (<see cref="SurfaceChartPlanner"/> via <see cref="ChartLayoutEngine"/>, the same geometry the
    /// Avalonia and PDF hosts paint): two hidden axes span the layout's pixel space (y down) and the
    /// band pieces, walls, axis labels and the band legend become annotations.
    /// </summary>
    private static PlotModel BuildSurfaceModel(
        ChartModel chart,
        PlotModel model,
        ChartLayoutRequestBuilder.ChartCellValueAccessor valueAccessor,
        WorkbookTheme theme)
    {
        var width = Math.Max(40, chart.Width - 16);
        var titleBand = string.IsNullOrWhiteSpace(chart.Title) ? 8 : 12 + (chart.ChartTitleFontSize * 1.4);
        var height = Math.Max(40, chart.Height - titleBand - 12);
        var plot = new PlotRect(0, 0, width, height);

        model.IsLegendVisible = false;
        model.PlotMargins = new OxyThickness(8, 0, 8, 8);
        model.PlotAreaBorderThickness = new OxyThickness(0);
        model.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Bottom,
            Minimum = plot.X,
            Maximum = plot.X + plot.Width,
            MinimumPadding = 0,
            MaximumPadding = 0,
            IsAxisVisible = false,
            IsZoomEnabled = false,
            IsPanEnabled = false,
        });
        model.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Left,
            Minimum = plot.Y,
            Maximum = plot.Y + plot.Height,
            StartPosition = 1,
            EndPosition = 0,
            MinimumPadding = 0,
            MaximumPadding = 0,
            IsAxisVisible = false,
            IsZoomEnabled = false,
            IsPanEnabled = false,
        });

        ChartLayout layout;
        try
        {
            var request = ChartLayoutRequestBuilder.TryBuild(chart, plot, valueAccessor, WpfChartTextMeasurer.Instance);
            if (request is null)
                return model;
            layout = ChartLayoutEngine.Layout(request);
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return model;
        }

        var palette = ChartStylePlanner.BuildExcelSeriesPalette(theme);
        foreach (var series in layout.Series)
        {
            foreach (var primitive in series.SurfacePrimitives)
            {
                if (primitive.Points.Count < 2)
                    continue;
                var paint = SurfaceChartPlanner.ResolvePaint(primitive, palette, chart, theme);
                var stroke = ToOxyColor(paint.Stroke) ?? OxyColors.Transparent;
                if (primitive.Closed)
                {
                    var polygon = new PolygonAnnotation
                    {
                        Fill = ToOxyColor(paint.Fill) ?? OxyColors.Transparent,
                        Stroke = stroke,
                        StrokeThickness = paint.StrokeThickness,
                        Layer = AnnotationLayer.BelowSeries,
                    };
                    foreach (var point in primitive.Points)
                        polygon.Points.Add(new DataPoint(point.X, point.Y));
                    model.Annotations.Add(polygon);
                }
                else
                {
                    var line = new PolylineAnnotation
                    {
                        Color = stroke,
                        StrokeThickness = paint.StrokeThickness,
                        LineStyle = LineStyle.Solid,
                        Layer = AnnotationLayer.BelowSeries,
                    };
                    foreach (var point in primitive.Points)
                        line.Points.Add(new DataPoint(point.X, point.Y));
                    model.Annotations.Add(line);
                }
            }
        }

        var labelColor = ToOxyColor(chart.ResolveYAxisLabelTextColor(theme)) ?? SurfaceAxisLabelColor;
        foreach (var label in layout.FreeLabels)
            model.Annotations.Add(CreateSurfaceText(label.Text, label.Anchor, label.AlignX, label.AlignY, label.FontSize, labelColor));

        var legendColor = ToOxyColor(chart.ResolveLegendTextColor(theme)) ?? SurfaceAxisLabelColor;
        foreach (var entry in layout.Legend.Entries)
        {
            var band = SurfaceChartPlanner.ResolveBandFillColor(palette, entry.SeriesIndex, chart, theme);
            var swatch = new PolygonAnnotation
            {
                Fill = band is { } color ? OxyColor.FromRgb(color.R, color.G, color.B) : OxyColors.Transparent,
                StrokeThickness = 0,
                Layer = AnnotationLayer.AboveSeries,
            };
            var r = entry.SwatchRect;
            swatch.Points.Add(new DataPoint(r.Left, r.Top));
            swatch.Points.Add(new DataPoint(r.Right, r.Top));
            swatch.Points.Add(new DataPoint(r.Right, r.Bottom));
            swatch.Points.Add(new DataPoint(r.Left, r.Bottom));
            model.Annotations.Add(swatch);
            model.Annotations.Add(CreateSurfaceText(
                entry.Label,
                new LayoutPoint(entry.LabelRect.Left, entry.LabelRect.Top + (entry.LabelRect.Height / 2)),
                0,
                0.5,
                chart.LegendFontSize,
                legendColor));
        }

        return model;
    }

    private static TextAnnotation CreateSurfaceText(string text, LayoutPoint anchor, double alignX, double alignY, double fontSize, OxyColor color) =>
        new()
        {
            Text = text,
            TextPosition = new DataPoint(anchor.X, anchor.Y),
            TextHorizontalAlignment = alignX < 0.25 ? OxyPlot.HorizontalAlignment.Left : alignX > 0.75 ? OxyPlot.HorizontalAlignment.Right : OxyPlot.HorizontalAlignment.Center,
            TextVerticalAlignment = alignY < 0.25 ? OxyPlot.VerticalAlignment.Top : alignY > 0.75 ? OxyPlot.VerticalAlignment.Bottom : OxyPlot.VerticalAlignment.Middle,
            FontSize = fontSize > 0 ? fontSize : 9,
            TextColor = color,
            Stroke = OxyColors.Transparent,
            StrokeThickness = 0,
            Background = OxyColors.Transparent,
            Padding = new OxyThickness(0),
            Layer = AnnotationLayer.AboveSeries,
        };
}
