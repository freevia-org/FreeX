namespace Free.Shared.Drawing;

public static class DrawingMlColorTransform
{
    public static DrawingMlRgbColor FromHsl(double hueTurns, double saturation, double luminance) =>
        HlsToRgb(NormalizeHue(hueTurns), Math.Clamp(luminance, 0.0, 1.0), Math.Clamp(saturation, 0.0, 1.0));

    public static DrawingMlRgbColor FromScRgb(double red, double green, double blue) =>
        new(EncodeSrgb(red), EncodeSrgb(green), EncodeSrgb(blue));

    public static DrawingMlRgbColor Apply(
        DrawingMlRgbColor baseColor,
        double lumMod = 1.0,
        double lumOff = 0.0,
        double tint = 1.0,
        double shade = 1.0,
        double satMod = 1.0,
        double hueMod = 1.0)
    {
        var resolved = ApplyLuminance(baseColor, lumMod, lumOff);
        resolved = ApplySaturation(resolved, satMod);
        resolved = ApplyHue(resolved, hueMod);
        resolved = ApplyTint(resolved, tint);
        return ApplyShade(resolved, shade);
    }

    public static DrawingMlRgbColor ApplyLuminance(DrawingMlRgbColor baseColor, double lumMod, double lumOff)
    {
        if (lumMod == 1.0 && lumOff == 0.0)
            return baseColor;

        RgbToHls(baseColor, out var h, out var l, out var s);
        l = Math.Clamp(l * lumMod + lumOff, 0.0, 1.0);
        return HlsToRgb(h, l, s);
    }

    /// <summary>
    /// Applies the DrawingML &lt;a:satMod&gt; scheme-color modifier: the HSL saturation channel is
    /// multiplied by <paramref name="satModFraction"/> and clamped to [0,1] (ECMA-376 §20.1.2.3.32;
    /// ordinal formula mirrors the reference OOXML consumer's saturation-modulate transform:
    /// s' = clamp(s * satMod, 0, 1)). A value of 1.0 (100%) is a no-op.
    /// </summary>
    public static DrawingMlRgbColor ApplySaturation(DrawingMlRgbColor baseColor, double satModFraction)
    {
        if (satModFraction == 1.0)
            return baseColor;

        RgbToHls(baseColor, out var h, out var l, out var s);
        s = Math.Clamp(s * satModFraction, 0.0, 1.0);
        return HlsToRgb(h, l, s);
    }

    /// <summary>
    /// Applies the DrawingML &lt;a:hueMod&gt; scheme-color modifier: the normalized hue channel
    /// (fraction of 360 degrees) is multiplied by <paramref name="hueModFraction"/> and clamped to
    /// [0,1] (ECMA-376 §20.1.2.3.25; mirrors the reference OOXML consumer's hue-modulate transform:
    /// h' = clamp(h * hueMod, 0, 1), clamped rather than wrapped). A value of 1.0 (100%) is a no-op.
    /// </summary>
    public static DrawingMlRgbColor ApplyHue(DrawingMlRgbColor baseColor, double hueModFraction)
    {
        if (hueModFraction == 1.0)
            return baseColor;

        RgbToHls(baseColor, out var h, out var l, out var s);
        h = Math.Clamp(h * hueModFraction, 0.0, 1.0);
        return HlsToRgb(h, l, s);
    }

    public static DrawingMlRgbColor ApplyHueValue(DrawingMlRgbColor baseColor, double hueFraction)
    {
        RgbToHls(baseColor, out _, out var l, out var s);
        return HlsToRgb(NormalizeHue(hueFraction), l, s);
    }

    public static DrawingMlRgbColor ApplyHueOffset(DrawingMlRgbColor baseColor, double hueOffsetFraction)
    {
        RgbToHls(baseColor, out var h, out var l, out var s);
        return HlsToRgb(NormalizeHue(h + hueOffsetFraction), l, s);
    }

    public static DrawingMlRgbColor ApplySaturationValue(DrawingMlRgbColor baseColor, double saturation)
    {
        RgbToHls(baseColor, out var h, out var l, out _);
        return HlsToRgb(h, l, Math.Clamp(saturation, 0.0, 1.0));
    }

    public static DrawingMlRgbColor ApplySaturationOffset(DrawingMlRgbColor baseColor, double saturationOffset)
    {
        RgbToHls(baseColor, out var h, out var l, out var s);
        return HlsToRgb(h, l, Math.Clamp(s + saturationOffset, 0.0, 1.0));
    }

    public static DrawingMlRgbColor ApplyLuminanceValue(DrawingMlRgbColor baseColor, double luminance)
    {
        RgbToHls(baseColor, out var h, out _, out var s);
        return HlsToRgb(h, Math.Clamp(luminance, 0.0, 1.0), s);
    }

    public static DrawingMlRgbColor ApplyComplement(DrawingMlRgbColor baseColor) => ApplyHueOffset(baseColor, 0.5);

    public static DrawingMlRgbColor ApplyGrayscale(DrawingMlRgbColor baseColor)
    {
        // Approximate grayscale with coefficients observed in LibreOffice's OOXML renderer; Excel
        // uses the same DrawingML transform name, but coefficient parity remains unverified.
        var gray = ClampByte(baseColor.R * 0.22 + baseColor.G * 0.72 + baseColor.B * 0.06);
        return new DrawingMlRgbColor(gray, gray, gray);
    }

    public static DrawingMlRgbColor ApplyInverse(DrawingMlRgbColor baseColor) =>
        new((byte)(255 - baseColor.R), (byte)(255 - baseColor.G), (byte)(255 - baseColor.B));

    public static DrawingMlRgbColor ApplySrgbGamma(DrawingMlRgbColor baseColor, bool inverse) =>
        new(ApplySrgbGamma(baseColor.R, inverse), ApplySrgbGamma(baseColor.G, inverse), ApplySrgbGamma(baseColor.B, inverse));

    private static double NormalizeHue(double hue)
    {
        hue %= 1.0;
        return hue < 0 ? hue + 1.0 : hue;
    }

    private static byte ApplySrgbGamma(byte channel, bool inverse)
    {
        var value = channel / 255.0;
        var transformed = inverse
            ? value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4)
            : value <= 0.0031308 ? value * 12.92 : 1.055 * Math.Pow(value, 1.0 / 2.4) - 0.055;
        return ClampByte(transformed * 255.0);
    }

    private static byte EncodeSrgb(double linearValue)
    {
        var value = Math.Clamp(linearValue, 0.0, 1.0);
        var encoded = value <= 0.0031308
            ? value * 12.92
            : 1.055 * Math.Pow(value, 1.0 / 2.4) - 0.055;
        return ClampByte(encoded * 255.0);
    }

    public static DrawingMlRgbColor ApplyTint(DrawingMlRgbColor baseColor, double tintFraction)
    {
        if (tintFraction >= 1.0)
            return baseColor;
        if (tintFraction <= 0.0)
            return DrawingMlRgbColor.White;

        var r = baseColor.R * tintFraction + 255.0 * (1.0 - tintFraction);
        var g = baseColor.G * tintFraction + 255.0 * (1.0 - tintFraction);
        var b = baseColor.B * tintFraction + 255.0 * (1.0 - tintFraction);
        return new DrawingMlRgbColor(ClampByte(r), ClampByte(g), ClampByte(b));
    }

    public static DrawingMlRgbColor ApplyShade(DrawingMlRgbColor baseColor, double shadeFraction)
    {
        if (shadeFraction >= 1.0)
            return baseColor;
        if (shadeFraction <= 0.0)
            return DrawingMlRgbColor.Black;

        return new DrawingMlRgbColor(
            ClampByte(baseColor.R * shadeFraction),
            ClampByte(baseColor.G * shadeFraction),
            ClampByte(baseColor.B * shadeFraction));
    }

    private static void RgbToHls(DrawingMlRgbColor color, out double h, out double l, out double s)
    {
        var r = color.R / 255.0;
        var g = color.G / 255.0;
        var b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        l = (max + min) / 2.0;

        if (delta < 1e-10)
        {
            h = 0;
            s = 0;
            return;
        }

        s = l < 0.5 ? delta / (max + min) : delta / (2.0 - max - min);

        if (max == r)
            h = ((g - b) / delta % 6.0) / 6.0;
        else if (max == g)
            h = ((b - r) / delta + 2.0) / 6.0;
        else
            h = ((r - g) / delta + 4.0) / 6.0;

        if (h < 0)
            h += 1.0;
    }

    private static DrawingMlRgbColor HlsToRgb(double h, double l, double s)
    {
        if (s < 1e-10)
        {
            var v = ClampByte(l * 255);
            return new DrawingMlRgbColor(v, v, v);
        }

        var q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
        var p = 2.0 * l - q;

        return new DrawingMlRgbColor(
            HueToRgb(p, q, h + 1.0 / 3.0),
            HueToRgb(p, q, h),
            HueToRgb(p, q, h - 1.0 / 3.0));
    }

    private static byte HueToRgb(double p, double q, double t)
    {
        if (t < 0)
            t += 1;
        if (t > 1)
            t -= 1;

        var value = t < 1.0 / 6.0 ? p + (q - p) * 6.0 * t
            : t < 1.0 / 2.0 ? q
            : t < 2.0 / 3.0 ? p + (q - p) * (2.0 / 3.0 - t) * 6.0
            : p;

        return ClampByte(value * 255);
    }

    private static byte ClampByte(double value) =>
        (byte)Math.Clamp(Math.Round(value), 0, 255);
}
