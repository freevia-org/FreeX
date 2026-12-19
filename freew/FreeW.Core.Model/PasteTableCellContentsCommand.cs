namespace FreeW.Core.Model;

/// <summary>Replaces cell contents without changing the destination table's grid or cell properties.</summary>
public sealed class PasteTableCellContentsCommand(
    int blockIndex, IReadOnlyList<(int Row, int CellIndex, TableCell Destination, TableCell Source)> targets)
    : IDocumentCommand
{
    private readonly List<(Paragraph[] Paragraphs, Table[] Tables, int[] Offsets)> _previous = [];

    public string Label => "Paste table cells";

    public bool HasEffect(IDocumentCommandContext context) => TryGetTable(context, out _);

    private bool TryGetTable(IDocumentCommandContext context, out Table? table)
    {
        table = blockIndex >= 0 && blockIndex < context.Document.Blocks.Count
            ? context.Document.Blocks[blockIndex] as Table : null;
        if (table is null || targets.Count == 0) return false;
        foreach (var target in targets)
            if (target.Row < 0 || target.Row >= table.Rows.Count
                || target.CellIndex < 0 || target.CellIndex >= table.Rows[target.Row].Cells.Count
                || !ReferenceEquals(table.Rows[target.Row].Cells[target.CellIndex], target.Destination))
                return false;
        return true;
    }

    public void Apply(IDocumentCommandContext context)
    {
        if (!TryGetTable(context, out _)) return;
        _previous.Clear();
        foreach (var (_, _, destination, source) in targets)
        {
            _previous.Add(([.. destination.Paragraphs], [.. destination.NestedTables],
                [.. destination.NestedTableParagraphOffsets]));
            destination.Paragraphs.Clear();
            destination.Paragraphs.AddRange(source.Paragraphs);
            if (destination.Paragraphs.Count == 0) destination.Paragraphs.Add(new Paragraph());
            destination.NestedTables.Clear();
            destination.NestedTables.AddRange(source.NestedTables);
            destination.NestedTableParagraphOffsets.Clear();
            destination.NestedTableParagraphOffsets.AddRange(source.NestedTableParagraphOffsets);
        }
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previous.Count != targets.Count || !TryGetTable(context, out _)) return;
        for (var i = 0; i < targets.Count; i++)
        {
            var destination = targets[i].Destination;
            var previous = _previous[i];
            destination.Paragraphs.Clear();
            destination.Paragraphs.AddRange(previous.Paragraphs);
            destination.NestedTables.Clear();
            destination.NestedTables.AddRange(previous.Tables);
            destination.NestedTableParagraphOffsets.Clear();
            destination.NestedTableParagraphOffsets.AddRange(previous.Offsets);
        }
        _previous.Clear();
    }
}
