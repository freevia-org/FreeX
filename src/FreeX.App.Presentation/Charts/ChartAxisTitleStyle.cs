using FreeX.Core.Model;
using Free.Shared.Drawing;
using FreeX.App.Presentation.Text;

namespace FreeX.App.Presentation.Charts;

/// <summary>Resolves the physical X or Y axis title's authored formatting.</summary>
public static class ChartAxisTitleStyle
{
    /// <summary>Returns the authored clockwise rotation in degrees, when present.</summary>
    public static double? Rotation(ChartModel chart, bool horizontal, bool secondary = false)
    {
        var raw = secondary ? chart.SecondaryAxisTitleRotation : horizontal ? chart.XAxisTitleRotation : chart.YAxisTitleRotation;
        return raw is { } value && double.IsFinite(value) ? (value / 60000) % 360 : null;
    }

    public static (double Width, double Height) RotatedSize(double width, double height, double rotation)
    {
        var radians = rotation * Math.PI / 180;
        return (Math.Abs(Math.Cos(radians)) * width + Math.Abs(Math.Sin(radians)) * height,
            Math.Abs(Math.Sin(radians)) * width + Math.Abs(Math.Cos(radians)) * height);
    }

    /// <summary>Measures the space occupied outside a vertical axis by its tick labels.</summary>
    public static double VerticalLabelOutwardExtent(ChartModel chart, AxisLayout axis, ITextMeasurer measurer, string? fontFamily = null, bool secondary = false)
    {
        if (!chart.ShowYAxisLabels)
            return 0;

        var fontSize = ChartAxisLabelStyle.FontSize(chart, horizontal: false, secondary);
        var radians = Math.Abs(axis.LabelAngle) * Math.PI / 180;
        var sin = Math.Abs(Math.Sin(radians));
        var cos = Math.Abs(Math.Cos(radians));
        return axis.Ticks.Where(tick => !string.IsNullOrEmpty(tick.Label))
            .Select(tick =>
            {
                var size = measurer.Measure(tick.Label, fontFamily, fontSize, false, false);
                return size.Width * cos + size.Height / 2 * sin;
            })
            .DefaultIfEmpty(0)
            .Max();
    }

    /// <summary>Measures the gap between an axis and its title, including tick and group labels.</summary>
    public static double OutwardGap(ChartModel chart, AxisLayout axis, ITextMeasurer measurer,
        bool secondary = false, bool categoryAxis = false, string? fontFamily = null)
    {
        const double tickLength = 4;
        var horizontal = axis.Side is AxisSide.Bottom or AxisSide.Top;
        var groupExtent = axis.GroupLabels.Select(label => label.OutwardOffset + label.Extent).DefaultIfEmpty(0).Max();
        if (ChartAxisLabelPlacement.ResolveSide(axis.Side, ChartAxisLabelPlacement.GetPosition(chart, axis.Side, secondary)) != axis.Side)
            groupExtent = 0;
        var categoryGap = categoryAxis && chart.Type is not (ChartType.Scatter or ChartType.Bubble)
            ? Math.Max(0, ChartAxisLabelPlacement.CategoryGap(ChartAxisLabelStyle.FontSize(chart, horizontal), chart.XAxisLabelOffset) - tickLength - 1)
            : 0;
        double extent;
        if (horizontal)
        {
            var angle = Math.Abs(axis.LabelAngle) * Math.PI / 180;
            var fontSize = ChartAxisLabelStyle.FontSize(chart, true, secondary);
            extent = chart.ShowXAxisLabels
                ? axis.Ticks.Where(tick => !string.IsNullOrEmpty(tick.Label)).Select(tick =>
                {
                    var size = measurer.Measure(tick.Label, fontFamily, fontSize, false, false);
                    return size.Width / 2 * Math.Abs(Math.Sin(angle)) + size.Height * Math.Abs(Math.Cos(angle));
                }).DefaultIfEmpty(0).Max()
                : 0;
        }
        else
            extent = VerticalLabelOutwardExtent(chart, axis, measurer, fontFamily, secondary);
        return Math.Max(tickLength + 1 + categoryGap + extent + 2, groupExtent + 2);
    }

    /// <summary>Places a rotated title outside its axis using its visible bounds.</summary>
    public static LayoutRect Place(AxisSide side, LayoutRect plot, double axisPosition,
        double textWidth, double textHeight, double rotation, double outwardGap,
        ChartManualLayoutModel? manual, double chartWidth, double chartHeight)
    {
        var bounds = PlaceBox(side, plot, axisPosition, textWidth, textHeight, rotation, outwardGap,
            manual, chartWidth, chartHeight);
        return new LayoutRect(bounds.Center.X - textWidth / 2, bounds.Center.Y - textHeight / 2, textWidth, textHeight);
    }

    /// <summary>Fits text to the physical dimensions of a manually sized, possibly rotated title.</summary>
    public static double FitFontSize(AxisSide side, LayoutRect plot, double axisPosition, double fontSize,
        double textWidth, double textHeight, double rotation, double outwardGap,
        ChartManualLayoutModel? manual, double chartWidth, double chartHeight)
    {
        if (!ChartTitleLayoutGeometry.HasSize(manual) || chartWidth <= 0 || chartHeight <= 0)
            return fontSize;
        var (width, height) = RotatedSize(textWidth, textHeight, rotation);
        var box = PlaceBox(side, plot, axisPosition, textWidth, textHeight, rotation, outwardGap, manual, chartWidth, chartHeight);
        return ChartTitleFit.ResolveFittingFontSize(fontSize, width, box.Width, height, box.Height);
    }

    private static LayoutRect PlaceBox(AxisSide side, LayoutRect plot, double axisPosition,
        double textWidth, double textHeight, double rotation, double outwardGap,
        ChartManualLayoutModel? manual, double chartWidth, double chartHeight)
    {
        var (width, height) = RotatedSize(textWidth, textHeight, rotation);
        var centerX = side switch
        {
            AxisSide.Left => axisPosition - outwardGap - width / 2,
            AxisSide.Right => axisPosition + outwardGap + width / 2,
            _ => (plot.Left + plot.Right) / 2,
        };
        var centerY = side switch
        {
            AxisSide.Top => axisPosition - outwardGap - height / 2,
            AxisSide.Bottom => axisPosition + outwardGap + height / 2,
            _ => (plot.Top + plot.Bottom) / 2,
        };
        var bounds = new LayoutRect(centerX - width / 2, centerY - height / 2, width, height);
        if (ChartTitleLayoutGeometry.HasSize(manual) && chartWidth > 0 && chartHeight > 0 &&
            ChartManualLayoutGeometry.TryResolveRect(manual, chartWidth, chartHeight, bounds, out var sized))
        {
            bounds = ChartManualLayoutGeometry.ClampInside(new LayoutRect(sized.Left, sized.Top,
                Math.Clamp(sized.Width, 0, chartWidth), Math.Clamp(sized.Height, 0, chartHeight)), chartWidth, chartHeight);
        }
        else if (ChartManualLayoutGeometry.TryResolveOrigin(manual, chartWidth, chartHeight,
                new LayoutPoint(bounds.Left, bounds.Top), out var origin))
            bounds = ChartManualLayoutGeometry.ClampInside(new LayoutRect(origin.X, origin.Y, width, height), chartWidth, chartHeight);
        else if (chartWidth > 0 && chartHeight > 0)
        {
            // Reserve a small raster margin around automatically positioned titles.
            const double inset = 4;
            var insetX = Math.Min(inset, Math.Max(0, (chartWidth - width) / 2));
            var insetY = Math.Min(inset, Math.Max(0, (chartHeight - height) / 2));
            bounds = new LayoutRect(
                Math.Clamp(bounds.Left, insetX, Math.Max(insetX, chartWidth - width - insetX)),
                Math.Clamp(bounds.Top, insetY, Math.Max(insetY, chartHeight - height - insetY)),
                width, height);
        }
        return bounds;
    }

    public static double FontSize(ChartModel chart, bool horizontal, bool secondary = false)
    {
        var specific = secondary ? chart.SecondaryAxisTitleFontSize : horizontal ? chart.XAxisTitleFontSize : chart.YAxisTitleFontSize;
        if (specific is { } size && double.IsFinite(size) && size > 0)
            return size;
        return double.IsFinite(chart.AxisTitleFontSize) && chart.AxisTitleFontSize > 0
            ? chart.AxisTitleFontSize
            : 12;
    }

    public static CellColor? Color(ChartModel chart, WorkbookTheme theme, bool horizontal, bool secondary = false)
    {
        var themeColor = secondary ? chart.SecondaryAxisTitleTextThemeColor : horizontal ? chart.XAxisTitleTextThemeColor : chart.YAxisTitleTextThemeColor;
        var color = secondary ? chart.SecondaryAxisTitleTextColor : horizontal ? chart.XAxisTitleTextColor : chart.YAxisTitleTextColor;
        return themeColor?.Resolve(theme) ?? color ?? chart.ResolveAxisTitleTextColor(theme)
            ?? chart.ResolveChartDefaultTextColor(theme);
    }
}

/// <summary>Resolves the tick-label typography of each physical axis.</summary>
public static class ChartAxisLabelStyle
{
    public static double FontSize(ChartModel chart, bool horizontal, bool secondary = false)
    {
        var size = secondary ? chart.SecondaryAxisLabelFontSize ?? chart.ChartDefaultFontSize
            : horizontal ? chart.XAxisLabelFontSize : chart.YAxisLabelFontSize;
        return double.IsFinite(size) && size > 0 ? size : 10;
    }

    public static CellColor? Color(ChartModel chart, WorkbookTheme theme, bool horizontal, bool secondary = false) =>
        secondary
            ? chart.SecondaryAxisLabelTextThemeColor?.Resolve(theme) ?? chart.SecondaryAxisLabelTextColor ??
              chart.ResolveYAxisLabelTextColor(theme) ?? chart.ResolveChartDefaultTextColor(theme)
            : (horizontal ? chart.ResolveXAxisLabelTextColor(theme) : chart.ResolveYAxisLabelTextColor(theme))
              ?? chart.ResolveChartDefaultTextColor(theme);
}
