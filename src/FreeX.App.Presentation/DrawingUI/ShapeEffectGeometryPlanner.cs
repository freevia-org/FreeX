using FreeX.Core.Model;

namespace FreeX.App.Presentation.DrawingUI;

/// <summary>
/// Mirror copy drawn below a shape: the shape flipped about <see cref="MirrorTop"/>, faded from
/// <see cref="StartOpacity"/> at the mirror line to <see cref="EndOpacity"/> at
/// <see cref="FadeEndFraction"/> of its height. <see cref="VisibleHeight"/> is how much of the flipped
/// copy shows (the rest is fully transparent when the fade ends at 0).
/// </summary>
public readonly record struct ShapeReflectionGeometry(
    double MirrorTop,
    double VisibleHeight,
    double StartOpacity,
    double EndOpacity,
    double FadeEndFraction);

/// <summary>Raised-edge bevel: a highlight stroke offset up-left and a shadow stroke offset down-right.</summary>
public readonly record struct ShapeBevelGeometry(
    double Thickness,
    double Inset,
    double HighlightOffset,
    byte HighlightAlpha,
    byte ShadowAlpha);

/// <summary>3-D rotation approximation: a rear face offset by (<see cref="OffsetX"/>, <see cref="OffsetY"/>).</summary>
public readonly record struct ShapeThreeDGeometry(
    double OffsetX,
    double OffsetY,
    byte FaceAlpha,
    byte EdgeAlpha,
    double EdgeThickness);

/// <summary>
/// Shared geometry for the shape effects that need more than a bitmap effect (reflection, bevel,
/// 3-D rotation), so the WPF and Avalonia grids draw them the same way. Values for authored presets
/// match what FreeX writes for them (XlsxWorksheetDrawingObjectWriter: reflection stA 45%, endPos
/// 65%, dist 12000 EMU); theme effect styles carry their own reflection values.
/// </summary>
public static class ShapeEffectGeometryPlanner
{
    private const double EmuPerPixel = 9525;

    /// <summary>Reflection FreeX writes for the Reflection preset.</summary>
    public const double AuthoredReflectionStartOpacity = 0.45;
    public const double AuthoredReflectionEndPosition = 0.65;
    public const double AuthoredReflectionDistancePixels = 12000 / EmuPerPixel;

    public static ShapeReflectionGeometry PlanReflection(
        double top,
        double height,
        double startOpacity,
        double endOpacity,
        double endPosition,
        double distance)
    {
        var clampedHeight = Math.Max(0, height);
        var fadeEnd = Math.Clamp(endPosition, 0, 1);
        var start = Math.Clamp(startOpacity, 0, 1);
        var end = Math.Clamp(endOpacity, 0, 1);
        var visibleFraction = end > 0 ? 1 : fadeEnd;
        return new ShapeReflectionGeometry(
            top + clampedHeight + Math.Max(0, distance),
            clampedHeight * visibleFraction,
            start,
            end,
            fadeEnd);
    }

    public static ShapeReflectionGeometry PlanAuthoredReflection(double top, double height) =>
        PlanReflection(
            top,
            height,
            AuthoredReflectionStartOpacity,
            0,
            AuthoredReflectionEndPosition,
            AuthoredReflectionDistancePixels);

    public static ShapeReflectionGeometry? PlanThemeReflection(
        double top,
        double height,
        WorkbookThemeEffectDefaults? effect) =>
        effect is { HasReflection: true }
            ? PlanReflection(
                top,
                height,
                effect.ReflectionStartOpacity,
                effect.ReflectionEndOpacity,
                effect.ReflectionEndPosition,
                effect.ReflectionDistance)
            : null;

    public static ShapeBevelGeometry PlanBevel(double width, double height)
    {
        var thickness = Math.Clamp(Math.Min(width, height) / 12, 2, 5);
        var inset = thickness / 2;
        return new ShapeBevelGeometry(thickness, inset, inset / 3, HighlightAlpha: 170, ShadowAlpha: 118);
    }

    public static ShapeThreeDGeometry PlanThreeD(double width, double height) =>
        new(
            Math.Clamp(width * 0.14, 4, 10),
            -Math.Clamp(height * 0.12, 3, 8),
            FaceAlpha: 26,
            EdgeAlpha: 130,
            EdgeThickness: 1.25);

    /// <summary>
    /// Which of the geometry effects a shape draws, from its authored preset plus the theme effect
    /// style it references (both can apply, as in Excel where spPr effects add to the style's).
    /// </summary>
    public static (bool Reflection, bool Bevel, bool ThreeD) ResolveGeometryEffects(
        DrawingShapeEffectPreset authored,
        WorkbookThemeEffectDefaults? theme) =>
        (authored == DrawingShapeEffectPreset.Reflection || theme is { HasReflection: true },
         authored == DrawingShapeEffectPreset.Bevel || theme is { HasBevel: true },
         authored == DrawingShapeEffectPreset.ThreeDRotation || theme is { HasThreeDRotation: true });
}
