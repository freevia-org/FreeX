namespace FreeW.Core.Model;

/// <summary>A copied, declarative structural splice. No user callback runs while the story is mutated.</summary>
public sealed class HeaderFooterEditRequest
{
    internal enum TargetKind { Blocks, Rows, Cells }
    internal HeaderFooterEditRequest(HeaderFooter story, object owner, TargetKind kind, int start, int count,
        long generation, object[] replacement, object address)
    { Story = story; Owner = owner; Kind = kind; Start = start; Count = count; Generation = generation; Replacement = replacement; Address = address; }
    internal HeaderFooter Story { get; }
    internal object Owner { get; }
    internal TargetKind Kind { get; }
    internal int Start { get; }
    internal int Count { get; }
    internal long Generation { get; }
    internal object[] Replacement { get; }
    internal object Address { get; }

    public static HeaderFooterEditRequest Splice(HeaderFooterBlockRange range, IReadOnlyList<Block> replacement)
    {
        ArgumentNullException.ThrowIfNull(range); ArgumentNullException.ThrowIfNull(replacement);
        return new(range.Container.Story, (object?)range.Container.Cell ?? range.Container.Story, TargetKind.Blocks,
            range.Start, range.Count, range.Generation, replacement.Cast<object>().ToArray(), range.Container);
    }
}

/// <summary>A prepared edit is valid only in the structure generation in which it was planned.</summary>
public sealed class HeaderFooterEdit
{
    internal HeaderFooterEdit(HeaderFooter story, HeaderFooterStoryStructure before, HeaderFooterStoryStructure after, long generation)
    { Story = story; Before = before; After = after; Generation = generation; }
    public HeaderFooter Story { get; }
    public bool HasChanges => !Before.SameStructure(After);
    internal HeaderFooterStoryStructure Before { get; }
    internal HeaderFooterStoryStructure After { get; }
    internal long Generation { get; }
    private bool _applied;
    public HeaderFooterEditReceipt Apply()
    {
        if (_applied) throw HeaderFooterStoryStructure.Error("StalePlan", "The prepared edit has already been applied.");
        Story.ApplyPrepared(this); _applied = true;
        return new(Story, Before, After);
    }
}

/// <summary>Restores exact node/list membership, not cloned replacements. Redo never reruns a factory.</summary>
public sealed class HeaderFooterEditReceipt
{
    internal HeaderFooterEditReceipt(HeaderFooter story, HeaderFooterStoryStructure before, HeaderFooterStoryStructure after)
    { Story = story; _before = before; _after = after; }
    public HeaderFooter Story { get; }
    private readonly HeaderFooterStoryStructure _before;
    private readonly HeaderFooterStoryStructure _after;
    private bool _applied = true;
    public void Undo()
    {
        if (!_applied) throw HeaderFooterStoryStructure.Error("ReceiptState", "The edit is already undone.");
        Story.RestoreStructure(_after, _before); _applied = false;
    }
    public void Redo()
    {
        if (_applied) throw HeaderFooterStoryStructure.Error("ReceiptState", "The edit is already applied.");
        Story.RestoreStructure(_before, _after); _applied = true;
    }
}

public sealed partial class HeaderFooter
{
    public HeaderFooterEdit PrepareSplice(HeaderFooterBlockRange range, IReadOnlyList<Block> replacement) =>
        PrepareBatch([HeaderFooterEditRequest.Splice(range, replacement)]);

    public HeaderFooterEdit PrepareParagraphSplice(HeaderFooterParagraphAddress start, int removeCount,
        IReadOnlyList<Paragraph> replacement)
    {
        ArgumentNullException.ThrowIfNull(start); ArgumentNullException.ThrowIfNull(replacement);
        var structure = OrderedStructure();
        if (!TryGetFlatIndex(start, out _)) throw HeaderFooterStoryStructure.Error("StaleAddress", "The paragraph address is stale or foreign.");
        var blocks = structure.Content(start.Container);
        var index = HeaderFooterStoryStructure.IndexOfReference(blocks, (Block)start.Paragraph);
        if (!ParagraphSegment(blocks, index, removeCount))
            throw HeaderFooterStoryStructure.Error("ContainerBoundary", "Paragraph edits cannot cross a table, cell or wrapper boundary.");
        return PrepareSplice(Range(start.Container, index, removeCount), replacement);
    }

    public HeaderFooterEditRequest RowsRequest(HeaderFooterTableAddress table, int start, int count, IReadOnlyList<TableRow> replacement)
    {
        ArgumentNullException.ThrowIfNull(table); ArgumentNullException.ThrowIfNull(replacement);
        var structure = OrderedStructure();
        ValidateTableAddress(structure, table);
        ValidateRange(start, count, structure.Rows[table.Table].Length);
        return new(this, table.Table, HeaderFooterEditRequest.TargetKind.Rows, start, count, _structureGeneration,
            replacement.Cast<object>().ToArray(), table);
    }

    public HeaderFooterEditRequest CellsRequest(HeaderFooterRowAddress row, int start, int count, IReadOnlyList<TableCell> replacement)
    {
        ArgumentNullException.ThrowIfNull(row); ArgumentNullException.ThrowIfNull(replacement);
        var structure = OrderedStructure(); ValidateTableAddress(structure, row.Table);
        if (!structure.Rows[row.Table.Table].Any(candidate => ReferenceEquals(candidate, row.Row)))
            throw HeaderFooterStoryStructure.Error("StaleAddress", "The row no longer belongs to this table.");
        ValidateRange(start, count, structure.RowCells[row.Row].Length);
        return new(this, row.Row, HeaderFooterEditRequest.TargetKind.Cells, start, count, _structureGeneration,
            replacement.Cast<object>().ToArray(), row);
    }

    public HeaderFooterEdit PrepareRowsSplice(HeaderFooterTableAddress table, int start, int count, IReadOnlyList<TableRow> replacement) =>
        PrepareBatch([RowsRequest(table, start, count, replacement)]);
    public HeaderFooterEdit PrepareCellsSplice(HeaderFooterRowAddress row, int start, int count, IReadOnlyList<TableCell> replacement) =>
        PrepareBatch([CellsRequest(row, start, count, replacement)]);

    private static void ValidateTableAddress(HeaderFooterStoryStructure structure, HeaderFooterTableAddress table)
    {
        if (!structure.Tables.TryGetValue(table.Table, out var current) || !current.SameOwner(table))
            throw HeaderFooterStoryStructure.Error("StaleAddress", "The table's parent path is stale or foreign.");
    }

    public HeaderFooterEdit PrepareBatch(IReadOnlyList<HeaderFooterEditRequest> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var before = OrderedStructure();
        var groups = new List<List<HeaderFooterEditRequest>>();
        foreach (var request in changes)
        {
            ArgumentNullException.ThrowIfNull(request);
            if (!ReferenceEquals(request.Story, this)) throw HeaderFooterStoryStructure.Error("ForeignAddress", "A batch cannot edit a different story.");
            if (request.Generation != _structureGeneration) throw HeaderFooterStoryStructure.Error("StalePlan", "A batch request is from an earlier structure generation.");
            var group = groups.FirstOrDefault(items => items[0].Kind == request.Kind && ReferenceEquals(items[0].Owner, request.Owner));
            if (group is null) groups.Add([request]); else group.Add(request);
        }
        var roots = before.Roots;
        var rows = new Dictionary<Table, TableRow[]>(ReferenceEqualityComparer.Instance);
        var cells = new Dictionary<TableRow, TableCell[]>(ReferenceEqualityComparer.Instance);
        var contents = new Dictionary<TableCell, HeaderFooterStoryStructure.CellContent>(ReferenceEqualityComparer.Instance);
        foreach (var group in groups)
        {
            var first = group[0];
            object[] original;
            if (first.Kind == HeaderFooterEditRequest.TargetKind.Blocks)
                original = before.Content((HeaderFooterContainerAddress)first.Address).Cast<object>().ToArray();
            else if (first.Kind == HeaderFooterEditRequest.TargetKind.Rows)
            {
                ValidateTableAddress(before, (HeaderFooterTableAddress)first.Address);
                original = before.Rows[(Table)first.Owner].Cast<object>().ToArray();
            }
            else
            {
                var address = (HeaderFooterRowAddress)first.Address;
                ValidateTableAddress(before, address.Table);
                if (!before.Rows[address.Table.Table].Any(row => ReferenceEquals(row, address.Row)))
                    throw HeaderFooterStoryStructure.Error("StaleAddress", "The row no longer belongs to its table.");
                original = before.RowCells[address.Row].Cast<object>().ToArray();
            }
            var ordered = group.OrderBy(request => request.Start).ToArray();
            for (var index = 0; index < ordered.Length; index++)
            {
                var request = ordered[index]; ValidateRange(request.Start, request.Count, original.Length);
                if (request.Kind == HeaderFooterEditRequest.TargetKind.Blocks)
                    _ = before.Content((HeaderFooterContainerAddress)request.Address);
                if (index > 0 && (request.Start == ordered[index - 1].Start
                    || request.Start < ordered[index - 1].Start + ordered[index - 1].Count))
                    throw HeaderFooterStoryStructure.Error("OverlappingEdits", "Batch ranges must not overlap or insert at the same boundary.");
            }
            var result = original.ToList();
            foreach (var request in ordered.Reverse())
            { result.RemoveRange(request.Start, request.Count); result.InsertRange(request.Start, request.Replacement); }
            if (first.Kind == HeaderFooterEditRequest.TargetKind.Rows) rows[(Table)first.Owner] = result.Cast<TableRow>().ToArray();
            else if (first.Kind == HeaderFooterEditRequest.TargetKind.Cells) cells[(TableRow)first.Owner] = result.Cast<TableCell>().ToArray();
            else if (first.Owner is TableCell cell) contents[cell] = HeaderFooterStoryStructure.CellContent.FromBlocks(result.Cast<Block>().ToArray(), cell, before.CellPaths[cell]);
            else roots = result.Cast<Block>().ToArray();
        }
        var after = HeaderFooterStoryStructure.Capture(this, roots, rows, cells, contents);
        foreach (var request in changes)
        {
            var survives = request.Kind switch
            {
                HeaderFooterEditRequest.TargetKind.Rows => after.Rows.ContainsKey((Table)request.Owner),
                HeaderFooterEditRequest.TargetKind.Cells => after.RowCells.ContainsKey((TableRow)request.Owner),
                _ => request.Owner is not TableCell cell || after.Cells.ContainsKey(cell),
            };
            if (!survives) throw HeaderFooterStoryStructure.Error("RemovedContainer", "A batch removes another participant's container.");
        }
        return new(this, before, after, _structureGeneration);
    }

    internal void ApplyPrepared(HeaderFooterEdit edit)
    {
        var current = OrderedStructure();
        if (edit.Generation != _structureGeneration || !current.SameStructure(edit.Before))
            throw HeaderFooterStoryStructure.Error("StalePlan", "The prepared story edit is stale.");
        Publish(current, edit.After);
    }

    internal void RestoreStructure(HeaderFooterStoryStructure expected, HeaderFooterStoryStructure replacement)
    {
        var current = OrderedStructure();
        if (!current.SameStructure(expected)) throw HeaderFooterStoryStructure.Error("StaleReceipt", "Undo/redo cannot retarget a changed graph.");
        Publish(current, replacement);
    }

    private void Publish(HeaderFooterStoryStructure current, HeaderFooterStoryStructure replacement)
    {
        replacement.EnsureDetachedNodesUnchanged(current);
        if (current.SameStructure(replacement)) return;
        // Allocate before writing any list. Model commands run on one UI thread; no callbacks occur here.
        _orderedRoots!.EnsureCapacity(replacement.Roots.Length); Paragraphs.EnsureCapacity(replacement.Flat.Length);
        foreach (var pair in replacement.Rows) pair.Key.Rows.EnsureCapacity(pair.Value.Length);
        foreach (var pair in replacement.RowCells) pair.Key.Cells.EnsureCapacity(pair.Value.Length);
        foreach (var pair in replacement.Cells)
        {
            pair.Key.Paragraphs.EnsureCapacity(pair.Value.Paragraphs.Length);
            pair.Key.NestedTables.EnsureCapacity(pair.Value.Nested.Length);
            pair.Key.NestedTableParagraphOffsets.EnsureCapacity(pair.Value.Offsets.Length);
        }
        foreach (var pair in replacement.Rows) { pair.Key.Rows.Clear(); pair.Key.Rows.AddRange(pair.Value); }
        foreach (var pair in replacement.RowCells) { pair.Key.Cells.Clear(); pair.Key.Cells.AddRange(pair.Value); }
        foreach (var pair in replacement.Cells)
        {
            pair.Key.Paragraphs.Clear(); pair.Key.Paragraphs.AddRange(pair.Value.Paragraphs);
            pair.Key.NestedTables.Clear(); pair.Key.NestedTables.AddRange(pair.Value.Nested);
            pair.Key.NestedTableParagraphOffsets.Clear(); pair.Key.NestedTableParagraphOffsets.AddRange(pair.Value.Offsets);
        }
        _orderedRoots.Clear(); _orderedRoots.AddRange(replacement.Roots);
        Paragraphs.Clear(); Paragraphs.AddRange(replacement.Flat);
        _acceptedStructure = replacement; _structureGeneration++;
    }
}
