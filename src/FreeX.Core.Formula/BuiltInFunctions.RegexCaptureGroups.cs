using System.Globalization;
using System.Text;

namespace FreeX.Core.Formula;

public static partial class BuiltInFunctions
{
    // .NET numbers unnamed groups before named groups. PCRE2 numbers both in
    // opening-parenthesis order. Give unnamed captures private names so .NET
    // assigns all captures in that order, including for pattern backreferences.
    private static string TranslatePcreCaptureGroups(string pattern, string? replacement)
    {
        const string prefix = "freexPcreCapture";
        var reservedNames = new HashSet<string>(StringComparer.Ordinal);
        ReserveCaptureNames(pattern, prefix, reservedNames);
        if (replacement is not null)
            ReserveCaptureNames(replacement, prefix, reservedNames);

        static void ReserveCaptureNames(string text, string prefix, HashSet<string> names)
        {
            for (var start = text.IndexOf(prefix, StringComparison.Ordinal); start >= 0;)
            {
                var end = start + prefix.Length;
                while (end < text.Length && char.IsAsciiDigit(text[end]))
                    end++;
                if (end > start + prefix.Length)
                    names.Add(text[start..end]);
                start = text.IndexOf(prefix, end, StringComparison.Ordinal);
            }
        }

        var result = new StringBuilder(pattern.Length);
        var scopes = new Stack<(bool ExplicitCapture, bool IgnoreWhitespace)>();
        var explicitCapture = false;
        var ignoreWhitespace = false;
        var inClass = false;
        var classStart = 0;
        var nextCaptureName = 0;
        var hasNamedCapture = false;

        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (c == '\\' && i + 1 < pattern.Length)
            {
                result.Append(c).Append(pattern[++i]);
                continue;
            }

            if (inClass)
            {
                result.Append(c);
                if (c == ']' && i > classStart &&
                    !(i == classStart + 1 && pattern[classStart] == '^'))
                    inClass = false;
                continue;
            }

            if (c == '[')
            {
                inClass = true;
                classStart = i + 1;
                result.Append(c);
                continue;
            }

            if (ignoreWhitespace && c == '#')
            {
                while (i < pattern.Length && pattern[i] != '\n')
                    result.Append(pattern[i++]);
                if (i < pattern.Length)
                    result.Append(pattern[i]);
                continue;
            }

            if (c == ')')
            {
                if (scopes.TryPop(out var previous))
                    (explicitCapture, ignoreWhitespace) = previous;
                result.Append(c);
                continue;
            }

            if (c != '(')
            {
                result.Append(c);
                continue;
            }

            if (pattern.AsSpan(i).StartsWith("(?#", StringComparison.Ordinal))
            {
                var end = pattern.IndexOf(')', i + 3);
                if (end < 0)
                    return pattern;
                result.Append(pattern, i, end - i + 1);
                i = end;
                continue;
            }

            if (pattern.AsSpan(i).StartsWith("(?P=", StringComparison.Ordinal))
            {
                var end = pattern.IndexOf(')', i + 4);
                if (end < 0)
                    return pattern;
                result.Append(@"\k<").Append(pattern, i + 4, end - i - 4).Append('>');
                i = end;
                continue;
            }

            if (TryReadRegexOptions(pattern, i, explicitCapture, ignoreWhitespace,
                    out var optionEnd, out var nextExplicit, out var nextWhitespace))
            {
                if (pattern[optionEnd] == ':')
                    scopes.Push((explicitCapture, ignoreWhitespace));
                (explicitCapture, ignoreWhitespace) = (nextExplicit, nextWhitespace);
                result.Append(pattern, i, optionEnd - i + 1);
                i = optionEnd;
                continue;
            }

            scopes.Push((explicitCapture, ignoreWhitespace));
            if (i + 1 >= pattern.Length || pattern[i + 1] != '?')
            {
                if (explicitCapture)
                    result.Append('(');
                else
                {
                    string name;
                    do
                    {
                        name = prefix + (++nextCaptureName).ToString(CultureInfo.InvariantCulture);
                    }
                    while (!reservedNames.Add(name));
                    result.Append("(?<").Append(name).Append('>');
                }
                continue;
            }

            if (pattern.AsSpan(i).StartsWith("(?P<", StringComparison.Ordinal))
            {
                hasNamedCapture = true;
                result.Append("(?<");
                i += 3;
                continue;
            }

            if (i + 3 < pattern.Length &&
                ((pattern[i + 2] == '<' && pattern[i + 3] is not ('=' or '!')) ||
                 pattern[i + 2] == '\''))
            {
                hasNamedCapture = true;
            }

            // A conditional's group name or number is a test, not a capture.
            if (pattern.AsSpan(i).StartsWith("(?(", StringComparison.Ordinal) &&
                i + 3 < pattern.Length && pattern[i + 3] != '?')
            {
                var end = pattern.IndexOf(')', i + 3);
                if (end >= 0)
                {
                    result.Append(pattern, i, end - i + 1);
                    i = end;
                    continue;
                }
            }

            result.Append('(');
        }

        // Avoid changing patterns that have no named captures at all.
        return hasNamedCapture ? result.ToString() : pattern;
    }

    private static bool TryReadRegexOptions(
        string pattern, int start, bool explicitCapture, bool ignoreWhitespace,
        out int end, out bool nextExplicit, out bool nextWhitespace)
    {
        end = start + 2;
        nextExplicit = explicitCapture;
        nextWhitespace = ignoreWhitespace;
        if (start + 2 >= pattern.Length || pattern[start + 1] != '?')
            return false;

        var enabling = true;
        var sawOption = false;
        for (; end < pattern.Length; end++)
        {
            var c = pattern[end];
            if (c == '-' && enabling)
            {
                enabling = false;
                continue;
            }
            if (c is ':' or ')')
                return sawOption;
            if (c is not ('i' or 'm' or 'n' or 's' or 'x'))
                return false;

            sawOption = true;
            if (c == 'n') nextExplicit = enabling;
            if (c == 'x') nextWhitespace = enabling;
        }
        return false;
    }
}
