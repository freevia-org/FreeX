using System.Text;
using System.Text.RegularExpressions;

namespace FreeP.App.Compositor;

public interface IPresentationSpellingProvider
{
    // Null means that no dictionary is available for this language.
    bool? Check(string word, string? language);
    IReadOnlyList<string> Suggest(string word, string? language);
}

public sealed record PresentationProofingLanguageSpan(int Start, int Length, string? Language, bool NoProof);

/// <summary>Offline English dictionaries from the pinned ESDB release.</summary>
public sealed class PresentationSpellingProvider : IPresentationSpellingProvider
{
    public static PresentationSpellingProvider Default { get; } = new();

    private const int SuggestionCacheCapacity = 256;
    private readonly Lazy<HashSet<string>> _us = new(() => Load("en_US"));
    private readonly Lazy<HashSet<string>> _gb = new(() => Load("en_GB-ise"));
    private readonly object _cacheLock = new();
    private readonly Dictionary<(HashSet<string> Dictionary, string Word), Lazy<IReadOnlyList<string>>> _suggestions = new();
    private readonly Queue<(HashSet<string> Dictionary, string Word)> _insertionOrder = new();

    public bool? Check(string word, string? language) =>
        GetDictionary(language) is { } dictionary ? dictionary.Contains(Normalize(word)) : null;

    public IReadOnlyList<string> Suggest(string word, string? language)
    {
        var dictionary = GetDictionary(language);
        var value = Normalize(word);
        if (dictionary is null || value.Length is < 2 or > 32 || dictionary.Contains(value))
            return [];

        Lazy<IReadOnlyList<string>> result;
        lock (_cacheLock)
        {
            var key = (dictionary, value);
            if (!_suggestions.TryGetValue(key, out result!))
            {
                if (_suggestions.Count == SuggestionCacheCapacity)
                    _suggestions.Remove(_insertionOrder.Dequeue());
                result = new Lazy<IReadOnlyList<string>>(() => BuildSuggestions(dictionary, value));
                _suggestions.Add(key, result);
                _insertionOrder.Enqueue(key);
            }
        }
        return result.Value;
    }

    private static IReadOnlyList<string> BuildSuggestions(HashSet<string> dictionary, string value)
    {
        var candidates = new Dictionary<string, int>(StringComparer.Ordinal);
        void Add(string candidate, int cost)
        {
            if (dictionary.Contains(candidate) &&
                (!candidates.TryGetValue(candidate, out var previous) || cost < previous))
                candidates[candidate] = cost;
        }

        // Generate one-edit candidates, including transpositions and word splits.
        for (int i = 0; i <= value.Length; i++)
        {
            if (i > 0 && i < value.Length)
            {
                var left = value[..i];
                var right = value[i..];
                if (dictionary.Contains(left) && dictionary.Contains(right))
                    candidates[left + " " + right] =
                        left is "a" or "i" || right is "a" or "i" ? 1 : 3;
            }
            if (i < value.Length)
                Add(value.Remove(i, 1), 3);
            if (i + 1 < value.Length)
                Add(value[..i] + value[i + 1] + value[i] + value[(i + 2)..], i == 0 ? 2 : 1);
            for (char c = 'a'; c <= 'z'; c++)
            {
                Add(value.Insert(i, c.ToString()), 2);
                if (i < value.Length && value[i] != c)
                    Add(value[..i] + c + value[(i + 1)..], 3);
            }
        }
        // Search farther only when no single-word edit was found.
        if (!candidates.Keys.Any(candidate => !candidate.Contains(' ')))
        {
            foreach (var candidate in dictionary)
            {
                if (Math.Abs(candidate.Length - value.Length) > 2 || candidate.Length > 34)
                    continue;
                var distance = BoundedDistance(value, candidate);
                if (distance <= 2)
                    Add(candidate, 3 + distance);
            }
        }
        return candidates.OrderBy(pair => pair.Value).ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Take(5).Select(pair => pair.Key).ToArray();
    }

    private static int BoundedDistance(string source, string target)
    {
        Span<int> previous = stackalloc int[target.Length + 1];
        Span<int> current = stackalloc int[target.Length + 1];
        for (int j = 0; j <= target.Length; j++)
            previous[j] = j;
        for (int i = 1; i <= source.Length; i++)
        {
            current[0] = i;
            int minimum = i;
            for (int j = 1; j <= target.Length; j++)
            {
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1),
                    previous[j - 1] + (source[i - 1] == target[j - 1] ? 0 : 1));
                minimum = Math.Min(minimum, current[j]);
            }
            if (minimum > 2)
                return minimum;
            var swap = previous;
            previous = current;
            current = swap;
        }
        return previous[target.Length];
    }

    private HashSet<string>? GetDictionary(string? language)
    {
        var tag = string.IsNullOrWhiteSpace(language) ? "en-US" : language.Trim().Replace('_', '-');
        return tag.Equals("en-US", StringComparison.OrdinalIgnoreCase) || tag.Equals("en", StringComparison.OrdinalIgnoreCase)
            ? _us.Value
            : tag.Equals("en-GB", StringComparison.OrdinalIgnoreCase) ? _gb.Value : null;
    }

    private static string Normalize(string word) =>
        word.Replace('\u2019', '\'').Normalize(NormalizationForm.FormC).ToLowerInvariant();

    private static HashSet<string> Load(string name)
    {
        using var stream = typeof(PresentationSpellingProvider).Assembly
            .GetManifestResourceStream("FreeP.Spelling." + name + ".txt")
            ?? throw new InvalidOperationException("Missing spelling dictionary: " + name);
        using var reader = new StreamReader(stream, Encoding.UTF8, true);
        var words = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
            if (line.Length > 0)
                words.Add(Normalize(line.Trim()));
        return words;
    }
}

internal static class PresentationProofingTokenizer
{
    // Consume URLs and email addresses as whole tokens so their components are not checked.
    private static readonly Regex Tokens = new(
        @"(?:https?://|www\.|mailto:)\S+|[\p{L}\p{M}\p{Nd}._%+-]+@[\p{L}\p{Nd}.-]+|[\p{L}\p{M}\p{Nd}]+(?:['\u2019][\p{L}\p{M}\p{Nd}]+)*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static IEnumerable<(int Start, int Length, string Text)> Words(string text)
    {
        foreach (Match match in Tokens.Matches(text))
        {
            var value = match.Value;
            if (value.Contains('@') || value.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) || value.Contains("://", StringComparison.Ordinal) ||
                value.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ||
                value.Any(char.IsDigit) || !value.Any(char.IsLetter))
                continue;
            yield return (match.Index, match.Length, value);
        }
    }
}
