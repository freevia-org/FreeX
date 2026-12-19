namespace FreeW.Core.Model;

/// <summary>Replace an inner table with row paragraphs in its containing cell.</summary>
public sealed class ConvertNestedTableToTextCommand(int blockIndex, TableParagraphAddress address, char delimiter)
    : IDocumentCommand
{
    private Paragraph[]? _paragraphs;
    private Table[]? _tables;
    private int[]? _offsets;

    public string Label => "Convert Table to Text";
    public TableParagraphAddress? ResultAddress { get; private set; }

    public bool HasEffect(IDocumentCommandContext context) =>
        NestedTableContainer.TryGet(context.Document, blockIndex, address, out var cell, out var index)
        && index >= 0 && index < cell.NestedTables.Count && cell.NestedTables[index].Rows.Count > 0;

    public void Apply(IDocumentCommandContext context)
    {
        if (_paragraphs is not null || !NestedTableContainer.TryGet(context.Document, blockIndex, address, out var cell, out var index)
            || index < 0 || index >= cell.NestedTables.Count || cell.NestedTables[index].Rows.Count == 0)
            return;

        var converted = TextTableConvert.TableToText(cell.NestedTables[index], delimiter);
        _paragraphs = [.. cell.Paragraphs];
        _tables = [.. cell.NestedTables];
        _offsets = [.. cell.NestedTableParagraphOffsets];
        var offset = OffsetAt(index);
        cell.Paragraphs.InsertRange(offset, converted);
        cell.NestedTables.RemoveAt(index);
        cell.NestedTableParagraphOffsets.Clear();
        for (var i = 0; i < _tables.Length; i++)
        {
            if (i == index) continue;
            var position = OffsetAt(i);
            if (position > offset || (position == offset && i > index)) position += converted.Count;
            cell.NestedTableParagraphOffsets.Add(position);
        }
        ResultAddress = NestedTableContainer.ParentAddress(address, offset);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_paragraphs is null || _tables is null || _offsets is null
            || !NestedTableContainer.TryGet(context.Document, blockIndex, address, out var cell, out _))
            return;
        cell.Paragraphs.Clear();
        cell.Paragraphs.AddRange(_paragraphs);
        cell.NestedTables.Clear();
        cell.NestedTables.AddRange(_tables);
        cell.NestedTableParagraphOffsets.Clear();
        cell.NestedTableParagraphOffsets.AddRange(_offsets);
        _paragraphs = null;
        _tables = null;
        _offsets = null;
        ResultAddress = null;
    }

    private int OffsetAt(int index) => Math.Clamp(index < _offsets!.Length ? _offsets[index] : 0, 0, _paragraphs!.Length);

}

internal static class NestedTableContainer
{
    internal static bool TryGet(TextDocument document, int blockIndex, TableParagraphAddress address, out TableCell cell, out int index)
    {
        cell = null!;
        index = -1;
        if (address is null || blockIndex < 0 || blockIndex >= document.Blocks.Count || document.Blocks[blockIndex] is not Table table)
            return false;
        var current = address;
        while (current.NestedParagraph is { } child && current.NestedTableIndex is { } nested)
        {
            if (current.RowIndex < 0 || current.RowIndex >= table.Rows.Count || current.CellIndex < 0
                || current.CellIndex >= table.Rows[current.RowIndex].Cells.Count)
                return false;
            cell = table.Rows[current.RowIndex].Cells[current.CellIndex];
            if (child.NestedParagraph is null && child.NestedTableIndex is null)
            {
                if (nested < 0) return false;
                index = nested;
                return true;
            }
            if (nested < 0 || nested >= cell.NestedTables.Count) return false;
            table = cell.NestedTables[nested];
            current = child;
        }
        return false;
    }

    internal static TableParagraphAddress ParentAddress(TableParagraphAddress current, int offset) =>
        current.NestedParagraph?.NestedParagraph is not null
            ? current with { NestedParagraph = ParentAddress(current.NestedParagraph, offset) }
            : current with { ParagraphIndex = offset, NestedTableIndex = null, NestedParagraph = null };
}
