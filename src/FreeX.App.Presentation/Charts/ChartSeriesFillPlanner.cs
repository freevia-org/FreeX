using System.Globalization;
using System.Xml.Linq;
using Free.Shared.Drawing;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

public sealed record ChartSeriesGradientStop(double Offset, CellColor Color, double Opacity);

public enum ChartSeriesGradientPathKind
{
    Circle,
    Rectangle,
    Shape,
}

public sealed record ChartSeriesGradientFill(
    CellGradientFillType Type,
    double Degree,
    double Left,
    double Right,
    double Top,
    double Bottom,
    IReadOnlyList<ChartSeriesGradientStop> Stops,
    ChartSeriesGradientPathKind PathKind);

public sealed record ChartSeriesPatternFill(
    DrawingMlPatternFillRecipe Recipe,
    CellColor? Foreground,
    double ForegroundOpacity,
    CellColor? Background,
    double BackgroundOpacity);

/// <summary>
/// Theme-resolved rendering description for the DrawingML gradient and pattern fills retained on
/// <see cref="ChartSeriesFormat.RawFillXml"/>. Raw XML remains authoritative for XLSX round-tripping.
/// </summary>
public sealed record ChartSeriesFillPlan(
    ChartSeriesGradientFill? Gradient,
    ChartSeriesPatternFill? Pattern);

/// <summary>Parses the authored series fill into renderer-neutral gradient/pattern primitives.</summary>
public static class ChartSeriesFillPlanner
{
    private static readonly XNamespace DrawingNs = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private const double DrawingMlScale = 100000d;

    public static ChartSeriesFillPlan? Plan(string? rawFillXml, WorkbookTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);
        if (string.IsNullOrWhiteSpace(rawFillXml))
            return null;

        XElement root;
        try
        {
            root = XElement.Parse(rawFillXml, LoadOptions.None);
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }

        if (root.Name == DrawingNs + "gradFill")
            return new ChartSeriesFillPlan(ReadGradient(root, theme), null);
        if (root.Name == DrawingNs + "pattFill")
            return new ChartSeriesFillPlan(null, ReadPattern(root, theme));
        return null;
    }

    private static ChartSeriesGradientFill ReadGradient(XElement root, WorkbookTheme theme)
    {
        var linear = root.Element(DrawingNs + "lin");
        var path = root.Element(DrawingNs + "path");
        var stops = new List<ChartSeriesGradientStop>();
        var hasUnresolvedStop = false;
        if (root.Element(DrawingNs + "gsLst") is { } stopList)
        {
            foreach (var stop in stopList.Elements(DrawingNs + "gs"))
            {
                var position = ParseNumber(stop.Attribute("pos")?.Value) / DrawingMlScale;
                if (ReadColor(stop, theme) is not { } resolved)
                {
                    hasUnresolvedStop = true;
                    break;
                }
                stops.Add(new ChartSeriesGradientStop(
                    Math.Clamp(position, 0, 1),
                    resolved.Color,
                    resolved.Opacity));
            }
        }
        if (hasUnresolvedStop)
            stops.Clear();

        var fillToRect = path?.Element(DrawingNs + "fillToRect");
        var pathKind = path?.Attribute("path")?.Value switch
        {
            "circle" => ChartSeriesGradientPathKind.Circle,
            "shape" => ChartSeriesGradientPathKind.Shape,
            // The DrawingML default path is rectangular.
            _ => ChartSeriesGradientPathKind.Rectangle,
        };
        return new ChartSeriesGradientFill(
            path is null ? CellGradientFillType.Linear : CellGradientFillType.Path,
            ParseNumber(linear?.Attribute("ang")?.Value) / 60000d,
            ParseNumber(fillToRect?.Attribute("l")?.Value) / DrawingMlScale,
            ParseNumber(fillToRect?.Attribute("r")?.Value) / DrawingMlScale,
            ParseNumber(fillToRect?.Attribute("t")?.Value) / DrawingMlScale,
            ParseNumber(fillToRect?.Attribute("b")?.Value) / DrawingMlScale,
            stops,
            pathKind);
    }

    private static ChartSeriesPatternFill? ReadPattern(XElement root, WorkbookTheme theme)
    {
        var foregroundElement = root.Element(DrawingNs + "fgClr");
        var backgroundElement = root.Element(DrawingNs + "bgClr");
        var foreground = ReadColor(foregroundElement, theme);
        var background = ReadColor(backgroundElement, theme);
        if ((foregroundElement is not null && foreground is null) ||
            (backgroundElement is not null && background is null))
        {
            return null;
        }

        var preset = root.Attribute("prst")?.Value;
        return new ChartSeriesPatternFill(
            DrawingMlPatternFillPlanner.Plan(preset),
            foreground?.Color,
            foreground?.Opacity ?? 1,
            background?.Color,
            background?.Opacity ?? 0);
    }

    private static (CellColor Color, double Opacity)? ReadColor(XElement? parent, WorkbookTheme theme)
    {
        if (parent is null)
            return null;

        var color = parent.Elements().FirstOrDefault(element =>
            element.Name == DrawingNs + "srgbClr"
            || element.Name == DrawingNs + "scrgbClr"
            || element.Name == DrawingNs + "hslClr"
            || element.Name == DrawingNs + "schemeClr"
            || element.Name == DrawingNs + "sysClr"
            || element.Name == DrawingNs + "prstClr");
        if (color is null)
            return null;

        CellColor resolved;
        if (color.Name == DrawingNs + "srgbClr")
        {
            if (!TryHex(color.Attribute("val")?.Value, out resolved))
                return null;
        }
        else if (color.Name == DrawingNs + "scrgbClr")
        {
            if (!TryReadTransform(color.Attribute("r")?.Value, out var red)
                || !TryReadTransform(color.Attribute("g")?.Value, out var green)
                || !TryReadTransform(color.Attribute("b")?.Value, out var blue))
                return null;
            var rgb = DrawingMlColorTransform.FromScRgb(red, green, blue);
            resolved = new CellColor(rgb.R, rgb.G, rgb.B);
        }
        else if (color.Name == DrawingNs + "hslClr")
        {
            if (!TryReadAngle(color.Attribute("hue")?.Value, out var hue)
                || !TryReadTransform(color.Attribute("sat")?.Value, out var saturation)
                || !TryReadTransform(color.Attribute("lum")?.Value, out var luminance))
                return null;
            var rgb = DrawingMlColorTransform.FromHsl(hue, saturation, luminance);
            resolved = new CellColor(rgb.R, rgb.G, rgb.B);
        }
        else if (color.Name == DrawingNs + "schemeClr")
        {
            if (!DrawingMlThemeColorSlotMapper.TryMapRole(color.Attribute("val")?.Value, out var slot))
                return null;
            resolved = theme.ResolveColor((WorkbookThemeColorSlot)slot);
        }
        else if (color.Name == DrawingNs + "sysClr")
        {
            if (!TryHex(color.Attribute("lastClr")?.Value, out resolved))
                return null;
        }
        else if (!TryPresetColor(color.Attribute("val")?.Value, out resolved))
        {
            return null;
        }

        if (!TryApplyColorTransforms(color, ref resolved, out var opacity))
            return null;
        return (resolved, opacity);
    }

    private static bool TryApplyColorTransforms(XElement element, ref CellColor color, out double opacity)
    {
        opacity = 1;
        foreach (var transform in element.Elements())
        {
            switch (transform.Name.LocalName)
            {
                case "comp":
                    color = Apply(color, DrawingMlColorTransform.ApplyComplement);
                    break;
                case "inv":
                    color = Apply(color, DrawingMlColorTransform.ApplyInverse);
                    break;
                case "gray":
                    color = Apply(color, DrawingMlColorTransform.ApplyGrayscale);
                    break;
                case "gamma":
                    color = Apply(color, rgb => DrawingMlColorTransform.ApplySrgbGamma(rgb, inverse: false));
                    break;
                case "invGamma":
                    color = Apply(color, rgb => DrawingMlColorTransform.ApplySrgbGamma(rgb, inverse: true));
                    break;
                case "hue":
                    if (!TryReadAngle(transform.Attribute("val")?.Value, out var hue))
                        return false;
                    color = Apply(color, DrawingMlColorTransform.ApplyHueValue, hue);
                    break;
                case "hueOff":
                    if (!TryReadAngle(transform.Attribute("val")?.Value, out var hueOffset))
                        return false;
                    color = Apply(color, DrawingMlColorTransform.ApplyHueOffset, hueOffset);
                    break;
                case "sat":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var saturation))
                        return false;
                    color = Apply(color, DrawingMlColorTransform.ApplySaturationValue, saturation);
                    break;
                case "satOff":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var saturationOffset))
                        return false;
                    color = Apply(color, DrawingMlColorTransform.ApplySaturationOffset, saturationOffset);
                    break;
                case "lum":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var luminance))
                        return false;
                    color = Apply(color, DrawingMlColorTransform.ApplyLuminanceValue, luminance);
                    break;
                case "alpha":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var alpha))
                        return false;
                    opacity = alpha;
                    break;
                case "alphaMod":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var alphaMod))
                        return false;
                    opacity *= alphaMod;
                    break;
                case "alphaOff":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var alphaOff))
                        return false;
                    opacity += alphaOff;
                    break;
                case "red":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var red))
                        return false;
                    color = color with { R = ToByte(red * byte.MaxValue) };
                    break;
                case "redMod":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var redMod))
                        return false;
                    color = color with { R = ToByte(color.R * redMod) };
                    break;
                case "redOff":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var redOff))
                        return false;
                    color = color with { R = ToByte(color.R + redOff * byte.MaxValue) };
                    break;
                case "green":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var green))
                        return false;
                    color = color with { G = ToByte(green * byte.MaxValue) };
                    break;
                case "greenMod":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var greenMod))
                        return false;
                    color = color with { G = ToByte(color.G * greenMod) };
                    break;
                case "greenOff":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var greenOff))
                        return false;
                    color = color with { G = ToByte(color.G + greenOff * byte.MaxValue) };
                    break;
                case "blue":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var blue))
                        return false;
                    color = color with { B = ToByte(blue * byte.MaxValue) };
                    break;
                case "blueMod":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var blueMod))
                        return false;
                    color = color with { B = ToByte(color.B * blueMod) };
                    break;
                case "blueOff":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var blueOff))
                        return false;
                    color = color with { B = ToByte(color.B + blueOff * byte.MaxValue) };
                    break;
                case "lumMod":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var luminanceMod))
                        return false;
                    color = Apply(color, (rgb, factor) => DrawingMlColorTransform.ApplyLuminance(rgb, factor, 0), luminanceMod);
                    break;
                case "lumOff":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var luminanceOff))
                        return false;
                    color = Apply(color, (rgb, offset) => DrawingMlColorTransform.ApplyLuminance(rgb, 1, offset), luminanceOff);
                    break;
                case "satMod":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var saturationMod))
                        return false;
                    color = Apply(color, DrawingMlColorTransform.ApplySaturation, saturationMod);
                    break;
                case "hueMod":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var hueMod))
                        return false;
                    color = Apply(color, DrawingMlColorTransform.ApplyHue, hueMod);
                    break;
                case "tint":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var tint))
                        return false;
                    color = Apply(color, DrawingMlColorTransform.ApplyTint, tint);
                    break;
                case "shade":
                    if (!TryReadTransform(transform.Attribute("val")?.Value, out var shade))
                        return false;
                    color = Apply(color, DrawingMlColorTransform.ApplyShade, shade);
                    break;
                default:
                    // A fill with a transform we do not implement should not be rendered using
                    // the untransformed color. Returning unresolved lets the caller retain its
                    // normal renderer fallback instead of silently showing the wrong color.
                    return false;
            }
        }

        opacity = Math.Clamp(opacity, 0, 1);
        return true;
    }

    private static CellColor Apply(
        CellColor color,
        Func<DrawingMlRgbColor, double, DrawingMlRgbColor> transform,
        double value)
    {
        var transformed = transform(new DrawingMlRgbColor(color.R, color.G, color.B), value);
        return new CellColor(transformed.R, transformed.G, transformed.B);
    }

    private static CellColor Apply(CellColor color, Func<DrawingMlRgbColor, DrawingMlRgbColor> transform)
    {
        var transformed = transform(new DrawingMlRgbColor(color.R, color.G, color.B));
        return new CellColor(transformed.R, transformed.G, transformed.B);
    }

    private static bool TryReadTransform(string? value, out double result)
    {
        result = 0;
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var raw))
            return false;

        result = raw / DrawingMlScale;
        return true;
    }

    private static bool TryReadAngle(string? value, out double result)
    {
        result = 0;
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var raw))
            return false;

        result = raw / 21600000d;
        return true;
    }

    private static byte ToByte(double value) =>
        (byte)Math.Clamp(Math.Round(value), byte.MinValue, byte.MaxValue);

    private static bool TryPresetColor(string? name, out CellColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(name))
            return false;

        var canonicalName = name.ToLowerInvariant();
        canonicalName = canonicalName.StartsWith("dk", StringComparison.Ordinal)
            ? "dark" + canonicalName[2..]
            : canonicalName.StartsWith("lt", StringComparison.Ordinal)
                ? "light" + canonicalName[2..]
                : canonicalName.StartsWith("med", StringComparison.Ordinal)
                    ? "medium" + canonicalName[3..]
                    : canonicalName;
        canonicalName = canonicalName.Replace("grey", "gray", StringComparison.Ordinal);

        // DrawingML's preset list is the CSS color set with Office's dk/lt/med abbreviations and
        // gray/grey aliases. Reject .NET's extra system-color names and Transparent, which are not
        // ST_PresetColorVal members.
        if (canonicalName == "transparent")
            return false;
        var namedColor = System.Drawing.Color.FromName(canonicalName);
        if (!namedColor.IsKnownColor || namedColor.IsSystemColor)
            return false;

        color = new CellColor(namedColor.R, namedColor.G, namedColor.B);
        return true;
    }

    private static bool TryHex(string? value, out CellColor color)
    {
        color = default;
        return value is { Length: 6 }
            && byte.TryParse(value[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var red)
            && byte.TryParse(value[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var green)
            && byte.TryParse(value[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var blue)
            && Assign(red, green, blue, out color);
    }

    private static bool Assign(byte red, byte green, byte blue, out CellColor color)
    {
        color = new CellColor(red, green, blue);
        return true;
    }

    private static double ReadTransform(XElement? element, double fallback) =>
        ReadTransform(element?.Attribute("val")?.Value, fallback);

    private static double ReadTransform(string? value, double fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var raw)
            ? raw / DrawingMlScale
            : fallback;

    private static double ParseNumber(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : 0;
}

/// <summary>
/// Rasterizes rectangular path gradients for the rectangular data-point shapes handled by the
/// WPF and Avalonia chart adapters. The generated buffer is premultiplied BGRA, matching WPF
/// Pbgra32 and Avalonia Bgra8888/Premul.
/// </summary>
public static class ChartSeriesPathGradientRasterizer
{
    public static byte[] RasterizePbgra32(ChartSeriesGradientFill gradient, int width, int height, int stride)
    {
        ArgumentNullException.ThrowIfNull(gradient);
        if (width <= 0 || height <= 0 || stride < width * 4)
            throw new ArgumentOutOfRangeException(nameof(width), "The image dimensions and stride must describe a non-empty 32-bit image.");

        var stops = gradient.Stops.OrderBy(stop => stop.Offset).ToArray();
        var pixels = new byte[checked(stride * height)];
        if (stops.Length == 0)
            return pixels;

        var (left, right, top, bottom) = FocusRect(gradient);
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var u = (x + 0.5) / width;
            var v = (y + 0.5) / height;
            var progress = gradient.PathKind == ChartSeriesGradientPathKind.Circle
                ? CircularProgress(u, v, left, right, top, bottom)
                : Math.Max(Progress(u, left, right), Progress(v, top, bottom));
            var (color, opacity) = Sample(stops, progress);
            var alpha = ToByte(opacity * byte.MaxValue);
            var offset = (y * stride) + (x * 4);
            pixels[offset] = Premultiply(color.B, alpha);
            pixels[offset + 1] = Premultiply(color.G, alpha);
            pixels[offset + 2] = Premultiply(color.R, alpha);
            pixels[offset + 3] = alpha;
        }

        return pixels;
    }

    private static (double Left, double Right, double Top, double Bottom) FocusRect(ChartSeriesGradientFill gradient)
    {
        // DrawingML permits negative margins to move the focus rectangle beyond the shape edge.
        // Keep those signed offsets so the center shade can correctly cover the full visible shape.
        var left = double.IsFinite(gradient.Left) ? gradient.Left : 0;
        var right = 1 - (double.IsFinite(gradient.Right) ? gradient.Right : 0);
        var top = double.IsFinite(gradient.Top) ? gradient.Top : 0;
        var bottom = 1 - (double.IsFinite(gradient.Bottom) ? gradient.Bottom : 0);
        if (right < left)
            left = right = (left + right) / 2;
        if (bottom < top)
            top = bottom = (top + bottom) / 2;
        return (left, right, top, bottom);
    }

    private static double Progress(double position, double focusStart, double focusEnd)
    {
        if (position < focusStart)
            return focusStart <= 0 ? 0 : (focusStart - position) / focusStart;
        if (position > focusEnd)
            return focusEnd >= 1 ? 0 : (position - focusEnd) / (1 - focusEnd);
        return 0;
    }

    private static double CircularProgress(
        double x,
        double y,
        double left,
        double right,
        double top,
        double bottom)
    {
        if (x >= left && x <= right && y >= top && y <= bottom)
            return 0;

        var centerX = (left + right) / 2;
        var centerY = (top + bottom) / 2;
        var directionX = x - centerX;
        var directionY = y - centerY;
        var lengthSquared = (directionX * directionX) + (directionY * directionY);
        if (lengthSquared <= double.Epsilon)
            return 0;

        // The focus rectangle is the flat center shade. From its boundary, follow a ray through
        // the normalized circular path to the ellipse fitted to the rectangular data-point box.
        var exitFocusX = directionX > 0
            ? (right - centerX) / directionX
            : directionX < 0
                ? (left - centerX) / directionX
                : double.PositiveInfinity;
        var exitFocusY = directionY > 0
            ? (bottom - centerY) / directionY
            : directionY < 0
                ? (top - centerY) / directionY
                : double.PositiveInfinity;
        var inner = Math.Min(exitFocusX, exitFocusY);

        const double radiusX = 0.5;
        const double radiusY = 0.5;
        var offsetX = centerX - 0.5;
        var offsetY = centerY - 0.5;
        var a = (directionX * directionX / (radiusX * radiusX)) +
            (directionY * directionY / (radiusY * radiusY));
        var b = 2 * ((offsetX * directionX / (radiusX * radiusX)) +
            (offsetY * directionY / (radiusY * radiusY)));
        var c = (offsetX * offsetX / (radiusX * radiusX)) +
            (offsetY * offsetY / (radiusY * radiusY)) - 1;
        var discriminant = (b * b) - (4 * a * c);
        if (a <= double.Epsilon || discriminant < 0)
            return 1;

        var outer = (-b + Math.Sqrt(discriminant)) / (2 * a);
        if (!double.IsFinite(inner) || !double.IsFinite(outer) || outer <= inner)
            return 1;

        // (x,y) is one unit along the ray from the focus center.
        return Math.Clamp((1 - inner) / (outer - inner), 0, 1);
    }

    private static (CellColor Color, double Opacity) Sample(
        IReadOnlyList<ChartSeriesGradientStop> stops,
        double position)
    {
        if (position <= stops[0].Offset)
            return (stops[0].Color, stops[0].Opacity);

        for (var index = 1; index < stops.Count; index++)
        {
            var next = stops[index];
            if (position >= next.Offset)
                continue;

            var previous = stops[index - 1];
            var span = next.Offset - previous.Offset;
            var fraction = span <= 0 ? 1 : Math.Clamp((position - previous.Offset) / span, 0, 1);
            return (
                new CellColor(
                    Interpolate(previous.Color.R, next.Color.R, fraction),
                    Interpolate(previous.Color.G, next.Color.G, fraction),
                    Interpolate(previous.Color.B, next.Color.B, fraction)),
                previous.Opacity + (next.Opacity - previous.Opacity) * fraction);
        }

        return (stops[^1].Color, stops[^1].Opacity);
    }

    private static byte Interpolate(byte first, byte second, double fraction) =>
        ToByte(first + ((second - first) * fraction));

    private static byte ToByte(double value) =>
        (byte)Math.Clamp(Math.Round(value), byte.MinValue, byte.MaxValue);

    private static byte Premultiply(byte channel, byte alpha) =>
        (byte)((channel * alpha + 127) / 255);
}
