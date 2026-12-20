using System.Text;

namespace FreeW.Core.Model;

/// <summary>The five "Change Case" transforms offered by the Home &gt; Font command.</summary>
public enum CaseKind
{
    /// <summary>Every letter upper-cased (e.g. "Hello World" → "HELLO WORLD").</summary>
    Upper,

    /// <summary>Every letter lower-cased (e.g. "Hello World" → "hello world").</summary>
    Lower,

    /// <summary>First letter of each sentence upper, the rest lower (e.g. "hi. bye" → "Hi. Bye").</summary>
    Sentence,

    /// <summary>First letter of each word upper, the rest lower (e.g. "hello world" → "Hello World").</summary>
    Capitalize,

    /// <summary>Invert the case of every letter (e.g. "Hello" → "hELLO").</summary>
    Toggle,
}

/// <summary>
/// Pure, deterministic "Change Case" transforms over a string, culture-invariant so results are stable
/// across locales. Nothing here touches the document model — callers transform the selection's text and
/// feed the result back through the editor. The transforms:
/// <list type="bullet">
/// <item><see cref="CaseKind.Upper"/> / <see cref="CaseKind.Lower"/> — every letter upper/lower.</item>
/// <item><see cref="CaseKind.Sentence"/> — the first letter of the string and the first letter following
/// each sentence terminator (<c>.</c>, <c>!</c>, <c>?</c>) plus whitespace is upper-cased; everything else
/// is lower-cased.</item>
/// <item><see cref="CaseKind.Capitalize"/> — the first letter of every whitespace-delimited word is
/// upper-cased; every other letter is lower-cased (title-ish casing).</item>
/// <item><see cref="CaseKind.Toggle"/> — each letter's case is inverted; non-letters are untouched.</item>
/// </list>
/// Empty/whitespace input is returned unchanged.
/// </summary>
public static class ChangeCase
{
    /// <summary>
    /// Return <paramref name="text"/> transformed by <paramref name="kind"/>. A null argument throws; an
    /// empty string returns empty. The transform is culture-invariant and deterministic.
    /// </summary>
    public static string Apply(string text, CaseKind kind)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0)
            return text;

        return kind switch
        {
            CaseKind.Upper => text.ToUpperInvariant(),
            CaseKind.Lower => text.ToLowerInvariant(),
            CaseKind.Sentence => ToSentenceCase(text),
            CaseKind.Capitalize => ToCapitalizeCase(text),
            CaseKind.Toggle => ToToggleCase(text),
            _ => text,
        };
    }

    private static string ToSentenceCase(string text) => TransformLetters(text, CaseKind.Sentence);

    private static string ToCapitalizeCase(string text) => TransformLetters(text, CaseKind.Capitalize);

    private static string ToToggleCase(string text) => TransformLetters(text, CaseKind.Toggle);

    private static string TransformLetters(string text, CaseKind kind)
    {
        var builder = new StringBuilder(text.Length);
        var atStart = true;
        for (var index = 0; index < text.Length; index++)
        {
            // Preserve unpaired surrogates verbatim rather than replacing them with U+FFFD.
            if (!Rune.TryGetRuneAt(text, index, out var rune))
            {
                builder.Append(text[index]);
                continue;
            }

            var sourceLength = rune.Utf16SequenceLength;
            if (kind == CaseKind.Toggle)
                rune = Rune.IsUpper(rune) ? Rune.ToLowerInvariant(rune)
                    : Rune.IsLower(rune) ? Rune.ToUpperInvariant(rune) : rune;
            else if (Rune.IsLetter(rune))
            {
                rune = atStart ? Rune.ToUpperInvariant(rune) : Rune.ToLowerInvariant(rune);
                atStart = false;
            }
            else if (kind == CaseKind.Sentence && rune.Value is '.' or '!' or '?'
                || kind == CaseKind.Capitalize && Rune.IsWhiteSpace(rune))
                atStart = true;

            builder.Append(rune.ToString());
            index += sourceLength - 1;
        }
        return builder.ToString();
    }
}
