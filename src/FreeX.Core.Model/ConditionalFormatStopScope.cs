using System.Text;

namespace FreeX.Core.Model;

/// <summary>
/// Excel scopes "Stop If True" to the rules that apply to exactly the same range set (the rules that
/// share one &lt;conditionalFormatting sqref&gt; block): a matching Stop-If-True rule hides the lower-priority
/// rules over the identical range, but a lower-priority rule on a different (sub-, super- or partly
/// overlapping) range still contributes. Measured with Range.DisplayFormat against real Excel.
/// </summary>
public static class ConditionalFormatStopScope
{
    /// <summary>
    /// Returns, for each rule in <paramref name="rules"/> (same order), an id that is equal for rules covering
    /// exactly the same set of ranges.
    /// </summary>
    public static int[] ComputeScopeIds(IReadOnlyList<ConditionalFormat> rules)
    {
        var ids = new int[rules.Count];
        var byKey = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < rules.Count; i++)
        {
            var key = BuildKey(rules[i]);
            if (!byKey.TryGetValue(key, out var id))
            {
                id = byKey.Count;
                byKey[key] = id;
            }

            ids[i] = id;
        }

        return ids;
    }

    private static string BuildKey(ConditionalFormat rule)
    {
        if (rule.AdditionalRanges is not { Count: > 0 })
            return RangeKey(rule.AppliesTo);

        var parts = new List<string>(rule.RangeCount);
        foreach (var range in rule.AllRanges)
            parts.Add(RangeKey(range));
        parts.Sort(StringComparer.Ordinal);
        var builder = new StringBuilder();
        foreach (var part in parts.Distinct(StringComparer.Ordinal))
            builder.Append(part).Append(';');
        return builder.ToString();
    }

    private static string RangeKey(GridRange range) =>
        $"{range.Start.Row},{range.Start.Col},{range.End.Row},{range.End.Col};";
}
