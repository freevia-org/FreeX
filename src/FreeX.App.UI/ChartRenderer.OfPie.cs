using Free.Shared.Drawing;
using OxyPlot;
using OxyPlot.Annotations;
using OxyPlot.Axes;
using OxyPlot.Series;
using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;

namespace FreeX.App.UI;

public static partial class ChartRenderer
{
    private const string OfPieXAxisKey = "OfPieX";
    private const string OfPieYAxisKey = "OfPieY";

    /// <summary>
    /// Pie of Pie / Bar of Pie. OxyPlot's PieSeries draws a single pie, so the shared
    /// <see cref="OfPieLayoutPlanner"/> geometry is drawn as polygon annotations on hidden axes that
    /// keep one data unit square (a Cartesian plot), so both pies stay round at any chart size.
    /// </summary>
    private static PlotModel BuildOfPieModel(
        PlotModel model,
        ChartModel chart,
        WorkbookTheme theme,
        IReadOnlyList<OfPiePoint> points,
        int pointCount,
        string seriesName)
    {
        // Lay out in a box with the chart's own aspect; the Cartesian axes then fit it to the plot.
        var width = Math.Max(1, chart.Width);
        var height = Math.Max(1, chart.Height);
        var geometry = OfPieLayoutPlanner.Plan(chart, points, pointCount, new LayoutRect(0, 0, width, height));

        model.PlotType = PlotType.Cartesian;
        model.PlotAreaBorderThickness = new OxyThickness(0);
        model.Axes.Add(new LinearAxis
        {
            Key = OfPieXAxisKey,
            Position = AxisPosition.Bottom,
            IsAxisVisible = false,
            IsZoomEnabled = false,
            IsPanEnabled = false,
            Minimum = 0,
            Maximum = width,
        });
        model.Axes.Add(new LinearAxis
        {
            Key = OfPieYAxisKey,
            Position = AxisPosition.Left,
            IsAxisVisible = false,
            IsZoomEnabled = false,
            IsPanEnabled = false,
            // Layout space grows downward; flip so the geometry is not mirrored.
            StartPosition = 1,
            EndPosition = 0,
            Minimum = 0,
            Maximum = height,
        });

        var palette = BuildExcelSeriesPalette(theme);
        var pieFormat = GetSeriesFormat(chart, 0);
        OxyColor ResolveFill(int pointIndex)
        {
            if (GetPointFillColor(chart, 0, pointIndex, theme) is { } pointFill)
                return ApplyFillAlpha(
                    OxyColor.FromRgb(pointFill.R, pointFill.G, pointFill.B),
                    ChartStylePlanner.FindPointFillFormat(chart, 0, pointIndex)?.FillAlpha);
            if (pieFormat?.ResolveFillColor(theme) is { } fill)
                return ApplyFillAlpha(OxyColor.FromRgb(fill.R, fill.G, fill.B), pieFormat?.FillAlpha);
            return palette[pointIndex % palette.Count];
        }

        foreach (var slice in geometry.Slices)
        {
            if (slice.Arc.SweepAngleDegrees <= 0 || slice.Arc.OuterRadius <= 0)
                continue;

            var polygon = new PolygonAnnotation
            {
                XAxisKey = OfPieXAxisKey,
                YAxisKey = OfPieYAxisKey,
                Fill = ResolveFill(slice.PointIndex),
                Stroke = OxyColors.White,
                StrokeThickness = 1,
                Layer = AnnotationLayer.BelowSeries,
            };
            polygon.Points.AddRange(SampleSlice(slice.Arc));
            model.Annotations.Add(polygon);
        }

        foreach (var bar in geometry.Bars)
        {
            model.Annotations.Add(new RectangleAnnotation
            {
                XAxisKey = OfPieXAxisKey,
                YAxisKey = OfPieYAxisKey,
                MinimumX = bar.Rect.Left,
                MaximumX = bar.Rect.Right,
                MinimumY = bar.Rect.Top,
                MaximumY = bar.Rect.Bottom,
                Fill = ResolveFill(bar.PointIndex),
                Stroke = OxyColors.White,
                StrokeThickness = 1,
                Layer = AnnotationLayer.BelowSeries,
            });
        }

        if (geometry.SeriesLines.Count > 0)
        {
            var (lineColor, thickness, dashStyle) = ChartStylePlanner.ResolveSeriesLineStroke(chart, theme);
            foreach (var (from, to) in geometry.SeriesLines)
            {
                var line = new PolylineAnnotation
                {
                    XAxisKey = OfPieXAxisKey,
                    YAxisKey = OfPieYAxisKey,
                    Color = OxyColor.FromRgb(lineColor.R, lineColor.G, lineColor.B),
                    StrokeThickness = thickness,
                    LineStyle = ToOxyLineStyle(dashStyle),
                    Layer = AnnotationLayer.BelowSeries,
                };
                line.Points.Add(new DataPoint(from.X, from.Y));
                line.Points.Add(new DataPoint(to.X, to.Y));
                model.Annotations.Add(line);
            }
        }

        if (chart.ShowDataLabels)
            AddOfPieDataLabels(model, chart, theme, geometry, points, seriesName);

        if (chart.ShowLegend && chart.LegendPosition != ChartLegendPosition.None && points.Count > 0)
        {
            // Excel's of-pie legend lists the categories (not the aggregate "Other" slice).
            AddPieAnnotationAxes(model);
            foreach (var point in points)
            {
                if (ChartRenderPolicyPlanner.IsPieLegendEntryDeleted(chart, point.PointIndex))
                    continue;

                model.Series.Add(new ScatterSeries
                {
                    Title = point.Label,
                    XAxisKey = PieAnnotationXAxisKey,
                    YAxisKey = PieAnnotationYAxisKey,
                    MarkerType = MarkerType.Square,
                    MarkerSize = PieLegendMarkerHalfSize,
                    MarkerFill = ResolveFill(point.PointIndex),
                    MarkerStroke = OxyColors.Transparent,
                    MarkerStrokeThickness = 0
                });
            }
        }

        return model;
    }

    private static void AddOfPieDataLabels(PlotModel model, ChartModel chart, WorkbookTheme theme, OfPieGeometry geometry, IReadOnlyList<OfPiePoint> points, string seriesName)
    {
        var textColor = ToOxyColor(chart.ResolveDataLabelTextColor(theme)) ?? OxyColor.FromRgb(0x40, 0x40, 0x40);
        void AddLabel(string text, LayoutPoint anchor)
        {
            if (string.IsNullOrEmpty(text))
                return;

            model.Annotations.Add(new TextAnnotation
            {
                XAxisKey = OfPieXAxisKey,
                YAxisKey = OfPieYAxisKey,
                Text = text,
                TextPosition = new DataPoint(anchor.X, anchor.Y),
                TextHorizontalAlignment = OxyPlot.HorizontalAlignment.Center,
                TextVerticalAlignment = OxyPlot.VerticalAlignment.Middle,
                FontSize = chart.DataLabelFontSize,
                TextColor = textColor,
                Stroke = OxyColors.Transparent,
                StrokeThickness = 0,
            });
        }

        var radiusFraction = ChartRenderPolicyPlanner.ResolvePieLabelRadiusFraction(chart.DataLabelPosition);
        foreach (var slice in geometry.Slices)
        {
            var anchor = OfPieLayoutPlanner.PolarToPixel(slice.Arc.Center, slice.Arc.MidAngleDegrees, slice.Arc.OuterRadius * radiusFraction);
            AddLabel(ChartDataLabelTextPlanner.FormatPieDataLabel(chart, seriesName, slice.Label, slice.Value, slice.Fraction), anchor);
        }

        foreach (var bar in geometry.Bars)
        {
            var fraction = geometry.Fractions.TryGetValue(bar.PointIndex, out var value) ? value : 0;
            var label = points.FirstOrDefault(point => point.PointIndex == bar.PointIndex).Label ?? "";
            AddLabel(ChartDataLabelTextPlanner.FormatPieDataLabel(chart, seriesName, label, bar.Value, fraction), bar.Rect.Center);
        }
    }

    private static IEnumerable<DataPoint> SampleSlice(LayoutArc arc)
    {
        if (arc.SweepAngleDegrees < 360)
            yield return new DataPoint(arc.Center.X, arc.Center.Y);

        var steps = Math.Max(2, (int)Math.Ceiling(arc.SweepAngleDegrees / 3.0));
        for (var i = 0; i <= steps; i++)
        {
            var angle = arc.StartAngleDegrees + (arc.SweepAngleDegrees * i / steps);
            var point = OfPieLayoutPlanner.PolarToPixel(arc.Center, angle, arc.OuterRadius);
            yield return new DataPoint(point.X, point.Y);
        }
    }
}
