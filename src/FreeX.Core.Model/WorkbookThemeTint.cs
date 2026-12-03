namespace FreeX.Core.Model;

internal static class WorkbookThemeTint
{
    private const double NeutralTintThreshold = 0.000001d;
    private const int HlsMax = 240;
    private const int RgbMax = 255;

    /// <summary>
    /// Applies an Excel theme tint. Measured against Excel (Interior.TintAndShade through COM): Excel runs
    /// the tint on the classic shlwapi integer HLS scale (hue/luminance/saturation each 0..240), truncating
    /// the tinted luminance, which differs from a floating-point HSL calculation by up to 2 per channel.
    /// </summary>
    public static CellColor Apply(CellColor color, double tint)
    {
        if (Math.Abs(tint) < NeutralTintThreshold)
            return color;

        RgbToHls(color, out var hue, out var luminance, out var saturation);
        var tinted = tint < 0
            ? luminance * (1.0 + tint)
            : luminance * (1.0 - tint) + (HlsMax - HlsMax * (1.0 - tint));
        var newLuminance = (int)Math.Clamp(Math.Floor(tinted), 0, HlsMax);
        return HlsToRgb(hue, newLuminance, saturation);
    }

    internal static void RgbToHls(CellColor color, out int hue, out int luminance, out int saturation)
    {
        int r = color.R, g = color.G, b = color.B;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var sum = max + min;
        var delta = max - min;
        luminance = (sum * HlsMax + RgbMax) / (2 * RgbMax);
        if (delta == 0)
        {
            saturation = 0;
            hue = 160;
            return;
        }

        saturation = luminance <= HlsMax / 2
            ? (delta * HlsMax + sum / 2) / sum
            : (delta * HlsMax + (2 * RgbMax - sum) / 2) / (2 * RgbMax - sum);
        var rDelta = ((max - r) * (HlsMax / 6) + delta / 2) / delta;
        var gDelta = ((max - g) * (HlsMax / 6) + delta / 2) / delta;
        var bDelta = ((max - b) * (HlsMax / 6) + delta / 2) / delta;
        if (r == max)
            hue = bDelta - gDelta;
        else if (g == max)
            hue = HlsMax / 3 + rDelta - bDelta;
        else
            hue = 2 * HlsMax / 3 + gDelta - rDelta;
        if (hue < 0)
            hue += HlsMax;
        if (hue > HlsMax)
            hue -= HlsMax;
    }

    internal static CellColor HlsToRgb(int hue, int luminance, int saturation)
    {
        if (saturation == 0)
        {
            var gray = (byte)((luminance * RgbMax + HlsMax / 2) / HlsMax);
            return new CellColor(gray, gray, gray);
        }

        var magic2 = luminance <= HlsMax / 2
            ? (luminance * (HlsMax + saturation) + HlsMax / 2) / HlsMax
            : luminance + saturation - (luminance * saturation + HlsMax / 2) / HlsMax;
        var magic1 = 2 * luminance - magic2;
        return new CellColor(
            (byte)Math.Clamp((HueToRgb(magic1, magic2, hue + HlsMax / 3) * RgbMax + HlsMax / 2) / HlsMax, 0, 255),
            (byte)Math.Clamp((HueToRgb(magic1, magic2, hue) * RgbMax + HlsMax / 2) / HlsMax, 0, 255),
            (byte)Math.Clamp((HueToRgb(magic1, magic2, hue - HlsMax / 3) * RgbMax + HlsMax / 2) / HlsMax, 0, 255));
    }

    private static int HueToRgb(int n1, int n2, int hue)
    {
        if (hue < 0)
            hue += HlsMax;
        if (hue > HlsMax)
            hue -= HlsMax;
        if (hue < HlsMax / 6)
            return n1 + ((n2 - n1) * hue + HlsMax / 12) / (HlsMax / 6);
        if (hue < HlsMax / 2)
            return n2;
        if (hue < HlsMax * 2 / 3)
            return n1 + ((n2 - n1) * (HlsMax * 2 / 3 - hue) + HlsMax / 12) / (HlsMax / 6);
        return n1;
    }
}
