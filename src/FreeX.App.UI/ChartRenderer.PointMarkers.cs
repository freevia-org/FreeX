using FreeX.App.Presentation.Charts;
using FreeX.Core.Model;
using OxyPlot;
using OxyPlot.Series;

namespace FreeX.App.UI;

public static partial class ChartRenderer
{
    /// <summary>
    /// Retains OxyPlot's line, labels, tracker and legend while painting each source data point's
    /// marker with its own Excel <c>c:dPt/c:marker</c> formatting.
    /// </summary>
    private sealed class PerPointMarkerLineSeries : LineSeries
    {
        private readonly Dictionary<int, ChartPointMarkerFormat> _pointFormats;
        private readonly ChartSeriesFormat? _seriesFormat;
        private readonly WorkbookTheme _theme;
        private readonly List<int> _sourcePointIndexes = [];
        private MarkerType _seriesMarkerType;
        private double _seriesMarkerSize;
        private OxyColor _seriesMarkerFill;
        private OxyColor _seriesMarkerStroke;
        private double _seriesMarkerStrokeThickness;

        public PerPointMarkerLineSeries(
            ChartModel chart,
            int seriesIndex,
            ChartSeriesFormat? seriesFormat,
            WorkbookTheme theme)
        {
            _pointFormats = chart.PointMarkerFormats
                .Where(format => format.SeriesIndex == seriesIndex)
                .GroupBy(format => format.PointIndex)
                .ToDictionary(group => group.Key, group => group.Last());
            _seriesFormat = seriesFormat;
            _theme = theme;
        }

        public void AddPoint(DataPoint point, int sourcePointIndex)
        {
            Points.Add(point);
            _sourcePointIndexes.Add(sourcePointIndex);
        }

        public override void Render(IRenderContext rc)
        {
            if (_pointFormats.Count == 0)
            {
                base.Render(rc);
                return;
            }

            _seriesMarkerType = MarkerType;
            _seriesMarkerSize = MarkerSize;
            _seriesMarkerFill = ActualMarkerFill;
            _seriesMarkerStroke = MarkerStroke;
            _seriesMarkerStrokeThickness = MarkerStrokeThickness;
            var labelFormatString = LabelFormatString;
            MarkerType = MarkerType.None;
            LabelFormatString = null;
            try
            {
                base.Render(rc);
            }
            finally
            {
                MarkerType = _seriesMarkerType;
                LabelFormatString = labelFormatString;
            }

            RenderPointMarkers(rc);
            if (labelFormatString is not null)
                RenderPointLabels(rc);
        }

        private void RenderPointMarkers(IRenderContext rc)
        {
            if (PlotModel is null || Points.Count == 0)
                return;

            var plotArea = PlotModel.PlotArea;
            rc.PushClip(plotArea);
            try
            {
                for (var pointPosition = 0; pointPosition < Points.Count; pointPosition++)
                {
                    var point = Points[pointPosition];
                    if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                        continue;

                    var sourcePointIndex = pointPosition < _sourcePointIndexes.Count
                        ? _sourcePointIndexes[pointPosition]
                        : pointPosition;
                    var screenPosition = Transform(point);
                    if (!double.IsFinite(screenPosition.X) || !double.IsFinite(screenPosition.Y))
                        continue;

                    _pointFormats.TryGetValue(sourcePointIndex, out var pointFormat);
                    var markerType = pointFormat?.MarkerStyle is { } pointStyle
                        ? ToOxyMarkerType(pointStyle)
                        : _seriesMarkerType;
                    if (markerType == MarkerType.None)
                        continue;

                    var markerSize = pointFormat?.MarkerSize is { } pointSize
                        ? ToOxyMarkerSize(pointSize) *
                          (pointFormat.MarkerStyle == ChartMarkerStyle.Dot ||
                           (pointFormat.MarkerStyle is null && _seriesFormat?.MarkerStyle == ChartMarkerStyle.Dot)
                              ? DotMarkerSizeScale
                              : 1)
                        : _seriesMarkerSize;
                    var fill = ResolveMarkerFill(pointFormat, _seriesFormat, _theme, _seriesMarkerFill, out var fillPlan);
                    var stroke = pointFormat?.ResolveBorderColor(_theme) is { } borderColor
                        ? OxyColor.FromRgb(borderColor.R, borderColor.G, borderColor.B)
                        : _seriesMarkerStroke;
                    var strokeThickness = pointFormat?.BorderThickness ?? _seriesMarkerStrokeThickness;

                    DrawPointMarker(
                        rc,
                        screenPosition,
                        markerType,
                        MarkerOutline,
                        markerSize,
                        fill,
                        stroke,
                        strokeThickness,
                        EdgeRenderingMode,
                        fillPlan);
                }
            }
            finally
            {
                rc.PopClip();
            }
        }

    }

    private class PerPointMarkerScatterSeries : ScatterSeries
    {
        private readonly Dictionary<int, ChartPointMarkerFormat> _pointFormats;
        private readonly ChartSeriesFormat? _seriesFormat;
        private readonly WorkbookTheme _theme;
        private readonly List<int> _sourcePointIndexes = [];

        public PerPointMarkerScatterSeries(
            ChartModel chart,
            int seriesIndex,
            ChartSeriesFormat? seriesFormat,
            WorkbookTheme theme)
        {
            _pointFormats = chart.PointMarkerFormats
                .Where(format => format.SeriesIndex == seriesIndex)
                .GroupBy(format => format.PointIndex)
                .ToDictionary(group => group.Key, group => group.Last());
            _seriesFormat = seriesFormat;
            _theme = theme;
        }

        public void AddPoint(ScatterPoint point, int sourcePointIndex)
        {
            Points.Add(point);
            _sourcePointIndexes.Add(sourcePointIndex);
        }

        public override void Render(IRenderContext rc)
        {
            if (_pointFormats.Count == 0)
            {
                base.Render(rc);
                return;
            }

            var seriesMarkerType = MarkerType;
            var seriesMarkerSize = MarkerSize;
            var seriesMarkerFill = ActualMarkerFillColor;
            var seriesMarkerStroke = MarkerStroke;
            var seriesMarkerStrokeThickness = MarkerStrokeThickness;
            var labelFormatString = LabelFormatString;
            MarkerType = MarkerType.None;
            LabelFormatString = null;
            try
            {
                base.Render(rc);
            }
            finally
            {
                MarkerType = seriesMarkerType;
                LabelFormatString = labelFormatString;
            }

            if (PlotModel is null)
                return;

            var clippingRect = GetClippingRect();
            rc.PushClip(clippingRect);
            try
            {
                for (var pointPosition = 0; pointPosition < Points.Count; pointPosition++)
                {
                    var point = Points[pointPosition];
                    if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                        continue;

                    var colorAxis = ColorAxis;
                    if (colorAxis is not null && !double.IsFinite(point.Value))
                        continue;

                    var sourcePointIndex = pointPosition < _sourcePointIndexes.Count
                        ? _sourcePointIndexes[pointPosition]
                        : pointPosition;
                    _pointFormats.TryGetValue(sourcePointIndex, out var pointFormat);
                    var markerType = pointFormat?.MarkerStyle is { } pointStyle
                        ? ToOxyMarkerType(pointStyle)
                        : seriesMarkerType;
                    if (markerType == MarkerType.None)
                        continue;

                    var markerSize = pointFormat?.MarkerSize is { } pointSize
                        ? ToOxyMarkerSize(pointSize) *
                          (pointFormat.MarkerStyle == ChartMarkerStyle.Dot ||
                           (pointFormat.MarkerStyle is null && _seriesFormat?.MarkerStyle == ChartMarkerStyle.Dot)
                              ? DotMarkerSizeScale
                              : 1)
                        : double.IsNaN(point.Size) ? seriesMarkerSize : point.Size;
                    var colorAxisColor = colorAxis is null
                        ? seriesMarkerFill
                        : colorAxis.GetColor(colorAxis.GetPaletteIndex(point.Value));
                    var fill = ResolveMarkerFill(
                        pointFormat,
                        _seriesFormat,
                        _theme,
                        colorAxisColor,
                        out var fillPlan);
                    var stroke = pointFormat?.ResolveBorderColor(_theme) is { } borderColor
                        ? OxyColor.FromRgb(borderColor.R, borderColor.G, borderColor.B)
                        : colorAxis is not null && markerType is (MarkerType.Plus or MarkerType.Star or MarkerType.Cross)
                            ? colorAxisColor
                            : seriesMarkerStroke;
                    var strokeThickness = pointFormat?.BorderThickness ?? seriesMarkerStrokeThickness;
                    if (IsSelected() || IsItemSelected(pointPosition))
                    {
                        fill = PlotModel.SelectionColor;
                        stroke = PlotModel.SelectionColor;
                        fillPlan = null;
                    }

                    var screenPoint = Transform(new DataPoint(point.X, point.Y));
                    if (!double.IsFinite(screenPoint.X) || !double.IsFinite(screenPoint.Y))
                        continue;

                    DrawPointMarker(
                        rc,
                        screenPoint,
                        markerType,
                        MarkerOutline,
                        markerSize,
                        fill,
                        stroke,
                        strokeThickness,
                        EdgeRenderingMode,
                        fillPlan);
                }
            }
            finally
            {
                rc.PopClip();
            }

            if (labelFormatString is not null)
                RenderPointLabels(rc, clippingRect);
        }
    }

    private static OxyColor ResolveMarkerFill(
        ChartPointMarkerFormat? pointFormat,
        ChartSeriesFormat? seriesFormat,
        WorkbookTheme theme,
        OxyColor fallbackMarkerFill,
        out ChartSeriesFillPlan? fillPlan)
    {
        fillPlan = null;
        if (pointFormat?.NoFill == true)
            return OxyColors.Transparent;

        if (pointFormat?.RawFillXml is { } pointRawFill)
        {
            fillPlan = ChartSeriesFillPlanner.Plan(pointRawFill, theme);
            return OxyColors.Transparent;
        }

        if (pointFormat?.ResolveFillColor(theme) is { } pointColor)
            return OxyColor.FromRgb(pointColor.R, pointColor.G, pointColor.B);

        if (seriesFormat?.NoFill == true)
            return OxyColors.Transparent;

        if (seriesFormat?.RawFillXml is { } seriesRawFill)
        {
            fillPlan = ChartSeriesFillPlanner.Plan(seriesRawFill, theme);
            return OxyColors.Transparent;
        }

        if (seriesFormat?.ResolveFillColor(theme) is { } seriesColor)
            return OxyColor.FromRgb(seriesColor.R, seriesColor.G, seriesColor.B);

        return fallbackMarkerFill;
    }

    private static ScatterSeries CreatePointFormattedScatterSeries(
        ChartModel chart,
        int seriesIndex,
        ChartSeriesFormat? seriesFormat,
        WorkbookTheme theme) =>
        chart.PointMarkerFormats.Any(format => format.SeriesIndex == seriesIndex)
            ? new PerPointMarkerScatterSeries(chart, seriesIndex, seriesFormat, theme)
            : new ScatterSeries();

    private static void AddScatterPoint(ScatterSeries series, ScatterPoint point, int sourcePointIndex)
    {
        if (series is PerPointMarkerScatterSeries pointMarkerSeries)
            pointMarkerSeries.AddPoint(point, sourcePointIndex);
        else
            series.Points.Add(point);
    }

    private static void DrawPointMarker(
        IRenderContext rc,
        ScreenPoint position,
        MarkerType markerType,
        IList<ScreenPoint>? markerOutline,
        double markerSize,
        OxyColor fill,
        OxyColor stroke,
        double strokeThickness,
        EdgeRenderingMode edgeRenderingMode,
        ChartSeriesFillPlan? fillPlan)
    {
        if (fillPlan is null)
        {
            RenderingExtensions.DrawMarker(
                rc,
                position,
                markerType,
                markerOutline,
                markerSize,
                fill,
                stroke,
                strokeThickness,
                edgeRenderingMode);
            return;
        }

        RenderingExtensions.DrawMarker(
            new PieFillRenderContext(rc, [fillPlan]),
            position,
            markerType,
            markerOutline,
            markerSize,
            fill,
            stroke,
            strokeThickness,
            edgeRenderingMode);
    }
}
