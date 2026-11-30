namespace FreeW.Core.Model;

/// <summary>A copied, declarative structural splice. No user callback runs while the story is mutated.</summary>
public sealed class HeaderFooterEditRequest
{
    internal enum TargetKind { Blocks, Rows, Cells, RowControls, CellControls }
    internal HeaderFooterEditRequest(HeaderFooter story, object owner, TargetKind kind, int start, int count,
        long generation, object[] replacement, object address, TableContentControl? control = null)
    { Story = story; Owner = owner; Kind = kind; Start = start; Count = count; Generation = generation; Replacement = replacement; Address = address; Control = control; }
    internal HeaderFooter Story { get; }
    internal object Owner { get; }
    internal TargetKind Kind { get; }
    internal int Start { get; }
    internal int Count { get; }
    internal long Generation { get; }
    internal object[] Replacement { get; }
    internal object Address { get; }
    internal TableContentControl? Control { get; }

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
    /// <summary>
    /// Ordered graphs may share a HeaderFooter slot object, but not its mutable nodes with another
    /// story/body owner. Checks tables, rows, cells and paragraphs (including shape paragraphs).
    /// Structural table-control identities are also checked. Runs and block/inline wrappers shared across distinct paragraphs are outside this check.
    /// Check locally before document mutation; legacy-only sharing remains unchanged.
    /// </summary>
    public static void ValidateOrderedDocumentOwnership(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var stories = document.Sections.SelectMany(section => new[]
        {
            section.HeadersFooters.Header, section.HeadersFooters.Footer,
            section.HeadersFooters.EvenHeader, section.HeadersFooters.EvenFooter,
            section.HeadersFooters.FirstHeader, section.HeadersFooters.FirstFooter
        }).OfType<HeaderFooter>().Distinct(ReferenceEqualityComparer.Instance).Cast<HeaderFooter>().ToArray();
        if (!stories.Any(story => story.HasOrderedBlocks)) return;
        var orderedOwners = new Dictionary<object, HeaderFooter>(ReferenceEqualityComparer.Instance);
        foreach (var story in stories.Where(story => story.HasOrderedBlocks))
            foreach (var (node, path) in Walk(story.OrderedBlocks!, "ordered/roots"))
            {
                if (orderedOwners.TryGetValue(node, out var owner) && !ReferenceEquals(owner, story)) Reject(node, owner, story, path);
                orderedOwners[node] = story;
            }
        Check(document.Blocks, document.Blocks, "body/blocks");
        foreach (var story in stories.Where(story => !story.HasOrderedBlocks))
        {
            var nodes = story.Paragraphs.Cast<object>();
            if (story.Table is { } table) nodes = nodes.Append(table);
            Check(story, nodes, "legacy/story");
        }
        foreach (var note in document.Footnotes.Values) Check(note.Content, note.Content, "footnote/paragraphs");
        foreach (var note in document.Endnotes.Values) Check(note.Content, note.Content, "endnote/paragraphs");

        void Check(object owner, IEnumerable<object> roots, string path)
        {
            foreach (var (node, nodePath) in Walk(roots, path))
                if (orderedOwners.TryGetValue(node, out var ordered)) Reject(node, ordered, owner, nodePath);
        }
        static void Reject(object node, HeaderFooter expectedOwner, object actualOwner, string path) =>
            throw new HeaderFooterIntegrityException("CrossStoryOwnership", "An ordered story node is also attached to another story or body container.", path, expectedOwner, actualOwner, node);
        static IEnumerable<(object Node, string Path)> Walk(IEnumerable<object> roots, string path)
        {
            var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
            var work = new Stack<(object Node, string Path)>(); Push(roots, path);
            while (work.TryPop(out var item))
            {
                if (!visited.Add(item.Node)) continue;
                yield return item;
                switch (item.Node)
                {
                    case Table table: Push(table.Rows, $"{item.Path}/rows"); break;
                    case TableRow row:
                        if (row.RowContentControl is { } rowControl) yield return (rowControl, $"{item.Path}/rowContentControl");
                        Push(row.Cells, $"{item.Path}/cells"); break;
                    case TableCell cell:
                        if (cell.CellContentControl is { } cellControl) yield return (cellControl, $"{item.Path}/cellContentControl");
                        Push(cell.NestedTables, $"{item.Path}/nestedTables"); Push(cell.Paragraphs, $"{item.Path}/paragraphs"); break;
                    case Paragraph paragraph:
                        Push(paragraph.Runs.SelectMany(DocumentStories.TextShapes)
                            .SelectMany(shape => shape.Shape.TextParagraphs), $"{item.Path}/shapeParagraphs"); break;
                }
            }
            void Push(IEnumerable<object> nodes, string prefix)
            {
                var items = nodes.ToArray();
                for (var index = items.Length - 1; index >= 0; index--) work.Push((items[index], $"{prefix}/{index}"));
            }
        }
    }

    /// <summary>Returns a validated, read-only snapshot of this canonical container's block sequence.</summary>
    public IReadOnlyList<Block> GetContainerBlocks(HeaderFooterContainerAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return Array.AsReadOnly(OrderedStructure().Content(address).ToArray());
    }

    /// <summary>Resolves this story's canonical cell container, including its validated nested owner path.</summary>
    public HeaderFooterContainerAddress ResolveCellContainer(TableCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell);
        return OrderedStructure().Containers.TryGetValue(cell, out var container) ? container
            : throw HeaderFooterStoryStructure.Error("StaleAddress", "The cell no longer belongs to this story.");
    }

    internal HeaderFooterStructureCheckpoint CaptureStructureCheckpoint() => new(this, OrderedStructure());

    // The checkpoint exposes no mutable topology. Seal only after successful resolution; restoring
    // publishes the original memberships through the same validated, monotonic-generation contract.
    internal sealed class HeaderFooterStructureCheckpoint(HeaderFooter story, HeaderFooterStoryStructure before)
    {
        private HeaderFooterStoryStructure? _after;
        internal int EstimatedBytes => (int)Math.Min(int.MaxValue, 256L + Size(before) + (_after is null ? 0 : Size(_after)));
        private static long Size(HeaderFooterStoryStructure structure) =>
            80L * (structure.Rows.Count + structure.RowCells.Count + structure.Cells.Count + structure.Paragraphs.Count)
            + 16L * (structure.Roots.Length + structure.Flat.Length + structure.Rows.Values.Sum(rows => rows.Length)
                + structure.RowCells.Values.Sum(cells => cells.Length)
                + structure.Cells.Values.Sum(cell => cell.Paragraphs.Length + cell.Nested.Length))
            + 4L * structure.Cells.Values.Sum(cell => cell.Offsets.Length);
        internal void SealAfterResolution() => _after = story.OrderedStructure();
        internal void ValidateRestore()
        {
            var current = story.OrderedStructure();
            if (_after is null || !current.SameStructure(_after))
                throw HeaderFooterStoryStructure.Error("StaleReceipt", "Undo cannot retarget a changed ordered story.");
            before.EnsureDetachedNodesUnchanged(current);
        }
        internal void Restore() => story.RestoreStructure(_after ?? throw new InvalidOperationException("The checkpoint was not sealed."), before);
    }

    public HeaderFooterEdit PrepareSplice(HeaderFooterBlockRange range, IReadOnlyList<Block> replacement) =>
        PrepareBatch([HeaderFooterEditRequest.Splice(range, replacement)]);

    public HeaderFooterEdit PrepareParagraphSplice(HeaderFooterParagraphAddress start, int removeCount,
        IReadOnlyList<Paragraph> replacement) => PrepareBatch([CreateParagraphSpliceRequest(start, removeCount, replacement)]);

    /// <summary>Captures a validated paragraph-owner splice for one atomic structural batch.</summary>
    public HeaderFooterEditRequest CreateParagraphSpliceRequest(HeaderFooterParagraphAddress start, int removeCount,
        IReadOnlyList<Paragraph> replacement)
    {
        ArgumentNullException.ThrowIfNull(start); ArgumentNullException.ThrowIfNull(replacement);
        var structure = OrderedStructure();
        if (!TryGetFlatIndex(start, out _)) throw HeaderFooterStoryStructure.Error("StaleAddress", "The paragraph address is stale or foreign.");
        var blocks = structure.Content(start.Container);
        var index = HeaderFooterStoryStructure.IndexOfReference(blocks, (Block)start.Paragraph);
        if (!ParagraphSegment(blocks, index, removeCount))
            throw HeaderFooterStoryStructure.Error("ContainerBoundary", "Paragraph edits cannot cross a table, cell or wrapper boundary.");
        return HeaderFooterEditRequest.Splice(Range(start.Container, index, removeCount), replacement);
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
        if (!structure.Rows[row.Table.Table].Any(candidate => ReferenceEquals(candidate, row.Row))
            || !row.HasOwner(structure.RowControls[row.Row]))
            throw HeaderFooterStoryStructure.Error("StaleAddress", "The row no longer belongs to this table.");
        ValidateRange(start, count, structure.RowCells[row.Row].Length);
        return new(this, row.Row, HeaderFooterEditRequest.TargetKind.Cells, start, count, _structureGeneration,
            replacement.Cast<object>().ToArray(), row);
    }

    /// <summary>Assigns or explicitly unwraps complete row control groups; no binding or displayed text is evaluated.</summary>
    public HeaderFooterEditRequest SetRowContentControlRequest(HeaderFooterTableAddress table, int start, int count, TableContentControl? wrapper)
    {
        ArgumentNullException.ThrowIfNull(table);
        var structure = OrderedStructure(); ValidateTableAddress(structure, table);
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        TableContentControlGroups.ValidateRange(structure.Rows[table.Table], row => structure.RowControls[row], start, count, table.Table);
        return new(this, table.Table, HeaderFooterEditRequest.TargetKind.RowControls, start, count, _structureGeneration, [], table, wrapper);
    }

    /// <summary>Assigns or explicitly unwraps complete cell control groups; no binding or displayed text is evaluated.</summary>
    public HeaderFooterEditRequest SetCellContentControlRequest(HeaderFooterRowAddress row, int start, int count, TableContentControl? wrapper)
    {
        ArgumentNullException.ThrowIfNull(row);
        var structure = OrderedStructure(); ValidateRowAddress(structure, row);
        if (count <= 0) throw new ArgumentOutOfRangeException(nameof(count));
        TableContentControlGroups.ValidateRange(structure.RowCells[row.Row], cell => structure.CellControls[cell], start, count, row.Row);
        return new(this, row.Row, HeaderFooterEditRequest.TargetKind.CellControls, start, count, _structureGeneration, [], row, wrapper);
    }

    private static void ValidateRowAddress(HeaderFooterStoryStructure structure, HeaderFooterRowAddress row)
    {
        ValidateTableAddress(structure, row.Table);
        if (!structure.Rows[row.Table.Table].Any(candidate => ReferenceEquals(candidate, row.Row))
            || !row.HasOwner(structure.RowControls[row.Row]))
            throw HeaderFooterStoryStructure.Error("StaleAddress", "The row's control owner or table path is stale.");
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
        var rowControls = new Dictionary<TableRow, TableContentControl?>(ReferenceEqualityComparer.Instance);
        var cellControls = new Dictionary<TableCell, TableContentControl?>(ReferenceEqualityComparer.Instance);
        foreach (var group in groups)
        {
            var first = group[0];
            object[] original;
            if (first.Kind == HeaderFooterEditRequest.TargetKind.Blocks)
                original = before.Content((HeaderFooterContainerAddress)first.Address).Cast<object>().ToArray();
            else if (first.Kind is HeaderFooterEditRequest.TargetKind.Rows or HeaderFooterEditRequest.TargetKind.RowControls)
            {
                ValidateTableAddress(before, (HeaderFooterTableAddress)first.Address);
                original = before.Rows[(Table)first.Owner].Cast<object>().ToArray();
            }
            else
            {
                var address = (HeaderFooterRowAddress)first.Address;
                ValidateRowAddress(before, address);
                original = before.RowCells[address.Row].Cast<object>().ToArray();
            }
            var ordered = group.OrderBy(request => request.Start).ToArray();
            for (var index = 0; index < ordered.Length; index++)
            {
                var request = ordered[index]; ValidateRange(request.Start, request.Count, original.Length);
                if (request.Kind == HeaderFooterEditRequest.TargetKind.Blocks)
                    _ = before.Content((HeaderFooterContainerAddress)request.Address);
                else if (request.Kind is HeaderFooterEditRequest.TargetKind.Rows or HeaderFooterEditRequest.TargetKind.RowControls)
                    TableContentControlGroups.ValidateRange(before.Rows[(Table)request.Owner], row => before.RowControls[row], request.Start, request.Count, request.Owner);
                else TableContentControlGroups.ValidateRange(before.RowCells[(TableRow)request.Owner], cell => before.CellControls[cell], request.Start, request.Count, request.Owner);
                if (index > 0 && (request.Start == ordered[index - 1].Start
                    || request.Start < ordered[index - 1].Start + ordered[index - 1].Count))
                    throw HeaderFooterStoryStructure.Error("OverlappingEdits", "Batch ranges must not overlap or insert at the same boundary.");
            }
            if (first.Kind is HeaderFooterEditRequest.TargetKind.RowControls or HeaderFooterEditRequest.TargetKind.CellControls)
            {
                foreach (var request in ordered)
                    for (var index = request.Start; index < request.Start + request.Count; index++)
                        if (first.Kind == HeaderFooterEditRequest.TargetKind.RowControls) rowControls[(TableRow)original[index]] = request.Control;
                        else cellControls[(TableCell)original[index]] = request.Control;
                continue;
            }
            var result = original.ToList();
            foreach (var request in ordered.Reverse())
            { result.RemoveRange(request.Start, request.Count); result.InsertRange(request.Start, request.Replacement); }
            if (first.Kind == HeaderFooterEditRequest.TargetKind.Rows) rows[(Table)first.Owner] = result.Cast<TableRow>().ToArray();
            else if (first.Kind == HeaderFooterEditRequest.TargetKind.Cells) cells[(TableRow)first.Owner] = result.Cast<TableCell>().ToArray();
            else if (first.Owner is TableCell cell) contents[cell] = HeaderFooterStoryStructure.CellContent.FromBlocks(result.Cast<Block>().ToArray(), cell, before.CellPaths[cell]);
            else roots = result.Cast<Block>().ToArray();
        }
        var after = HeaderFooterStoryStructure.Capture(this, roots, rows, cells, contents, rowControls, cellControls);
        if (rowControls.Keys.Any(row => !after.RowControls.ContainsKey(row)) || cellControls.Keys.Any(cell => !after.CellControls.ContainsKey(cell)))
            throw HeaderFooterStoryStructure.Error("RemovedContainer", "A batch removes a control-assignment participant.");
        foreach (var request in changes)
        {
            var survives = request.Kind switch
            {
                HeaderFooterEditRequest.TargetKind.Rows or HeaderFooterEditRequest.TargetKind.RowControls => after.Rows.ContainsKey((Table)request.Owner),
                HeaderFooterEditRequest.TargetKind.Cells or HeaderFooterEditRequest.TargetKind.CellControls => after.RowCells.ContainsKey((TableRow)request.Owner),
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
        foreach (var pair in replacement.RowControls) pair.Key.RowContentControl = pair.Value;
        foreach (var pair in replacement.CellControls) pair.Key.CellContentControl = pair.Value;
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
