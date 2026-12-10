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
    private readonly ShapeOwner? _shape;
    private readonly HeaderFooterWrapperOwnership _paragraphWrapper;

    private sealed record CellOwner(int RowIndex, int Column, Table Table, TableRow Row, TableCell Cell,
        TableContentControl? RowControl, TableContentControl? CellControl, HeaderFooterWrapperOwnership Wrapper);
    private sealed record StoryOwner(int SectionIndex, bool Final, Section? Section, SectionHeadersFooters Store,
        int Slot, HeaderFooter Story, HeaderFooterParagraphAddress? OrderedAddress);
    private sealed record ShapeOwner(ShapeTextSourceTarget Target, RevisionList.ParagraphPropertiesOwner SourceOwner,
        Run[] Runs, NoteRunState[] RunStates, ParagraphReplayPolicy InitialPolicy);

    private ParagraphFormattingTarget(TextDocument document, int blockIndex, int ordinal, Paragraph source,
        CellOwner? cell = null, StoryOwner? story = null, BodyTableParagraphOwnerPath? bodyPath = null,
        ShapeOwner? shape = null)
    {
        _document = document; _blockIndex = blockIndex; Ordinal = ordinal; Paragraph = source;
        _cell = cell; _story = story; _bodyPath = bodyPath; _shape = shape; _paragraphWrapper = new(source);
        Validate(document);
    }

    public Paragraph Paragraph { get; }
    public int Ordinal { get; }

    public static ParagraphFormattingTarget ForBody(TextDocument document, int blockIndex, Paragraph source)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(source);
        return new(document, blockIndex, blockIndex, source);
    }

    /// <summary>One exact header/footer textbox paragraph. New edits admit only ordinary,
    /// untracked literal source; accepted inverse history retains its original source authority.</summary>
    public static ParagraphFormattingTarget ForShape(ShapeTextSourceTarget target, int paragraphIndex, Paragraph source)
    {
        ArgumentNullException.ThrowIfNull(target); ArgumentNullException.ThrowIfNull(source);
        if (target.IsBody) throw Stale();
        target.ValidateSource(target.Document); target.ValidateParagraph(paragraphIndex, source);
        var owner = RevisionList.CaptureUniqueParagraphSourceOwner(target.Document, source, target.Shape) ?? throw Stale();
        return new(target.Document, -1, paragraphIndex, source, shape: new(target, owner,
            source.Runs.ToArray(), source.Runs.Select(run => new NoteRunState(run)).ToArray(), new(source)));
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
            && _story?.Slot == other._story?.Slot && SameShapeOwner(other);
    }

    private bool SameShapeOwner(ParagraphFormattingTarget other) => _shape is not { } shape ? other._shape is null
        : other._shape is { } second && ReferenceEquals(shape.Target.AnchorParagraph, second.Target.AnchorParagraph)
            && ReferenceEquals(shape.Target.AnchorRun, second.Target.AnchorRun)
            && ReferenceEquals(shape.Target.Shape, second.Target.Shape)
            && shape.Target.ChildPath.SequenceEqual(second.Target.ChildPath);

    internal ParagraphReplayPolicy? CaptureShapeParagraphPolicy()
    {
        if (_shape is not { } shape) return null;
        Validate(_document);
        if (!shape.InitialPolicy.SameValues(new(Paragraph))) throw Stale();
        return shape.InitialPolicy;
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
            var previous = _shape is { } shape ? shape.Target.Shape.TextParagraphs.ElementAtOrDefault(Ordinal - 1)
                : _cell is { } cell ? cell.Cell.Paragraphs.ElementAtOrDefault(Ordinal - 1)
                : _story is { } story ? story.Story.Paragraphs.ElementAtOrDefault(Ordinal - 1)
                : Ordinal > 0 ? _document.Blocks[Ordinal - 1] as Paragraph : null;
            return previous?.Formatting.ListKind == ListKind.Number;
        }
    }

    // Root header/footer paragraph targets retain strict ordinary ownership. Shape targets use
    // their existing source-bound drawing replay protocol through the context overloads below.
    internal bool CanRecordReplay => _story is null;
    internal void CaptureReplayOwnership(DocumentOwnershipCapture capture)
    {
        if (_shape is not null) throw Stale(); // Shape replay requires the real command context.
        capture.BlockAt(_document, _blockIndex); capture.Block(Paragraph);
        if (_cell is { } cell) capture.Cell(cell.Table, cell.Row, cell.Cell);
        _bodyPath?.CaptureReplayOwnership(capture);
    }
    internal void CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        if (_shape is not { } shape) { CaptureReplayOwnership(capture); return; }
        shape.Target.CaptureReplayOwnership(capture, context); capture.Block(Paragraph);
    }
    internal void ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        if (_shape is not { } shape) { ValidateReplayStage(context.Document, view, apply); return; }
        if (!ReferenceEquals(context.Document, _document) || !_paragraphWrapper.SameOwner(view.Wrapper(Paragraph))) throw Stale();
        shape.Target.ValidateReplayStage(context, view, apply);
        if (!ReferenceEquals(view.Read<Paragraph>(shape.Target.Shape, "text").ElementAtOrDefault(Ordinal), Paragraph)
            || !view.Read<Run>(Paragraph, "runs").SequenceEqual(shape.Runs, ReferenceEqualityComparer.Instance)
            || !view.Read<NoteRunState>(Paragraph, "note-runs").SequenceEqual(shape.RunStates)) throw Stale();
        if (apply) ValidateShapeAvailability(shape);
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
        if (_shape is { } shape)
        {
            shape.Target.ValidateSource(document); shape.Target.ValidateParagraph(Ordinal, Paragraph);
            var owner = RevisionList.CaptureUniqueParagraphSourceOwner(document, Paragraph, shape.Target.Shape);
            if (owner is null || !shape.SourceOwner.SameSource(owner)
                || !Paragraph.Runs.SequenceEqual(shape.Runs, ReferenceEqualityComparer.Instance)
                || !Paragraph.Runs.Select(run => new NoteRunState(run)).SequenceEqual(shape.RunStates)) throw Stale();
            return;
        }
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
        if (_shape is { } shape) { ValidateShapeAvailability(shape); return; }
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

    private void ValidateShapeAvailability(ShapeOwner shape)
    {
        if (_document.TrackRevisions || _document.MarkedAsFinal || _document.Protection.Mode != ProtectionMode.None
            || Paragraph.ParagraphFormatRevision is not null || Paragraph.MarkRevision != RevisionKind.None
            || Paragraph.MarkRevisionAuthor is not null || Paragraph.MarkRevisionDateXml is not null
            || Paragraph.SpanningFieldStart is not null || Paragraph.SpanningFieldOwner is not null || Paragraph.EndsSpanningField
            || Paragraph.Runs.Any(run => StoryParagraphRunEditPlanner.IsAtomic(run) || run.Revision != RevisionKind.None
                || run.RevisionAuthor is not null || run.RevisionDateXml is not null || run.FormatRevision is not null
                || run.MoveRevisionId is not null || run.NestedRevision is not null
                || Locked(run.Control?.LockMode)
                || run.Control?.Kind is not null and not (ContentControlKind.PlainText or ContentControlKind.RichText)))
            throw LockedError();
        shape.Target.ValidateAvailability(Paragraph, 0, Paragraph.PlainText.Length);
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
