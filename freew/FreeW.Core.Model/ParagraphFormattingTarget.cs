namespace FreeW.Core.Model;

/// <summary>
/// A paragraph-properties destination with its original document and container ownership. An
/// equal-data table, section or story replacement does not inherit this destination's authority.
/// </summary>
public sealed class ParagraphFormattingTarget
{
    private readonly TextDocument _document;
    private readonly int _blockIndex;
    private readonly CellOwner? _cell;
    private readonly StoryOwner? _story;
    private readonly BodyTableParagraphOwnerPath? _bodyPath;
    private readonly HeaderFooterWrapperOwnership _paragraphWrapper;

    private sealed record CellOwner(int RowIndex, int Column, Table Table, TableRow Row, TableCell Cell,
        TableContentControl? RowControl, TableContentControl? CellControl, HeaderFooterWrapperOwnership Wrapper);
    private sealed record StoryOwner(int SectionIndex, bool Final, Section? Section, SectionHeadersFooters Store,
        int Slot, HeaderFooter Story, HeaderFooterParagraphAddress? OrderedAddress);

    private ParagraphFormattingTarget(TextDocument document, int blockIndex, int ordinal, Paragraph source,
        CellOwner? cell = null, StoryOwner? story = null, BodyTableParagraphOwnerPath? bodyPath = null)
    {
        _document = document; _blockIndex = blockIndex; Ordinal = ordinal; Paragraph = source;
        _cell = cell; _story = story; _bodyPath = bodyPath; _paragraphWrapper = new(source);
        Validate(document);
    }

    public Paragraph Paragraph { get; }
    public int Ordinal { get; }

    public static ParagraphFormattingTarget ForBody(TextDocument document, int blockIndex, Paragraph source)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(source);
        return new(document, blockIndex, blockIndex, source);
    }

    /// <summary>The column is the cell's logical grid start, including horizontally merged cells.</summary>
    public static ParagraphFormattingTarget ForCell(TextDocument document, int tableIndex, int rowIndex,
        int cellStartColumn, int paragraphIndex, Paragraph source)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(source);
        if (tableIndex < 0 || tableIndex >= document.Blocks.Count || document.Blocks[tableIndex] is not Table table
            || !TableCellCommandAddress.TryGetCell(document, tableIndex, rowIndex, cellStartColumn, out var cell))
            throw Stale();
        var row = table.Rows[rowIndex];
        return new(document, tableIndex, paragraphIndex, source,
            new(rowIndex, cellStartColumn, table, row, cell, row.RowContentControl, cell.CellContentControl, new(table)));
    }

    /// <summary>Each ancestor enters an exact parent cell's NestedTables[index]; grid columns
    /// denote cell starts, never flattened paragraph ordinals. Header/footer paths use their own factory.</summary>
    public static ParagraphFormattingTarget ForCellPath(TextDocument document, int tableIndex,
        IReadOnlyList<(int RowIndex, int CellStartColumn, int NestedTableIndex)> ancestors,
        int rowIndex, int cellStartColumn, int paragraphIndex, Paragraph source)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(ancestors);
        ArgumentNullException.ThrowIfNull(source);
        if (ancestors.Count == 0) return ForCell(document, tableIndex, rowIndex, cellStartColumn, paragraphIndex, source);
        var path = BodyTableParagraphOwnerPath.Capture(document, tableIndex, ancestors);
        var table = path.Resolve(document, tableIndex);
        var cell = BodyTableParagraphOwnerPath.CellAt(table, rowIndex, cellStartColumn) ?? throw Stale();
        var row = table.Rows[rowIndex];
        return new(document, tableIndex, paragraphIndex, source,
            new(rowIndex, cellStartColumn, table, row, cell, row.RowContentControl, cell.CellContentControl, new(table)),
            bodyPath: path);
    }

    /// <summary>Slot order: Header, Footer, FirstHeader, FirstFooter, EvenHeader, EvenFooter.</summary>
    public static ParagraphFormattingTarget ForHeaderFooter(TextDocument document, int sectionIndex,
        bool useFinalSectionStore, int slot, int paragraphIndex, Paragraph source)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(source);
        var sections = document.Sections;
        if (sectionIndex < 0 || sectionIndex >= sections.Count
            || (useFinalSectionStore && sectionIndex != sections.Count - 1)) throw Stale();
        var section = sections[sectionIndex];
        var final = useFinalSectionStore || ReferenceEquals(section.HeadersFooters, document.FinalSectionHeadersFooters);
        var store = section.HeadersFooters;
        var story = Slot(store, slot) ?? throw Stale();
        HeaderFooter.ValidateOrderedDocumentOwnership(document);
        story.EnsureValidStructure();
        return new(document, -1, paragraphIndex, source, story: new(sectionIndex, final, final ? null : section,
            store, slot, story, story.HasOrderedBlocks ? story.ResolveParagraph(paragraphIndex) : null));
    }

    /// <summary>Includes both source identity and all enclosing owners, independent of paragraph values.</summary>
    public bool HasSameOwner(ParagraphFormattingTarget other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return IsCurrent && other.IsCurrent && ReferenceEquals(_document, other._document)
            && ReferenceEquals(Paragraph, other.Paragraph) && _blockIndex == other._blockIndex && Ordinal == other.Ordinal
            && (_bodyPath is null ? other._bodyPath is null : other._bodyPath is not null && _bodyPath.SamePath(other._bodyPath))
            && ReferenceEquals(_cell?.Cell, other._cell?.Cell) && _cell?.RowIndex == other._cell?.RowIndex
            && _cell?.Column == other._cell?.Column && ReferenceEquals(_story?.Store, other._story?.Store)
            && _story?.Slot == other._story?.Slot;
    }

    public bool IsCurrent
    {
        get { try { Validate(_document); return true; } catch (InvalidOperationException) { return false; } }
    }

    public bool CanFormat
    {
        get { try { Validate(_document); ValidateAvailability(); return true; } catch (InvalidOperationException) { return false; } }
    }

    /// <summary>Checks an initial named paragraph-style edit against this original owner and the
    /// same tracked-revision policy used when the command executes. No catalog entry is seeded.</summary>
    public bool CanApplyLinkedStyle(string styleId)
    {
        if (string.IsNullOrWhiteSpace(styleId)) return false;
        try
        {
            Validate(_document);
            ValidateAvailability();
            TrackedFormattingRevisionFactory.ValidateParagraphStyleChange(_document, Paragraph, styleId);
            return true;
        }
        catch (InvalidOperationException) { return false; }
    }

    public bool ContinuesNumberList
    {
        get
        {
            Validate(_document);
            var previous = _cell is { } cell ? cell.Cell.Paragraphs.ElementAtOrDefault(Ordinal - 1)
                : _story is { } story ? story.Story.Paragraphs.ElementAtOrDefault(Ordinal - 1)
                : Ordinal > 0 ? _document.Blocks[Ordinal - 1] as Paragraph : null;
            return previous?.Formatting.ListKind == ListKind.Number;
        }
    }

    // Ordered header/footer transitions are not represented by this bounded replay protocol.
    // Their ordinary strict ownership checks remain in force.
    internal bool CanRecordReplay => _story is null;
    internal void CaptureReplayOwnership(DocumentOwnershipCapture capture)
    {
        capture.BlockAt(_document, _blockIndex); capture.Block(Paragraph);
        if (_cell is { } cell) capture.Cell(cell.Table, cell.Row, cell.Cell);
        _bodyPath?.CaptureReplayOwnership(capture);
    }
    internal void ValidateReplayStage(TextDocument document, DocumentOwnershipView view, bool apply) =>
        ValidateReplayStageCore(document, view, apply, checkAllRunControls: true);

    // Container ownership/locks only. The formatting command must separately validate its
    // selected literal ranges and controls; this does not add HF replay certification.
    internal void ValidateSelectedRunContainerReplayStage(TextDocument document, DocumentOwnershipView view, bool apply) =>
        ValidateReplayStageCore(document, view, apply, checkAllRunControls: false);

    private void ValidateReplayStageCore(TextDocument document, DocumentOwnershipView view, bool apply, bool checkAllRunControls)
    {
        if (_story is not null || !ReferenceEquals(document, _document)
            || !_paragraphWrapper.SameOwner(view.Wrapper(Paragraph))) throw Stale();
        if (_cell is not { } target)
        {
            if (!ReferenceEquals(view.BlockAt(document, _blockIndex), Paragraph)) throw Stale();
        }
        else
        {
            var table = _bodyPath?.ResolveReplay(document, _blockIndex, view) ?? view.BlockAt(document, _blockIndex) as Table;
            if (!ReferenceEquals(table, target.Table)
                || !target.Wrapper.SameOwner(view.Wrapper(target.Table))
                || !ReferenceEquals(view.Read<TableRow>(target.Table, "rows").ElementAtOrDefault(target.RowIndex), target.Row)
                || !ReferenceEquals(view.CellAt(target.Table, target.RowIndex, target.Column), target.Cell)
                || !ReferenceEquals(view.Read<TableContentControl?>(target.Row, "control")[0], target.RowControl)
                || !ReferenceEquals(view.Read<TableContentControl?>(target.Cell, "control")[0], target.CellControl)
                || !ReferenceEquals(view.Read<Paragraph>(target.Cell, "paragraphs").ElementAtOrDefault(Ordinal), Paragraph)) throw Stale();
        }
        if (!apply) return;
        _bodyPath?.ValidateReplayAvailability(view);
        CheckRecordedBlock(Paragraph);
        if (checkAllRunControls && view.Read<ContentControl?>(Paragraph, "controls").Any(control => Locked(control?.LockMode))) throw LockedError();
        if (_cell is { } owner)
        {
            CheckRecordedBlock(owner.Table);
            if (Locked(view.Read<TableContentControl?>(owner.Row, "control")[0]?.Properties.LockMode)
                || Locked(view.Read<TableContentControl?>(owner.Cell, "control")[0]?.Properties.LockMode)) throw LockedError();
        }
        void CheckRecordedBlock(Block block)
        {
            var seen = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
            for (var control = view.Read<BlockContentControl?>(block, "block-control")[0]; control is not null; control = control.Parent)
                if (!seen.Add(control) || Locked(control.LockMode)) throw LockedError();
        }
    }

    internal void Validate(TextDocument document)
    {
        if (!ReferenceEquals(document, _document)
            || !_paragraphWrapper.SameOwner(new HeaderFooterWrapperOwnership(Paragraph))) throw Stale();
        if (_story is { } story)
        {
            var sections = document.Sections;
            if (story.SectionIndex >= sections.Count
                || (story.Final ? story.SectionIndex != sections.Count - 1
                    : !ReferenceEquals(sections[story.SectionIndex], story.Section))
                || !ReferenceEquals(sections[story.SectionIndex].HeadersFooters, story.Store)
                || !ReferenceEquals(Slot(story.Store, story.Slot), story.Story)) throw Stale();
            HeaderFooter.ValidateOrderedDocumentOwnership(document);
            story.Story.EnsureValidStructure();
            if (story.OrderedAddress is { } address)
            {
                if (!ReferenceEquals(address.Paragraph, Paragraph) || !story.Story.TryGetFlatIndex(address, out _)) throw Stale();
            }
            else if (story.Story.HasOrderedBlocks || Ordinal < 0 || Ordinal >= story.Story.Paragraphs.Count
                || !ReferenceEquals(story.Story.Paragraphs[Ordinal], Paragraph)) throw Stale();
            return;
        }
        if (_blockIndex < 0 || _blockIndex >= document.Blocks.Count) throw Stale();
        if (_cell is not { } target)
        {
            if (!ReferenceEquals(document.Blocks[_blockIndex], Paragraph)) throw Stale();
            return;
        }
        var ownedTable = _bodyPath?.Resolve(document, _blockIndex) ?? document.Blocks[_blockIndex] as Table;
        if (!ReferenceEquals(ownedTable, target.Table)
            || !target.Wrapper.SameOwner(new HeaderFooterWrapperOwnership(target.Table))
            || target.RowIndex >= target.Table.Rows.Count || !ReferenceEquals(target.Table.Rows[target.RowIndex], target.Row)
            || BodyTableParagraphOwnerPath.CellAt(target.Table, target.RowIndex, target.Column) is not { } cell
            || !ReferenceEquals(cell, target.Cell) || !ReferenceEquals(target.Row.RowContentControl, target.RowControl)
            || !ReferenceEquals(cell.CellContentControl, target.CellControl)
            || Ordinal < 0 || Ordinal >= cell.Paragraphs.Count || !ReferenceEquals(cell.Paragraphs[Ordinal], Paragraph)) throw Stale();
    }

    internal void ValidateAvailability() => ValidateAvailabilityCore(checkAllRunControls: true);

    // Not complete range permission: callers must check selected runs/controls themselves.
    internal void ValidateSelectedRunContainerAvailability() => ValidateAvailabilityCore(checkAllRunControls: false);

    private void ValidateAvailabilityCore(bool checkAllRunControls)
    {
        CheckBlock(Paragraph);
        if (checkAllRunControls && Paragraph.Runs.Any(run => Locked(run.Control?.LockMode))) throw LockedError();
        if (_cell is { } cell) CheckCell(cell.Table, cell.Row, cell.Cell);
        _bodyPath?.ValidateAvailability();
        if (_story is { } story)
        {
            if (story.Story.IsReadOnly) throw LockedError();
            if (story.OrderedAddress is { } address)
                foreach (var step in address.Container.Path) CheckCell(step.Table, step.Row, step.Cell);
        }
    }

    private static void CheckCell(Table table, TableRow row, TableCell cell)
    {
        CheckBlock(table);
        if (Locked(row.RowContentControl?.Properties.LockMode) || Locked(cell.CellContentControl?.Properties.LockMode))
            throw LockedError();
    }
    private static void CheckBlock(Block block)
    {
        var seen = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
        for (var control = block.BlockContentControl; control is not null; control = control.Parent)
            if (!seen.Add(control) || Locked(control.LockMode)) throw LockedError();
    }
    private static bool Locked(ContentControlLockMode? mode) =>
        mode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked;
    private static HeaderFooter? Slot(SectionHeadersFooters store, int slot) => slot switch
    { 0 => store.Header, 1 => store.Footer, 2 => store.FirstHeader, 3 => store.FirstFooter,
        4 => store.EvenHeader, 5 => store.EvenFooter, _ => null };
    private static InvalidOperationException Stale() => new("The paragraph formatting target no longer has its original source owner.");
    private static InvalidOperationException LockedError() => new("The source paragraph is locked against formatting edits.");
}
