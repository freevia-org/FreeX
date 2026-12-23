namespace FreeW.Core.Model;

/// <summary>Options belonging to one source in a native CITATION field.</summary>
public sealed record CitationFieldOptions(
    string Tag,
    string Pages = "",
    string Prefix = "",
    string Suffix = "",
    bool SuppressAuthor = false,
    bool SuppressYear = false,
    bool SuppressTitle = false,
    string Volume = "");

/// <summary>Edits supported citation switches without rewriting other sources or field switches.</summary>
public static class CitationFieldEditing
{
    private sealed record Entry(CitationFieldOptions Options, int TagEnd, List<(int Start, int Length)> Switches);

    public static bool TryRead(ComplexField field, out IReadOnlyList<CitationFieldOptions> options)
    {
        var entries = Parse(field);
        options = entries?.Select(entry => entry.Options).ToArray() ?? [];
        return entries is not null;
    }

    public static bool TryUpdate(ComplexField field, int sourceIndex, CitationFieldOptions options, out ComplexField updated)
    {
        ArgumentNullException.ThrowIfNull(options);
        updated = field;
        var entries = Parse(field);
        if (entries is null || sourceIndex < 0 || sourceIndex >= entries.Count)
            return false;

        var entry = entries[sourceIndex];
        if (!string.Equals(entry.Options.Tag, options.Tag, StringComparison.Ordinal))
            return false;
        if (entry.Options == options)
            return true;

        var instruction = field.Instruction;
        foreach (var span in entry.Switches.OrderByDescending(span => span.Start))
            instruction = instruction.Remove(span.Start, span.Length);

        var switches = new List<string>();
        if (options.Pages.Length > 0) switches.Add(@"\p " + Quote(options.Pages));
        if (options.Volume.Length > 0) switches.Add(@"\v " + Quote(options.Volume));
        if (options.Prefix.Length > 0) switches.Add(@"\f " + Quote(options.Prefix));
        if (options.Suffix.Length > 0) switches.Add(@"\s " + Quote(options.Suffix));
        if (options.SuppressAuthor) switches.Add(@"\n");
        if (options.SuppressYear) switches.Add(@"\y");
        if (options.SuppressTitle) switches.Add(@"\t");
        if (switches.Count > 0)
            instruction = instruction.Insert(entry.TagEnd, " " + string.Join(" ", switches));
        updated = field with { Instruction = instruction };
        return true;
    }

    private static List<Entry>? Parse(ComplexField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (field.Keyword != "CITATION" || field.IsLocked || field.NestedFields is { Count: > 0 })
            return null;

        var tokens = ComplexFieldEngine.TokenizeWithSpans(field.Instruction).ToArray();
        var entries = new List<Entry>();
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (!token.Value.StartsWith('\\'))
            {
                if (entries.Count != 0 || string.IsNullOrWhiteSpace(token.Value))
                    return null;
                entries.Add(new Entry(new CitationFieldOptions(token.Value), token.Start + token.Length, []));
                continue;
            }

            if (token.Value.Length != 2)
            {
                if (entries.Count == 0 || !token.Value.StartsWith(@"\v", StringComparison.OrdinalIgnoreCase))
                    return null;
                var attached = entries[^1];
                entries[^1] = attached with { Options = attached.Options with { Volume = token.Value[2..] } };
                attached.Switches.Add((token.Start, token.Length));
                continue;
            }
            var kind = char.ToLowerInvariant(token.Value[1]);
            if (kind is 'l' or '*')
            {
                if (++i >= tokens.Length || tokens[i].Value.StartsWith('\\')
                    || (kind == '*' && !tokens[i].Value.Equals("MERGEFORMAT", StringComparison.OrdinalIgnoreCase)
                        && !tokens[i].Value.Equals("CHARFORMAT", StringComparison.OrdinalIgnoreCase)))
                    return null;
                continue;
            }
            if (entries.Count == 0)
                return null;
            if (kind is 'n' or 'y' or 't')
            {
                var entry = entries[^1];
                entries[^1] = entry with { Options = kind switch
                {
                    'n' => entry.Options with { SuppressAuthor = true },
                    'y' => entry.Options with { SuppressYear = true },
                    _ => entry.Options with { SuppressTitle = true }
                }};
                entry.Switches.Add((token.Start, token.Length));
                continue;
            }
            if (kind is not ('m' or 'p' or 'f' or 's' or 'v') || ++i >= tokens.Length
                || tokens[i].Value.StartsWith('\\'))
                return null;
            var value = tokens[i];
            if (kind == 'm')
            {
                if (string.IsNullOrWhiteSpace(value.Value))
                    return null;
                entries.Add(new Entry(new CitationFieldOptions(value.Value), value.Start + value.Length, []));
                continue;
            }
            var current = entries[^1];
            entries[^1] = current with { Options = kind switch
            {
                'p' => current.Options with { Pages = value.Value },
                'v' => current.Options with { Volume = value.Value },
                'f' => current.Options with { Prefix = value.Value },
                _ => current.Options with { Suffix = value.Value }
            }};
            current.Switches.Add((token.Start, value.Start + value.Length - token.Start));
        }
        return entries.Count == 0 ? null : entries;
    }

    private static string Quote(string value) =>
        "\"" + value.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
