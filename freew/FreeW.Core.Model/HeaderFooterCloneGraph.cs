namespace FreeW.Core.Model;

/// <summary>Clones each story graph once, retaining its ownership mode and paragraph aliases.</summary>
internal static class HeaderFooterCloneGraph
{
    internal static HeaderFooter Clone(HeaderFooter source, Func<Block, Block> cloneBlock)
    {
        if (source.OriginalSource is { } original)
        {
            source.EnsurePreservedSourceProjectionUnchanged();
            return HeaderFooter.FromPreservedSource(original.Duplicate());
        }
        if (source.HasOrderedBlocks)
        {
            source.EnsureValidStructure();
            var roots = source.OrderedBlocks!.Select(cloneBlock).ToArray();
            CloneWrapperGroups(roots);
            return HeaderFooter.FromOrderedBlocks(roots);
        }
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

    private static void CloneWrapperGroups(IEnumerable<Block> roots)
    {
        var controls = new Dictionary<BlockContentControl, BlockContentControl>(ReferenceEqualityComparer.Instance);
        var custom = new Dictionary<BlockCustomXml, BlockCustomXml>(ReferenceEqualityComparer.Instance);
        foreach (var block in Walk(roots))
        {
            if (block.BlockContentControl is { } control)
            {
                if (!controls.TryGetValue(control, out var clone)) controls.Add(control, clone = control with { });
                block.BlockContentControl = clone;
            }
            if (block.BlockCustomXml is { } xml)
            {
                if (!custom.TryGetValue(xml, out var clone)) custom.Add(xml, clone = xml with { });
                block.BlockCustomXml = clone;
            }
        }
        static IEnumerable<Block> Walk(IEnumerable<Block> blocks)
        {
            foreach (var block in blocks)
            {
                yield return block;
                if (block is not Table table) continue;
                foreach (var cell in table.Rows.SelectMany(row => row.Cells))
                {
                    foreach (var paragraph in cell.Paragraphs) yield return paragraph;
                    foreach (var nested in Walk(cell.NestedTables)) yield return nested;
                }
            }
        }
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
