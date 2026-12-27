using System.Globalization;
using System.Text;
using Free.Shared.TextSearch;

namespace FreeW.Core.Model;

public enum ProofingDiagnosticKind
{
    Spelling,
    Grammar
}

public sealed record ProofingDiagnostic(
    int BlockIndex,
    int RunIndex,
    int RunOffset,
    int ParagraphOffset,
    int Length,
    string Word,
    string NormalizedWord,
    string? LanguageTag,
    ProofingDiagnosticKind Kind = ProofingDiagnosticKind.Spelling,
    string? RuleId = null,
    IReadOnlyList<ProofingSuggestion>? Suggestions = null,
    TableParagraphAddress? TableParagraph = null)
{
    /// <summary>The proposed fixes, never null (empty when the issue has an explanation only).</summary>
    public IReadOnlyList<ProofingSuggestion> SuggestionsOrEmpty => Suggestions ?? [];
}

/// <summary>
/// One proposed fix for a <see cref="ProofingDiagnostic"/>: replace <see cref="Length"/> characters at
/// <see cref="ParagraphOffset"/> (paragraph plain-text coordinates) with <see cref="Replacement"/>. The
/// edit range may differ from the flagged range: deleting a repeated word also removes the whitespace
/// in front of it.
/// </summary>
public sealed record ProofingSuggestion(string Replacement, int ParagraphOffset, int Length);

/// <summary>Optional host dictionary. A null result means the language is unavailable.</summary>
public interface IProofingSpellingProvider
{
    ProofingSpellingResult? Check(string word, string? languageTag);
}

public sealed record ProofingSpellingResult(bool IsCorrect, IReadOnlyList<string> Suggestions);

public static class ProofingDiagnosticPlanner
{
    private readonly record struct ProofingToken(
        int Start,
        int Length,
        string Word,
        string Normalized,
        bool IsEmailOrUrlLike)
    {
        public int End => Start + Length;
    }

    public static IReadOnlyList<ProofingDiagnostic> Build(
        TextDocument document,
        bool spellCheckEnabled,
        IEnumerable<string>? customDictionaryWords = null) =>
        Build(document, spellCheckEnabled, customDictionaryWords, GrammarCheckOptions.Default);

    /// <summary>
    /// Builds spelling and grammar diagnostics with an explicit grammar-rule selection. Grammar rules
    /// other than the repeated-word check are English-only: they skip runs whose proofing language is
    /// not English, and every rule skips no-proof text.
    /// </summary>
    public static IReadOnlyList<ProofingDiagnostic> Build(
        TextDocument document,
        bool spellCheckEnabled,
        IEnumerable<string>? customDictionaryWords,
        GrammarCheckOptions? grammarOptions,
        IProofingSpellingProvider? spellingProvider = null,
        bool includeTables = false)
    {
        ArgumentNullException.ThrowIfNull(document);
        grammarOptions ??= GrammarCheckOptions.Default;

        if (!spellCheckEnabled)
            return [];

        var customWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (customDictionaryWords is not null)
        {
            foreach (var word in customDictionaryWords)
                if (NormalizeWord(word) is { } normalized)
                    customWords.Add(normalized);
        }

        var diagnostics = new List<ProofingDiagnostic>();
        foreach (var location in DocumentBodyParagraphs.Enumerate(document))
        {
            if (!includeTables && location.TableParagraph is not null)
                continue;

            var first = diagnostics.Count;
            AddParagraphDiagnostics(
                diagnostics,
                location.BlockIndex,
                location.Paragraph,
                document,
                customWords,
                grammarOptions,
                spellingProvider);
            if (location.TableParagraph is { } address)
                for (var i = first; i < diagnostics.Count; i++)
                    diagnostics[i] = diagnostics[i] with { TableParagraph = address };
        }

        return diagnostics;
    }

    public static IReadOnlyList<ProofingDiagnostic> Build(
        TextDocument document,
        bool spellCheckEnabled,
        CustomDictionary customDictionary) =>
        Build(document, spellCheckEnabled, customDictionary.Words);

    /// <summary>
    /// Builds the diagnostics whose visual indicators are enabled by the document settings. The underlying
    /// diagnostics remain available through <see cref="Build(TextDocument, bool, IEnumerable{string}?)"/> so
    /// hiding squiggles does not discard proofing information or disable proofing commands.
    /// </summary>
    public static IReadOnlyList<ProofingDiagnostic> BuildVisibleIndicators(
        TextDocument document,
        bool spellCheckEnabled,
        IEnumerable<string>? customDictionaryWords = null,
        GrammarCheckOptions? grammarOptions = null,
        IProofingSpellingProvider? spellingProvider = null,
        bool includeTables = false) =>
        Build(document, spellCheckEnabled, customDictionaryWords, grammarOptions, spellingProvider, includeTables)
            .Where(diagnostic => diagnostic.Kind switch
            {
                ProofingDiagnosticKind.Spelling => !document.HideSpellingErrors,
                ProofingDiagnosticKind.Grammar => !document.HideGrammaticalErrors,
                _ => true,
            })
            .ToArray();

    public static string? NormalizeWord(string? word)
    {
        if (string.IsNullOrWhiteSpace(word))
            return null;

        var start = -1;
        var end = 0;
        var hasLetter = false;
        for (var index = 0; index < word.Length;)
        {
            if (Rune.TryGetRuneAt(word, index, out var rune))
            {
                if (IsWordRune(rune))
                {
                    if (start < 0)
                        start = index;
                    end = index + rune.Utf16SequenceLength;
                    hasLetter |= Rune.IsLetter(rune);
                }
                index += rune.Utf16SequenceLength;
            }
            else
                index++;
        }
        if (start < 0 || !hasLetter)
            return null;

        var normalized = word[start..end];
        if (normalized.Any(char.IsWhiteSpace))
            return null;

        return normalized.Normalize(NormalizationForm.FormC).ToLower(CultureInfo.InvariantCulture);
    }

    private static void AddParagraphDiagnostics(
        List<ProofingDiagnostic> diagnostics,
        int blockIndex,
        Paragraph paragraph,
        TextDocument document,
        HashSet<string> customWords,
        GrammarCheckOptions grammarOptions,
        IProofingSpellingProvider? spellingProvider)
    {
        var text = paragraph.PlainText;
        var noProofOffsets = BuildNoProofOffsets(document, paragraph, text.Length);
        var spellingLanguage = spellingProvider is null ? null
            : ResolveStyleLanguage(document, paragraph.StyleId) ?? document.DefaultRun.LanguageTag;
        var firstDiagnostic = diagnostics.Count;
        var checkRepeatedWords = grammarOptions.IsEnabled(GrammarRuleIds.RepeatedWord);
        var i = 0;
        ProofingToken? previousToken = null;
        while (i < text.Length)
        {
            while (i < text.Length && WordRuneLength(text, i) == 0)
                i++;
            if (i >= text.Length)
                break;

            var start = i;
            while (i < text.Length && WordRuneLength(text, i) is var lengthInChars && lengthInChars > 0)
                i += lengthInChars;
            var length = i - start;
            var word = text.Substring(start, length);

            if (NormalizeWord(word) is not { } normalized)
                continue;

            var token = new ProofingToken(
                start,
                length,
                word,
                normalized,
                LooksLikeEmailOrUrlToken(text, start, length));

            if (TokenTouchesNoProof(noProofOffsets, token))
            {
                previousToken = null;
                continue;
            }

            if (!token.IsEmailOrUrlLike && !customWords.Contains(normalized))
            {
                var language = spellingProvider is null ? null : LocateRun(paragraph, token.Start, spellingLanguage).LanguageTag;
                var dictionaryWord = token.Word.Normalize(NormalizationForm.FormC);
                var result = spellingProvider?.Check(dictionaryWord, language);
                var fallback = result is null ? ProofingCorrectionCatalog.SuggestionsFor(dictionaryWord) : null;
                if (result is { IsCorrect: false } || fallback is { Count: > 0 })
                {
                    var suggestions = result?.Suggestions ?? fallback!;
                    AddDiagnostic(diagnostics, blockIndex, paragraph, document.DefaultRun.LanguageTag, token,
                        ProofingDiagnosticKind.Spelling, ruleId: null,
                        suggestions.Select(suggestion => new ProofingSuggestion(suggestion, token.Start, token.Length)).ToArray());
                }
            }

            if (checkRepeatedWords
                && previousToken is { } previous
                && IsAdjacentRepeatedWord(previous, token, text))
            {
                AddDiagnostic(
                    diagnostics,
                    blockIndex,
                    paragraph,
                    document.DefaultRun.LanguageTag,
                    token,
                    ProofingDiagnosticKind.Grammar,
                    GrammarRuleIds.RepeatedWord,
                    [new ProofingSuggestion(string.Empty, previous.End, token.End - previous.End)]);
            }

            previousToken = token;
        }

        AddGrammarRuleDiagnostics(diagnostics, blockIndex, paragraph, document, text, noProofOffsets, grammarOptions);

        // Keep each paragraph's diagnostics in reading order whichever pass produced them.
        if (diagnostics.Count - firstDiagnostic > 1)
        {
            var ordered = diagnostics
                .Skip(firstDiagnostic)
                .OrderBy(diagnostic => diagnostic.ParagraphOffset)
                .ToArray();
            diagnostics.RemoveRange(firstDiagnostic, ordered.Length);
            diagnostics.AddRange(ordered);
        }
    }

    private static void AddGrammarRuleDiagnostics(
        List<ProofingDiagnostic> diagnostics,
        int blockIndex,
        Paragraph paragraph,
        TextDocument document,
        string text,
        bool[] noProofOffsets,
        GrammarCheckOptions grammarOptions)
    {
        if (text.Length == 0)
            return;

        // The rule engine is English-only: text in any other proofing language is as off-limits to it
        // as no-proof text.
        var excluded = BuildNonEnglishOffsets(document, paragraph, text.Length);
        for (var offset = 0; offset < excluded.Length; offset++)
            excluded[offset] |= noProofOffsets[offset];
        if (Array.TrueForAll(excluded, static isExcluded => isExcluded))
            return;

        foreach (var issue in GrammarRuleEngine.Check(text, grammarOptions, offset => excluded[offset]))
        {
            AddDiagnostic(
                diagnostics,
                blockIndex,
                paragraph,
                document.DefaultRun.LanguageTag,
                new ProofingToken(
                    issue.Start,
                    issue.Length,
                    issue.Text,
                    issue.Text.ToLower(CultureInfo.InvariantCulture),
                    IsEmailOrUrlLike: false),
                ProofingDiagnosticKind.Grammar,
                issue.RuleId,
                issue.Suggestions);
        }
    }

    private static bool[] BuildNonEnglishOffsets(TextDocument document, Paragraph paragraph, int textLength)
    {
        var offsets = new bool[textLength];
        var inheritedLanguage = ResolveStyleLanguage(document, paragraph.StyleId)
            ?? NormalizeLanguageTag(document.DefaultRun.LanguageTag);
        var paragraphOffset = 0;
        foreach (var run in paragraph.Runs)
        {
            var language = NormalizeLanguageTag(run.Formatting.LanguageTag) ?? inheritedLanguage;
            if (!GrammarRuleEngine.IsEnglish(language))
            {
                var end = Math.Min(textLength, paragraphOffset + run.Text.Length);
                for (var offset = paragraphOffset; offset < end; offset++)
                    offsets[offset] = true;
            }

            paragraphOffset += run.Text.Length;
        }

        return offsets;
    }

    private static string? ResolveStyleLanguage(TextDocument document, string? styleId)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (!string.IsNullOrEmpty(styleId)
            && seen.Add(styleId)
            && document.Styles.TryGetValue(styleId, out var style))
        {
            if (NormalizeLanguageTag(style.Run.LanguageTag) is { } language)
                return language;
            styleId = style.BasedOnStyleId;
        }

        return null;
    }

    private static bool[] BuildNoProofOffsets(TextDocument document, Paragraph paragraph, int textLength)
    {
        var offsets = new bool[textLength];
        var styleNoProof = ResolveStyleNoProof(document, paragraph.StyleId);
        var paragraphOffset = 0;
        foreach (var run in paragraph.Runs)
        {
            var noProof = run.Formatting.NoProof || styleNoProof || document.DefaultRun.NoProof;
            if (noProof)
            {
                var end = Math.Min(textLength, paragraphOffset + run.Text.Length);
                for (var offset = paragraphOffset; offset < end; offset++)
                    offsets[offset] = true;
            }

            paragraphOffset += run.Text.Length;
        }

        return offsets;
    }

    private static bool ResolveStyleNoProof(TextDocument document, string? styleId)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (!string.IsNullOrEmpty(styleId)
            && seen.Add(styleId)
            && document.Styles.TryGetValue(styleId, out var style))
        {
            if (style.Run.NoProof)
                return true;
            styleId = style.BasedOnStyleId;
        }

        return false;
    }

    private static bool TokenTouchesNoProof(bool[] noProofOffsets, ProofingToken token)
    {
        var end = Math.Min(noProofOffsets.Length, token.End);
        for (var offset = token.Start; offset < end; offset++)
        {
            if (noProofOffsets[offset])
                return true;
        }

        return false;
    }

    private static void AddDiagnostic(
        List<ProofingDiagnostic> diagnostics,
        int blockIndex,
        Paragraph paragraph,
        string? defaultLanguageTag,
        ProofingToken token,
        ProofingDiagnosticKind kind,
        string? ruleId,
        IReadOnlyList<ProofingSuggestion> suggestions)
    {
        var (runIndex, runOffset, languageTag) = LocateRun(paragraph, token.Start, defaultLanguageTag);

        diagnostics.Add(new ProofingDiagnostic(
            blockIndex,
            runIndex,
            runOffset,
            token.Start,
            token.Length,
            token.Word,
            token.Normalized,
            languageTag,
            kind,
            ruleId,
            suggestions));
    }

    private static bool IsAdjacentRepeatedWord(ProofingToken previous, ProofingToken current, string text)
    {
        if (previous.IsEmailOrUrlLike || current.IsEmailOrUrlLike)
            return false;
        if (!string.Equals(previous.Normalized, current.Normalized, StringComparison.Ordinal))
            return false;
        if (previous.End >= current.Start)
            return false;

        for (var i = previous.End; i < current.Start; i++)
        {
            if (!char.IsWhiteSpace(text[i]))
                return false;
        }

        return true;
    }

    private static (int RunIndex, int RunOffset, string? LanguageTag) LocateRun(
        Paragraph paragraph,
        int paragraphOffset,
        string? defaultLanguageTag)
    {
        var offset = 0;
        for (var i = 0; i < paragraph.Runs.Count; i++)
        {
            var run = paragraph.Runs[i];
            var next = offset + run.Text.Length;
            if (paragraphOffset < next || (paragraphOffset == next && run.Text.Length == 0))
            {
                return (
                    i,
                    Math.Clamp(paragraphOffset - offset, 0, run.Text.Length),
                    NormalizeLanguageTag(run.Formatting.LanguageTag) ?? NormalizeLanguageTag(defaultLanguageTag));
            }

            offset = next;
        }

        return (Math.Max(0, paragraph.Runs.Count - 1), 0, NormalizeLanguageTag(defaultLanguageTag));
    }

    private static string? NormalizeLanguageTag(string? tag) =>
        string.IsNullOrWhiteSpace(tag) ? null : tag.Trim();

    private static int WordRuneLength(string text, int index) =>
        Rune.TryGetRuneAt(text, index, out var rune) && IsWordRune(rune) ? rune.Utf16SequenceLength : 0;

    private static bool IsWordRune(Rune rune) =>
        Rune.IsLetter(rune) || rune.Value is '\'' or '-' or '\u2019'
        || Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark
            or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark;

    private static bool LooksLikeEmailOrUrlToken(string text, int start, int length)
    {
        var end = start + length;
        if (start > 0 && text[start - 1] is '@' or '.' or '/')
            return true;
        if (end < text.Length && text[end] is '@' or '.')
            return true;

        var tokenStart = start;
        while (tokenStart > 0 && !char.IsWhiteSpace(text[tokenStart - 1]))
            tokenStart--;
        var tokenEnd = end;
        while (tokenEnd < text.Length && !char.IsWhiteSpace(text[tokenEnd]))
            tokenEnd++;

        var surroundingToken = text[tokenStart..tokenEnd];
        return surroundingToken.Contains('@', StringComparison.Ordinal)
            || surroundingToken.Contains("://", StringComparison.Ordinal)
            || surroundingToken.StartsWith("www.", StringComparison.OrdinalIgnoreCase);
    }
}
