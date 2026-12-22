using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>One resolved gradient stop: offset in 0..1 and a concrete colour.</summary>
public sealed record TextEffectGradientStopPlan(double Offset, TextEffectArgb Color);

/// <summary>A resolved glyph or outline fill, ready for a renderer to turn into a brush.</summary>
public sealed record TextEffectFillPlan
{
    /// <summary>True for <c>w14:noFill</c>: nothing is painted.</summary>
    public bool IsNone { get; init; }

    /// <summary>The solid colour, or null for a gradient.</summary>
    public TextEffectArgb? Solid { get; init; }

    /// <summary>Gradient stops in ascending offset (empty for a solid fill).</summary>
    public IReadOnlyList<TextEffectGradientStopPlan> Stops { get; init; } = [];

    /// <summary>Linear gradient angle in degrees, clockwise, 0 = left to right.</summary>
    public double AngleDegrees { get; init; }

    /// <summary>True for a path (circle/rect/shape) gradient, drawn as a radial gradient.</summary>
    public bool IsRadial { get; init; }
}

/// <summary>A resolved glyph outline.</summary>
public sealed record TextEffectOutlinePlan(
    double WidthDip,
    TextEffectFillPlan Fill,
    IReadOnlyList<double> DashPattern,
    bool RoundCap,
    TextOutlineJoin Join)
{
    public bool SquareCap { get; init; }
}

/// <summary>A resolved outer shadow: an offset, blurred, tinted copy of the glyphs.</summary>
public sealed record TextEffectShadowPlan(double OffsetXDip, double OffsetYDip, double BlurDip, double ScaleX, TextEffectArgb Color)
{
    public double ScaleY { get; init; } = 1;
    public double SkewXDegrees { get; init; }
    public double SkewYDegrees { get; init; }
    public double AnchorX { get; init; } = 0.5;
    public double AnchorY { get; init; } = 0.5;

    /// <summary>Affine transform in screen coordinates, anchored to the glyph bounds.</summary>
    public (double A, double B, double C, double D, double E, double F) Transform(
        double left, double top, double width, double height) => TextEffectAffine.Calculate(
            left, top, width, height, AnchorX, AnchorY, ScaleX, ScaleY, SkewXDegrees, SkewYDegrees, OffsetXDip, OffsetYDip);
}

public static class TextEffectAffine
{
    public static (double A, double B, double C, double D, double E, double F) Calculate(
        double left, double top, double width, double height, double anchorX, double anchorY,
        double scaleX, double scaleY, double skewX, double skewY, double offsetX, double offsetY)
    {
        var x = left + width * anchorX;
        var y = top + height * anchorY;
        var a = scaleX;
        var b = Math.Tan(skewY * Math.PI / 180) * scaleX;
        var c = Math.Tan(skewX * Math.PI / 180) * scaleY;
        var d = scaleY;
        return (a, b, c, d, x - a * x - c * y + offsetX, y - b * x - d * y + offsetY);
    }

    public static (double X, double Y) Anchor(string? alignment) =>
        (alignment is "tl" or "l" or "bl" ? 0 : alignment is "tr" or "r" or "br" ? 1 : 0.5,
         alignment is "tl" or "t" or "tr" ? 0 : alignment is "bl" or "b" or "br" ? 1 : 0.5);

    public static (double X, double Y, double Width, double Height) Bounds(
        (double A, double B, double C, double D, double E, double F) m,
        double x, double y, double width, double height)
    {
        var xs = new[] { m.A * x + m.C * y + m.E, m.A * (x + width) + m.C * y + m.E,
            m.A * x + m.C * (y + height) + m.E, m.A * (x + width) + m.C * (y + height) + m.E };
        var ys = new[] { m.B * x + m.D * y + m.F, m.B * (x + width) + m.D * y + m.F,
            m.B * x + m.D * (y + height) + m.F, m.B * (x + width) + m.D * (y + height) + m.F };
        return (xs.Min(), ys.Min(), xs.Max() - xs.Min(), ys.Max() - ys.Min());
    }
}

/// <summary>A resolved glow: a blurred halo of the glyphs grown by <see cref="RadiusDip"/>.</summary>
public sealed record TextEffectGlowPlan(double RadiusDip, TextEffectArgb Color);

/// <summary>
/// A resolved reflection: the glyphs mirrored about their baseline area, offset down by
/// <see cref="DistanceDip"/>, fading from <see cref="StartOpacity"/> at <see cref="StartOffset"/> to
/// <see cref="EndOpacity"/> at <see cref="EndOffset"/> (offsets are fractions of the glyph height).
/// </summary>
public sealed record TextEffectReflectionPlan(
    double BlurDip,
    double DistanceDip,
    double StartOpacity,
    double StartOffset,
    double EndOpacity,
    double EndOffset)
{
    public double ScaleX { get; init; } = 1;
    public double ScaleY { get; init; } = -1;
    public double SkewXDegrees { get; init; }
    public double SkewYDegrees { get; init; }
    public double AnchorX { get; init; }
    public double AnchorY { get; init; } = 1;
    public double OffsetXDip { get; init; }
    public double OffsetYDip { get; init; }
    public double FadeDirectionDegrees { get; init; } = 90;

    public (double A, double B, double C, double D, double E, double F) Transform(
        double left, double top, double width, double height) => TextEffectAffine.Calculate(
            left, top, width, height, AnchorX, AnchorY, ScaleX, ScaleY, SkewXDegrees, SkewYDegrees, OffsetXDip, OffsetYDip);
}

/// <summary>
/// Everything a renderer needs to draw a body run's text effects, with theme colours resolved and
/// EMU converted to device-independent pixels. A null member means "that effect is absent".
/// </summary>
public sealed record RunTextEffectVisualPlan
{
    public TextEffectFillPlan? Fill { get; init; }
    public TextEffectOutlinePlan? Outline { get; init; }
    public TextEffectShadowPlan? Shadow { get; init; }
    public TextEffectGlowPlan? Glow { get; init; }
    public TextEffectReflectionPlan? Reflection { get; init; }

    /// <summary>True when something must be drawn beyond recolouring the glyphs themselves.</summary>
    public bool NeedsOverlay => Outline is not null || Shadow is not null || Glow is not null || Reflection is not null;

    public bool IsEmpty => Fill is null && !NeedsOverlay;
}

/// <summary>
/// Turns a run's stored text effects into a renderer-neutral drawing plan. Effects that are absent,
/// that the typed layer cannot interpret, or that have no drawable form (3-D scene and bevel) simply
/// produce no plan member — the run is then drawn without them and still round-trips untouched.
/// </summary>
public static class RunTextEffectVisualPlanner
{
    /// <summary>Hard cap on blur/glow extents so a hostile document cannot request a huge raster.</summary>
    public const double MaxExtentDip = 96;

    private const double DipPerPoint = 96.0 / 72.0;

    public static RunTextEffectVisualPlan? Build(RunTextEffects? effects, ThemeColorScheme scheme)
    {
        ArgumentNullException.ThrowIfNull(scheme);
        if (effects is null || !effects.HasVisualEffects())
            return null;

        var plan = new RunTextEffectVisualPlan
        {
            Fill = effects.GetFill() is { } fill ? BuildFill(fill, scheme) : null,
            Outline = BuildOutline(effects.GetOutline(), scheme),
            Shadow = BuildShadow(effects.GetShadow(), scheme),
            Glow = BuildGlow(effects.GetGlow(), scheme),
            Reflection = BuildReflection(effects.GetReflection()),
        };
        return plan.IsEmpty ? null : plan;
    }

    private static TextEffectFillPlan BuildFill(TextFillEffect fill, ThemeColorScheme scheme)
    {
        switch (fill.Kind)
        {
            case TextFillKind.None:
                return new TextEffectFillPlan { IsNone = true };
            case TextFillKind.Gradient when fill.Stops.Count >= 2:
                return new TextEffectFillPlan
                {
                    Stops = fill.Stops
                        .OrderBy(stop => stop.Position)
                        .Select(stop => new TextEffectGradientStopPlan(
                            Math.Clamp(stop.Position / 100000.0, 0, 1),
                            stop.Color.Resolve(scheme)))
                        .ToArray(),
                    AngleDegrees = fill.LinearAngleDegrees,
                    IsRadial = fill.GradientKind != TextGradientKind.Linear,
                };
            default:
                var color = fill.Color ?? fill.Stops.FirstOrDefault()?.Color ?? TextEffectColor.FromScheme("tx1");
                return new TextEffectFillPlan { Solid = color.Resolve(scheme) };
        }
    }

    private static TextEffectOutlinePlan? BuildOutline(TextOutlineEffect? outline, ThemeColorScheme scheme)
    {
        if (outline is null || outline.IsInvisible || outline.Fill is null)
            return null;

        var widthDip = Math.Min(outline.WidthPt * DipPerPoint, MaxExtentDip);
        return new TextEffectOutlinePlan(
            widthDip,
            BuildFill(outline.Fill, scheme),
            DashPattern(outline.Dash),
            RoundCap: outline.Cap == "rnd",
            outline.Join) { SquareCap = outline.Cap == "sq" };
    }

    private static TextEffectShadowPlan? BuildShadow(TextShadowEffect? shadow, ThemeColorScheme scheme)
    {
        if (shadow is null)
            return null;

        var color = shadow.Color.Resolve(scheme);
        if (color.A == 0)
            return null;

        var distanceDip = Math.Min(shadow.DistancePt * DipPerPoint, MaxExtentDip);
        var radians = shadow.DirectionDegrees * Math.PI / 180.0;
        return new TextEffectShadowPlan(
            Round(distanceDip * Math.Cos(radians)),
            Round(distanceDip * Math.Sin(radians)),
            Math.Min(shadow.BlurRadiusPt * DipPerPoint, MaxExtentDip),
            Math.Clamp(shadow.ScaleX / 100000.0, -4, 4),
            color)
        {
            ScaleY = Math.Clamp(shadow.ScaleY / 100000.0, -4, 4),
            SkewXDegrees = Math.Clamp(shadow.SkewX / TextEffectUnits.AngleUnitsPerDegree, -89, 89),
            SkewYDegrees = Math.Clamp(shadow.SkewY / TextEffectUnits.AngleUnitsPerDegree, -89, 89),
            AnchorX = shadow.Alignment is "tl" or "l" or "bl" ? 0 : shadow.Alignment is "tr" or "r" or "br" ? 1 : 0.5,
            AnchorY = shadow.Alignment is "tl" or "t" or "tr" ? 0 : shadow.Alignment is "bl" or "b" or "br" ? 1 : 0.5
        };
    }

    private static TextEffectGlowPlan? BuildGlow(TextGlowEffect? glow, ThemeColorScheme scheme)
    {
        if (glow is null || glow.RadiusEmu <= 0)
            return null;

        var color = glow.Color.Resolve(scheme);
        return color.A == 0
            ? null
            : new TextEffectGlowPlan(Math.Min(glow.RadiusPt * DipPerPoint, MaxExtentDip), color);
    }

    private static TextEffectReflectionPlan? BuildReflection(TextReflectionEffect? reflection)
    {
        if (reflection is null || (reflection.StartOpacity <= 0 && reflection.EndOpacity <= 0))
            return null;

        var direction = reflection.DirectionAngle / TextEffectUnits.AngleUnitsPerDegree * Math.PI / 180;
        var distance = Math.Min(reflection.DistancePt * DipPerPoint, MaxExtentDip);
        var anchor = TextEffectAffine.Anchor(reflection.Alignment);
        return new TextEffectReflectionPlan(
            Math.Min(reflection.BlurRadiusPt * DipPerPoint, MaxExtentDip),
            Math.Min(reflection.DistancePt * DipPerPoint, MaxExtentDip),
            reflection.StartOpacity / 100000.0,
            reflection.StartPosition / 100000.0,
            reflection.EndOpacity / 100000.0,
            Math.Max(reflection.EndPosition, reflection.StartPosition) / 100000.0)
        {
            ScaleX = Math.Clamp(reflection.ScaleX / 100000.0, -4, 4),
            ScaleY = Math.Clamp(reflection.ScaleY / 100000.0, -4, 4),
            SkewXDegrees = Math.Clamp(reflection.SkewX / TextEffectUnits.AngleUnitsPerDegree, -89, 89),
            SkewYDegrees = Math.Clamp(reflection.SkewY / TextEffectUnits.AngleUnitsPerDegree, -89, 89),
            AnchorX = anchor.X, AnchorY = anchor.Y,
            OffsetXDip = Round(distance * Math.Cos(direction)), OffsetYDip = Round(distance * Math.Sin(direction)),
            FadeDirectionDegrees = reflection.FadeDirectionAngle / TextEffectUnits.AngleUnitsPerDegree
        };
    }

    /// <summary>Preset dash tokens as on/off lengths in multiples of the pen width (empty = solid).</summary>
    private static IReadOnlyList<double> DashPattern(string? dash) => dash switch
    {
        "sysDot" => [1, 1],
        "dot" => [1, 3],
        "sysDash" => [3, 1],
        "dash" => [4, 3],
        "dashDot" => [4, 3, 1, 3],
        "lgDash" => [8, 3],
        "lgDashDot" => [8, 3, 1, 3],
        "lgDashDotDot" => [8, 3, 1, 3, 1, 3],
        "sysDashDot" => [3, 1, 1, 1],
        "sysDashDotDot" => [3, 1, 1, 1, 1, 1],
        _ => [],
    };

    private static double Round(double value) => Math.Round(value, 4);
}
