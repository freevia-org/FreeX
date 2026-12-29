namespace FreeW.Core.Model;

/// <summary>Finds the immediate table grid owning a real field run, in any modeled table story.</summary>
internal static class TableFieldFormulaContext
{
    internal static bool TryFind(TextDocument document, Run owner, out Table table, out int row, out int column)
    {
        table = null!;
        row = column = -1;
        var seen = new HashSet<Table>(ReferenceEqualityComparer.Instance);
        foreach (var root in StoryTables(document))
        {
            foreach (var candidate in Tables(root, seen))
            {
                for (var r = 0; r < candidate.Rows.Count; r++)
                {
                    foreach (var cell in TableGridProjection.ProjectRow(candidate.Rows[r]))
                    {
                        if (!cell.Cell.Paragraphs.Any(p => p.Runs.Any(run => ReferenceEquals(run, owner))))
                            continue;
                        if (row >= 0)
                            return false; // A shared run has no unambiguous owning grid.
                        table = candidate;
                        row = r;
                        column = cell.StartColumn;
                    }
                }
            }
        }
        return row >= 0;
    }

    private static IEnumerable<Table> StoryTables(TextDocument document)
    {
        foreach (var table in document.Blocks.OfType<Table>())
            yield return table;
        foreach (var table in document.Footnotes.Values.SelectMany(note => note.StoryBlocks.OfType<Table>())
                     .Concat(document.Endnotes.Values.SelectMany(note => note.StoryBlocks.OfType<Table>())))
            yield return table;
        foreach (var section in document.Sections)
        {
            var headers = section.HeadersFooters;
            foreach (var header in new[] { headers.Header, headers.Footer, headers.EvenHeader,
                         headers.EvenFooter, headers.FirstHeader, headers.FirstFooter })
                if (header?.Table is { } table)
                    yield return table;
        }
    }

    private static IEnumerable<Table> Tables(Table table, HashSet<Table> seen)
    {
        if (!seen.Add(table))
            yield break;
        yield return table;
        foreach (var row in table.Rows)
            foreach (var cell in row.Cells)
                foreach (var nested in cell.NestedTables)
                    foreach (var child in Tables(nested, seen))
                        yield return child;
    }
}
