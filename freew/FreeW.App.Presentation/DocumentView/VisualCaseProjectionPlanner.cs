using System.Globalization;
using System.Text;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>
/// Bounded display-only ASCII policy. Semantic text, source tokens and caller-authorized source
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
    {
        ArgumentNullException.ThrowIfNull(semanticText);
        ArgumentNullException.ThrowIfNull(tokens);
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

    private static VisualCaseIssueReason? UnsupportedReason(string cluster, VisualCaseFormat format)
    {
        if (format.AllCaps && format.SmallCaps) return VisualCaseIssueReason.InvalidCombinedCaseFlags;
        // Source ASCII only. A combining/supplementary/other non-ASCII cluster is preserved as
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
