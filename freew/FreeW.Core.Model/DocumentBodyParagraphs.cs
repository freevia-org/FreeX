namespace FreeW.Core.Model;

/// <summary>
/// Enumerates paragraphs in authored main-document order, including nested tables at their
/// cell paragraph offsets, as emitted by <see cref="TextDocumentStoryTraversal.EnumerateCellBlocks"/>.
/// </summary>
internal static class DocumentBodyParagraphs
{
    internal static DocumentParagraphAddress? AddressOf(TextDocument document, Paragraph paragraph)
    {
        foreach (var location in Enumerate(document))
            if (ReferenceEquals(location.Paragraph, paragraph))
                return new DocumentParagraphAddress(location.BlockIndex, location.TableParagraph);
        return null;
    }

    internal static Paragraph? Resolve(TextDocument document, DocumentParagraphAddress address)
    {
        if (address.BlockIndex < 0 || address.BlockIndex >= document.Blocks.Count)
            return null;
        if (address.TableParagraph is not { } current)
            return document.Blocks[address.BlockIndex] as Paragraph;
        if (document.Blocks[address.BlockIndex] is not Table table)
            return null;
        while (true)
        {
            if (current.RowIndex < 0 || current.RowIndex >= table.Rows.Count)
                return null;
            var cells = table.Rows[current.RowIndex].Cells;
            if (current.CellIndex < 0 || current.CellIndex >= cells.Count)
                return null;
            var cell = cells[current.CellIndex];
            if (current.NestedParagraph is not { } child)
                return current.ParagraphIndex >= 0 && current.ParagraphIndex < cell.Paragraphs.Count
                    ? cell.Paragraphs[current.ParagraphIndex] : null;
            if (current.NestedTableIndex is not { } index || index < 0 || index >= cell.NestedTables.Count)
                return null;
            table = cell.NestedTables[index];
            current = child;
        }
    }

    public static IEnumerable<DocumentBodyParagraphLocation> Enumerate(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        for (var blockIndex = 0; blockIndex < document.Blocks.Count; blockIndex++)
        {
            switch (document.Blocks[blockIndex])
            {
                case Paragraph paragraph:
                    yield return new DocumentBodyParagraphLocation(blockIndex, paragraph);
                    break;
                case Table table:
                    foreach (var tableParagraph in EnumerateTableLocations(table))
                    {
                        yield return new DocumentBodyParagraphLocation(
                            blockIndex,
                            tableParagraph.Paragraph,
                            tableParagraph.Address);
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// Every paragraph in <paramref name="table"/> (recursing into nested tables in the same
    /// serialized order as <see cref="Enumerate"/>), paired with its outer-table logical row index --
    /// the same <see cref="TableParagraphAddress.RowIndex"/> a nested-table paragraph's address carries
    /// for its containing row, matching what <see cref="Enumerate"/> reports via
    /// <c>TableParagraph?.RowIndex</c> for a body paragraph in this table.
    /// </summary>
    internal static IEnumerable<(Paragraph Paragraph, int RowIndex)> EnumerateTable(Table table) =>
        EnumerateTableLocations(table).Select(location => (location.Paragraph, location.Address.RowIndex));

    internal static IEnumerable<(Paragraph Paragraph, TableParagraphAddress Address)> EnumerateTableLocations(
        Table table)
    {
        for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
        {
            var row = table.Rows[rowIndex];
            for (var cellIndex = 0; cellIndex < row.Cells.Count; cellIndex++)
            {
                var cell = row.Cells[cellIndex];
                var tablesByOffset = Enumerable.Range(0, cell.NestedTables.Count).ToLookup(index =>
                    index < cell.NestedTableParagraphOffsets.Count
                        ? Math.Clamp(cell.NestedTableParagraphOffsets[index], 0, cell.Paragraphs.Count) : 0);
                for (var paragraphIndex = 0; paragraphIndex <= cell.Paragraphs.Count; paragraphIndex++)
                {
                    foreach (var nestedTableIndex in tablesByOffset[paragraphIndex])
                    {
                        foreach (var nested in EnumerateTableLocations(cell.NestedTables[nestedTableIndex]))
                        {
                            yield return (nested.Paragraph, new TableParagraphAddress(
                                rowIndex, cellIndex, ParagraphIndex: -1, nestedTableIndex, nested.Address));
                        }
                    }
                    if (paragraphIndex < cell.Paragraphs.Count)
                        yield return (cell.Paragraphs[paragraphIndex], new TableParagraphAddress(rowIndex, cellIndex, paragraphIndex));
                }
            }
        }
    }
}

internal readonly record struct DocumentBodyParagraphLocation(
    int BlockIndex,
    Paragraph Paragraph,
    TableParagraphAddress? TableParagraph = null);

internal readonly record struct DocumentParagraphAddress(int BlockIndex, TableParagraphAddress? TableParagraph);
