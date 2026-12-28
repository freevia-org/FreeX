using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts.Editing;

public sealed record ChartPointFormatInput(
    CellColor? FillColor,
    CellColor? MarkerFillColor,
    CellColor? MarkerBorderColor,
    double? MarkerBorderThickness,
    ChartMarkerStyle? MarkerStyle,
    double? MarkerSize,
    double? FillTransparency = null,
    double? MarkerFillTransparency = null,
    double? MarkerBorderTransparency = null,
    CellColor? BorderColor = null,
    double? BorderThickness = null,
    double? BorderTransparency = null,
    bool NoBorder = false);

public static class ChartPointFormatPlanner
{
    public static ChartPointFormatInput Read(ChartModel chart, int series, int point, WorkbookTheme theme)
    {
        var fill = chart.PointFillColors.LastOrDefault(p => p.SeriesIndex == series && p.PointIndex == point);
        var marker = chart.PointMarkerFormats.LastOrDefault(p => p.SeriesIndex == series && p.PointIndex == point);
        return new(fill?.ResolveFillColor(theme), marker?.ResolveFillColor(theme), marker?.ResolveBorderColor(theme),
            marker?.BorderThickness, marker?.MarkerStyle, marker?.MarkerSize,
            Transparency(fill?.FillAlpha), Transparency(marker?.FillAlpha), Transparency(marker?.BorderAlpha),
            fill?.ResolveStrokeColor(theme), fill?.StrokeThickness, Transparency(fill?.StrokeAlpha), fill?.NoLine == true);
    }

    public static bool IsValidTransparency(double? value) =>
        value is null || double.IsFinite(value.Value) && value.Value >= 0 && value.Value <= 100;

    private static double? Transparency(double? opacity) => opacity is { } value ? (1 - value) * 100 : null;
    private static double? Opacity(double? transparency) => transparency is { } value ? 1 - value / 100 : null;

    public static SetChartPointFormatCommand Plan(
        SheetId sheet, ChartModel chart, int series, int point, WorkbookTheme theme, ChartPointFormatInput input)
    {
        var old = Read(chart, series, point, theme);
        var fill = chart.PointFillColors.LastOrDefault(p => p.SeriesIndex == series && p.PointIndex == point)
            ?? new ChartPointFillFormat(series, point);
        var marker = chart.PointMarkerFormats.LastOrDefault(p => p.SeriesIndex == series && p.PointIndex == point)
            ?? new ChartPointMarkerFormat(series, point);
        if (input.FillColor != old.FillColor)
            fill = fill with { FillColor = input.FillColor, FillThemeColor = null };
        if (input.BorderColor != old.BorderColor)
            fill = fill with { StrokeColor = input.BorderColor, StrokeThemeColor = null };
        if (input.MarkerFillColor != old.MarkerFillColor)
            marker = marker with { FillColor = input.MarkerFillColor, FillThemeColor = null };
        if (input.MarkerBorderColor != old.MarkerBorderColor)
            marker = marker with { BorderColor = input.MarkerBorderColor, BorderThemeColor = null };

        fill = fill with
        {
            FillAlpha = Opacity(input.FillTransparency),
            StrokeThickness = input.BorderThickness,
            StrokeAlpha = Opacity(input.BorderTransparency),
            NoLine = input.NoBorder
        };
        marker = marker with
        {
            FillAlpha = Opacity(input.MarkerFillTransparency),
            BorderAlpha = Opacity(input.MarkerBorderTransparency),
            BorderThickness = input.MarkerBorderThickness,
            MarkerStyle = input.MarkerStyle,
            MarkerSize = input.MarkerSize
        };

        // DrawingML stores opacity on a color. Resolve the inherited palette or series
        // color when an opacity-only override needs to be saved.
        var format = ChartStylePlanner.FindSeriesFormat(chart, series);
        var pointPalette = chart.Type is ChartType.Pie or ChartType.ThreeDPie or ChartType.Doughnut
            or ChartType.PieOfPie or ChartType.BarOfPie ||
            chart.VaryColorsByPoint == true && ChartTypeSupport.GetDataSeriesCount(chart) == 1;
        var hasFill = format?.FillColor is not null || format?.FillThemeColor is not null;
        var seriesColor = hasFill ? format?.FillColor : format?.StrokeColor;
        var seriesTheme = hasFill ? format?.FillThemeColor : format?.StrokeThemeColor;
        var fillPalette = ChartStylePlanner.GetSeriesPaletteReference(pointPalette ? point : series);
        if (!input.NoBorder && fill.StrokeColor is null && fill.StrokeThemeColor is null &&
            (input.BorderThickness != old.BorderThickness || input.BorderTransparency != old.BorderTransparency || old.NoBorder && !input.NoBorder))
        {
            var hasStroke = format?.StrokeColor is not null || format?.StrokeThemeColor is not null;
            var strokeColor = hasStroke ? format?.StrokeColor : format?.FillColor;
            var strokeTheme = hasStroke ? format?.StrokeThemeColor : format?.FillThemeColor;
            fill = fill with { StrokeColor = strokeColor, StrokeThemeColor = strokeTheme ?? (strokeColor is null ? fillPalette : null) };
        }
        if (fill.FillAlpha is not null && fill.FillColor is null && fill.FillThemeColor is null)
            fill = fill with
            {
                FillColor = pointPalette ? null : seriesColor,
                FillThemeColor = pointPalette ? fillPalette : seriesTheme ?? (seriesColor is null ? fillPalette : null)
            };
        if (marker.FillAlpha is not null && marker.FillColor is null && marker.FillThemeColor is null)
            marker = marker with
            {
                FillColor = seriesColor,
                FillThemeColor = seriesTheme ?? (seriesColor is null ? ChartStylePlanner.GetSeriesPaletteReference(series) : null)
            };
        if (marker.BorderAlpha is not null && marker.BorderColor is null && marker.BorderThemeColor is null)
        {
            var hasBorder = format?.MarkerBorderColor is not null || format?.MarkerBorderThemeColor is not null;
            var hasStroke = format?.StrokeColor is not null || format?.StrokeThemeColor is not null;
            var borderColor = hasBorder ? format?.MarkerBorderColor : hasStroke ? format?.StrokeColor : format?.FillColor;
            var borderTheme = hasBorder ? format?.MarkerBorderThemeColor : hasStroke ? format?.StrokeThemeColor : format?.FillThemeColor;
            marker = marker with
            {
                BorderColor = borderColor,
                BorderThemeColor = borderTheme ?? (borderColor is null ? ChartStylePlanner.GetSeriesPaletteReference(series) : null)
            };
        }
        return new SetChartPointFormatCommand(sheet, chart.Id, series, point,
            fill == new ChartPointFillFormat(series, point) ? null : fill,
            marker == new ChartPointMarkerFormat(series, point) ? null : marker);
    }
}
