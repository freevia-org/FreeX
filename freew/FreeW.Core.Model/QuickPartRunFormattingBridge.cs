namespace FreeW.Core.Model;

/// <summary>
/// Prepares direct character properties for a rich fragment without transferring its paragraph
/// properties. This is a pure formatting projection, not permission to insert or import resources.
/// The caller supplies the destination's already planned style catalog and the actual output pPr.
/// </summary>
public static class QuickPartRunFormattingBridge
{
    public static bool TryProject(TextDocument sourceContext, Paragraph sourceParagraph, Run sourceRun,
        TextDocument destinationContext, Paragraph destinationParagraph, string? mappedStyleId,
        out RunFormatting formatting, out string? refusal)
    {
        ArgumentNullException.ThrowIfNull(sourceContext);
        ArgumentNullException.ThrowIfNull(sourceParagraph);
        ArgumentNullException.ThrowIfNull(sourceRun);
        ArgumentNullException.ThrowIfNull(destinationContext);
        ArgumentNullException.ThrowIfNull(destinationParagraph);
        formatting = RunFormatting.Default;
        refusal = null;
        if (mappedStyleId is not null && !destinationContext.Styles.ContainsKey(mappedStyleId))
        {
            refusal = "The imported character style has no destination definition.";
            return false;
        }

        var desired = Effective(sourceContext, sourceParagraph, sourceRun.Formatting, sourceRun.StyleId);
        if (!Finite(desired))
        {
            refusal = "The captured character formatting contains an invalid numeric value.";
            return false;
        }
        if (desired.ThemeColor is not null && desired.ColorHex is null
            || UnresolvedFontTokens(desired) is not null)
        {
            refusal = "The captured theme properties have no resolved source appearance.";
            return false;
        }

        // A resolved false/default must not mean 'inherit the destination heading's value'.
        // Keep the original raw properties in the stored fragment; these are insertion properties.
        var off = (!desired.Bold ? RunToggleOverrides.Bold : 0)
            | (!desired.Italic ? RunToggleOverrides.Italic : 0)
            | (!desired.Underline ? RunToggleOverrides.Underline : 0)
            | (!desired.Strikethrough ? RunToggleOverrides.Strikethrough : 0)
            | (!desired.AllCaps ? RunToggleOverrides.AllCaps : 0)
            | (!desired.SmallCaps ? RunToggleOverrides.SmallCaps : 0)
            | (!desired.Rtl ? RunToggleOverrides.Rtl : 0)
            | (!desired.Hidden ? RunToggleOverrides.Hidden : 0)
            | (!desired.DoubleStrikethrough ? RunToggleOverrides.DoubleStrikethrough : 0);
        var candidate = desired with
        {
            // These are absolute insertion properties. Keeping a theme token beside its cached
            // literal lets another document's theme reinterpret that literal on a later open.
            // The lossless fragment still keeps the original theme linkage for future editing.
            ThemeColor = null,
            ThemeFonts = null,
            ExplicitlyOff = off,
            VerticalAlignExplicitBaseline = desired.VerticalAlign == VerticalAlign.Baseline,
            CharacterSpacingExplicitZero = desired.CharacterSpacingPt == 0,
            PositionExplicitZero = desired.PositionPt == 0,
            CharacterScalePercent = desired.CharacterScalePercent == 0 ? 100 : desired.CharacterScalePercent,
            KerningMinSizePt = desired.KerningMinSizePt ?? 0,
            Ligatures = desired.Ligatures == LigatureMode.None ? LigatureMode.NoneExplicit : desired.Ligatures,
            NumberForm = desired.NumberForm == NumberForm.Default ? NumberForm.DefaultExplicit : desired.NumberForm,
            NumberSpacing = desired.NumberSpacing == NumberSpacing.Default ? NumberSpacing.DefaultExplicit : desired.NumberSpacing,
        };
        var actual = Effective(destinationContext, destinationParagraph, candidate, mappedStyleId);
        // Several legacy properties cannot yet express an authored reset (for example, clearing
        // an inherited character border). Refuse that mismatch rather than publishing
        // different formatting or changing the destination paragraph to make the comparison pass.
        if (!AreEquivalent(desired, actual))
        {
            refusal = "The destination requires a character-property reset that the model cannot express.";
            return false;
        }
        formatting = candidate;
        return true;
    }

    private static RunFormatting Effective(TextDocument document, Paragraph paragraph,
        RunFormatting direct, string? styleId) => ThemeFontTokenResolver.ApplyForRendering(
            RunStyleCascade.Resolve(document, paragraph, direct, styleId), document);

    internal static bool AreEquivalent(RunFormatting left, RunFormatting right) =>
        Comparable(left) == Comparable(right);

    private static bool Finite(RunFormatting value) =>
        (value.FontSizePt is null || double.IsFinite(value.FontSizePt.Value) && value.FontSizePt > 0)
        && (value.ComplexScriptFontSizePt is null || double.IsFinite(value.ComplexScriptFontSizePt.Value)
            && value.ComplexScriptFontSizePt > 0)
        && double.IsFinite(value.CharacterSpacingPt) && double.IsFinite(value.PositionPt)
        && (value.KerningMinSizePt is null || double.IsFinite(value.KerningMinSizePt.Value)
            && value.KerningMinSizePt >= 0)
        && value.CharacterScalePercent >= 0;

    private static RunFormatting Comparable(RunFormatting value) => value with
    {
        // These presence flags/default spellings are necessary in the authored insertion layer,
        // but do not distinguish the resulting character properties after the cascade.
        ExplicitlyOff = RunToggleOverrides.None,
        VerticalAlignExplicitBaseline = false,
        CharacterSpacingExplicitZero = false,
        PositionExplicitZero = false,
        CharacterScalePercent = value.CharacterScalePercent == 0 ? 100 : value.CharacterScalePercent,
        KerningMinSizePt = value.KerningMinSizePt ?? 0,
        Ligatures = value.Ligatures == LigatureMode.NoneExplicit ? LigatureMode.None : value.Ligatures,
        NumberForm = value.NumberForm == NumberForm.DefaultExplicit ? NumberForm.Default : value.NumberForm,
        NumberSpacing = value.NumberSpacing == NumberSpacing.DefaultExplicit ? NumberSpacing.Default : value.NumberSpacing,
        ThemeFonts = UnresolvedFontTokens(value),
        ThemeColor = value.ColorHex is not null ? null : value.ThemeColor,
        TextEffects = value.TextEffects?.IsEmpty == true ? null : value.TextEffects,
    };

    private static RunThemeFontTokens? UnresolvedFontTokens(RunFormatting value)
    {
        if (value.ThemeFonts is not { } tokens) return null;
        var unresolved = new RunThemeFontTokens(
            value.FontFamily is null ? tokens.Ascii : null,
            value.FontFamily is null ? tokens.HAnsi : null,
            value.EastAsiaFontFamily is null ? tokens.EastAsia : null,
            value.ComplexScriptFontFamily is null ? tokens.ComplexScript : null);
        return unresolved.IsEmpty ? null : unresolved;
    }
}
