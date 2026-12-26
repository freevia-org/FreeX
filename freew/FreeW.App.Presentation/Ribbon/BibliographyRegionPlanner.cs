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
            if (members.Any(item => Citations.IsBibliographyStyleId(item.Paragraph!.StyleId))
                || !Citations.TryBuildBibliographyField(document, owner, out var fieldParagraphs))
                continue;

            var original = members[0].Paragraph!;
            var entries = fieldParagraphs.Skip(1).ToArray();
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

        var owner = existingIndices.AsEnumerable().Reverse()
            .Select(index => (document.Blocks[index] as Paragraph)?.SpanningFieldOwner)
            .FirstOrDefault(field => field is { Keyword: "BIBLIOGRAPHY" });
        if (owner is not null && !Citations.TryBuildBibliographyField(document, owner, out _, resolvedStyle))
            return new BibliographyRegionPlan([], insertAt, []);

        var paragraphs = BuildBibliographyRegionParagraphs(document, resolvedStyle, out var control, owner);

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
        out BlockContentControl control,
        ComplexField? owner = null)
    {
        control = BlockContentControl.BibliographyRegion();
        IReadOnlyList<Paragraph> paragraphs;
        if (owner is not null && Citations.TryBuildBibliographyField(document, owner, out var selected, style))
        {
            paragraphs = selected;
            for (var index = 1; index < paragraphs.Count; index++)
            {
                var paragraph = paragraphs[index];
                if (paragraph.SpanningFieldOwner is null)
                {
                    if (paragraph.Runs.Count == 1 && paragraph.Runs[0].ComplexField is not null)
                        paragraph.Runs[0].ComplexField = owner;
                    continue;
                }
                paragraph.SpanningFieldOwner = owner;
                paragraph.SpanningFieldStart = index == 1 ? owner : null;
            }
        }
        else
            paragraphs = Citations.BuildBibliography(document, style);
        foreach (var paragraph in paragraphs)
            paragraph.BlockContentControl = control;
        return paragraphs;
    }
}
