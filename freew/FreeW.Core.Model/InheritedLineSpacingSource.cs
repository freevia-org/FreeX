namespace FreeW.Core.Model;

/// <summary>
/// The unchanged line tuple baked into raw paragraph formatting from document defaults at import.
/// Source context is not visible formatting: its equality and hash are deliberately neutral when
/// ParagraphFormatting compares values. Use Matches to test the contained tuple for serialization.
/// The value is immutable and travels through generated record copies, edits, clones, and undo.
/// </summary>
public readonly struct InheritedLineSpacingSource : IEquatable<InheritedLineSpacingSource>
{
    private readonly LineSpacingRule? _rule;
    private readonly double _multiple;
    private readonly double _heightPt;
    private InheritedLineSpacingSource(ParagraphFormatting formatting)
    {
        _rule = formatting.LineRule; _multiple = formatting.LineSpacing; _heightPt = formatting.LineHeightPt;
    }
    public bool HasValue => _rule.HasValue;
    public static InheritedLineSpacingSource Capture(ParagraphFormatting formatting) => new(formatting);
    public bool Matches(ParagraphFormatting formatting) => _rule == formatting.LineRule
        && (formatting.LineRule == LineSpacingRule.Multiple
            ? _multiple.Equals(formatting.LineSpacing) : _heightPt.Equals(formatting.LineHeightPt));
    public bool Equals(InheritedLineSpacingSource other) => true;
    public override bool Equals(object? obj) => obj is InheritedLineSpacingSource;
    public override int GetHashCode() => 0;
}
