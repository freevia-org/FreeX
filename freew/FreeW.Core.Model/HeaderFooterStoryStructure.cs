namespace FreeW.Core.Model;

/// <summary>Reference snapshots only: no cloned nodes and no mutations while a candidate is validated.</summary>
internal sealed class HeaderFooterStoryStructure
{
    internal sealed class CellContent(Paragraph[] paragraphs, Table[] nested, int[] offsets)
    {
        internal Paragraph[] Paragraphs { get; } = paragraphs;
        internal Table[] Nested { get; } = nested;
        internal int[] Offsets { get; } = offsets;
        internal Block[] Blocks()
        {
            if (Paragraphs.Length == 0 || Offsets.Length > Nested.Length)
                throw Error("CellContent", "Every ordered cell requires a final paragraph and paired nested-table hints.");
            var result = new List<Block>(); var nestedIndex = 0; var previous = -1;
            for (var index = 0; index < Nested.Length; index++)
            {
                var offset = index < Offsets.Length ? Offsets[index] : 0;
                if (offset < previous || offset < 0 || offset >= Paragraphs.Length)
                    throw Error("NestedOrder", "Nested-table offsets must be ordered and precede a final cell paragraph.");
                previous = offset;
            }
            for (var index = 0; index < Paragraphs.Length; index++)
            {
                while (nestedIndex < Nested.Length && (nestedIndex < Offsets.Length ? Offsets[nestedIndex] : 0) == index)
                    result.Add(Nested[nestedIndex++]);
                result.Add(Paragraphs[index]);
            }
            return result.ToArray();
        }
        internal static CellContent FromBlocks(IReadOnlyList<Block> blocks)
        {
            var paragraphs = new List<Paragraph>(); var nested = new List<Table>(); var offsets = new List<int>();
            foreach (var block in blocks)
                if (block is Paragraph paragraph) paragraphs.Add(paragraph);
                else if (block is Table table) { offsets.Add(paragraphs.Count); nested.Add(table); }
                else throw Error("BlockKind", "Ordered stories support only paragraphs and tables.");
            var content = new CellContent(paragraphs.ToArray(), nested.ToArray(), offsets.ToArray());
            _ = content.Blocks();
            return content;
        }
    }

    internal Block[] Roots { get; private init; } = [];
    internal Paragraph[] Flat { get; private set; } = [];
    internal Dictionary<Paragraph, HeaderFooterParagraphAddress> Paragraphs { get; } = new(ReferenceEqualityComparer.Instance);
    internal Dictionary<Table, HeaderFooterTableAddress> Tables { get; } = new(ReferenceEqualityComparer.Instance);
    internal Dictionary<Table, TableRow[]> Rows { get; } = new(ReferenceEqualityComparer.Instance);
    internal Dictionary<TableRow, TableCell[]> RowCells { get; } = new(ReferenceEqualityComparer.Instance);
    internal Dictionary<TableCell, CellContent> Cells { get; } = new(ReferenceEqualityComparer.Instance);
    internal Dictionary<TableCell, HeaderFooterContainerAddress> Containers { get; } = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Block, (BlockContentControl? Control, BlockCustomXml? Custom)> _wrappers = new(ReferenceEqualityComparer.Instance);
    private readonly HeaderFooter _story;
    private HeaderFooterStoryStructure(HeaderFooter story) => _story = story;

    internal static HeaderFooterIntegrityException Error(string reason, string message) => new(reason, message);

    internal static HeaderFooterStoryStructure Capture(HeaderFooter story, IReadOnlyList<Block> roots,
        IReadOnlyDictionary<Table, TableRow[]>? rowOverrides = null,
        IReadOnlyDictionary<TableRow, TableCell[]>? cellOverrides = null,
        IReadOnlyDictionary<TableCell, CellContent>? contentOverrides = null)
    {
        var result = new HeaderFooterStoryStructure(story) { Roots = roots.ToArray() };
        var owned = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var wrapperOwners = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        var flat = new List<Paragraph>();
        var rootContainer = new HeaderFooterContainerAddress(story, []);
        var work = new Stack<(Block? Block, TableCell? Cell, HeaderFooterContainerAddress Container)>();
        ValidateWrappers(result.Roots, story, wrapperOwners);
        PushBlocks(result.Roots, rootContainer);
        while (work.TryPop(out var item))
        {
            if (item.Cell is { } cell)
            {
                Own(cell);
                var content = contentOverrides is not null && contentOverrides.TryGetValue(cell, out var replacement)
                    ? replacement : new CellContent(cell.Paragraphs.ToArray(), cell.NestedTables.ToArray(), cell.NestedTableParagraphOffsets.ToArray());
                result.Cells.Add(cell, content); result.Containers.Add(cell, item.Container);
                var blocks = content.Blocks();
                ValidateWrappers(blocks, cell, wrapperOwners);
                PushBlocks(blocks, item.Container);
                continue;
            }
            var block = item.Block!;
            if (block is not Paragraph && block is not Table) throw Error("BlockKind", "Ordered stories support only paragraphs and tables.");
            Own(block); result._wrappers.Add(block, (block.BlockContentControl, block.BlockCustomXml));
            if (block is Paragraph paragraph)
            {
                flat.Add(paragraph); result.Paragraphs.Add(paragraph, new(item.Container, paragraph));
                continue;
            }
            var table = (Table)block;
            result.Tables.Add(table, new(item.Container, table));
            var rows = rowOverrides is not null && rowOverrides.TryGetValue(table, out var replacementRows)
                ? replacementRows : table.Rows.ToArray();
            result.Rows.Add(table, rows);
            foreach (var row in rows)
            {
                if (row is null) throw Error("NullNode", "An ordered table contains a null row.");
                Own(row);
                var cells = cellOverrides is not null && cellOverrides.TryGetValue(row, out var replacementCells)
                    ? replacementCells : row.Cells.ToArray();
                result.RowCells.Add(row, cells);
            }
            for (var rowIndex = rows.Length - 1; rowIndex >= 0; rowIndex--)
            {
                var row = rows[rowIndex]; var cells = result.RowCells[row];
                for (var cellIndex = cells.Length - 1; cellIndex >= 0; cellIndex--)
                {
                    if (cells[cellIndex] is not { } target) throw Error("NullNode", "An ordered row contains a null cell.");
                    var path = item.Container.Path.Append(new HeaderFooterCellPathStep(table, row, target));
                    work.Push((null, target, new(story, path)));
                }
            }
        }
        result.Flat = flat.ToArray();
        return result;

        void Own(object node)
        {
            if (!owned.Add(node)) throw Error("DuplicateOwnership", "A story node is owned twice or forms a cycle.");
        }
        void PushBlocks(IReadOnlyList<Block> blocks, HeaderFooterContainerAddress owner)
        {
            for (var index = blocks.Count - 1; index >= 0; index--)
            {
                if (blocks[index] is null) throw Error("NullNode", "An ordered container contains a null block.");
                work.Push((blocks[index], null, owner));
            }
        }
    }

    private static void ValidateWrappers(IReadOnlyList<Block> blocks, object owner, Dictionary<object, object> owners)
    {
        object? previous = null;
        var completed = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var block in blocks)
        {
            if (block is null) throw Error("NullNode", "An ordered container contains a null block.");
            if (block.BlockContentControl is { Parent: not null }
                || block.BlockContentControl is not null && block.BlockCustomXml is not null)
                throw Error("UnsupportedWrapper", "Only a single direct SDT or custom XML wrapper is supported.");
            object? wrapper = (object?)block.BlockContentControl ?? block.BlockCustomXml;
            if (!ReferenceEquals(wrapper, previous))
            {
                if (previous is not null) completed.Add(previous);
                if (wrapper is not null && completed.Contains(wrapper))
                    throw Error("WrapperBoundary", "A wrapper group must be contiguous inside one container.");
                previous = wrapper;
            }
            if (wrapper is null) continue;
            if (owners.TryGetValue(wrapper, out var priorOwner) && !ReferenceEquals(priorOwner, owner))
                throw Error("WrapperBoundary", "A wrapper cannot span distinct story containers.");
            owners[wrapper] = owner;
        }
    }

    internal IReadOnlyList<Block> Content(HeaderFooterContainerAddress address)
    {
        if (!ReferenceEquals(address.Story, _story)) throw Error("ForeignAddress", "The address belongs to another story.");
        if (address.Cell is null)
        {
            if (address.Path.Count != 0) throw Error("StaleAddress", "The root address is inconsistent.");
            return Roots;
        }
        if (!Containers.TryGetValue(address.Cell, out var current) || !current.SameContainer(address))
            throw Error("StaleAddress", "The cell address no longer belongs to this parent path.");
        return Cells[address.Cell].Blocks();
    }

    internal void EnsureDetachedNodesUnchanged(HeaderFooterStoryStructure active)
    {
        foreach (var pair in Rows)
            if (!active.Rows.ContainsKey(pair.Key) && !SameReferences(pair.Key.Rows, pair.Value)) Detached();
        foreach (var pair in RowCells)
            if (!active.RowCells.ContainsKey(pair.Key) && !SameReferences(pair.Key.Cells, pair.Value)) Detached();
        foreach (var pair in Cells)
            if (!active.Cells.ContainsKey(pair.Key) && (!SameReferences(pair.Key.Paragraphs, pair.Value.Paragraphs)
                || !SameReferences(pair.Key.NestedTables, pair.Value.Nested)
                || !pair.Key.NestedTableParagraphOffsets.SequenceEqual(pair.Value.Offsets))) Detached();
        foreach (var pair in _wrappers)
            if (!active._wrappers.ContainsKey(pair.Key)
                && (!ReferenceEquals(pair.Key.BlockContentControl, pair.Value.Control)
                    || !ReferenceEquals(pair.Key.BlockCustomXml, pair.Value.Custom))) Detached();
        static void Detached() => throw Error("StagedStructureChanged", "A detached replacement/undo node changed after preparation.");
    }

    internal HeaderFooterValidation DescribeDifference(HeaderFooterStoryStructure other)
    {
        var difference = References("roots", Roots, other.Roots);
        if (difference is not null) return difference;
        foreach (var pair in Rows)
        {
            if (!other.Rows.TryGetValue(pair.Key, out var rows)) return Changed("tables", pair.Key, null);
            difference = References("table/rows", pair.Value, rows);
            if (difference is not null) return difference;
        }
        foreach (var pair in RowCells)
        {
            if (!other.RowCells.TryGetValue(pair.Key, out var cells)) return Changed("rows", pair.Key, null);
            difference = References("row/cells", pair.Value, cells);
            if (difference is not null) return difference;
        }
        foreach (var pair in Cells)
        {
            if (!other.Cells.TryGetValue(pair.Key, out var content)) return Changed("cells", pair.Key, null);
            difference = References("cell/paragraphs", pair.Value.Paragraphs, content.Paragraphs)
                ?? References("cell/nestedTables", pair.Value.Nested, content.Nested);
            if (difference is not null) return difference;
            if (!pair.Value.Offsets.SequenceEqual(content.Offsets))
                return Changed("cell/nestedTableOffsets", pair.Key, pair.Key);
        }
        foreach (var pair in _wrappers)
            if (!other._wrappers.TryGetValue(pair.Key, out var wrapper)
                || !ReferenceEquals(pair.Value.Control, wrapper.Control) || !ReferenceEquals(pair.Value.Custom, wrapper.Custom))
                return Changed("block/wrapper", pair.Key, pair.Key);
        return Changed("structure", _story, _story);

        static HeaderFooterValidation Changed(string path, object? expected, object? actual) =>
            new(false, "OutOfBandStructure", "Ordered story ownership changed outside its edit API.", path, expected, actual);
        static HeaderFooterValidation? References<T>(string path, IReadOnlyList<T> expected, IReadOnlyList<T> actual) where T : class
        {
            for (var index = 0; index < Math.Max(expected.Count, actual.Count); index++)
            {
                var first = index < expected.Count ? expected[index] : null;
                var second = index < actual.Count ? actual[index] : null;
                if (!ReferenceEquals(first, second)) return Changed($"{path}/{index}", first, second);
            }
            return null;
        }
    }

    internal bool SameStructure(HeaderFooterStoryStructure other) => ReferenceEquals(_story, other._story)
        && SameReferences(Roots, other.Roots)
        && Rows.Count == other.Rows.Count && Rows.All(pair => other.Rows.TryGetValue(pair.Key, out var value) && SameReferences(pair.Value, value))
        && RowCells.Count == other.RowCells.Count && RowCells.All(pair => other.RowCells.TryGetValue(pair.Key, out var value) && SameReferences(pair.Value, value))
        && Cells.Count == other.Cells.Count && Cells.All(pair => other.Cells.TryGetValue(pair.Key, out var value)
            && SameReferences(pair.Value.Paragraphs, value.Paragraphs) && SameReferences(pair.Value.Nested, value.Nested)
            && pair.Value.Offsets.SequenceEqual(value.Offsets))
        && _wrappers.Count == other._wrappers.Count && _wrappers.All(pair => other._wrappers.TryGetValue(pair.Key, out var value)
            && ReferenceEquals(pair.Value.Control, value.Control) && ReferenceEquals(pair.Value.Custom, value.Custom));

    internal static bool SameReferences<T>(IReadOnlyList<T> first, IReadOnlyList<T> second) where T : class =>
        first.Count == second.Count && first.Zip(second).All(pair => ReferenceEquals(pair.First, pair.Second));
    internal static int IndexOfReference<T>(IReadOnlyList<T> list, T item) where T : class
    {
        for (var index = 0; index < list.Count; index++) if (ReferenceEquals(list[index], item)) return index;
        return -1;
    }
}
