namespace FreeW.Core.Model;

/// <summary>
/// Imported before/after values and known token presence. This immutable source annotation is not
/// visible formatting: equality/hash are intentionally neutral in ParagraphFormatting. Serialization
/// uses the explicit per-axis Matches methods, never annotation equality, to detect unflagged edits.
/// It covers known numeric/automatic axes, not the complete unmodelled w:spacing XML vocabulary.
/// </summary>
public readonly struct InheritedParagraphSpacingSource : IEquatable<InheritedParagraphSpacingSource>
{
    private readonly double? _beforePt;
    private readonly double _afterPt;
    private readonly bool _beforeAutomatic;
    private readonly bool _afterAutomatic;
    private InheritedParagraphSpacingSource(ParagraphFormatting formatting, bool beforeNumeric,
        bool afterNumeric, bool beforeAutomatic, bool afterAutomatic)
    {
        _beforePt = formatting.SpaceBeforePt; _afterPt = formatting.SpaceAfterPt;
        _beforeAutomatic = formatting.BeforeAutoSpacing; _afterAutomatic = formatting.AfterAutoSpacing;
        BeforeNumericWasAuthored = beforeNumeric; AfterNumericWasAuthored = afterNumeric;
        BeforeAutomaticWasAuthored = beforeAutomatic; AfterAutomaticWasAuthored = afterAutomatic;
    }
    public bool HasValue => _beforePt.HasValue;
    public bool BeforeNumericWasAuthored { get; }
    public bool AfterNumericWasAuthored { get; }
    public bool BeforeAutomaticWasAuthored { get; }
    public bool AfterAutomaticWasAuthored { get; }
    public bool BeforeWasAutomatic => _beforeAutomatic;
    public bool AfterWasAutomatic => _afterAutomatic;
    public static InheritedParagraphSpacingSource Capture(ParagraphFormatting formatting,
        bool beforeNumeric = false, bool afterNumeric = false,
        bool beforeAutomatic = false, bool afterAutomatic = false) =>
        new(formatting, beforeNumeric, afterNumeric, beforeAutomatic, afterAutomatic);
    public bool MatchesBefore(ParagraphFormatting formatting) => HasValue
        && _beforePt!.Value.Equals(formatting.SpaceBeforePt) && _beforeAutomatic == formatting.BeforeAutoSpacing;
    public bool MatchesAfter(ParagraphFormatting formatting) => HasValue
        && _afterPt.Equals(formatting.SpaceAfterPt) && _afterAutomatic == formatting.AfterAutoSpacing;
    public bool Equals(InheritedParagraphSpacingSource other) => true;
    public override bool Equals(object? obj) => obj is InheritedParagraphSpacingSource;
    public override int GetHashCode() => 0;
}
