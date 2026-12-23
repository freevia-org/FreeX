using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Formula;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Rendering;

/// <summary>Maps text-format placeholders to the original character styles.</summary>
public static class FormattedRichTextRuns
{
    public static IReadOnlyList<ResolvedCellTextRun>? Resolve(
        string displayText, string? numberFormat, IReadOnlyList<ResolvedCellTextRun>? runs)
    {
        if (runs is null or { Count: 0 })
            return null;

        var source = string.Concat(runs.Select(run => run.Text));
        if (source == displayText)
            return runs;
        if (string.IsNullOrEmpty(numberFormat) ||
            NumberFormatter.Format(new TextValue(source), numberFormat) != displayText)
            return null;

        // Ask the number formatter to expose the placeholders using a marker absent
        // from the format. This also handles quoted and escaped literal @ characters.
        var marker = "\u0001";
        while (numberFormat.Contains(marker, StringComparison.Ordinal))
            marker += "\u0001";
        var template = NumberFormatter.Format(new TextValue(marker), numberFormat);
        var literals = template.Split(marker, StringSplitOptions.None);
        if (literals.Length < 2 || string.Join(source, literals) != displayText)
            return null;

        var result = new List<ResolvedCellTextRun>();
        for (var index = 0; index < literals.Length; index++)
        {
            if (literals[index].Length > 0)
                result.Add((index == 0 ? runs[0] : runs[^1]) with { Text = literals[index] });
            if (index < literals.Length - 1)
                result.AddRange(runs);
        }
        return result;
    }
}
