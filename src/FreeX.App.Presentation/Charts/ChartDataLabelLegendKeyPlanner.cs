using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

public readonly record struct ChartDataLabelLegendKey(
    CellColor? Fill, CellColor Stroke, bool IsSymbol, bool DrawLine, ChartLineDashStyle? Dash,
    double StrokeWidth, ChartMarkerStyle Marker, double? MarkerSize,
    CellColor MarkerFill, CellColor MarkerStroke, double MarkerStrokeWidth,
    double FillOpacity, double StrokeOpacity, double MarkerFillOpacity, double MarkerStrokeOpacity);

/// <summary>Resolves the small symbol beside a data label from the plotted series and point styles.</summary>
public static class ChartDataLabelLegendKeyPlanner
{
    public static ChartDataLabelLegendKey Resolve(ChartModel chart, int seriesIndex, int pointIndex,
        IReadOnlyList<SeriesLayout> series, WorkbookTheme theme, IReadOnlyList<CellColor> palette)
    {
        var format = ChartStylePlanner.FindSeriesFormat(chart, seriesIndex);
        var point = chart.PointMarkerFormats.LastOrDefault(f => f.SeriesIndex == seriesIndex && f.PointIndex == pointIndex);
        var kind = series.FirstOrDefault(s => s.SeriesIndex == seriesIndex)?.Kind;
        var lineSeries = kind is SeriesGeometryKind.Line or SeriesGeometryKind.RadarPolyline;
        var scatter = kind == SeriesGeometryKind.ScatterPoints;
        var bubble = kind == SeriesGeometryKind.Bubbles;
        var paint = ChartStylePlanner.ResolveSeriesPaint(chart, seriesIndex, theme, palette);
        var fill = ChartStylePlanner.ResolveDataLabelLegendKeyColor(chart, seriesIndex, pointIndex, series.Count, theme, palette);
        var marker = point?.MarkerStyle ?? format?.MarkerStyle ??
            (scatter || bubble || kind == SeriesGeometryKind.RadarPolyline && chart.RadarFilled != true
                ? ChartMarkerStyle.Circle : ChartMarkerStyle.None);
        var fillOpacity = Opacity(format?.FillAlpha);
        var strokeOpacity = Opacity(format?.StrokeAlpha ??
            (format?.ResolveStrokeColor(theme) is null && format?.ResolveFillColor(theme) is not null
                ? format.FillAlpha : null));
        var markerFillOpacity = bubble ? Opacity(format?.FillAlpha ?? 0.6) : fillOpacity;
        var pointFill = ChartStylePlanner.FindPointFillFormat(chart, seriesIndex, pointIndex);
        var markerBorder = point?.ResolveBorderColor(theme) ?? ChartStylePlanner.ResolveMarkerBorderColor(format, theme);
        return new ChartDataLabelLegendKey(fill, paint.StrokeColor, lineSeries || scatter || bubble,
            (lineSeries || scatter && ChartStylePlanner.ScatterConnectsPoints(chart, seriesIndex)) && format?.NoLine != true,
            format?.DashStyle, format?.StrokeThickness is { } width && double.IsFinite(width) && width > 0 ? width : 2,
            marker, point?.MarkerSize ?? format?.MarkerSize,
            point?.ResolveFillColor(theme) ?? paint.FillColor,
            markerBorder ?? paint.StrokeColor,
            point?.BorderThickness ?? format?.MarkerBorderThickness ?? format?.StrokeThickness ?? 1,
            pointFill?.ResolveFillColor(theme) is not null ? Opacity(pointFill.FillAlpha) : fillOpacity, strokeOpacity,
            point?.FillAlpha is { } markerFillAlpha ? Opacity(markerFillAlpha) : point?.ResolveFillColor(theme) is not null ? 1 : markerFillOpacity,
            point?.BorderAlpha is { } markerBorderAlpha ? Opacity(markerBorderAlpha) : markerBorder is not null ? 1 : strokeOpacity);
    }

    private static double Opacity(double? value) =>
        value is { } alpha && double.IsFinite(alpha) ? Math.Clamp(alpha, 0, 1) : 1;
}
