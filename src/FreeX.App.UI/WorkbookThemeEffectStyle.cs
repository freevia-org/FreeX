using FreeX.Core.Model;

namespace FreeX.App.UI;

public readonly record struct WorkbookThemeEffectStyle(
    double ShadowOpacity,
    double ShadowOffsetX,
    double ShadowOffsetY,
    double GlowOpacity = 0,
    double GlowRadius = 0,
    CellColor? GlowColor = null,
    double SoftEdgeRadius = 0,
    double InnerShadowOpacity = 0,
    double InnerShadowOffsetX = 0,
    double InnerShadowOffsetY = 0,
    double InnerShadowBlurRadius = 0,
    bool HasBevel = false,
    bool HasThreeDRotation = false)
{
    public bool HasShadow => ShadowOpacity > 0;
    public bool HasGlow => GlowOpacity > 0 && GlowRadius > 0;
    public bool HasSoftEdge => SoftEdgeRadius > 0;
    public bool HasInnerShadow => InnerShadowOpacity > 0;
    public WorkbookThemeEffectDefaults? Source { get; init; }
    public bool HasReflection => Source is { HasReflection: true };
    public bool HasAnyEffect => HasShadow || HasGlow || HasSoftEdge || HasInnerShadow || HasBevel || HasThreeDRotation || HasReflection;

    public static WorkbookThemeEffectStyle FromTheme(WorkbookTheme theme)
    {
        ArgumentNullException.ThrowIfNull(theme);

        if (theme.EffectDefaults is { HasAnyEffect: true } effectDefaults)
            return FromEffectDefaults(effectDefaults);

        return theme.EffectsName.Trim().ToUpperInvariant() switch
        {
            "SUBTLE" => new WorkbookThemeEffectStyle(0.18, 2, 2),
            "REFINED" => new WorkbookThemeEffectStyle(0.28, 3, 3),
            _ => default
        };
    }

    /// <summary>
    /// The effect a shape draws for its theme effect style (a:effectRef idx). Themes that carry
    /// native format-scheme XML resolve the exact style; others keep the single theme-wide effect.
    /// </summary>
    public static WorkbookThemeEffectStyle ForShape(
        WorkbookTheme theme,
        bool usesThemeEffects,
        int effectStyleIndex,
        WorkbookThemeEffectStyle themeWideEffect,
        DrawingShapeEffectPreset authoredEffect = DrawingShapeEffectPreset.None)
    {
        ArgumentNullException.ThrowIfNull(theme);
        if (!usesThemeEffects)
            return default;
        if (effectStyleIndex <= 0 || string.IsNullOrWhiteSpace(theme.NativeFormatSchemeXml))
            return themeWideEffect;

        return theme.GetEffectStyle(effectStyleIndex)?.WithoutPartsReplacedBy(authoredEffect) is { } style
            ? FromEffectDefaults(style)
            : default;
    }

    public static WorkbookThemeEffectStyle FromEffectDefaults(WorkbookThemeEffectDefaults effectDefaults)
    {
        ArgumentNullException.ThrowIfNull(effectDefaults);
        return new WorkbookThemeEffectStyle(
            effectDefaults.ShadowOpacity,
            effectDefaults.ShadowOffsetX,
            effectDefaults.ShadowOffsetY,
            effectDefaults.GlowOpacity,
            effectDefaults.GlowRadius,
            effectDefaults.GlowColor,
            effectDefaults.SoftEdgeRadius,
            effectDefaults.InnerShadowOpacity,
            effectDefaults.InnerShadowOffsetX,
            effectDefaults.InnerShadowOffsetY,
            effectDefaults.InnerShadowBlurRadius,
            effectDefaults.HasBevel,
            effectDefaults.HasThreeDRotation)
        {
            Source = effectDefaults,
        };
    }
}
