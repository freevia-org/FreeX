namespace FreeW.Core.Model;

/// <summary>An exact canonical note owner. Paragraph ordinals in Content are display aliases, not block addresses.</summary>
public sealed class NoteStoryOwner
{
    public TextDocument Document { get; }
    public int Id { get; }
    public bool IsFootnote { get; }
    internal object Note { get; }
    private NoteStoryOwner(TextDocument document, int id, bool footnote)
    {
        Document = document; Id = id; IsFootnote = footnote;
        Note = Resolve() ?? throw new InvalidOperationException("The note does not exist.");
        Validate();
    }
    public static NoteStoryOwner Capture(TextDocument document, int id, bool footnote)
    { ArgumentNullException.ThrowIfNull(document); return new(document, id, footnote); }
    private object? Resolve() => IsFootnote ? Document.Footnotes.GetValueOrDefault(Id) : Document.Endnotes.GetValueOrDefault(Id);
    internal List<Paragraph> Aliases => Note is Footnote f ? f.Content : ((Endnote)Note).Content;
    internal NoteOrderedStory? Story => Note is Footnote f ? f.OrderedStory : ((Endnote)Note).OrderedStory;
    public IReadOnlyList<Block> Roots
    {
        get { Validate(); return Story?.OrderedBlocks ?? Aliases.Cast<Block>().ToArray(); }
    }
    internal void Validate()
    {
        if (!ReferenceEquals(Resolve(), Note)) throw Error("The original note owner has been replaced.");
        Story?.EnsureValidStructure();
    }
    internal void SetStory(NoteOrderedStory? story)
    { if (Note is Footnote f) f.PublishOrderedStory(story); else ((Endnote)Note).PublishOrderedStory(story); }
    internal InvalidOperationException Error(string message) => new NoteStoryIntegrityException(message, Note);

    public NoteContainerAddress RootContainer()
    {
        Validate(); return new(this, Story, null, null);
    }
    /// <summary>Resolves an actual cell through the canonical graph; no flat index is interpreted as a cell address.</summary>
    public NoteContainerAddress CellContainer(TableCell cell)
    {
        ArgumentNullException.ThrowIfNull(cell); Validate();
        var story = Story ?? throw Error("A legacy note has no table cell owners.");
        var snapshot = story.Storage.NoteStructure();
        if (!snapshot.Containers.TryGetValue(cell, out var address)) throw Error("The cell is foreign to this note.");
        return new(this, story, cell, address);
    }
    public NoteParagraphAddress ParagraphAddress(Paragraph paragraph)
    {
        ArgumentNullException.ThrowIfNull(paragraph); Validate();
        if (Story is { } story)
        {
            var snapshot = story.Storage.NoteStructure();
            if (!snapshot.Paragraphs.TryGetValue(paragraph, out var address)) throw Error("The paragraph is foreign to this note.");
            return new(new(this, story, address.Container.Cell, address.Container), paragraph);
        }
        if (!Aliases.Any(p => ReferenceEquals(p, paragraph))) throw Error("The paragraph is foreign to this note.");
        return new(RootContainer(), paragraph);
    }
    public NoteStoryEdit PrepareSplice(NoteContainerAddress container, int start, int count, IReadOnlyList<Block> replacement)
        => PrepareBatch([NoteSpliceRequest.Create(container, start, count, replacement)]);
    public NoteStoryEdit PrepareBatch(IReadOnlyList<NoteSpliceRequest> requests)
    {
        try { return PrepareCore(requests); }
        catch (HeaderFooterIntegrityException error) { throw new NoteStoryIntegrityException(error.Message, Note, error); }
    }
    private NoteStoryEdit PrepareCore(IReadOnlyList<NoteSpliceRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(requests); Validate();
        var originalStory = Story;
        var storage = originalStory?.Storage ?? HeaderFooter.FromOrderedBlocks(Aliases);
        var before = storage.NoteStructure();
        var changes = new List<HeaderFooterEditRequest>();
        foreach (var request in requests)
        {
            request.Container.Validate(this, originalStory);
            HeaderFooterContainerAddress address = request.Container.Inner ?? new(storage, []);
            var range = address.Cell is null ? storage.RootRange(request.Start, request.Count)
                : storage.CellRange(address, request.Start, request.Count);
            changes.Add(HeaderFooterEditRequest.Splice(range, request.Replacement));
        }
        var prepared = storage.PrepareBatch(changes);
        var afterStory = originalStory ?? (prepared.After.Roots.Any(b => b is Table)
            ? new NoteOrderedStory(Note, storage, Aliases) : null);
        var edit = new NoteStoryEdit(this, storage, before, prepared.After, originalStory, afterStory,
            requests.SelectMany(r => r.Affected(before)).Distinct(ReferenceEqualityComparer.Instance).Cast<Block>().ToArray(),
            requests.SelectMany(r => r.Replacement).Distinct(ReferenceEqualityComparer.Instance).Cast<Block>().ToArray(),
            requests.SelectMany(r => r.Container.Path).Distinct().ToArray());
        edit.Validate(false, false);
        return edit;
    }
    internal void CaptureReplayOwnership(DocumentOwnershipCapture capture)
    {
        capture.Add(Note, "note-owner", () => [Resolve()]);
        capture.Add(Note, "note-mode", () => [Story]);
        capture.Add(Note, "roots", () => Roots.Cast<object?>().ToArray());
    }
}

/// <summary>A root/cell container with exact enclosing table, row, cell and wrapper identities.</summary>
public sealed class NoteContainerAddress
{
    internal NoteStoryOwner Owner { get; }
    private readonly NoteOrderedStory? _story;
    internal HeaderFooterContainerAddress? Inner { get; }
    internal IReadOnlyList<HeaderFooterCellPathStep> Path => Inner?.Path ?? [];
    public TableCell? Cell { get; }
    internal NoteContainerAddress(NoteStoryOwner owner, NoteOrderedStory? story, TableCell? cell, HeaderFooterContainerAddress? inner)
    { Owner = owner; _story = story; Cell = cell; Inner = inner; }
    internal void Validate(NoteStoryOwner owner, NoteOrderedStory? story)
    {
        if (!ReferenceEquals(owner.Note, Owner.Note) || !ReferenceEquals(owner.Document, Owner.Document)
            || !ReferenceEquals(_story, story)) throw owner.Error("The note container is stale or foreign.");
        if (Inner is not null) _ = story!.Storage.NoteStructure().Content(Inner);
    }
}

public sealed class NoteParagraphAddress
{
    public NoteContainerAddress Container { get; }
    public Paragraph Paragraph { get; }
    private readonly HeaderFooterWrapperOwnership _wrapper;
    internal NoteParagraphAddress(NoteContainerAddress container, Paragraph paragraph)
    { Container = container; Paragraph = paragraph; _wrapper = new(paragraph); }
    public NoteSpliceRequest Replace(IReadOnlyList<Paragraph> replacement)
    {
        var owner = Container.Owner; owner.Validate(); Container.Validate(owner, owner.Story);
        var blocks = Container.Cell is null ? owner.Roots : owner.Story!.Storage.NoteStructure().Content(Container.Inner!);
        var index = HeaderFooterStoryStructure.IndexOfReference(blocks, (Block)Paragraph);
        if (index < 0 || !_wrapper.SameOwner(new(Paragraph))) throw owner.Error("The paragraph address is stale.");
        return NoteSpliceRequest.Create(Container, index, 1, replacement.Cast<Block>().ToArray());
    }
}

/// <summary>A copied declarative block splice, never a callback allowed to mutate an ordered graph.</summary>
public sealed class NoteSpliceRequest
{
    internal NoteContainerAddress Container { get; }
    internal int Start { get; }
    internal int Count { get; }
    internal Block[] Replacement { get; }
    private readonly Block[] _original;
    private readonly long? _generation;
    private NoteSpliceRequest(NoteContainerAddress container, int start, int count, Block[] replacement, Block[] original)
    { Container = container; Start = start; Count = count; Replacement = replacement; _original = original; _generation = container.Owner.Story?.Storage.NoteGeneration; }
    public static NoteSpliceRequest Create(NoteContainerAddress container, int start, int count, IReadOnlyList<Block> replacement)
    {
        ArgumentNullException.ThrowIfNull(container); ArgumentNullException.ThrowIfNull(replacement);
        var owner = container.Owner; owner.Validate(); container.Validate(owner, owner.Story);
        var blocks = container.Cell is null ? owner.Roots : owner.Story!.Storage.NoteStructure().Content(container.Inner!);
        HeaderFooter.ValidateRange(start, count, blocks.Count);
        return new(container, start, count, replacement.ToArray(), blocks.ToArray());
    }
    internal IEnumerable<Block> Affected(HeaderFooterStoryStructure before)
    {
        var current = Container.Inner is null ? before.Roots : before.Content(Container.Inner);
        if (_generation != Container.Owner.Story?.Storage.NoteGeneration || !HeaderFooterStoryStructure.SameReferences(_original, current))
            throw Container.Owner.Error("The splice container changed after the request was captured.");
        return current.Skip(Start).Take(Count);
    }
}

/// <summary>Prepared before/after membership, retaining exact nodes. Only root/cell block splices are represented.</summary>
public sealed class NoteStoryEdit
{
    internal NoteStoryOwner Owner { get; }
    private readonly HeaderFooter _storage;
    internal HeaderFooterStoryStructure Before { get; }
    internal HeaderFooterStoryStructure After { get; }
    private readonly NoteOrderedStory? _beforeStory;
    private readonly NoteOrderedStory? _afterStory;
    private readonly Block[] _affected;
    private readonly Block[] _inserted;
    private readonly HeaderFooterCellPathStep[] _path;
    private bool _applied;
    private bool _started;
    private readonly long _generation;
    internal NoteStoryEdit(NoteStoryOwner owner, HeaderFooter storage, HeaderFooterStoryStructure before,
        HeaderFooterStoryStructure after, NoteOrderedStory? beforeStory, NoteOrderedStory? afterStory,
        Block[] affected, Block[] inserted, HeaderFooterCellPathStep[] path)
    { Owner = owner; _storage = storage; Before = before; After = after; _beforeStory = beforeStory; _afterStory = afterStory; _affected = affected; _inserted = inserted; _path = path; _generation = storage.NoteGeneration; }
    public bool HasChanges => !Before.SameStructure(After);
    internal void Validate(bool undo, bool availability)
    {
        Owner.Validate();
        var expected = undo ? After : Before;
        var replacement = undo ? Before : After;
        if ((!_started && _storage.NoteGeneration != _generation) || !ReferenceEquals(Owner.Story, undo ? _afterStory : _beforeStory)
            || !HeaderFooterStoryStructure.SameReferences(Owner.Roots, expected.Roots)
            || !HeaderFooterStoryStructure.SameReferences(Owner.Aliases, expected.Flat)
            || !_storage.NoteStructure().SameStructure(expected)) throw Owner.Error("The prepared note edit has a stale ownership boundary.");
        replacement.EnsureDetachedNodesUnchanged(expected);
        NoteGraphOwnership.Validate(Owner, replacement);
        if (availability) ValidateLocks(undo);
    }
    internal void ValidateLocks(bool undo)
    {
        foreach (var step in _path)
        {
            CheckBlock(step.Table, contentOnly: true);
            if (ContentLocked(step.Row.RowContentControl?.Properties.LockMode) || ContentLocked(step.Cell.CellContentControl?.Properties.LockMode)) Deny();
        }
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var block in undo ? _inserted : _affected) Walk(block);
        void Walk(Block block)
        {
            if (!seen.Add(block)) return;
            CheckBlock(block);
            if (block is Paragraph p && p.Runs.Any(r => Locked(r.Control?.LockMode))) Deny();
            if (block is not Table table) return;
            foreach (var row in table.Rows)
            {
                if (Locked(row.RowContentControl?.Properties.LockMode)) Deny();
                foreach (var cell in row.Cells)
                {
                    if (Locked(cell.CellContentControl?.Properties.LockMode)) Deny();
                    foreach (var cellParagraph in cell.Paragraphs) Walk(cellParagraph);
                    foreach (var nested in cell.NestedTables) Walk(nested);
                }
            }
        }
        void CheckBlock(Block block, bool contentOnly = false)
        {
            for (var c = block.BlockContentControl; c is not null; c = c.Parent)
                if (contentOnly ? ContentLocked(c.LockMode) : Locked(c.LockMode)) Deny();
        }
        void Deny() => throw Owner.Error("The note splice contains a locked owner.");
    }
    private static bool ContentLocked(ContentControlLockMode? mode) => mode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked;
    private static bool Locked(ContentControlLockMode? mode) => mode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlLocked or ContentControlLockMode.ControlAndContentLocked;
    internal void Apply()
    {
        if (_applied) throw Owner.Error("The note edit is already applied.");
        Validate(false, true); Publish(Before, After, _afterStory); _applied = true; _started = true;
    }
    internal void Undo()
    {
        if (!_started || !_applied) return; // permits bus compensation when Apply refused before writes
        Validate(true, true); Publish(After, Before, _beforeStory); _applied = false;
    }
    private void Publish(HeaderFooterStoryStructure expected, HeaderFooterStoryStructure replacement, NoteOrderedStory? story)
    {
        // Both external aliases and storage lists reserve before the first graph write. No callbacks
        // or resource resolution execute inside the publication region.
        var aliases = Owner.Aliases;
        aliases.EnsureCapacity(replacement.Flat.Length);
        _storage.PublishNoteStructure(expected, replacement);
        aliases.Clear(); aliases.AddRange(replacement.Flat); Owner.SetStory(story);
    }
    internal void Capture(DocumentOwnershipCapture capture)
    {
        Owner.CaptureReplayOwnership(capture);
        foreach (var block in _storage.NoteStructure().Roots) capture.Block(block);
        // Detached retained nodes must also be fenced before any ordinary sibling changes.
        foreach (var block in Before.Roots.Concat(After.Roots)) capture.Block(block);
    }
    internal void ValidateStage(DocumentOwnershipView view, bool apply)
    {
        var snapshot = apply ? Before : After;
        if (!ReferenceEquals(view.Read<object?>(Owner.Note, "note-owner")[0], Owner.Note)
            || !ReferenceEquals(view.Read<object?>(Owner.Note, "note-mode")[0], apply ? _beforeStory : _afterStory)
            || !HeaderFooterStoryStructure.SameReferences(view.Read<Block>(Owner.Note, "roots"), snapshot.Roots))
            throw Owner.Error("The replay stage has a foreign note boundary.");
        // Boundary/view ownership checks run before siblings; the normal live checks repeat at
        // the actual child stage. Locks belong to retained exact objects, never numerical retargets.
        ValidateLocks(!apply);
    }
}

/// <summary>A canonical note structural command; may run on its owner's bus or its bound projection.</summary>
public sealed class NoteStoryEditCommand(NoteStoryEdit edit) : IDocumentCommand,
    IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable
{
    internal NoteStoryOwner Owner => edit.Owner;
    public string Label => "Edit Note Story";
    public bool HasEffect(IDocumentCommandContext context) { ValidateContext(context); edit.Validate(false, false); return edit.HasChanges; }
    public void Apply(IDocumentCommandContext context) { ValidateContext(context); edit.Apply(); }
    public void Revert(IDocumentCommandContext context) { ValidateContext(context); edit.Undo(); }
    private void ValidateContext(IDocumentCommandContext context)
    { if (!ReferenceEquals(context.Document, Owner.Document)) throw Owner.Error("The command has a foreign document context."); }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) { ValidateContext(context); edit.Validate(false, false); }
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) { ValidateContext(context); edit.Validate(true, false); }
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context) { ValidateContext(context); edit.Validate(false, true); }
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context) => edit.Capture(capture);
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply) { ValidateContext(context); edit.ValidateStage(view, apply); }
}

public sealed partial class NoteOrderedStory
{
    internal HeaderFooter Storage => _structure;
    // Preparing a first-table promotion must not touch the live legacy alias list.
    internal NoteOrderedStory(object owner, HeaderFooter storage, List<Paragraph> aliases)
    { _owner = owner; _structure = storage; _aliases = aliases; }
}

public sealed partial class HeaderFooter
{
    internal HeaderFooterStoryStructure NoteStructure() => OrderedStructure();
    internal long NoteGeneration => _structureGeneration;
    internal void PublishNoteStructure(HeaderFooterStoryStructure expected, HeaderFooterStoryStructure replacement) => RestoreStructure(expected, replacement);
}
