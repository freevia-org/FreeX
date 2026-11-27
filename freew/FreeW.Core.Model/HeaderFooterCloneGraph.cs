namespace FreeW.Core.Model;

/// <summary>Clones the legacy story graph once, retaining its flat paragraph aliases and order.</summary>
internal static class HeaderFooterCloneGraph
{
    internal static HeaderFooter Clone(HeaderFooter source, Func<Block, Block> cloneBlock)
    {
        var clone = new HeaderFooter();
        var paragraphs = new Dictionary<Paragraph, Paragraph>(ReferenceEqualityComparer.Instance);
        if (source.Table is { } table)
        {
            clone.Table = (Table)cloneBlock(table);
            MapTableParagraphs(table, clone.Table, paragraphs);
        }

        foreach (var paragraph in source.Paragraphs)
        {
            if (!paragraphs.TryGetValue(paragraph, out var paragraphClone))
            {
                paragraphClone = (Paragraph)cloneBlock(paragraph);
                paragraphs.Add(paragraph, paragraphClone);
            }
            // Table cell text has already been cloned/transformed. Reusing that object also avoids
            // evaluating merge rules or interactive prompts again through the compatibility list.
            clone.Paragraphs.Add(paragraphClone);
        }
        return clone;
    }

    private static void MapTableParagraphs(
        Table source,
        Table clone,
        Dictionary<Paragraph, Paragraph> paragraphs)
    {
        foreach (var (sourceRow, clonedRow) in source.Rows.Zip(clone.Rows))
            foreach (var (sourceCell, clonedCell) in sourceRow.Cells.Zip(clonedRow.Cells))
            {
                foreach (var (paragraph, paragraphClone) in sourceCell.Paragraphs.Zip(clonedCell.Paragraphs))
                    paragraphs.Add(paragraph, paragraphClone);
                foreach (var (nested, nestedClone) in sourceCell.NestedTables.Zip(clonedCell.NestedTables))
                    MapTableParagraphs(nested, nestedClone, paragraphs);
            }
    }
}
