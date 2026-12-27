namespace FreeW.Core.Model;

/// <summary>Locates formula runs in their owning table's logical grid.</summary>
public static class TableFormulaStories
{
    public static IEnumerable<(Run Run, Table Table, int Row, int Column)> Enumerate(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var seen = new HashSet<Table>(ReferenceEqualityComparer.Instance);

        IEnumerable<(Run, Table, int, int)> Walk(Table table)
        {
            if (!seen.Add(table)) yield break;
            for (var row = 0; row < table.Rows.Count; row++)
            {
                foreach (var cell in TableGridProjection.ProjectRow(table.Rows[row]))
                {
                    foreach (var run in cell.Cell.Paragraphs.SelectMany(paragraph => paragraph.Runs))
                        if (run.TableFormula is not null)
                            yield return (run, table, row, cell.StartColumn);
                    foreach (var nested in cell.Cell.NestedTables)
                        foreach (var item in Walk(nested)) yield return item;
                }
            }
        }

        var tables = document.Blocks.OfType<Table>()
            .Concat(document.Footnotes.Values.SelectMany(note => note.StoryBlocks.OfType<Table>()))
            .Concat(document.Endnotes.Values.SelectMany(note => note.StoryBlocks.OfType<Table>()));
        foreach (var table in tables)
            foreach (var item in Walk(table)) yield return item;

        foreach (var section in document.Sections)
        {
            var headers = section.HeadersFooters;
            foreach (var header in new[] { headers.Header, headers.Footer, headers.EvenHeader,
                         headers.EvenFooter, headers.FirstHeader, headers.FirstFooter })
                if (header?.Table is { } table)
                    foreach (var item in Walk(table)) yield return item;
        }
    }
}
