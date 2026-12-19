namespace FreeW.Core.Model;

/// <summary>Sort an inner table without replacing its containing cell or losing row content.</summary>
public sealed class SortNestedTableRowsCommand(
    int blockIndex, TableParagraphAddress address, int gridColumn, SortKind kind,
    bool ascending, bool caseSensitive, bool hasHeaderRow) : IDocumentCommand
{
    private TableRow[]? _previous;

    public string Label => "Sort Table";

    public bool HasEffect(IDocumentCommandContext context)
    {
        if (!RecursiveTableCellAddress.TryGetTable(context.Document, blockIndex, address, out var table)
            || table.Rows.Count < 2)
            return false;
        return !table.Rows.SequenceEqual(Sorted(table));
    }

    public void Apply(IDocumentCommandContext context)
    {
        if (!HasEffect(context)
            || !RecursiveTableCellAddress.TryGetTable(context.Document, blockIndex, address, out var table))
            return;
        var sorted = Sorted(table);
        _previous = [.. table.Rows];
        table.Rows.Clear();
        table.Rows.AddRange(sorted);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previous is null
            || !RecursiveTableCellAddress.TryGetTable(context.Document, blockIndex, address, out var table))
            return;
        table.Rows.Clear();
        table.Rows.AddRange(_previous);
        _previous = null;
    }

    private IReadOnlyList<TableRow> Sorted(Table table) =>
        ParagraphSort.SortRows(table.Rows, gridColumn, kind, ascending, caseSensitive, hasHeaderRow);
}
