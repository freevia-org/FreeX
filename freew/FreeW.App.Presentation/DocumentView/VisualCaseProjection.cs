namespace FreeW.App.Presentation.DocumentView;

public enum MappingAffinity { Backward, Forward }
public enum VisualCaseSizeRole { Full, ReducedSmallCapital }
public enum VisualCaseOutcome { NoCaseEffect, ProjectedAscii, ObservedBothRtlAllCapsSuppression, SourcePreservingFallback, ProjectedEnUsAllCaps }
/// <summary>Additional display capability; existing callers retain the measured ASCII default.</summary>
public enum VisualCaseProjectionPolicy { Ascii, EnUsBoundedAllCaps }
public enum VisualCaseIssueReason
{
    UnsupportedUnicodeCluster, UnsupportedLanguage, UnsupportedRtlCombination,
    InvalidCombinedCaseFlags, CrossTokenCaseCluster, UnsupportedSize
}

/// <summary>Effective case inputs, resolved by the caller; never uses the process culture.</summary>
public sealed record VisualCaseFormat(double NominalFontSizePoints, bool AllCaps, bool SmallCaps,
    string? ResolvedLanguageTag, bool ParagraphRtl = false, bool RunRtl = false);

/// <summary>An explicit caller-authorized semantic-to-source map, or an atomic source range.</summary>
public sealed class VisualCaseSourceMap
{
    public bool IsAtomic { get; }
    public int SourceStart { get; }
    public int SourceLength { get; }
    public IReadOnlyList<int>? SemanticToSourceBoundaries { get; }

    private VisualCaseSourceMap(int start, int length, bool atomic, int[]? boundaries)
    {
        SourceStart = start; SourceLength = length; IsAtomic = atomic;
        SemanticToSourceBoundaries = boundaries is null ? null : Array.AsReadOnly(boundaries);
    }

    public static VisualCaseSourceMap Identity(int sourceStart, int semanticLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sourceStart);
        ArgumentOutOfRangeException.ThrowIfNegative(semanticLength);
        if (semanticLength == int.MaxValue || sourceStart > int.MaxValue - semanticLength)
            throw new ArgumentOutOfRangeException(nameof(semanticLength));
        var boundaries = new int[semanticLength + 1];
        for (var index = 0; index <= semanticLength; index++) boundaries[index] = sourceStart + index;
        return new(sourceStart, semanticLength, false, boundaries);
    }

    public static VisualCaseSourceMap Mapped(IReadOnlyList<int> semanticToSourceBoundaries)
    {
        ArgumentNullException.ThrowIfNull(semanticToSourceBoundaries);
        if (semanticToSourceBoundaries.Count == 0)
            throw new ArgumentException("A map must include its initial boundary.", nameof(semanticToSourceBoundaries));
        var copy = semanticToSourceBoundaries.ToArray();
        for (var index = 0; index < copy.Length; index++)
            if (copy[index] < 0 || index > 0 && copy[index] < copy[index - 1])
                throw new ArgumentException("Source boundaries must be nonnegative and monotonic.", nameof(semanticToSourceBoundaries));
        return new(copy[0], copy[^1] - copy[0], false, copy);
    }

    public static VisualCaseSourceMap Atomic(int sourceStart, int sourceLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sourceStart);
        ArgumentOutOfRangeException.ThrowIfNegative(sourceLength);
        if (sourceStart > int.MaxValue - sourceLength) throw new ArgumentOutOfRangeException(nameof(sourceLength));
        return new(sourceStart, sourceLength, true, null);
    }

    internal int Map(int localBoundary, int semanticLength)
    {
        if (!IsAtomic) return SemanticToSourceBoundaries![localBoundary];
        if (localBoundary == 0) return SourceStart;
        if (localBoundary == semanticLength) return SourceStart + SourceLength;
        throw new InvalidOperationException("An atomic token has no intermediate source stop.");
    }
}

/// <summary>
/// A physical semantic token. SourceToken is an opaque identity; offsets and caller-authorized
/// maps are UTF-16. Nonvisual zero-length tokens remain upstream, outside this projection.
/// </summary>
public sealed record VisualCaseToken<TSource>(TSource SourceToken, int SemanticStart, int SemanticLength,
    VisualCaseSourceMap SourceMap, VisualCaseFormat Format) where TSource : notnull;

public readonly record struct VisualCaseCluster(int SemanticStart, int SemanticLength,
    int VisualStart, int VisualLength, VisualCaseOutcome Outcome);

/// <summary>
/// One physical style/size span, which may intersect a larger grapheme cluster. The original
/// strut size names full-source font provenance: adapters must retain its ascent, baseline and
/// line height, measured with original formatting, independently of reduced glyph metrics.
/// It is not a measured baseline/height, and does not authorize a smaller paragraph line box.
/// </summary>
public readonly record struct VisualCaseSpan(int SourceTokenIndex, int SemanticStart, int SemanticLength,
    int VisualStart, int VisualLength, VisualCaseSizeRole SizeRole, double VisualFontSizePoints,
    double OriginalFontStrutSizePoints);

public readonly record struct VisualCaseIssue(int SemanticStart, int SemanticLength, int SourceTokenIndex,
    VisualCaseIssueReason Reason);
public sealed record VisualCaseSourcePosition<TSource>(TSource SourceToken, int SourceTokenIndex,
    int SourceOffset) where TSource : notnull;
internal readonly record struct VisualCaseBoundary(int SemanticOffset, int VisualOffset);

/// <summary>
/// Display-only output. SemanticText remains the exact input; VisualText must never be fed back
/// to semantic/native text, saved into the model, or projected a second time. Clusters carry
/// global grapheme boundaries; physical spans retain source-token identities independently.
/// </summary>
public sealed class VisualCaseProjection<TSource> where TSource : notnull
{
    public string SemanticText { get; }
    public string VisualText { get; }
    public IReadOnlyList<VisualCaseToken<TSource>> Tokens { get; }
    public IReadOnlyList<VisualCaseCluster> Clusters { get; }
    public IReadOnlyList<VisualCaseSpan> Spans { get; }
    public IReadOnlyList<VisualCaseIssue> Issues { get; }
    public bool IsFullySupported => Issues.Count == 0;
    private readonly VisualCaseBoundary[] _legalStops;

    internal VisualCaseProjection(string semanticText, string visualText, VisualCaseToken<TSource>[] tokens,
        VisualCaseCluster[] clusters, VisualCaseSpan[] spans, VisualCaseIssue[] issues, VisualCaseBoundary[] legalStops)
    {
        SemanticText = semanticText; VisualText = visualText;
        Tokens = Array.AsReadOnly(tokens); Clusters = Array.AsReadOnly(clusters);
        Spans = Array.AsReadOnly(spans); Issues = Array.AsReadOnly(issues); _legalStops = legalStops;
    }

    public int MapVisualToSemantic(int visualBoundary, MappingAffinity affinity)
        => FindStop(visualBoundary, affinity, visual: true).SemanticOffset;

    public int MapSemanticToVisual(int semanticBoundary, MappingAffinity affinity)
        => FindStop(semanticBoundary, affinity, visual: false).VisualOffset;

    public VisualCaseSourcePosition<TSource>? MapVisualToSource(int visualBoundary, MappingAffinity affinity)
    {
        var semantic = MapVisualToSemantic(visualBoundary, affinity);
        if (Tokens.Count == 0) return null;
        // Upper-bound search by token start. Backward affinity selects the previous token at
        // a shared boundary; at document edges the only available token wins.
        var low = 0; var high = Tokens.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (Tokens[middle].SemanticStart <= semantic) low = middle + 1; else high = middle;
        }
        var index = Math.Max(0, low - 1);
        if (affinity == MappingAffinity.Backward && index > 0 && Tokens[index].SemanticStart == semantic) index--;
        var token = Tokens[index];
        return new(token.SourceToken, index, token.SourceMap.Map(semantic - token.SemanticStart, token.SemanticLength));
    }

    private VisualCaseBoundary FindStop(int offset, MappingAffinity affinity, bool visual)
    {
        if (affinity is not (MappingAffinity.Backward or MappingAffinity.Forward))
            throw new ArgumentOutOfRangeException(nameof(affinity));
        if (offset < 0 || offset > (visual ? VisualText.Length : SemanticText.Length))
            throw new ArgumentOutOfRangeException(nameof(offset));
        var low = 0; var high = _legalStops.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            var position = visual ? _legalStops[middle].VisualOffset : _legalStops[middle].SemanticOffset;
            if (position < offset) low = middle + 1; else high = middle;
        }
        if (low < _legalStops.Length && (visual ? _legalStops[low].VisualOffset : _legalStops[low].SemanticOffset) == offset)
            return _legalStops[low];
        return _legalStops[affinity == MappingAffinity.Backward ? low - 1 : low];
    }
}
