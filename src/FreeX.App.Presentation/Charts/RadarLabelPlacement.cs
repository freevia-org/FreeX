using FreeX.App.Presentation.Text;

namespace FreeX.App.Presentation.Charts;

/// <summary>Positions category labels around a radar plot, keeping their boxes inside its bounds.</summary>
public static class RadarLabelPlacement
{
    public static double Rotation(double angle) => double.IsFinite(angle) ? angle % 360 : 0;

    public static TextSize RotatedSize(TextSize size, double angle)
    {
        var (sin, cos) = Math.SinCos(Rotation(angle) * Math.PI / 180);
        return new TextSize(Math.Abs(cos) * size.Width + Math.Abs(sin) * size.Height,
            Math.Abs(sin) * size.Width + Math.Abs(cos) * size.Height);
    }

    private static LayoutPoint BoundOrigin(RadarLayout radar, double left, double top, TextSize size, double rotation)
    {
        var bounds = radar.PlotBounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return new LayoutPoint(left, top);
        var rotated = RotatedSize(size, rotation);
        var insetX = (rotated.Width - size.Width) / 2;
        var insetY = (rotated.Height - size.Height) / 2;
        left = Math.Clamp(left, bounds.Left + insetX, Math.Max(bounds.Left + insetX, bounds.Right - size.Width - insetX));
        top = Math.Clamp(top, bounds.Top + insetY, Math.Max(bounds.Top + insetY, bounds.Bottom - size.Height - insetY));
        return new LayoutPoint(left, top);
    }

    public static LayoutPoint CategoryOrigin(RadarLayout radar, double angleDegrees, TextSize size, double rotation = 0)
    {
        var (sin, cos) = Math.SinCos(angleDegrees * Math.PI / 180);
        var radius = radar.OuterRadius + 10;
        var left = radar.Center.X + radius * sin + (sin - 1) * size.Width / 2;
        var top = radar.Center.Y - radius * cos - (1 + cos) * size.Height / 2;
        return BoundOrigin(radar, left, top, size, rotation);
    }

    public static double ValueLabelWidth(RadarLayout radar) =>
        Math.Max(0, radar.Center.X - radar.PlotBounds.Left - 3);

    public static LayoutPoint ValueOrigin(RadarLayout radar, double radius, TextSize size, double rotation = 0)
    {
        var left = radar.Center.X - size.Width - 3;
        var top = radar.Center.Y - radius - size.Height / 2;
        return BoundOrigin(radar, left, top, size, rotation);
    }

    public static string Fit(string label, double width, ITextMeasurer measurer, double fontSize, string? fontFamily = null)
    {
        if (width <= 0)
            return string.Empty;
        if (measurer.Measure(label, fontFamily, fontSize, false, false).Width <= width)
            return label;
        var elements = System.Globalization.StringInfo.ParseCombiningCharacters(label);
        var low = 0;
        var high = elements.Length - 1;
        var fitted = string.Empty;
        while (low <= high)
        {
            var count = low + (high - low) / 2;
            var candidate = label[..elements[count]] + "…";
            if (measurer.Measure(candidate, fontFamily, fontSize, false, false).Width <= width)
            {
                fitted = candidate;
                low = count + 1;
            }
            else
                high = count - 1;
        }
        return fitted;
    }
}
