using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Free.Shared.TextSearch;

namespace FreeW.Core.Model;

/// <summary>
/// Pure, WPF-free text matching used by the editor's Find &amp; Replace surface. Lives in the model
/// project so it can be unit-tested without any UI. Matches are reported as (Start, Length) spans
/// over a haystack string and never overlap: after a match is found, scanning resumes at the end of
/// that match.
/// </summary>
public static class TextSearch
{
    /// <summary>
    /// Enumerates every non-overlapping occurrence of <paramref name="needle"/> in
    /// <paramref name="haystack"/>, in left-to-right order, as (Start, Length) spans. Honours
    /// <paramref name="matchCase"/> (ordinal when true, ordinal-ignore-case when false) and, when
    /// <paramref name="wholeWord"/> is set, only yields matches whose surrounding characters are word
    /// boundaries (see <see cref="IsWholeWordMatch"/>). When <paramref name="useWildcards"/> is true
    /// the needle is interpreted as a Word-style wildcard pattern (*, ?, [set], &lt;, &gt;) and translated
    /// to a regex; <paramref name="wholeWord"/> is ignored in that mode (word-boundary anchors can be
    /// expressed with &lt; and &gt; directly). An empty needle yields no matches.
    /// </summary>
    public static IEnumerable<(int Start, int Length)> FindAll(
        string haystack,
        string needle,
        bool matchCase,
        bool wholeWord,
        bool useWildcards = false)
    {
        ArgumentNullException.ThrowIfNull(haystack);
        ArgumentNullException.ThrowIfNull(needle);

        if (needle.Length == 0)
            yield break;

        if (useWildcards)
        {
            Regex regex;
            try
            {
                var regexOptions = matchCase ? RegexOptions.None : RegexOptions.IgnoreCase;
                regex = new Regex(WildcardToRegex(needle), regexOptions, WildcardMatchTimeout);
            }
            catch (ArgumentException)
            {
                // Malformed wildcard pattern — yield nothing rather than throwing.
                yield break;
            }

            var from = 0;
            while (from <= haystack.Length)
            {
                var m = MatchWithinTimeout(regex, haystack, from);
                if (m is null || !m.Success)
                    yield break;

                yield return (m.Index, m.Length);
                // Advance at least one character to avoid infinite loops on zero-length matches.
                from = m.Index + Math.Max(1, m.Length);
            }
            yield break;
        }

        foreach (var match in PlainTextSearch.FindAll(haystack, needle, matchCase, wholeWord))
            yield return match;
    }

    /// <summary>
    /// Full-option overload. Wildcard searches and plain literal searches take the historical paths
    /// above unchanged; a non-wildcard needle that uses Word's caret codes (<c>^p ^t ^? ^#</c> ...)
    /// or the prefix / suffix / ignore-punctuation / ignore-white-space options is compiled through
    /// <see cref="FindSpecialCodes.ToRegexPattern"/> under the same timeout as a wildcard pattern.
    /// </summary>
    public static IEnumerable<(int Start, int Length)> FindAll(
        string haystack,
        string needle,
        TextSearchOptions options)
    {
        ArgumentNullException.ThrowIfNull(haystack);
        ArgumentNullException.ThrowIfNull(needle);

        if (needle.Length == 0)
            return [];
        if (FindWordMatching.IsWordSearch(options))
            return FindWordMatching.FindAll(haystack, needle, options);
        if (options.UseWildcards || !FindSpecialCodes.RequiresPatternSearch(needle, options))
            return FindAll(haystack, needle, options.MatchCase, options.WholeWord, options.UseWildcards);

        return FindAllByPattern(haystack, needle, options);
    }

    /// <summary>Finds non-overlapping matches right to left inside [0, endExclusive).
    /// The bound is applied by the matcher, so an occurrence overlapping a later one is still
    /// eligible when that later occurrence extends beyond the search range.</summary>
    public static IEnumerable<(int Start, int Length)> FindAllBackward(string haystack, string needle,
        TextSearchOptions options, int endExclusive = int.MaxValue, Func<int, int, bool>? accepts = null)
    {
        ArgumentNullException.ThrowIfNull(haystack); ArgumentNullException.ThrowIfNull(needle);
        var end = Math.Min(endExclusive, haystack.Length);
        if (needle.Length == 0 || end <= 0) yield break;
        if (FindWordMatching.IsWordSearch(options))
        {
            foreach (var match in FindWordMatching.FindAll(haystack, needle, options).Reverse())
                if (match.Start + match.Length <= end && (accepts is null || accepts(match.Start, match.Length))) yield return match;
            yield break;
        }
        if (!options.UseWildcards && !FindSpecialCodes.RequiresPatternSearch(needle, options))
        {
            var comparison = options.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            while (end >= needle.Length)
            {
                var start = haystack.LastIndexOf(needle, end - 1, end, comparison);
                if (start < 0) yield break;
                if ((!options.WholeWord || IsWholeWordMatch(haystack, start, needle.Length))
                    && (accepts is null || accepts(start, needle.Length)))
                { yield return (start, needle.Length); end = start; }
                else end = start + needle.Length - 1;
            }
            yield break;
        }
        Regex regex;
        try
        {
            var pattern = options.UseWildcards ? WildcardToRegex(needle) : FindSpecialCodes.ToRegexPattern(needle, options);
            if (pattern is null) yield break;
            var regexOptions = RegexOptions.RightToLeft | (options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
            if (!options.UseWildcards) regexOptions |= RegexOptions.CultureInvariant;
            regex = new Regex(pattern, regexOptions, WildcardMatchTimeout);
        }
        catch (ArgumentException) { yield break; }
        while (end > 0)
        {
            var match = MatchWithinTimeout(regex, haystack, end);
            if (match is null || !match.Success) yield break;
            var accepted = match.Length > 0 && (accepts is null || accepts(match.Index, match.Length));
            if (accepted) yield return (match.Index, match.Length);
            end = accepted ? match.Index : match.Length > 0 ? match.Index + match.Length - 1 : match.Index - 1;
        }
    }

    private static IEnumerable<(int Start, int Length)> FindAllByPattern(
        string haystack,
        string needle,
        TextSearchOptions options)
    {
        if (FindSpecialCodes.ToRegexPattern(needle, options) is not { } pattern)
            yield break;

        var regexOptions = RegexOptions.CultureInvariant
            | (options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
        var regex = new Regex(pattern, regexOptions, WildcardMatchTimeout);
        var from = 0;
        while (from <= haystack.Length)
        {
            var m = MatchWithinTimeout(regex, haystack, from);
            if (m is null || !m.Success)
                yield break;

            if (m.Length > 0)
                yield return (m.Index, m.Length);
            from = m.Index + Math.Max(1, m.Length);
        }
    }

    /// <summary>
    /// Translates a Word-style wildcard pattern to a .NET regular expression pattern string.
    /// <list type="bullet">
    /// <item><c>*</c> → zero-or-more characters, non-greedy (<c>.*?</c>) — matches the shortest sequence so patterns like <c>h*o</c> find each word separately rather than one giant span.</item>
    /// <item><c>?</c> → any single character (<c>.</c>).</item>
    /// <item><c>[abc]</c> / <c>[a-z]</c> → character class (passed through as-is after escaping outer literal chars).</item>
    /// <item><c>[!abc]</c> → negated class (<c>[^abc]</c>).</item>
    /// <item><c>&lt;</c> → word-start boundary (<c>\b(?=\w)</c>).</item>
    /// <item><c>&gt;</c> → word-end boundary (<c>\b(?&lt;=\w)</c>).</item>
    /// <item>All other regex metacharacters are escaped so they are treated as literals.</item>
    /// </list>
    /// </summary>
    /// <summary>
    /// Ceiling on a single wildcard match, mirroring the sibling app's formula-regex limit.
    /// </summary>
    /// <remarks>
    /// r287 judged a timeout unnecessary, reasoning that wildcard syntax cannot express a
    /// catastrophically backtracking expression because it has no grouping and no counted quantifier,
    /// so the <c>(a+)+</c> shape cannot be written. That much is true, but the classic exponential
    /// case needs no group at all: <c>.*?a.*?a.*?a...b</c>, which the user writes as
    /// <c>*a*a*a...*b</c>. Each wildcard can split the text in many ways and the failures multiply.
    /// r287's measurement used TEN CONSECUTIVE stars, which collapses immediately; stars SEPARATED by
    /// literals are the dangerous shape. Measured on the fixed build's own test: six of them take
    /// ~370ms and eight do not finish in five seconds, on a 40-character string.
    /// <para>Find runs on the UI thread, so without this the window simply stops responding, with no
    /// error and nothing to cancel -- the user has to kill the process and loses unsaved work. A
    /// timeout turns the pathological pattern into "no more matches", which is what the malformed
    /// pattern path above already does.</para>
    /// </remarks>
    public static readonly TimeSpan WildcardMatchTimeout = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Runs one match, converting a timeout into "no match". Separate because a <c>yield return</c>
    /// cannot live inside a try/catch, and the loop above needs both.
    /// </summary>
    private static Match? MatchWithinTimeout(Regex regex, string haystack, int startAt)
    {
        try
        {
            return regex.Match(haystack, startAt);
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    public static string WildcardToRegex(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);

        var sb = new System.Text.StringBuilder();
        var i = 0;
        while (i < pattern.Length)
        {
            var c = pattern[i];
            switch (c)
            {
                case '*':
                    sb.Append(".*?");
                    i++;
                    break;

                case '?':
                    sb.Append('.');
                    i++;
                    break;

                case '<':
                    // Word-start boundary: position where a word character follows.
                    sb.Append(@"\b(?=\w)");
                    i++;
                    break;

                case '>':
                    // Word-end boundary: position preceded by a word character.
                    sb.Append(@"\b(?<=\w)");
                    i++;
                    break;

                case '[':
                {
                    // Collect the bracketed class including the closing ']'.
                    var j = i + 1;
                    // Allow '[!' negation marker without consuming ']'.
                    if (j < pattern.Length && pattern[j] == '!')
                        j++;
                    // Skip past any ']' that appears immediately inside (literal ']' in a class).
                    if (j < pattern.Length && pattern[j] == ']')
                        j++;
                    while (j < pattern.Length && pattern[j] != ']')
                        j++;

                    if (j < pattern.Length)
                    {
                        // We found the closing ']': emit the class verbatim, translating '[!' to '[^'.
                        var inner = pattern.Substring(i + 1, j - i - 1);
                        if (inner.StartsWith("!", StringComparison.Ordinal))
                            sb.Append("[^").Append(inner.Substring(1)).Append(']');
                        else
                            sb.Append('[').Append(inner).Append(']');
                        i = j + 1;
                    }
                    else
                    {
                        // No closing ']': treat '[' as a literal.
                        sb.Append(@"\[");
                        i++;
                    }
                    break;
                }

                default:
                    // Escape any regex metacharacter so it is treated as a literal.
                    sb.Append(Regex.Escape(c.ToString()));
                    i++;
                    break;
            }
        }
        return sb.ToString();
    }

    /// <summary>
    /// Returns true when the span [<paramref name="start"/>, <paramref name="start"/> +
    /// <paramref name="length"/>) in <paramref name="text"/> stands on word boundaries: the character
    /// immediately before the span and the character immediately after it are both non-word characters
    /// (or the document edge). A word character is a letter, a digit, or an underscore
    /// (<see cref="char.IsLetterOrDigit(char)"/> or <c>'_'</c>).
    /// </summary>
    public static bool IsWholeWordMatch(string text, int start, int length) =>
        PlainTextSearch.IsWholeWordMatch(text, start, length);
}
