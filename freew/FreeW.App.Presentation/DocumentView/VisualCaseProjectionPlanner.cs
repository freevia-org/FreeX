using System.Globalization;
using System.Text;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>
/// Bounded display-only case policy, ASCII by default. Semantic text, source tokens and caller-authorized source
/// maps remain unchanged. No application renderer is enabled by this helper. Unknown contexts
/// are explicit source-preserving fallbacks, so adapters can decline a complete paragraph.
/// </summary>
public static class VisualCaseProjectionPlanner
{
    /// <summary>
    /// Candidate nominal SmallCaps size inferred from sampled Word exports (two regular font
    /// families): 80%, nearest half-point. This is not a universal Word/font algorithm. AwayFromZero
    /// is an explicit application midpoint policy; the corpus does not establish tie behavior.
    /// The PDF export's observed 0.12pt grid is deliberately NOT part of layout sizing.
    /// </summary>
    private static double CandidateSmallSize(double original)
    {
        var reduced = original * 0.8;
        // At this magnitude a double cannot represent sub-half-point increments. Avoid overflow
        // from doubling an otherwise valid finite font size merely to round its half-point units.
        return reduced >= 4503599627370496d ? reduced : Math.Round(reduced * 2, MidpointRounding.AwayFromZero) / 2;
    }

    public static VisualCaseProjection<TSource> Build<TSource>(string semanticText,
        IReadOnlyList<VisualCaseToken<TSource>> tokens) where TSource : notnull
        => Build(semanticText, tokens, VisualCaseProjectionPolicy.Ascii);

    /// <summary>Opt-in capabilities do not change semantic text or authorize a different source map.</summary>
    public static VisualCaseProjection<TSource> Build<TSource>(string semanticText,
        IReadOnlyList<VisualCaseToken<TSource>> tokens, VisualCaseProjectionPolicy policy) where TSource : notnull
    {
        ArgumentNullException.ThrowIfNull(semanticText);
        ArgumentNullException.ThrowIfNull(tokens);
        if (policy is not (VisualCaseProjectionPolicy.Ascii or VisualCaseProjectionPolicy.EnUsBoundedAllCaps))
            throw new ArgumentOutOfRangeException(nameof(policy));
        var snapshot = tokens.ToArray();
        Validate(semanticText, snapshot);
        var visual = new StringBuilder(semanticText.Length);
        var clusters = new List<VisualCaseCluster>();
        var spans = new List<VisualCaseSpan>();
        var issues = new List<VisualCaseIssue>();
        var starts = StringInfo.ParseCombiningCharacters(semanticText);
        var firstToken = 0;

        for (var clusterIndex = 0; clusterIndex < starts.Length; clusterIndex++)
        {
            var start = starts[clusterIndex];
            var end = clusterIndex + 1 < starts.Length ? starts[clusterIndex + 1] : semanticText.Length;
            while (snapshot[firstToken].SemanticStart + snapshot[firstToken].SemanticLength <= start) firstToken++;
            var lastToken = firstToken;
            while (snapshot[lastToken].SemanticStart + snapshot[lastToken].SemanticLength < end) lastToken++;
            var active = false;
            for (var index = firstToken; index <= lastToken; index++)
                active |= snapshot[index].Format.AllCaps || snapshot[index].Format.SmallCaps;

            var displayStart = visual.Length;
            var outcome = VisualCaseOutcome.NoCaseEffect;
            var sizeRole = VisualCaseSizeRole.Full;
            var emitted = semanticText.Substring(start, end - start);
            if (active && firstToken != lastToken)
            {
                outcome = VisualCaseOutcome.SourcePreservingFallback;
                for (var index = firstToken; index <= lastToken; index++)
                    issues.Add(new(start, end - start, index, VisualCaseIssueReason.CrossTokenCaseCluster));
            }
            else if (active)
            {
                var format = snapshot[firstToken].Format;
                var reason = UnsupportedReason(emitted, format);
                string? additionalText = null;
                var additional = reason == VisualCaseIssueReason.UnsupportedUnicodeCluster
                    && policy == VisualCaseProjectionPolicy.EnUsBoundedAllCaps
                    && format.AllCaps && !format.SmallCaps && !format.ParagraphRtl && !format.RunRtl
                    && string.Equals(format.ResolvedLanguageTag, "en-US", StringComparison.OrdinalIgnoreCase)
                    && TryProjectEnUsAllCaps(emitted, out additionalText);
                if (additional) reason = null;
                if (reason is not null)
                {
                    outcome = VisualCaseOutcome.SourcePreservingFallback;
                    issues.Add(new(start, end - start, firstToken, reason.Value));
                }
                else if (format.ParagraphRtl && format.RunRtl)
                {
                    // Only AllCaps, ASCII and the measured language contexts reach this branch.
                    // Both flags were toggled together: this does not assign single-flag causality.
                    outcome = VisualCaseOutcome.ObservedBothRtlAllCapsSuppression;
                }
                else
                {
                    if (additional)
                    {
                        outcome = VisualCaseOutcome.ProjectedEnUsAllCaps;
                        emitted = additionalText!;
                    }
                    else
                    {
                        outcome = VisualCaseOutcome.ProjectedAscii;
                        var character = emitted[0];
                        var lower = character is >= 'a' and <= 'z';
                        if (lower)
                            emitted = character == 'i' && IsLanguage(format.ResolvedLanguageTag, "tr")
                                ? "\u0130" : ((char)(character - ('a' - 'A'))).ToString();
                        if (format.SmallCaps && (lower || character == ' '))
                            sizeRole = VisualCaseSizeRole.ReducedSmallCapital;
                    }
                }
            }
            visual.Append(emitted);
            clusters.Add(new(start, end - start, displayStart, emitted.Length, outcome));

            // Keep physical style spans independent of global graphemes. A split combining
            // cluster can preserve multiple original run identities without an interior caret.
            for (var index = firstToken; index <= lastToken; index++)
            {
                var token = snapshot[index];
                var partStart = Math.Max(start, token.SemanticStart);
                var partEnd = Math.Min(end, token.SemanticStart + token.SemanticLength);
                var nominal = token.Format.NominalFontSizePoints;
                var span = new VisualCaseSpan(index, partStart, partEnd - partStart,
                    displayStart + partStart - start, partEnd - partStart, sizeRole,
                    sizeRole == VisualCaseSizeRole.ReducedSmallCapital ? CandidateSmallSize(nominal) : nominal, nominal);
                AppendSpan(spans, span);
            }
        }

        var stops = new List<VisualCaseBoundary> { new(0, 0) };
        var tokenIndex = 0;
        foreach (var cluster in clusters)
        {
            var boundary = cluster.SemanticStart + cluster.SemanticLength;
            while (tokenIndex < snapshot.Length && snapshot[tokenIndex].SemanticStart + snapshot[tokenIndex].SemanticLength < boundary)
                tokenIndex++;
            var insideAtomic = tokenIndex < snapshot.Length && snapshot[tokenIndex].SourceMap.IsAtomic
                && boundary > snapshot[tokenIndex].SemanticStart
                && boundary < snapshot[tokenIndex].SemanticStart + snapshot[tokenIndex].SemanticLength;
            if (!insideAtomic) stops.Add(new(boundary, cluster.VisualStart + cluster.VisualLength));
        }
        return new(semanticText, visual.ToString(), snapshot, clusters.ToArray(), spans.ToArray(), issues.ToArray(), stops.ToArray());
    }

    // Explicit finite application profiles. The Greek entries are positive cluster observations
    // from en-US Word U023; identity entries admit the paragraph without guessing other Greek.
    private static bool TryProjectEnUsAllCaps(string cluster, out string? projected)
    {
        if (TryProjectLatin1AllCaps(cluster, out projected)) return true;
        projected = cluster switch
        {
            "\u03C3" or "\u03C2" => "\u03A3",
            "\u03A3" => "\u03A3",
            "\u03AC" => "\u0386",
            "\u03B1\u0301" => "\u0391\u0301",
            "\u0390" => "\u03AA",
            "\u1F80" => "\u1F80",
            _ => null,
        };
        return projected is not null && projected.Length == cluster.Length;
    }

    // A finite canonical single-accent alphabet: Latin-1 letters plus their uppercase closure.
    // Normalization below classifies a copy only; the original spelling/mark order is emitted.
    // This application policy does not infer general Unicode, SmallCaps or Word language behavior.
    private static bool TryProjectLatin1AllCaps(string cluster, out string? projected)
    {
        projected = null;
        if (cluster.Length == 1)
        {
            if (!TryLatin1Decomposition(cluster[0], out var original)) return false;
            var upper = Rune.ToUpperInvariant(new Rune(cluster[0]));
            if (!upper.IsBmp || !TryLatin1Decomposition((char)upper.Value, out var destination)
                || destination[0] != UpperAscii(original[0]) || destination[1] != original[1]) return false;
            projected = upper.ToString();
        }
        else if (cluster.Length == 2 && IsAsciiLatin(cluster[0])
            && char.GetUnicodeCategory(cluster[1]) == UnicodeCategory.NonSpacingMark)
        {
            var composed = cluster.Normalize(NormalizationForm.FormC);
            if (composed.Length != 1 || !TryLatin1Decomposition(composed[0], out var decomposition)
                || decomposition[0] != cluster[0] || decomposition[1] != cluster[1]) return false;
            projected = string.Concat(UpperAscii(cluster[0]), cluster[1]);
        }
        return projected is not null && projected.Length == cluster.Length;

        static bool TryLatin1Decomposition(char character, out string decomposition)
        {
            decomposition = string.Empty;
            // U+0178 is the sole uppercase closure outside Latin-1 (U+00FF -> U+0178).
            if (character is not (>= '\u00C0' and <= '\u00FF') and not '\u0178') return false;
            decomposition = character.ToString().Normalize(NormalizationForm.FormD);
            return decomposition.Length == 2 && IsAsciiLatin(decomposition[0])
                && char.GetUnicodeCategory(decomposition[1]) == UnicodeCategory.NonSpacingMark;
        }
        static bool IsAsciiLatin(char character) => character is >= 'A' and <= 'Z' or >= 'a' and <= 'z';
        static char UpperAscii(char character) => character is >= 'a' and <= 'z' ? (char)(character - ('a' - 'A')) : character;
    }

    private static VisualCaseIssueReason? UnsupportedReason(string cluster, VisualCaseFormat format)
    {
        if (format.AllCaps && format.SmallCaps) return VisualCaseIssueReason.InvalidCombinedCaseFlags;
        // The default profile is ASCII only. Additional profile admission is explicit above.
        // A combining/supplementary/other non-ASCII cluster is otherwise preserved as
        // a whole, not partially converted or normalized. Structural controls remain upstream
        // semantic tokens with no active case effect; only U+0020 has observed reduced sizing.
        if (cluster.Length != 1 || cluster[0] is < ' ' or > '~')
            return VisualCaseIssueReason.UnsupportedUnicodeCluster;
        if (format.ParagraphRtl || format.RunRtl)
        {
            var measuredLanguage = string.Equals(format.ResolvedLanguageTag, "en-US", StringComparison.OrdinalIgnoreCase)
                || string.Equals(format.ResolvedLanguageTag, "he-IL", StringComparison.OrdinalIgnoreCase)
                || string.Equals(format.ResolvedLanguageTag, "ar-SA", StringComparison.OrdinalIgnoreCase);
            return format.AllCaps && format.ParagraphRtl && format.RunRtl && measuredLanguage
                ? null : VisualCaseIssueReason.UnsupportedRtlCombination;
        }
        if (!IsLanguage(format.ResolvedLanguageTag, "en") && !IsLanguage(format.ResolvedLanguageTag, "tr"))
            return VisualCaseIssueReason.UnsupportedLanguage;
        if (format.SmallCaps && CandidateSmallSize(format.NominalFontSizePoints) <= 0)
            return VisualCaseIssueReason.UnsupportedSize;
        return null;
    }

    private static bool IsLanguage(string? tag, string language)
        => string.Equals(tag, language, StringComparison.OrdinalIgnoreCase)
            || tag is not null && tag.Length > language.Length + 1
                && tag.StartsWith(language + "-", StringComparison.OrdinalIgnoreCase);

    private static void AppendSpan(List<VisualCaseSpan> spans, VisualCaseSpan span)
    {
        if (spans.Count > 0)
        {
            var previous = spans[^1];
            if (previous.SourceTokenIndex == span.SourceTokenIndex && previous.SizeRole == span.SizeRole
                && previous.SemanticStart + previous.SemanticLength == span.SemanticStart
                && previous.VisualStart + previous.VisualLength == span.VisualStart
                && previous.VisualFontSizePoints == span.VisualFontSizePoints)
            {
                spans[^1] = previous with { SemanticLength = previous.SemanticLength + span.SemanticLength,
                    VisualLength = previous.VisualLength + span.VisualLength };
                return;
            }
        }
        spans.Add(span);
    }

    private static void Validate<TSource>(string text, VisualCaseToken<TSource>[] tokens) where TSource : notnull
    {
        var position = 0;
        foreach (var token in tokens)
        {
            ArgumentNullException.ThrowIfNull(token);
            ArgumentNullException.ThrowIfNull(token.SourceToken);
            ArgumentNullException.ThrowIfNull(token.SourceMap);
            ArgumentNullException.ThrowIfNull(token.Format);
            if (token.SemanticStart != position || token.SemanticLength <= 0 || token.SemanticLength > text.Length - position)
                throw new ArgumentException("Tokens must cover semantic text in order without gaps, overlap or zero-length entries.", nameof(tokens));
            if (!double.IsFinite(token.Format.NominalFontSizePoints) || token.Format.NominalFontSizePoints <= 0)
                throw new ArgumentOutOfRangeException(nameof(tokens), "Original nominal font sizes must be positive and finite.");
            if (!token.SourceMap.IsAtomic && token.SourceMap.SemanticToSourceBoundaries!.Count - 1 != token.SemanticLength)
                throw new ArgumentException("Every semantic boundary requires an explicit source boundary.", nameof(tokens));
            position += token.SemanticLength;
        }
        if (position != text.Length) throw new ArgumentException("Tokens do not cover the complete semantic text.", nameof(tokens));
    }
}
