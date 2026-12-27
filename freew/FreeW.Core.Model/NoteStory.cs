namespace FreeW.Core.Model;

/// <summary>Maintains the shared paragraph view and ordered table blocks of a note story.</summary>
public static class NoteStory
{
    public static IReadOnlyList<Block> GetBlocks(IReadOnlyList<Paragraph> content, IReadOnlyList<Block> storyBlocks)
    {
        var tables = storyBlocks.OfType<Table>().ToArray();
        var byParagraph = new Dictionary<Paragraph, (Table Table, Paragraph[] Members)>(ReferenceEqualityComparer.Instance);
        foreach (var table in tables)
        {
            var members = TextDocumentStoryTraversal.EnumerateBlockParagraphs(
                [table], TextDocumentStoryTraversalOptions.IncludeNestedTables).ToArray();
            if (members.Length == 0)
                throw new InvalidOperationException("A note table must contain at least one paragraph.");
            foreach (var member in members)
                if (!byParagraph.TryAdd(member, (table, members)))
                    throw new InvalidOperationException("A note paragraph belongs to multiple tables.");
        }

        var blocks = new List<Block>();
        var emitted = new HashSet<Table>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < content.Count; i++)
        {
            if (!byParagraph.TryGetValue(content[i], out var group))
            {
                blocks.Add(content[i]);
                continue;
            }
            if (!emitted.Add(group.Table) || i + group.Members.Length > content.Count
                || !group.Members.SequenceEqual(content.Skip(i).Take(group.Members.Length), ReferenceEqualityComparer.Instance))
                throw new InvalidOperationException("Note table paragraphs must remain in their cell order in Content.");
            blocks.Add(group.Table);
            i += group.Members.Length - 1;
        }
        if (emitted.Count != tables.Length)
            throw new InvalidOperationException("A note table is missing from Content.");
        return blocks;
    }

    /// <summary>Replaces both views using the same paragraph instances.</summary>
    public static void SetBlocks(List<Paragraph> content, List<Block> storyBlocks, IEnumerable<Block> blocks)
    {
        var materialized = blocks.ToArray();
        var paragraphs = TextDocumentStoryTraversal.EnumerateBlockParagraphs(
            materialized, TextDocumentStoryTraversalOptions.IncludeNestedTables).ToArray();
        content.Clear();
        content.AddRange(paragraphs);
        storyBlocks.Clear();
        if (materialized.Any(block => block is Table))
            storyBlocks.AddRange(materialized);
    }

    public static void Copy(IReadOnlyList<Paragraph> sourceContent, IReadOnlyList<Block> sourceBlocks,
        List<Paragraph> targetContent, List<Block> targetBlocks, Func<Block, Block> clone)
    {
        SetBlocks(targetContent, targetBlocks, GetBlocks(sourceContent, sourceBlocks).Select(clone));
    }
}
