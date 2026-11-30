using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>A configured rendering profile, independent of an omitted model value.</summary>
public enum BodyApplicationLineSpacingProfile
{
    ExistingBehavior,
    WordReferenceApplicationDefault,
}

public enum BodyLineSpacingIntent
{
    AuthoredMultiple,
    AuthoredExact,
    AuthoredAtLeast,
    LegacyModelValue,
    OmittedNatural,
    ApplicationDefault,
}

public enum BodyLineSpacingProvenance
{
    ResolvedAuthoredRule,
    LegacyModelValue,
    Omitted,
    ApplicationOriginUnknown,
}

/// <summary>Resolved spacing intent; authored source tiers are intentionally not inferred.</summary>
public readonly record struct BodyParagraphLineSpacingPlan(
    BodyLineSpacingIntent Intent, double Multiple, double HeightPt,
    BodyApplicationLineSpacingProfile ApplicationProfile = BodyApplicationLineSpacingProfile.ExistingBehavior)
{
    public BodyLineSpacingProvenance Provenance => Intent switch
    {
        BodyLineSpacingIntent.ApplicationDefault => BodyLineSpacingProvenance.ApplicationOriginUnknown,
        BodyLineSpacingIntent.LegacyModelValue => BodyLineSpacingProvenance.LegacyModelValue,
        BodyLineSpacingIntent.OmittedNatural => BodyLineSpacingProvenance.Omitted,
        _ => BodyLineSpacingProvenance.ResolvedAuthoredRule,
    };

    public double Advance(double naturalHeight, double pixelsPerPoint) => Intent switch
    {
        BodyLineSpacingIntent.AuthoredExact => Math.Max(1, HeightPt * pixelsPerPoint),
        BodyLineSpacingIntent.AuthoredAtLeast => Math.Max(naturalHeight, HeightPt * pixelsPerPoint),
        BodyLineSpacingIntent.OmittedNatural => naturalHeight,
        _ => naturalHeight * Multiple,
    };
}

public static class BodyParagraphLineSpacingPlanner
{
    public static BodyParagraphLineSpacingPlan Resolve(TextDocument document, ParagraphFormatting formatting,
        BodyApplicationLineSpacingProfile profile)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (formatting.LineRule == LineSpacingRule.Exact)
            return new(BodyLineSpacingIntent.AuthoredExact, 1, formatting.LineHeightPt);
        if (formatting.LineRule == LineSpacingRule.AtLeast)
            return new(BodyLineSpacingIntent.AuthoredAtLeast, 1, formatting.LineHeightPt);
        if (formatting.LineSpacingIsSet)
            return new(BodyLineSpacingIntent.AuthoredMultiple, PositiveMultiple(formatting.LineSpacing), 0);
        if (Math.Abs(formatting.LineSpacing - ParagraphFormatting.Default.LineSpacing) > 0.0001)
            return new(BodyLineSpacingIntent.LegacyModelValue, PositiveMultiple(formatting.LineSpacing), 0);

        // Word16 materialized auto278 for the sanitized no-docDefaults reference. This is an
        // explicitly configured application policy, not a deduction from the model's1.15 placeholder
        // or a font-height calibration. Existing flags do not identify native/imported origin.
        if (profile == BodyApplicationLineSpacingProfile.WordReferenceApplicationDefault
            && document.UseWordApplicationDefaultLineSpacing)
            return new(BodyLineSpacingIntent.ApplicationDefault, 278d / 240, 0, profile);

        return new(BodyLineSpacingIntent.OmittedNatural, 1, 0);
    }

    private static double PositiveMultiple(double value) => value > 0 ? value : 1.15;
}
