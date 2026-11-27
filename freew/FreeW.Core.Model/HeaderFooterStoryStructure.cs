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
            if (Paragraphs.Length == 0)
                throw Error("CellContent", "Every ordered cell requires a final paragraph.", "paragraphs", "at least one paragraph", 0);
            if (Offsets.Length > Nested.Length)
                throw Error("CellContent", "Nested-table hints must be paired with nested tables.", "nestedTableOffsets", Nested.Length, Offsets.Length);
            var result = new List<Block>(); var nestedIndex = 0; var previous = -1;
            for (var index = 0; index < Nested.Length; index++)
            {
                var offset = index < Offsets.Length ? Offsets[index] : 0;
                if (offset < previous || offset < 0 || offset >= Paragraphs.Length)
                    throw Error("NestedOrder", "Nested-table offsets must be ordered and precede a final cell paragraph.",
                        $"nestedTableOffsets/{index}", $"{Math.Max(0, previous)}..{Paragraphs.Length - 1}", offset);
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
        internal static CellContent FromBlocks(IReadOnlyList<Block> blocks, TableCell owner, string path)
        {
            try
            {
                var paragraphs = new List<Paragraph>(); var nested = new List<Table>(); var offsets = new List<int>();
                for (var index = 0; index < blocks.Count; index++)
                    if (blocks[index] is Paragraph paragraph) paragraphs.Add(paragraph);
                    else if (blocks[index] is Table table) { offsets.Add(paragraphs.Count); nested.Add(table); }
                    else throw Error("BlockKind", "Ordered stories support only paragraphs and tables.", $"blocks/{index}", "Paragraph or Table", blocks[index]);
                var content = new CellContent(paragraphs.ToArray(), nested.ToArray(), offsets.ToArray());
                _ = content.Blocks();
                return content;
            }
            catch (HeaderFooterIntegrityException error) { throw Locate(error, path, owner); }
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
    internal Dictionary<TableCell, string> CellPaths { get; } = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Block, (BlockContentControl? Control, BlockCustomXml? Custom)> _wrappers = new(ReferenceEqualityComparer.Instance);
    internal Dictionary<TableRow, TableContentControl?> RowControls { get; } = new(ReferenceEqualityComparer.Instance);
    internal Dictionary<TableCell, TableContentControl?> CellControls { get; } = new(ReferenceEqualityComparer.Instance);
    internal Dictionary<object, string> ControlPaths { get; } = new(ReferenceEqualityComparer.Instance);
    private readonly HeaderFooter _story;
    private HeaderFooterStoryStructure(HeaderFooter story) => _story = story;

    internal static HeaderFooterIntegrityException Error(string reason, string message, string? path = null,
        object? expected = null, object? actual = null, object? owner = null) => new(reason, message, path, expected, actual, owner);

    private static HeaderFooterIntegrityException Locate(HeaderFooterIntegrityException error, string path, object owner) =>
        new(error.Reason, error.Message, error.Path is null ? path : $"{path}/{error.Path}", error.Expected, error.Actual, owner);

    internal static HeaderFooterStoryStructure Capture(HeaderFooter story, IReadOnlyList<Block> roots,
        IReadOnlyDictionary<Table, TableRow[]>? rowOverrides = null,
        IReadOnlyDictionary<TableRow, TableCell[]>? cellOverrides = null,
        IReadOnlyDictionary<TableCell, CellContent>? contentOverrides = null,
        IReadOnlyDictionary<TableRow, TableContentControl?>? rowControlOverrides = null,
        IReadOnlyDictionary<TableCell, TableContentControl?>? cellControlOverrides = null)
    {
        var result = new HeaderFooterStoryStructure(story) { Roots = roots.ToArray() };
        var owned = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var wrapperOwners = new Dictionary<object, object>(ReferenceEqualityComparer.Instance);
        var flat = new List<Paragraph>();
        var rootContainer = new HeaderFooterContainerAddress(story, []);
        var work = new Stack<(Block? Block, TableCell? Cell, HeaderFooterContainerAddress Container, string Path)>();
        ValidateWrappers(result.Roots, story, wrapperOwners, "roots");
        PushBlocks(result.Roots, rootContainer, "roots");
        while (work.TryPop(out var item))
        {
            if (item.Cell is { } cell)
            {
                Own(cell, item.Path, item.Container.Path[^1].Row);
                var content = contentOverrides is not null && contentOverrides.TryGetValue(cell, out var replacement)
                    ? replacement : new CellContent(cell.Paragraphs.ToArray(), cell.NestedTables.ToArray(), cell.NestedTableParagraphOffsets.ToArray());
                result.Cells.Add(cell, content); result.Containers.Add(cell, item.Container); result.CellPaths.Add(cell, item.Path);
                Block[] blocks;
                try { blocks = content.Blocks(); }
                catch (HeaderFooterIntegrityException error) { throw Locate(error, item.Path, cell); }
                ValidateWrappers(blocks, cell, wrapperOwners, $"{item.Path}/blocks");
                PushBlocks(blocks, item.Container, $"{item.Path}/blocks");
                continue;
            }
            var block = item.Block!;
            object blockOwner = (object?)item.Container.Cell ?? story;
            if (block is not Paragraph && block is not Table)
                throw Error("BlockKind", "Ordered stories support only paragraphs and tables.", item.Path, "Paragraph or Table", block, blockOwner);
            Own(block, item.Path, blockOwner); result._wrappers.Add(block, (block.BlockContentControl, block.BlockCustomXml));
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
                if (row is not null) result.RowControls[row] = rowControlOverrides is not null && rowControlOverrides.TryGetValue(row, out var control) ? control : row.RowContentControl;
            TableContentControlGroups.Validate(rows, row => result.RowControls[row], table, wrapperOwners, $"{item.Path}/rows");
            for (var index = 0; index < rows.Length; index++)
            {
                var row = rows[index]; var path = $"{item.Path}/rows/{index}";
                if (row is null) throw Error("NullNode", "An ordered table contains a null row.", path, "TableRow", null, table);
                Own(row, path, table);
                var cells = cellOverrides is not null && cellOverrides.TryGetValue(row, out var replacementCells)
                    ? replacementCells : row.Cells.ToArray();
                result.RowCells.Add(row, cells);
                result.ControlPaths[row] = $"{path}/rowContentControl";
                foreach (var member in cells)
                    if (member is not null) result.CellControls[member] = cellControlOverrides is not null && cellControlOverrides.TryGetValue(member, out var control) ? control : member.CellContentControl;
                TableContentControlGroups.Validate(cells, cell => result.CellControls[cell], row, wrapperOwners, $"{path}/cells");
            }
            for (var rowIndex = rows.Length - 1; rowIndex >= 0; rowIndex--)
            {
                var row = rows[rowIndex]; var cells = result.RowCells[row];
                for (var cellIndex = cells.Length - 1; cellIndex >= 0; cellIndex--)
                {
                    var path = $"{item.Path}/rows/{rowIndex}/cells/{cellIndex}";
                    if (cells[cellIndex] is not { } target) throw Error("NullNode", "An ordered row contains a null cell.", path, "TableCell", null, row);
                    result.ControlPaths[target] = $"{path}/cellContentControl";
                    var steps = item.Container.Path.Append(new HeaderFooterCellPathStep(table, row, target, result.RowControls[row], result.CellControls[target]));
                    work.Push((null, target, new(story, steps), path));
                }
            }
        }
        result.Flat = flat.ToArray();
        return result;

        void Own(object node, string path, object owner)
        {
            if (!owned.Add(node)) throw Error("DuplicateOwnership", "A story node is owned twice or forms a cycle.", path, "unique ownership", node, owner);
        }
        void PushBlocks(IReadOnlyList<Block> blocks, HeaderFooterContainerAddress owner, string path)
        {
            for (var index = blocks.Count - 1; index >= 0; index--)
            {
                if (blocks[index] is null) throw Error("NullNode", "An ordered container contains a null block.", $"{path}/{index}", "Paragraph or Table", null, (object?)owner.Cell ?? story);
                work.Push((blocks[index], null, owner, $"{path}/{index}"));
            }
        }
    }

    private static void ValidateWrappers(IReadOnlyList<Block> blocks, object owner, Dictionary<object, object> owners, string path)
    {
        object? previous = null;
        var completed = new HashSet<object>(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < blocks.Count; index++)
        {
            var block = blocks[index]; var blockPath = $"{path}/{index}";
            if (block is null) throw Error("NullNode", "An ordered container contains a null block.", blockPath, "Paragraph or Table", null, owner);
            if (block.BlockContentControl is { Parent: not null }
                || block.BlockContentControl is not null && block.BlockCustomXml is not null)
                throw Error("UnsupportedWrapper", "Only a single direct SDT or custom XML wrapper is supported.", $"{blockPath}/wrapper", "single direct wrapper", block, owner);
            object? wrapper = (object?)block.BlockContentControl ?? block.BlockCustomXml;
            if (!ReferenceEquals(wrapper, previous))
            {
                if (previous is not null) completed.Add(previous);
                if (wrapper is not null && completed.Contains(wrapper))
                    throw Error("WrapperBoundary", "A wrapper group must be contiguous inside one container.", $"{blockPath}/wrapper", "contiguous group", wrapper, owner);
                previous = wrapper;
            }
            if (wrapper is null) continue;
            if (owners.TryGetValue(wrapper, out var priorOwner) && !ReferenceEquals(priorOwner, owner))
                throw Error("WrapperBoundary", "A wrapper cannot span distinct story containers.", $"{blockPath}/wrapper", priorOwner, owner, block);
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
        foreach (var pair in RowControls)
            if (!active.RowControls.ContainsKey(pair.Key) && !ReferenceEquals(pair.Key.RowContentControl, pair.Value))
                throw Error("StagedStructureChanged", "A detached row control changed after preparation.", ControlPaths[pair.Key], pair.Value, pair.Key.RowContentControl, pair.Key);
        foreach (var pair in CellControls)
            if (!active.CellControls.ContainsKey(pair.Key) && !ReferenceEquals(pair.Key.CellContentControl, pair.Value))
                throw Error("StagedStructureChanged", "A detached cell control changed after preparation.", ControlPaths[pair.Key], pair.Value, pair.Key.CellContentControl, pair.Key);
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
        foreach (var pair in RowControls)
            if (!other.RowControls.TryGetValue(pair.Key, out var control) || !ReferenceEquals(pair.Value, control))
                return new(false, "OutOfBandStructure", "Row control ownership changed outside its edit API.", ControlPaths[pair.Key], pair.Value, control, pair.Key);
        foreach (var pair in CellControls)
            if (!other.CellControls.TryGetValue(pair.Key, out var control) || !ReferenceEquals(pair.Value, control))
                return new(false, "OutOfBandStructure", "Cell control ownership changed outside its edit API.", ControlPaths[pair.Key], pair.Value, control, pair.Key);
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
        && RowControls.Count == other.RowControls.Count && RowControls.All(pair => other.RowControls.TryGetValue(pair.Key, out var value) && ReferenceEquals(pair.Value, value))
        && CellControls.Count == other.CellControls.Count && CellControls.All(pair => other.CellControls.TryGetValue(pair.Key, out var value) && ReferenceEquals(pair.Value, value))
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
