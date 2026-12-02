using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public readonly record struct RunOptionalFontFeature(string Tag, int Value);

public sealed record RunOptionalFontFeaturePlan(
    bool Kerning, bool StandardLigatures, bool ContextualLigatures,
    bool HistoricalLigatures, bool DiscretionaryLigatures)
{
    // Nonpositional so the existing five-argument constructor and Deconstruct stay unchanged.
    public bool ContextualAlternates { get; init; }

    // Only optional features belong here. Required composition, marks and script shaping retain
    // their engine defaults; in particular this does not disable ccmp, mark, mkmk, rlig or rclt.
    public IReadOnlyList<RunOptionalFontFeature> Features =>
    [
        new("kern", Kerning ? 1 : 0), new("liga", StandardLigatures ? 1 : 0),
        new("clig", ContextualLigatures ? 1 : 0), new("hlig", HistoricalLigatures ? 1 : 0),
        new("dlig", DiscretionaryLigatures ? 1 : 0), new("calt", ContextualAlternates ? 1 : 0),
    ];
}

/// <summary>Resolves optional shaping policy after the document's style/default cascade.</summary>
public static class RunOptionalFontFeaturePlanner
{
    /// <param name="formatting">Logical source formatting, before super/subscript paint scaling.</param>
    /// <param name="defaultFontSizePt">Logical font size used when the formatting carries none.</param>
    /// <remarks>
    /// Unspecified kerning and ligatures are off. Zero kerning follows the existing FreeW model/WPF
    /// reset convention; this does not decide the separate raw w:kern=0 XML or compatibility policy.
    /// Unknown ligature values enable no optional ligatures rather than being interpreted as flags.
    /// Contextual alternates are independent of contextual ligatures. Their opaque XML is resolved
    /// by the existing cascade before projection; absent/uninterpretable values render off without
    /// modifying the source. Invalid-input fallback is FreeW policy, not measured Word repair.
    /// </remarks>
    public static RunOptionalFontFeaturePlan Build(RunFormatting formatting, double defaultFontSizePt)
    {
        ArgumentNullException.ThrowIfNull(formatting);
        var mode = formatting.Ligatures;
        return new(
            RunKerningPlanner.IsKerningEnabled(formatting, defaultFontSizePt),
            mode is LigatureMode.Standard or LigatureMode.StandardContextual or LigatureMode.StandardHistorical
                or LigatureMode.StandardContextualHistorical or LigatureMode.StandardDiscretional
                or LigatureMode.StandardContextualDiscretional or LigatureMode.StandardHistoricalDiscretional or LigatureMode.All,
            mode is LigatureMode.Contextual or LigatureMode.StandardContextual or LigatureMode.ContextualHistorical
                or LigatureMode.StandardContextualHistorical or LigatureMode.ContextualDiscretional
                or LigatureMode.StandardContextualDiscretional or LigatureMode.ContextualHistoricalDiscretional or LigatureMode.All,
            mode is LigatureMode.Historical or LigatureMode.StandardHistorical or LigatureMode.ContextualHistorical
                or LigatureMode.StandardContextualHistorical or LigatureMode.HistoricalDiscretional
                or LigatureMode.StandardHistoricalDiscretional or LigatureMode.ContextualHistoricalDiscretional or LigatureMode.All,
            mode is LigatureMode.Discretional or LigatureMode.ContextualDiscretional or LigatureMode.StandardDiscretional
                or LigatureMode.StandardContextualDiscretional or LigatureMode.HistoricalDiscretional
                or LigatureMode.StandardHistoricalDiscretional or LigatureMode.ContextualHistoricalDiscretional or LigatureMode.All)
        {
            ContextualAlternates = RunContextualAlternatesCodec.Read(formatting.TextEffects?.ContextualAlternates) == true,
        };
    }
}
