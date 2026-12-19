namespace FreeW.Core.Model;

/// <summary>Split an inner table before the caret row, with a paragraph between the two tables.</summary>
public sealed class SplitNestedTableCommand(int blockIndex, TableParagraphAddress address) : IDocumentCommand
{
    private Table[]? _tables;
    private int[]? _offsets;
    private Paragraph[]? _paragraphs;

    public string Label => "Split Table";
    public TableParagraphAddress? ResultAddress { get; private set; }

    public bool HasEffect(IDocumentCommandContext context)
    {
        if (!NestedTableContainer.TryGet(context.Document, blockIndex, address, out var cell, out var index)
            || index < 0 || index >= cell.NestedTables.Count)
            return false;
        var leaf = address;
        while (leaf.NestedParagraph is { } child) leaf = child;
        return leaf.RowIndex > 0 && leaf.RowIndex < cell.NestedTables[index].Rows.Count;
    }

    public void Apply(IDocumentCommandContext context)
    {
        if (_tables is not null || !HasEffect(context)
            || !NestedTableContainer.TryGet(context.Document, blockIndex, address, out var cell, out var index))
            return;
        var leaf = address;
        while (leaf.NestedParagraph is { } child) leaf = child;
        if (!TableLayoutOperations.TryBuildSplitReplacement(cell.NestedTables[index], leaf.RowIndex, out var replacement)
            || replacement is not [Table top, Paragraph separator, Table bottom])
            return;

        _tables = [.. cell.NestedTables];
        _offsets = [.. cell.NestedTableParagraphOffsets];
        _paragraphs = [.. cell.Paragraphs];
        int OffsetAt(int i) => Math.Clamp(i < _offsets.Length ? _offsets[i] : 0, 0, _paragraphs.Length);
        var offset = OffsetAt(index);
        cell.Paragraphs.Insert(offset, separator);
        cell.NestedTables[index] = top;
        cell.NestedTables.Insert(index + 1, bottom);
        cell.NestedTableParagraphOffsets.Clear();
        for (var i = 0; i < _tables.Length; i++)
        {
            var position = OffsetAt(i);
            if (i == index)
            {
                cell.NestedTableParagraphOffsets.Add(position);
                cell.NestedTableParagraphOffsets.Add(position + 1);
            }
            else
            {
                if (position > offset || (position == offset && i > index)) position++;
                cell.NestedTableParagraphOffsets.Add(position);
            }
        }
        ResultAddress = BottomAddress(address);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_tables is null || _offsets is null || _paragraphs is null
            || !NestedTableContainer.TryGet(context.Document, blockIndex, address, out var cell, out _))
            return;
        cell.NestedTables.Clear();
        cell.NestedTables.AddRange(_tables);
        cell.NestedTableParagraphOffsets.Clear();
        cell.NestedTableParagraphOffsets.AddRange(_offsets);
        cell.Paragraphs.Clear();
        cell.Paragraphs.AddRange(_paragraphs);
        _tables = null;
        _offsets = null;
        _paragraphs = null;
        ResultAddress = null;
    }

    private static TableParagraphAddress BottomAddress(TableParagraphAddress current) =>
        current.NestedParagraph?.NestedParagraph is not null
            ? current with { NestedParagraph = BottomAddress(current.NestedParagraph) }
            : current with { NestedTableIndex = current.NestedTableIndex + 1,
                NestedParagraph = current.NestedParagraph! with { RowIndex = 0 } };
}
