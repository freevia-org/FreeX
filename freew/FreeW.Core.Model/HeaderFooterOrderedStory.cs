namespace FreeW.Core.Model;

/// <summary>An ordered-story integrity failure; the supplied graph is left untouched.</summary>
public sealed class HeaderFooterIntegrityException(string reason, string message, string? path = null, object? expected = null, object? actual = null, object? owner = null) : InvalidOperationException(message)
{
    public string Reason { get; } = reason;
    public string? Path { get; } = path;
    public object? Expected { get; } = expected;
    public object? Actual { get; } = actual;
    public object? Owner { get; } = owner;
}

/// <summary>Integrity diagnostics use a logical model path and preserve the actual owning node reference.</summary>
public sealed record HeaderFooterValidation(bool IsValid, string? Reason = null, string? Message = null,
    string? Path = null, object? Expected = null, object? Actual = null, object? Owner = null);

// Wrapper metadata is immutable, but a detached block can acquire a different wrapper instance.
// Capture references now; rereading the same block later would erase its address's original owner.
internal sealed class HeaderFooterWrapperOwnership
{
    private readonly BlockContentControl[] _controls;
    private readonly BlockCustomXml? _customXml;
    internal HeaderFooterWrapperOwnership(Block block)
    {
        var controls = new List<BlockContentControl>();
        var seen = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
        for (var control = block.BlockContentControl; control is not null; control = control.Parent)
        {
            if (!seen.Add(control))
                throw new HeaderFooterIntegrityException("WrapperCycle", "Wrapper ownership contains a cycle.", "wrapper", owner: block);
            controls.Add(control);
        }
        _controls = controls.ToArray(); _customXml = block.BlockCustomXml;
    }
    internal bool SameOwner(HeaderFooterWrapperOwnership other) => ReferenceEquals(_customXml, other._customXml)
        && HeaderFooterStoryStructure.SameReferences(_controls, other._controls);
}

/// <summary>One identity-based step from an outer table into a cell, including nested tables.</summary>
public sealed class HeaderFooterCellPathStep
{
    internal HeaderFooterCellPathStep(Table table, TableRow row, TableCell cell, TableContentControl? rowControl, TableContentControl? cellControl)
    { Table = table; Row = row; Cell = cell; _ownership = new(table); _rowControl = rowControl; _cellControl = cellControl; }
    private readonly TableContentControl? _rowControl;
    private readonly TableContentControl? _cellControl;
    private readonly HeaderFooterWrapperOwnership _ownership;
    internal bool SameOwner(HeaderFooterCellPathStep other) => ReferenceEquals(Table, other.Table)
        && ReferenceEquals(Row, other.Row) && ReferenceEquals(Cell, other.Cell) && _ownership.SameOwner(other._ownership)
        && ReferenceEquals(_rowControl, other._rowControl) && ReferenceEquals(_cellControl, other._cellControl);
    public Table Table { get; }
    public TableRow Row { get; }
    public TableCell Cell { get; }
}

/// <summary>A story root or cell container. Table-wrapper ownership is captured at every ancestor step; indices are not identity.</summary>
public sealed class HeaderFooterContainerAddress
{
    internal HeaderFooterContainerAddress(HeaderFooter story, IEnumerable<HeaderFooterCellPathStep> path)
    { Story = story; Path = Array.AsReadOnly(path.ToArray()); }
    public HeaderFooter Story { get; }
    public IReadOnlyList<HeaderFooterCellPathStep> Path { get; }
    public TableCell? Cell => Path.Count == 0 ? null : Path[^1].Cell;

    internal bool SameContainer(HeaderFooterContainerAddress other) => ReferenceEquals(Story, other.Story)
        && Path.Count == other.Path.Count && Path.Zip(other.Path).All(pair => pair.First.SameOwner(pair.Second));
}

/// <summary>A paragraph identity including its direct wrapper owner and containing table ownership chain.</summary>
public sealed class HeaderFooterParagraphAddress
{
    internal HeaderFooterParagraphAddress(HeaderFooterContainerAddress container, Paragraph paragraph)
    { Container = container; Paragraph = paragraph; _ownership = new(paragraph); }
    private readonly HeaderFooterWrapperOwnership _ownership;
    internal bool SameOwner(HeaderFooterParagraphAddress other) => ReferenceEquals(Paragraph, other.Paragraph)
        && Container.SameContainer(other.Container) && _ownership.SameOwner(other._ownership);
    public HeaderFooterContainerAddress Container { get; }
    public Paragraph Paragraph { get; }
}

/// <summary>A table identity including its direct wrapper owner and containing table ownership chain.</summary>
public sealed class HeaderFooterTableAddress
{
    internal HeaderFooterTableAddress(HeaderFooterContainerAddress container, Table table)
    { Container = container; Table = table; _ownership = new(table); }
    private readonly HeaderFooterWrapperOwnership _ownership;
    internal bool SameOwner(HeaderFooterTableAddress other) => ReferenceEquals(Table, other.Table)
        && Container.SameContainer(other.Container) && _ownership.SameOwner(other._ownership);
    public HeaderFooterContainerAddress Container { get; }
    public Table Table { get; }
}

public sealed class HeaderFooterRowAddress
{
    internal HeaderFooterRowAddress(HeaderFooterTableAddress table, TableRow row, TableContentControl? control)
    { Table = table; Row = row; _control = control; }
    private readonly TableContentControl? _control;
    internal bool HasOwner(TableContentControl? control) => ReferenceEquals(_control, control);
    public HeaderFooterTableAddress Table { get; }
    public TableRow Row { get; }
}

/// <summary>A validated range in a particular structure generation; use a new range after any edit.</summary>
public sealed class HeaderFooterBlockRange
{
    internal HeaderFooterBlockRange(HeaderFooterContainerAddress container, int start, int count, long generation)
    { Container = container; Start = start; Count = count; Generation = generation; }
    public HeaderFooterContainerAddress Container { get; }
    public int Start { get; }
    public int Count { get; }
    internal long Generation { get; }
}

public sealed partial class HeaderFooter
{
    private List<Block>? _orderedRoots;
    private IReadOnlyList<Block>? _orderedView;
    private HeaderFooterStoryStructure? _acceptedStructure;
    private long _structureGeneration;

    /// <summary>Opt-in ownership mode; existing constructors and direct legacy List construction never enable it.</summary>
    public bool HasOrderedBlocks => _orderedRoots is not null;

    /// <summary>Canonical roots, or null for legacy stories. The root collection itself cannot be mutated.</summary>
    public IReadOnlyList<Block>? OrderedBlocks
    {
        get { if (HasOrderedBlocks) EnsureValidStructure(); return _orderedView; }
    }

    /// <summary>
    /// Adopts supplied block objects into an ordered story after complete validation; copies the input
    /// sequence, not the nodes. A copy/unlink caller must clone its graph first. Import is not enabled here.
    /// Legacy IO/transformation/rendering consumers still require migration before they can consume this mode.
    /// </summary>
    public static HeaderFooter FromOrderedBlocks(IEnumerable<Block> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var story = new HeaderFooter { _orderedRoots = roots.ToList() };
        story._orderedView = story._orderedRoots.AsReadOnly();
        var structure = HeaderFooterStoryStructure.Capture(story, story._orderedRoots);
        story.Paragraphs.AddRange(structure.Flat);
        story._acceptedStructure = structure;
        return story;
    }

    public HeaderFooterValidation ValidateStructure()
    {
        if (!HasOrderedBlocks) return new(true); // Legacy custom flat order and Table construction remain valid.
        try
        {
            var current = HeaderFooterStoryStructure.Capture(this, _orderedRoots!);
            if (!_acceptedStructure!.SameStructure(current))
                return _acceptedStructure.DescribeDifference(current);
            if (!HeaderFooterStoryStructure.SameReferences(current.Flat, Paragraphs))
            {
                var index = 0;
                while (index < current.Flat.Length && index < Paragraphs.Count && ReferenceEquals(current.Flat[index], Paragraphs[index])) index++;
                return new(false, "FlatProjection", "Paragraph aliases differ from canonical story traversal.",
                    $"paragraphs/{index}", index < current.Flat.Length ? current.Flat[index] : null,
                    index < Paragraphs.Count ? Paragraphs[index] : null);
            }
            return new(true);
        }
        catch (HeaderFooterIntegrityException error) { return new(false, error.Reason, error.Message, error.Path, error.Expected, error.Actual, error.Owner); }
    }

    public void EnsureValidStructure()
    {
        var validation = ValidateStructure();
        if (!validation.IsValid) throw new HeaderFooterIntegrityException(validation.Reason!, validation.Message!, validation.Path, validation.Expected, validation.Actual, validation.Owner);
    }

    private HeaderFooterStoryStructure OrderedStructure()
    {
        if (!HasOrderedBlocks) throw new InvalidOperationException("This API requires an explicitly ordered story.");
        EnsureValidStructure();
        return _acceptedStructure!;
    }

    private Table? OrderedTableAlias()
    {
        var roots = OrderedStructure().Roots;
        Table? table = null;
        foreach (var block in roots)
        {
            if (block is Table candidate) { if (table is not null) return null; table = candidate; }
            else if (block is not Paragraph { Runs.Count: 0 }) return null;
        }
        return table;
    }

    public HeaderFooterParagraphAddress ResolveParagraph(int flatIndex)
    {
        var structure = OrderedStructure();
        if (flatIndex < 0 || flatIndex >= structure.Flat.Length) throw new ArgumentOutOfRangeException(nameof(flatIndex));
        return structure.Paragraphs[structure.Flat[flatIndex]];
    }

    public bool TryGetFlatIndex(HeaderFooterParagraphAddress address, out int index)
    {
        ArgumentNullException.ThrowIfNull(address);
        var structure = OrderedStructure(); index = -1;
        if (!structure.Paragraphs.TryGetValue(address.Paragraph, out var current)
            || !current.SameOwner(address)) return false;
        index = Array.FindIndex(structure.Flat, paragraph => ReferenceEquals(paragraph, address.Paragraph));
        return index >= 0;
    }

    public HeaderFooterTableAddress ResolveTable(Table table)
    {
        ArgumentNullException.ThrowIfNull(table);
        if (!OrderedStructure().Tables.TryGetValue(table, out var address))
            throw new HeaderFooterIntegrityException("StaleAddress", "The table does not belong to this story.");
        return address;
    }

    public HeaderFooterRowAddress ResolveRow(TableRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        var structure = OrderedStructure();
        foreach (var pair in structure.Rows)
            if (pair.Value.Any(candidate => ReferenceEquals(candidate, row))) return new(structure.Tables[pair.Key], row, structure.RowControls[row]);
        throw new HeaderFooterIntegrityException("StaleAddress", "The row does not belong to this story.");
    }

    public HeaderFooterBlockRange RootRange(int start, int count) =>
        Range(new HeaderFooterContainerAddress(this, []), start, count);

    public HeaderFooterBlockRange CellRange(HeaderFooterContainerAddress cell, int start, int count)
    {
        ArgumentNullException.ThrowIfNull(cell);
        if (cell.Cell is null) throw new ArgumentException("A cell address is required.", nameof(cell));
        return Range(cell, start, count);
    }

    private HeaderFooterBlockRange Range(HeaderFooterContainerAddress container, int start, int count)
    {
        var blocks = OrderedStructure().Content(container);
        ValidateRange(start, count, blocks.Count);
        return new(container, start, count, _structureGeneration);
    }

    internal static void ValidateRange(int start, int count, int length)
    {
        if (start < 0 || count < 0 || start > length || count > length - start)
            throw new ArgumentOutOfRangeException(nameof(start), "The requested range is outside its container.");
    }

    public bool CanSpliceParagraphs(int firstFlatIndex, int removeCount)
    {
        var structure = OrderedStructure();
        if (firstFlatIndex < 0 || firstFlatIndex >= structure.Flat.Length || removeCount <= 0) return false;
        var address = structure.Paragraphs[structure.Flat[firstFlatIndex]];
        var blocks = structure.Content(address.Container);
        var index = HeaderFooterStoryStructure.IndexOfReference(blocks, address.Paragraph);
        return ParagraphSegment(blocks, index, removeCount);
    }

    internal static bool ParagraphSegment(IReadOnlyList<Block> blocks, int start, int count)
    {
        if (start < 0 || count <= 0 || count > blocks.Count - start || blocks[start] is not Paragraph first) return false;
        for (var index = start; index < start + count; index++)
            if (blocks[index] is not Paragraph paragraph
                || !ReferenceEquals(first.BlockContentControl, paragraph.BlockContentControl)
                || !ReferenceEquals(first.BlockCustomXml, paragraph.BlockCustomXml)) return false;
        return true;
    }
}
