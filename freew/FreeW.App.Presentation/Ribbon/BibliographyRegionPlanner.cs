using FreeW.Core.Model;

namespace FreeW.App.Presentation.Ribbon;

public sealed record BibliographyRegionPlan(
    IReadOnlyList<int> DeleteIndicesDescending,
    int InsertIndex,
    IReadOnlyList<Paragraph> Paragraphs) : IGeneratedReferenceRegionPlan
{
    public BlockContentControl? BlockContentControl { get; init; }
}

public static class BibliographyRegionPlanner
{
    /// <summary>
    /// Finds imported native bibliography results that do not use FreeW's generated styles.
    /// Field identity, rather than paragraph style or adjacency, owns the replacement.
    /// </summary>
    public static IReadOnlyList<BibliographyRegionPlan> BuildNativeRefreshPlans(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var groups = document.Blocks
            .Select((block, index) => (Paragraph: block as Paragraph, Index: index))
            .Where(item => item.Paragraph?.SpanningFieldOwner is { Keyword: "BIBLIOGRAPHY" })
            .GroupBy(item => item.Paragraph!.SpanningFieldOwner!,
                (IEqualityComparer<ComplexField>)ReferenceEqualityComparer.Instance);
        var plans = new List<BibliographyRegionPlan>();
        foreach (var group in groups)
        {
            var owner = group.Key;
            var members = group.ToArray();
            if (owner.IsLocked || members.Any(item => Citations.IsBibliographyStyleId(item.Paragraph!.StyleId)))
                continue;

            var original = members[0].Paragraph!;
            var entries = Citations.BuildBibliography(document, document.BibliographyStyle).Skip(1).ToArray();
            for (var index = 0; index < entries.Length; index++)
            {
                var entry = entries[index];
                var text = entry.PlainText;
                entry.Runs.Clear();
                entry.Runs.Add(new Run(text));
                entry.StyleId = original.StyleId;
                entry.Formatting = original.Formatting;
                entry.BlockContentControl = original.BlockContentControl;
                entry.SpanningFieldOwner = owner;
                entry.SpanningFieldStart = index == 0 ? owner : null;
                entry.EndsSpanningField = index == entries.Length - 1;
            }
            plans.Add(new BibliographyRegionPlan(
                members.Select(item => item.Index).OrderDescending().ToArray(),
                members[0].Index, entries));
        }
        return plans.OrderByDescending(plan => plan.InsertIndex).ToArray();
    }

    public static BibliographyRegionPlan BuildInsertPlan(
        TextDocument document,
        int insertAt,
        CitationStyle? style = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        var resolvedStyle = style ?? document.BibliographyStyle;
        Citations.EnsureStyles(document);

        var paragraphs = BuildBibliographyRegionParagraphs(document, resolvedStyle, out var control);

        return new BibliographyRegionPlan(
            DeleteIndicesDescending: [],
            InsertIndex: Math.Clamp(insertAt, 0, document.Blocks.Count),
            Paragraphs: paragraphs)
        {
            BlockContentControl = control
        };
    }

    public static BibliographyRegionPlan BuildRefreshPlan(
        TextDocument document,
        CitationStyle? style = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        var resolvedStyle = style ?? document.BibliographyStyle;
        Citations.EnsureStyles(document);

        var existingIndices = new List<int>();
        for (var i = 0; i < document.Blocks.Count; i++)
            if (Citations.IsBibliographyParagraph(document.Blocks[i]))
                existingIndices.Add(i);

        var insertAt = existingIndices.Count > 0
            ? existingIndices[0]
            : document.Blocks.Count;

        existingIndices.Reverse();

        var paragraphs = BuildBibliographyRegionParagraphs(document, resolvedStyle, out var control);

        return new BibliographyRegionPlan(
            DeleteIndicesDescending: existingIndices,
            InsertIndex: Math.Clamp(insertAt, 0, document.Blocks.Count),
            Paragraphs: paragraphs)
        {
            BlockContentControl = control
        };
    }

    private static IReadOnlyList<Paragraph> BuildBibliographyRegionParagraphs(
        TextDocument document,
        CitationStyle style,
        out BlockContentControl control)
    {
        control = BlockContentControl.BibliographyRegion();
        var paragraphs = Citations.BuildBibliography(document, style);
        foreach (var paragraph in paragraphs)
            paragraph.BlockContentControl = control;
        return paragraphs;
    }
}
