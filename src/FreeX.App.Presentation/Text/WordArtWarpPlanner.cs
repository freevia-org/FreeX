using System.Globalization;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Text;

/// <summary>Baseline curves for the supported WordArt text presets.</summary>
public static class WordArtWarpPlanner
{
    public static bool Supports(string? preset) => IsCircular(preset) || preset is
        "textWave1" or "textWave2" or "textDoubleWave1" ||
        IsEnvelope(preset);

    public static bool IsCircular(string? preset) => preset is
        "textArchUp" or "textArchDown" or "textCircle" or
        "textArchUpPour" or "textArchDownPour" or "textCirclePour" or
        "textRingInside" or "textRingOutside";

    public static bool IsButton(string? preset) => preset is "textButton" or "textButtonPour";

    public static bool IsEnvelope(string? preset) => IsButton(preset) || preset is
        "textSlantUp" or "textSlantDown" or "textInflate" or "textDeflate" or
        "textInflateTop" or "textInflateBottom" or "textDeflateTop" or "textDeflateBottom" or
        "textTriangle" or "textTriangleInverted" or "textChevron" or "textChevronInverted" or
        "textFadeRight" or "textFadeLeft" or "textFadeUp" or "textFadeDown" or "textCurveUp" or "textCurveDown" or
        "textCanUp" or "textCanDown" or "textCascadeUp" or "textCascadeDown" or "textStop" or
        "textDeflateInflate" or "textDeflateInflateDeflate" or
        "textWave1" or "textWave2" or "textDoubleWave1" or "textWave4";

    /// <summary>Horizontal displacement between the two wave paths, in shape-width units.</summary>
    public static double WaveHorizontalOffset(string? preset, IReadOnlyList<DrawingShapeAdjustValue>? adjustments)
    {
        if (preset is not ("textWave1" or "textWave2" or "textDoubleWave1" or "textWave4")) return 0;
        var formula = adjustments?.LastOrDefault(value => value.Name == "adj2")?.Formula;
        var parts = formula?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts is ["val", var number] &&
            double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
            ? Math.Clamp(value / 100000, -0.1, 0.1) / 2 : 0;
    }

    /// <summary>Maps a horizontal position onto the wave's baseline between its two paths.</summary>
    public static double WaveBaselineX(double t, double offset, double baselineFraction) =>
        t * (1 - Math.Abs(offset)) + Math.Max(0, -offset) + offset * baselineFraction;

    /// <summary>Maps the baseline and local glyph transform into a vertically tapered envelope.</summary>
    public static (double X, double Scale, double Shear) VerticalFade(
        string? preset, double t, double baselineFraction, double width, double height,
        IReadOnlyList<DrawingShapeAdjustValue>? adjustments)
    {
        if (preset is not ("textFadeUp" or "textFadeDown") || height <= 0) return (t, 1, 0);
        var amount = 0.33333;
        var formula = adjustments?.LastOrDefault(value => value.Name == "adj")?.Formula;
        var parts = formula?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts is ["val", var number] &&
            double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value))
            amount = Math.Clamp(value / 100000, 0, 0.49999);
        var up = preset == "textFadeUp";
        var depth = up ? 1 - baselineFraction : baselineFraction;
        var x = t + amount * (1 - 2 * t) * depth;
        var scale = 1 - 2 * amount * depth;
        var shear = amount * (1 - 2 * t) * width / height * (up ? -1 : 1);
        return (x, scale, shear);
    }

    /// <summary>Top and bottom edges of the DrawingML envelope, in shape coordinates.</summary>
    public static (double Top, double Bottom) Envelope(string preset, double t, double width, double height,
        IReadOnlyList<DrawingShapeAdjustValue>? adjustments = null)
    {
        t = Math.Clamp(t, 0, 1);
        if (height <= 0 || width <= 0) return (0, 1);
        double Adj(double fallback, double min, double max, string name = "adj")
        {
            var formula = adjustments?.LastOrDefault(value => value.Name == name)?.Formula;
            var parts = formula?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts is ["val", var number] &&
                double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
                ? Math.Clamp(value / 100000, min, max) : fallback;
        }
        var a = preset switch
        {
            "textSlantUp" => Adj(0.55555, 0, 0.71431),
            "textSlantDown" => Adj(0.44445, 0.28569, 1),
            "textInflate" => Adj(0.1875, 0, 0.2),
            "textDeflate" => Adj(0.1875, 0, 0.375),
            "textInflateTop" => Adj(0.4, 0, 0.5),
            "textInflateBottom" => Adj(0.6, 0.6, 1),
            "textDeflateTop" => Adj(0.5, 0, 0.9375),
            "textDeflateBottom" => Adj(0.5, 0.0625, 1),
            "textTriangle" or "textTriangleInverted" => Adj(0.5, 0, 1),
            "textChevron" => Adj(0.25, 0, 0.5),
            "textChevronInverted" => Adj(0.75, 0.5, 1),
            "textFadeRight" or "textFadeLeft" => Adj(0.33333, 0, 0.49999),
            "textCurveUp" or "textCurveDown" => Adj(0.45977, 0, 0.56338),
            "textCanUp" => Adj(0.85714, 0.66667, 1),
            "textCanDown" => Adj(0.14286, 0, 0.33333),
            "textCascadeUp" or "textCascadeDown" => Adj(0.44444, 0.28570, 1),
            "textStop" => Adj(0.25, 0.14286, 0.5),
            "textWave1" or "textWave2" => Adj(0.125, 0, 0.2, "adj1"),
            "textDoubleWave1" or "textWave4" => Adj(0.0625, 0, 0.125, "adj1"),
            _ => 0
        };
        var distance = Math.Min(width, height) * a / height;
        var peak = Math.Abs(2 * t - 1);
        var parabola = 4 * t * (1 - t);
        return preset switch
        {
            "textSlantUp" => (a * (1 - t), 1 - a * t),
            "textSlantDown" => ((1 - a) * t, a + (1 - a) * t),
            "textInflate" => Inflate(t, a),
            "textDeflate" => Deflate(t, distance),
            "textInflateTop" => (a * peak * peak, 1),
            "textInflateBottom" => (0, 1 - (1 - a) * peak * peak),
            "textDeflateTop" => (a * parabola, 1),
            "textDeflateBottom" => (0, 1 - (1 - distance) * parabola),
            "textTriangle" => (a * peak, 1),
            "textTriangleInverted" => (0, 1 - (1 - a) * peak),
            "textChevron" => (a * peak, 1 - a + a * peak),
            "textChevronInverted" => ((1 - a) * (1 - peak), 1 - (1 - a) * peak),
            "textFadeRight" => (a * t, 1 - a * t),
            "textFadeLeft" => (a * (1 - t), 1 - a * (1 - t)),
            "textCurveUp" => CurveEnvelope(t, true, a),
            "textCurveDown" => CurveEnvelope(t, false, a),
            "textCanUp" => (a - (1 - a) * Math.Sqrt(Math.Max(0, 1 - peak * peak)),
                           1 - (1 - a) * Math.Sqrt(Math.Max(0, 1 - peak * peak))),
            "textCanDown" => (a * Math.Sqrt(Math.Max(0, 1 - peak * peak)),
                             1 - a + a * Math.Sqrt(Math.Max(0, 1 - peak * peak))),
            "textCascadeUp" => ((1 - a) * (1 - t) / 4, 1 - (1 - a) * t),
            "textCascadeDown" => ((1 - a) * t / 4, a + (1 - a) * t),
            "textStop" => StopEnvelope(t, a),
            "textWave1" => WaveEnvelope(t, a, false, false),
            "textWave2" => WaveEnvelope(t, a, true, false),
            "textDoubleWave1" => WaveEnvelope(t, a, false, true),
            "textWave4" => WaveEnvelope(t, a, true, true),
            _ => (0, 1)
        };
    }

    /// <summary>Resolves the two envelope paths surrounding a line of WordArt.</summary>
    public static (double Top, double Bottom) LineEnvelope(string preset, double t, double width, double height,
        IReadOnlyList<DrawingShapeAdjustValue>? adjustments, int lineIndex, int lineCount)
    {
        t = Math.Clamp(t, 0, 1);
        lineCount = Math.Max(1, lineCount);
        lineIndex = Math.Clamp(lineIndex, 0, lineCount - 1);
        var formula = adjustments?.LastOrDefault(value => value.Name == "adj")?.Formula;
        var parts = formula?.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        double Adjustment(double fallback, double min, double max) =>
            parts is ["val", var number] && double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value)
                ? Math.Clamp(value / 100000, min, max) : fallback;
        double[] paths;
        if (preset == "textDeflateInflate")
        {
            var a = Adjustment(0.35, 0.05, 0.95);
            var curve = 2 * t * (1 - t);
            paths = [0, 0.45 + curve * (2 * a - 1), 0.55 + curve * (2 * a - 1), 1];
        }
        else if (preset == "textDeflateInflateDeflate")
        {
            var a = Adjustment(0.25, 0.03, 0.47);
            var curve = 2 * t * (1 - t);
            paths = [0, 0.30 + curve * (2 * a - 0.66), 0.36 + curve * (2 * a - 0.66),
                0.63 + curve * (0.68 - 2 * a), 0.70 + curve * (0.66 - 2 * a), 1];
        }
        else
        {
            var (top, bottom) = Envelope(preset, t, width, height, adjustments);
            return (top + (bottom - top) * lineIndex / lineCount,
                top + (bottom - top) * (lineIndex + 1) / lineCount);
        }

        double PathAt(double fraction)
        {
            var position = fraction * (paths.Length - 1);
            var index = Math.Min((int)position, paths.Length - 2);
            return paths[index] + (paths[index + 1] - paths[index]) * (position - index);
        }
        return (PathAt((double)lineIndex / lineCount), PathAt((double)(lineIndex + 1) / lineCount));
    }

    private static (double, double) Inflate(double t, double amount)
    {
        var inset = amount * (2 * t - 1) * (2 * t - 1);
        return (inset, 1 - inset);
    }

    private static (double, double) StopEnvelope(double t, double amount)
    {
        var inset = amount * Math.Max(0, Math.Max(1 - 3 * t, 3 * t - 2));
        return (inset, 1 - inset);
    }

    private static (double, double) Deflate(double t, double amount)
    {
        var inset = amount * 4 * t * (1 - t);
        return (inset, 1 - inset);
    }

    private static (double, double) CurveEnvelope(double t, bool up, double dy)
    {
        var top = up ? Cubic(t, dy, 1.25 * dy, 0.75 * dy, 0)
                     : Cubic(t, 0, 0.75 * dy, 1.25 * dy, dy);
        var bottom = Cubic(t, 1 - 0.375 * dy, 1 + 0.125 * dy, 1 + 0.125 * dy, 1 - 0.375 * dy);
        return (top, bottom);
    }

    private static (double, double) WaveEnvelope(double t, double inset, bool reverse, bool doubleWave)
    {
        var u = doubleWave ? (t == 1 ? 1 : (t * 2) % 1) : t;
        var offset = 10 * inset * u * (1 - u) * (2 * u - 1) * (reverse ? -1 : 1);
        return (inset + offset, 1 - inset + offset);
    }

    private static double Cubic(double t, double a, double b, double c, double d)
    {
        var u = 1 - t;
        return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
    }

    public static double Amplitude(double width, double height) => Math.Min(height * 0.20, width * 0.15);

    public static (double Offset, double Slope) Curve(string preset, double t)
    {
        t = Math.Clamp(t, 0, 1);
        if (preset == "textArchUp") return (4 * (t - 0.5) * (t - 0.5) - 0.5, 8 * (t - 0.5));
        if (preset == "textArchDown") return (0.5 - 4 * (t - 0.5) * (t - 0.5), -8 * (t - 0.5));
        var frequency = preset == "textDoubleWave1" ? 4 * Math.PI : 2 * Math.PI;
        var sign = preset == "textWave2" ? -1 : 1;
        return (sign * Math.Sin(frequency * t), sign * frequency * Math.Cos(frequency * t));
    }
}
