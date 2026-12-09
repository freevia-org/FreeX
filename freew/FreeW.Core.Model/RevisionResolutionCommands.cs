namespace FreeW.Core.Model;

/// <summary>
/// Base command for undoable tracked-change resolution. The snapshot covers every structure
/// <see cref="TrackChanges"/> can mutate: top-level blocks, table rows, table-cell paragraphs,
/// paragraph marks and formatting, and run membership/marks/formatting across body, header/footer,
/// note and recursively nested shape stories. Original objects and aliased memberships are retained.
/// </summary>
internal abstract class RevisionResolutionCommand : IDocumentCommand, IDocumentReplayRecordable, IDocumentCommandFailureProof
{
    private RevisionReplayOwnership? _replayOwnership;
    private IRevisionSnapshot? _snapshot;
    private int _estimatedBytes = 256;
    private bool _lastFailureLeftSourceUnchanged;
    private RevisionList.RowRevisionWitness.RowRevisionAppliedBoundary? _rowAppliedBoundary;
    bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _lastFailureLeftSourceUnchanged;

    public abstract string Label { get; }
    public int EstimatedBytes => _estimatedBytes;
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.Mixed;

    /// <summary>True immediately after this command resolved at least one pending revision.</summary>
    public bool WasResolved { get; private set; }

    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        (_replayOwnership ??= new(context.Document, includeParagraphPropertiesOwners: ParagraphPropertiesHistoryTarget is not null
            || ResolvesAllProperties && RevisionList.GroupedPropertiesOwners(context.Document).Count != 0
            || RevisionList.GroupedRevisionShapes(context.Document).Count != 0)).Capture(capture, context);
        RowHistoryTarget?.RowWitness?.CaptureReplayValues(capture);
    }

    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        (_replayOwnership ?? throw DocumentOwnershipView.Stale()).ValidateStage(context, view);
        if (RowHistoryTarget?.RowWitness is { } row && !row.Available(context.Document, RowHistoryAccept, undo: !apply))
            throw new InvalidOperationException("The row revision is unavailable under the current editing policy.");
    }

    protected abstract bool Resolve(TextDocument document);
    protected virtual RevisionEntry? ParagraphPropertiesHistoryTarget => null;
    protected virtual RevisionEntry? GroupedRevisionHistoryTarget => null;
    protected virtual bool ResolvesAllProperties => false;
    protected virtual RevisionEntry? RowHistoryTarget => null;
    protected virtual bool RowHistoryAccept => true;

    private void ValidateRowHistoryTarget(TextDocument document, bool apply)
    {
        if (RowHistoryTarget is not { } entry) return;
        _lastFailureLeftSourceUnchanged = true;
        if (entry.RowWitness is not { } row || !row.Available(document, RowHistoryAccept, undo: !apply)
            || (apply ? !row.IsCurrent(document, entry) || !row.CanMutate(document, RowHistoryAccept)
                : _rowAppliedBoundary?.IsCurrent(document) != true))
            throw new InvalidOperationException("The row revision lost its exact source, applied state or edit availability.");
        _lastFailureLeftSourceUnchanged = false;
    }

    private void ValidateParagraphPropertiesHistoryTarget(TextDocument document, bool apply)
    {
        if (ParagraphPropertiesHistoryTarget is not { } entry) return;
        // This proof covers only this invocation's pre-source pPr guard. It says nothing about
        // later snapshot/source failures, and leaves legacy run/mark/bulk behavior unchanged.
        _lastFailureLeftSourceUnchanged = true;
        if (!RevisionList.IsParagraphPropertiesHistoryTargetCurrent(document, entry, apply))
            throw new InvalidOperationException("The paragraph-properties revision lost its original source owner or pending metadata.");
        _lastFailureLeftSourceUnchanged = false;
    }

    /// <summary>
    /// Single-entry commands only mutate one paragraph, so they can retain a small focused undo snapshot.
    /// Bulk commands and move pairs spanning paragraphs capture the complete story graph that resolution
    /// may merge or remove. Ordinary single-entry commands keep their focused snapshot.
    /// </summary>
    protected virtual Paragraph? GetTargetParagraph(TextDocument document) => null;

    protected static Paragraph? GetEntrySnapshotParagraph(TextDocument document, RevisionEntry entry)
    {
        if (entry.Target == RevisionEntryTarget.ParagraphProperties) return entry.Paragraph;
        if (entry.GroupedWitness is not null) return null; // Group marks/runs retain their exact container and anchor.
        // Resolving a paragraph mark can merge its container; a single-paragraph snapshot cannot undo it.
        if (entry.Run is null)
            return null;
        // Single-run resolution also resolves the other half of a move, possibly in another story.
        // Formatting-only resolution and pairs within this same paragraph remain focused.
        if (entry.Kind != RevisionEntryKind.Formatting && entry.Run is { } run
            && RevisionList.FindMovePairParagraph(document, run) is { } partner
            && !ReferenceEquals(partner, entry.Paragraph))
            return null;
        return entry.Paragraph;
    }

    public void Apply(IDocumentCommandContext context)
    {
        _lastFailureLeftSourceUnchanged = false;
        ValidateRowHistoryTarget(context.Document, apply: true);
        ValidateParagraphPropertiesHistoryTarget(context.Document, apply: true);
        if (GroupedRevisionHistoryTarget is { } grouped)
        {
            _lastFailureLeftSourceUnchanged = true;
            if (!RevisionList.IsGroupedRevisionHistoryTargetCurrent(context.Document, grouped))
                throw new InvalidOperationException("The grouped revision lost its original source or edit availability.");
            _lastFailureLeftSourceUnchanged = false;
        }
        IRevisionSnapshot snapshot = CaptureSnapshot(context.Document,
            GetTargetParagraph(context.Document) is { } paragraph ? [paragraph] : null, ParagraphPropertiesHistoryTarget, ResolvesAllProperties);
        WasResolved = Resolve(context.Document);
        if (WasResolved) snapshot.SealAfterResolution();
        if (WasResolved && RowHistoryTarget?.RowWitness is { } row) _rowAppliedBoundary = row.SealAppliedBoundary();
        _snapshot = WasResolved ? snapshot : null;
        _estimatedBytes = WasResolved ? snapshot.EstimatedBytes : 256;
    }

    public void Revert(IDocumentCommandContext context)
    {
        _lastFailureLeftSourceUnchanged = false;
        if (!WasResolved || _snapshot is null)
            return;

        ValidateParagraphPropertiesHistoryTarget(context.Document, apply: false);
        ValidateRowHistoryTarget(context.Document, apply: false);
        _snapshot.Restore(context.Document);
        WasResolved = false;
    }

    /// <summary>
    /// Returns whether <paramref name="entry"/> still identifies a pending revision inside
    /// <paramref name="document"/>. Reviewing-pane entries are snapshots and may become stale.
    /// </summary>
    public static bool CanResolve(TextDocument document, RevisionEntry? entry)
    {
        return entry is not null && (RevisionList.CanResolve(document, entry, accept: true)
            || RevisionList.CanResolve(document, entry, accept: false));
    }

    internal static IRevisionSnapshot CaptureSnapshot(TextDocument document, IReadOnlyList<Paragraph>? targets, RevisionEntry? propertiesTarget = null, bool includeGroupedProperties = false)
    {
        if (propertiesTarget is not null)
        {
            if (propertiesTarget.Target != RevisionEntryTarget.ParagraphProperties || propertiesTarget.PropertiesWitness is not { } witness)
                throw new InvalidOperationException("A focused properties snapshot requires its original source witness.");
            return new ParagraphPropertiesCommandSnapshot(document, witness.Owner);
        }
        return targets is null ? DocumentSnapshot.Capture(document, includeGroupedProperties) : ParagraphCommandSnapshot.Capture(document, targets);
    }

    internal interface IRevisionSnapshot
    {
        int EstimatedBytes { get; }
        IReadOnlyList<ParagraphSnapshot> ParagraphSnapshots { get; }
        void SealAfterResolution() { }
        void Restore(TextDocument document);
    }

    private sealed class ParagraphPropertiesCommandSnapshot(TextDocument document, RevisionList.ParagraphPropertiesOwner owner) : IRevisionSnapshot
    {
        private readonly ParagraphSnapshot _paragraph = ParagraphSnapshot.Capture(owner.Paragraph);
        public int EstimatedBytes => owner.EstimatedBytes + _paragraph.EstimatedBytes;
        public IReadOnlyList<ParagraphSnapshot> ParagraphSnapshots => [_paragraph];
        public void Restore(TextDocument current)
        {
            if (!ReferenceEquals(document, current) || !owner.IsOwnerCurrent(current))
                throw new InvalidOperationException("The resolved properties paragraph lost its original physical owner.");
            _paragraph.ValidateAttachments(); _paragraph.Restore();
        }
    }

    private sealed class ParagraphCommandSnapshot : IRevisionSnapshot
    {
        private readonly TextDocument _document;
        private readonly Paragraph[] _targets;
        private readonly List<ParagraphSnapshot> _paragraphs;

        private ParagraphCommandSnapshot(TextDocument document, IReadOnlyList<Paragraph> targets)
        {
            _document = document;
            _targets = targets.Distinct<Paragraph>(ReferenceEqualityComparer.Instance).ToArray();
            _paragraphs = _targets.Select(ParagraphSnapshot.Capture).ToList();
        }

        public int EstimatedBytes => _paragraphs.Sum(paragraph => paragraph.EstimatedBytes);
        public IReadOnlyList<ParagraphSnapshot> ParagraphSnapshots => _paragraphs;

        public static ParagraphCommandSnapshot Capture(TextDocument document, IReadOnlyList<Paragraph> targets) =>
            new(document, targets);

        public void Restore(TextDocument document)
        {
            var attached = TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.All,
                TextDocumentStoryTraversalOptions.IncludeShapeTextBoxes | TextDocumentStoryTraversalOptions.IncludeNestedTables)
                .ToHashSet(ReferenceEqualityComparer.Instance);
            if (!ReferenceEquals(document, _document) || _targets.Any(paragraph => !attached.Contains(paragraph)))
                throw new InvalidOperationException("The resolved paragraph's story attachment changed before Undo.");
            foreach (var paragraph in _paragraphs) paragraph.ValidateAttachments();
            foreach (var paragraph in _paragraphs) paragraph.Restore();
        }
    }

    private sealed class DocumentSnapshot : IRevisionSnapshot
    {
        private readonly TextDocument _document;
        private readonly List<Block> _blocks;
        private readonly StorySnapshotGraph _graph;
        private readonly GroupedPropertiesSnapshot[] _groupedProperties;
        private Block[]? _appliedBlocks;
        private SectionHeadersFooters[]? _appliedSectionSlots;
        private HeaderFooter?[][]? _appliedStories;
        private KeyValuePair<int, Footnote>[]? _appliedFootnotes;
        private KeyValuePair<int, Endnote>[]? _appliedEndnotes;
        private (Footnote Note, NoteOrderedStory? Story)[]? _appliedFootnoteStories;
        private (Endnote Note, NoteOrderedStory? Story)[]? _appliedEndnoteStories;
        private readonly (Section Section, SectionHeadersFooters Owners, HeaderFooter?[] Stories)[] _originalSections;
        private readonly GroupedRevisionSnapshot[] _groupedRevisions;

        private DocumentSnapshot(TextDocument document, List<Block> blocks, StorySnapshotGraph graph, bool includeGroupedProperties)
        {
            _document = document;
            _blocks = blocks;
            _graph = graph;
            _groupedRevisions = RevisionList.GroupedRevisionShapes(document).Select(shape => new GroupedRevisionSnapshot(document, shape)).ToArray();
            foreach (var grouped in _groupedRevisions) graph.CaptureContainer(grouped.Shape.TextParagraphs);
            _groupedProperties = includeGroupedProperties
                ? RevisionList.GroupedPropertiesOwners(document).Select(owner => new GroupedPropertiesSnapshot(owner)).ToArray() : [];
            _originalSections = document.Sections.Select(section => (section, section.HeadersFooters, Slots(section.HeadersFooters))).ToArray();
        }

        public int EstimatedBytes => 128 + _blocks.Count * 16 + (_appliedBlocks?.Length ?? 0) * IntPtr.Size
            + _originalSections.Length * 128 + (_appliedSectionSlots?.Length ?? 0) * 7 * IntPtr.Size
            + ((_appliedFootnotes?.Length ?? 0) + (_appliedEndnotes?.Length ?? 0)) * 32 + _graph.EstimatedBytes
            + _groupedProperties.Sum(snapshot => snapshot.EstimatedBytes) + _groupedRevisions.Sum(snapshot => snapshot.EstimatedBytes);
        public IReadOnlyList<ParagraphSnapshot> ParagraphSnapshots => _graph.ParagraphSnapshots;

        public static DocumentSnapshot Capture(TextDocument document, bool includeGroupedProperties)
        {
            HeaderFooter.ValidateOrderedDocumentOwnership(document);
            var blocks = document.Blocks.ToList();
            var graph = new StorySnapshotGraph();
            foreach (var block in blocks)
            {
                if (block is Paragraph paragraph)
                    graph.CaptureParagraph(paragraph);
                else if (block is Table table)
                    graph.CaptureTable(table);
            }

            // Capture sections before resolving body marks, which can remove their owning paragraph.
            foreach (var section in document.Sections)
            {
                var slots = section.HeadersFooters;
                graph.CaptureHeaderFooter(slots.Header);
                graph.CaptureHeaderFooter(slots.Footer);
                graph.CaptureHeaderFooter(slots.EvenHeader);
                graph.CaptureHeaderFooter(slots.EvenFooter);
                graph.CaptureHeaderFooter(slots.FirstHeader);
                graph.CaptureHeaderFooter(slots.FirstFooter);
            }
            foreach (var note in document.Footnotes.Values)
                graph.CaptureNote(note.OrderedStory, note.Content);
            foreach (var note in document.Endnotes.Values)
                graph.CaptureNote(note.OrderedStory, note.Content);

            return new DocumentSnapshot(document, blocks, graph, includeGroupedProperties);
        }

        public void SealAfterResolution()
        {
            _graph.SealAfterResolution();
            foreach (var grouped in _groupedRevisions) grouped.SealAfterResolution();
            var groupedBoundaries = RevisionList.SealAppliedPropertiesOwners(_groupedProperties.Select(snapshot => snapshot.Owner).ToArray());
            for (var index = 0; index < _groupedProperties.Length; index++) _groupedProperties[index].SealAfterResolution(groupedBoundaries[index]);
            _appliedBlocks = _document.Blocks.ToArray();
            _appliedSectionSlots = _document.Sections.Select(section => section.HeadersFooters).ToArray();
            _appliedStories = _appliedSectionSlots.Select(Slots).ToArray();
            _appliedFootnotes = _document.Footnotes.ToArray();
            _appliedEndnotes = _document.Endnotes.ToArray();
            _appliedFootnoteStories = _appliedFootnotes.Select(pair => (pair.Value, pair.Value.OrderedStory)).ToArray();
            _appliedEndnoteStories = _appliedEndnotes.Select(pair => (pair.Value, pair.Value.OrderedStory)).ToArray();
        }

        public void Restore(TextDocument document)
        {
            if (!ReferenceEquals(document, _document) || _appliedBlocks is null
                || document.Blocks.Count != _appliedBlocks.Length
                || !document.Blocks.SequenceEqual<Block>(_appliedBlocks, ReferenceEqualityComparer.Instance))
                throw new InvalidOperationException("The resolved document's applied root ownership changed before Undo.");
            if (_originalSections.Any(item => !ReferenceEquals(item.Section.HeadersFooters, item.Owners)
                || !Slots(item.Owners).SequenceEqual<HeaderFooter?>(item.Stories, ReferenceEqualityComparer.Instance)))
                throw new InvalidOperationException("An original section's header/footer ownership changed before Undo.");
            var sectionSlots = document.Sections.Select(section => section.HeadersFooters).ToArray();
            if (_appliedSectionSlots is null || _appliedStories is null
                || !sectionSlots.SequenceEqual<SectionHeadersFooters>(_appliedSectionSlots, ReferenceEqualityComparer.Instance)
                || sectionSlots.Where((slots, index) => !Slots(slots).SequenceEqual<HeaderFooter?>(
                    _appliedStories[index], ReferenceEqualityComparer.Instance)).Any()
                || _appliedFootnotes is null || document.Footnotes.Count != _appliedFootnotes.Length
                || _appliedFootnotes.Any(pair => !document.Footnotes.TryGetValue(pair.Key, out var note) || !ReferenceEquals(note, pair.Value))
                || _appliedEndnotes is null || document.Endnotes.Count != _appliedEndnotes.Length
                || _appliedEndnotes.Any(pair => !document.Endnotes.TryGetValue(pair.Key, out var note) || !ReferenceEquals(note, pair.Value))
                || _appliedFootnoteStories is null || _appliedFootnoteStories.Any(pair => !ReferenceEquals(pair.Note.OrderedStory, pair.Story))
                || _appliedEndnoteStories is null || _appliedEndnoteStories.Any(pair => !ReferenceEquals(pair.Note.OrderedStory, pair.Story)))
                throw new InvalidOperationException("A resolved note or header/footer attachment changed before Undo.");
            RevisionList.ValidateAppliedPropertiesOwners(document, _groupedProperties.Select(snapshot => snapshot.AppliedBoundary).ToArray());
            foreach (var grouped in _groupedRevisions) grouped.ValidateRestore(document);
            _graph.Restore();
            foreach (var snapshot in _groupedProperties) snapshot.Restore();
            document.Blocks.Clear();
            document.Blocks.AddRange(_blocks);
        }

        private static HeaderFooter?[] Slots(SectionHeadersFooters slots) =>
            [slots.Header, slots.Footer, slots.FirstHeader, slots.FirstFooter, slots.EvenHeader, slots.EvenFooter];
    }

    // Grouped run/mark settlement retains exact containers, even when an accepted mark removes
    // its original paragraph. Applied membership/owner edges are checked before any restoration.
    private sealed class GroupedRevisionSnapshot
    {
        internal Shape Shape { get; }
        private readonly RevisionList.ParagraphPropertiesOwner[] _owners;
        private Paragraph[]? _applied;
        private Run[][]? _appliedRuns;
        private ShapeTextParagraphState[]? _appliedValues;
        private RevisionList.PropertiesAppliedBoundary[]? _boundaries;
        internal GroupedRevisionSnapshot(TextDocument document, Shape shape)
        {
            Shape = shape;
            _owners = shape.TextParagraphs.Select(paragraph => RevisionList.CaptureUniqueParagraphSourceOwner(document, paragraph, shape)
                ?? throw new InvalidOperationException("The grouped revision container lost its unique source owner.")).ToArray();
        }
        internal int EstimatedBytes => (int)Math.Min(int.MaxValue, 128L + _owners.Sum(owner => (long)owner.EstimatedBytes * 2)
            + (_applied?.Length ?? 0) * IntPtr.Size + (_appliedRuns?.Sum(runs => (long)runs.Length * IntPtr.Size) ?? 0)
            + (_appliedValues?.Sum(state => state.EstimatedBytes) ?? 0));
        internal void SealAfterResolution()
        {
            _applied = Shape.TextParagraphs.ToArray(); _appliedRuns = _applied.Select(paragraph => paragraph.Runs.ToArray()).ToArray();
            _appliedValues = _applied.Select(paragraph => new ShapeTextParagraphState(paragraph)).ToArray();
            _boundaries = RevisionList.SealAppliedPropertiesOwners(_owners);
        }
        internal void ValidateRestore(TextDocument document)
        {
            if (_applied is null || _appliedRuns is null || _appliedValues is null || _boundaries is null
                || !Shape.TextParagraphs.SequenceEqual(_applied, ReferenceEqualityComparer.Instance)
                || _applied.Where((paragraph, index) => !paragraph.Runs.SequenceEqual(_appliedRuns[index], ReferenceEqualityComparer.Instance)).Any()
                || _appliedValues.Any(state => !state.IsCurrent))
                throw new InvalidOperationException("The grouped revision's applied paragraph membership changed before Undo.");
            RevisionList.ValidateAppliedPropertiesOwners(document, _boundaries);
        }
    }

    // This retained snapshot remains pPr-only; grouped run/mark containers use the separate graph above.
    private sealed class GroupedPropertiesSnapshot(RevisionList.ParagraphPropertiesOwner owner)
    {
        private readonly ParagraphFormatting _formatting = owner.Paragraph.Formatting;
        private readonly string? _style = owner.Paragraph.StyleId;
        private readonly ParagraphFormatRevision? _revision = owner.Paragraph.ParagraphFormatRevision;
        private RevisionList.PropertiesAppliedBoundary? _applied;
        internal RevisionList.ParagraphPropertiesOwner Owner => owner;
        internal RevisionList.PropertiesAppliedBoundary AppliedBoundary => _applied ?? throw new InvalidOperationException("The grouped properties operation was not sealed.");
        internal int EstimatedBytes => 512 + owner.EstimatedBytes * 2 + (_formatting.TabStops.Count + (_revision?.PreviousParagraphFormatting.TabStops.Count ?? 0)) * 32;
        internal void SealAfterResolution(RevisionList.PropertiesAppliedBoundary boundary) => _applied = boundary;
        internal void Restore()
        {
            owner.Paragraph.Formatting = _formatting; owner.Paragraph.StyleId = _style;
            owner.Paragraph.ParagraphFormatRevision = _revision;
        }
    }

    /// <summary>
    /// Captures each mutable object/list once, even when shared by body, section slots and HF flat
    /// aliases. Membership snapshots are separate from paragraph state so restoring one alias cannot
    /// manufacture replacement objects or change another container's authored order.
    /// </summary>
    private sealed class StorySnapshotGraph
    {
        private readonly HashSet<Paragraph> _seenParagraphs = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<Table> _seenTables = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<List<Paragraph>> _seenContainers = new(ReferenceEqualityComparer.Instance);
        private readonly List<ParagraphSnapshot> _paragraphs = [];
        private readonly List<TableSnapshot> _tables = [];
        private readonly List<ParagraphContainerSnapshot> _containers = [];
        private readonly HashSet<HeaderFooter> _seenOrderedStories = new(ReferenceEqualityComparer.Instance);
        private readonly List<HeaderFooter.HeaderFooterStructureCheckpoint> _orderedStructures = [];
        private readonly List<RowSnapshot> _orderedRows = [];
        private readonly List<TableControlSnapshot> _tableControls = [];
        private readonly List<CellParagraphOrderSnapshot> _cellOrders = [];
        private readonly List<OrdinaryTableOwnershipSnapshot> _ordinaryTableOwners = [];
        private readonly List<NoteOrderedStory> _orderedNotes = [];
        public IReadOnlyList<ParagraphSnapshot> ParagraphSnapshots => _paragraphs;

        public int EstimatedBytes => _paragraphs.Sum(item => item.EstimatedBytes)
            + _tables.Sum(item => item.EstimatedBytes) + _containers.Sum(item => item.EstimatedBytes)
            + _orderedStructures.Sum(item => item.EstimatedBytes) + _orderedRows.Count * 128
            + _tableControls.Sum(item => item.EstimatedBytes) + _cellOrders.Sum(item => item.EstimatedBytes)
            + _ordinaryTableOwners.Sum(item => item.EstimatedBytes);

        public void CaptureNote(NoteOrderedStory? story, List<Paragraph> content)
        {
            if (story is null) { CaptureContainer(content); return; }
            story.EnsureValidStructure();
            if (!_orderedNotes.Contains(story)) _orderedNotes.Add(story);
            CaptureHeaderFooter(story.Storage);
        }

        public void CaptureHeaderFooter(HeaderFooter? story)
        {
            if (story is null)
                return;
            if (story.HasOrderedBlocks)
            {
                if (!_seenOrderedStories.Add(story)) return;
                _orderedStructures.Add(story.CaptureStructureCheckpoint());
                foreach (var paragraph in story.Paragraphs) CaptureParagraph(paragraph);
                foreach (var block in story.OrderedBlocks!) if (block is Table orderedTable) CaptureOrderedTable(orderedTable);
                return;
            }
            CaptureContainer(story.Paragraphs);
            if (story.Table is { } table)
                CaptureTable(table);
        }

        public void CaptureContainer(List<Paragraph> paragraphs)
        {
            if (!_seenContainers.Add(paragraphs))
                return;
            var membership = paragraphs.ToList();
            _containers.Add(new ParagraphContainerSnapshot(paragraphs, membership));
            foreach (var paragraph in membership)
                CaptureParagraph(paragraph);
        }

        public void CaptureParagraph(Paragraph paragraph)
        {
            if (!_seenParagraphs.Add(paragraph))
                return;
            _paragraphs.Add(ParagraphSnapshot.Capture(paragraph));
            foreach (var run in paragraph.Runs)
                if (run.Shape is { } shape)
                    CaptureContainer(shape.TextParagraphs);
        }

        public void CaptureTable(Table table)
        {
            if (!_seenTables.Add(table))
                return;
            _tables.Add(TableSnapshot.Capture(table));
            _ordinaryTableOwners.Add(new OrdinaryTableOwnershipSnapshot(table));
            if (table.Rows.Any(row => row.RowContentControl is not null || row.Cells.Any(cell => cell.CellContentControl is not null)))
                _tableControls.Add(new TableControlSnapshot(table));
            foreach (var row in table.Rows)
                foreach (var cell in row.Cells)
                {
                    _cellOrders.Add(new CellParagraphOrderSnapshot(cell));
                    CaptureContainer(cell.Paragraphs);
                    foreach (var nested in cell.NestedTables)
                        CaptureTable(nested);
                }
        }

        private void CaptureOrderedTable(Table table)
        {
            if (!_seenTables.Add(table)) return;
            foreach (var row in table.Rows)
            {
                _orderedRows.Add(RowSnapshot.Capture(row));
                foreach (var nested in row.Cells.SelectMany(cell => cell.NestedTables)) CaptureOrderedTable(nested);
            }
        }

        public void SealAfterResolution()
        {
            foreach (var checkpoint in _orderedStructures) checkpoint.SealAfterResolution();
            foreach (var table in _ordinaryTableOwners) table.SealAfterResolution();
            foreach (var cell in _cellOrders) cell.SealAfterResolution();
        }

        public void Restore()
        {
            foreach (var paragraph in _paragraphs) paragraph.ValidateAttachments();
            foreach (var note in _orderedNotes) note.EnsureValidStructure();
            foreach (var checkpoint in _orderedStructures) checkpoint.ValidateRestore();
            foreach (var controls in _tableControls) controls.ValidateRestore();
            foreach (var table in _ordinaryTableOwners) table.ValidateRestore();
            foreach (var cell in _cellOrders) cell.ValidateRestore();
            foreach (var checkpoint in _orderedStructures) checkpoint.Restore();
            foreach (var row in _orderedRows) row.Restore();
            foreach (var paragraph in _paragraphs)
                paragraph.Restore();
            foreach (var table in _tables)
                table.Restore();
            foreach (var container in _containers)
                container.Restore();
            foreach (var cell in _cellOrders) cell.RestoreOffsets();
            foreach (var note in _orderedNotes) note.RefreshRevisionAliases();
        }
    }

    // Validate table/row membership independently of cells, including empty tables/rows.
    // Removed revision rows are legitimate applied state; retain their original cell owners too.
    private sealed class OrdinaryTableOwnershipSnapshot(Table table)
    {
        private readonly TableRow[] _beforeRows = table.Rows.ToArray();
        private TableRow[]? _appliedRows;
        private (TableRow Row, TableCell[] Cells)[]? _appliedCells;
        internal int EstimatedBytes => 64 + _beforeRows.Length * IntPtr.Size
            + (_appliedRows?.Length ?? 0) * IntPtr.Size
            + (_appliedCells?.Sum(item => 24 + item.Cells.Length * IntPtr.Size) ?? 0);
        internal void SealAfterResolution()
        {
            _appliedRows = table.Rows.ToArray();
            _appliedCells = _beforeRows.Concat(_appliedRows).Distinct<TableRow>(ReferenceEqualityComparer.Instance)
                .Select(row => (row, row.Cells.ToArray())).ToArray();
        }
        internal void ValidateRestore()
        {
            if (_appliedRows is null || _appliedCells is null || table.Rows.Count != _appliedRows.Length
                || _appliedRows.Where((row, index) => !ReferenceEquals(table.Rows[index], row)).Any()
                || _appliedCells.Any(item => item.Row.Cells.Count != item.Cells.Length
                    || item.Cells.Where((cell, index) => !ReferenceEquals(item.Row.Cells[index], cell)).Any()))
                throw new InvalidOperationException("The resolved table's applied row/cell ownership changed before Undo.");
        }
    }

    // Ordinary body/legacy cells use separate paragraph and child-table lists. Only raw hints
    // change during resolution. Capture their original bytes; seal ownership against the actual
    // applied graph, since comparing to the original paragraph/hint state would reject valid Undo.
    private sealed class CellParagraphOrderSnapshot(TableCell cell)
    {
        private readonly int[] _beforeOffsets = cell.NestedTableParagraphOffsets.ToArray();
        private Table[]? _appliedChildren;
        private Paragraph[]? _appliedParagraphs;
        private int[]? _appliedOffsets;
        internal int EstimatedBytes => 96 + _beforeOffsets.Length * sizeof(int)
            + ((_appliedChildren?.Length ?? 0) + (_appliedParagraphs?.Length ?? 0)) * IntPtr.Size
            + (_appliedOffsets?.Length ?? 0) * sizeof(int);

        internal void SealAfterResolution()
        {
            _appliedChildren = cell.NestedTables.ToArray(); _appliedParagraphs = cell.Paragraphs.ToArray();
            _appliedOffsets = cell.NestedTableParagraphOffsets.ToArray();
        }
        internal void ValidateRestore()
        {
            if (_appliedChildren is null
                || _appliedParagraphs is null || _appliedOffsets is null
                || !SameReferences(cell.NestedTables, _appliedChildren) || !SameReferences(cell.Paragraphs, _appliedParagraphs)
                || !cell.NestedTableParagraphOffsets.SequenceEqual(_appliedOffsets))
                throw new InvalidOperationException("The resolved cell's applied paragraph/child ownership changed before Undo.");
        }
        internal void RestoreOffsets()
        {
            cell.NestedTableParagraphOffsets.Clear(); cell.NestedTableParagraphOffsets.AddRange(_beforeOffsets);
        }
        private static bool SameReferences<T>(IReadOnlyList<T> current, IReadOnlyList<T> expected) where T : class =>
            current.Count == expected.Count && !expected.Where((item, index) => !ReferenceEquals(current[index], item)).Any();
    }

    // Resolution never changes structural control ownership. For newly supported controlled legacy/body
    // tables, reject detached rewraps before restoring any earlier run/container; null-only legacy stays as before.
    private sealed class TableControlSnapshot(Table table)
    {
        private readonly (TableRow Row, TableContentControl? Control)[] _rows = table.Rows.Select(row => (row, row.RowContentControl)).ToArray();
        private readonly (TableCell Cell, TableContentControl? Control)[] _cells = table.Rows.SelectMany(row => row.Cells).Select(cell => (cell, cell.CellContentControl)).ToArray();
        internal int EstimatedBytes => 64 + 32 * (_rows.Length + _cells.Length);
        internal void ValidateRestore()
        {
            foreach (var (row, control) in _rows)
                if (!ReferenceEquals(row.RowContentControl, control))
                    throw new HeaderFooterIntegrityException("StaleReceipt", "A captured structural row control changed before Undo.", "table/rowContentControl", control, row.RowContentControl, row);
            foreach (var (cell, control) in _cells)
                if (!ReferenceEquals(cell.CellContentControl, control))
                    throw new HeaderFooterIntegrityException("StaleReceipt", "A captured structural cell control changed before Undo.", "table/cellContentControl", control, cell.CellContentControl, cell);
        }
    }

    private sealed record ParagraphContainerSnapshot(List<Paragraph> Container, List<Paragraph> Membership)
    {
        public int EstimatedBytes => 128 + Membership.Count * 16;

        public void Restore()
        {
            Container.Clear();
            Container.AddRange(Membership);
        }
    }

    private sealed record TableSnapshot(Table Table, List<TableRow> Rows, List<RowSnapshot> RowSnapshots)
    {
        public int EstimatedBytes => 128 + Rows.Count * 16 + RowSnapshots.Count * 128;

        public static TableSnapshot Capture(Table table) => new(
            table, table.Rows.ToList(), table.Rows.Select(RowSnapshot.Capture).ToList());

        public void Restore()
        {
            foreach (var row in RowSnapshots)
                row.Restore();
            Table.Rows.Clear();
            Table.Rows.AddRange(Rows);
        }
    }

    private sealed record RowSnapshot(TableRow Row, RevisionKind Revision, string? Author, string? DateXml)
    {
        public static RowSnapshot Capture(TableRow row) =>
            new(row, row.RowRevision, row.RowRevisionAuthor, row.RowRevisionDateXml);

        public void Restore()
        {
            Row.RowRevision = Revision;
            Row.RowRevisionAuthor = Author;
            Row.RowRevisionDateXml = DateXml;
        }
    }

    internal sealed class ParagraphSnapshot
    {
        private readonly Paragraph _paragraph;
        private readonly List<Run> _runs;
        private readonly List<RunSnapshot> _runSnapshots;
        private readonly (Run Run, Shape? Shape)[] _shapeAttachments;
        private readonly ParagraphFormatting _formatting;
        private readonly string? _styleId;
        private readonly ParagraphFormatRevision? _formatRevision;
        private readonly RevisionKind _markRevision;
        private readonly string? _markAuthor;
        private readonly string? _markDateXml;
        private readonly string[] _bookmarkNames;
        private readonly BookmarkBoundary[] _bookmarkBoundaries;

        private ParagraphSnapshot(
            Paragraph paragraph,
            List<Run> runs,
            List<RunSnapshot> runSnapshots,
            ParagraphFormatting formatting,
            string? styleId,
            ParagraphFormatRevision? formatRevision,
            RevisionKind markRevision,
            string? markAuthor,
            string? markDateXml,
            string[] bookmarkNames,
            BookmarkBoundary[] bookmarkBoundaries,
            int estimatedBytes)
        {
            _paragraph = paragraph;
            _runs = runs;
            _runSnapshots = runSnapshots;
            _shapeAttachments = runs.Select(run => (run, run.Shape)).ToArray();
            _formatting = formatting;
            _styleId = styleId;
            _formatRevision = formatRevision;
            _markRevision = markRevision;
            _markAuthor = markAuthor;
            _markDateXml = markDateXml;
            _bookmarkNames = bookmarkNames;
            _bookmarkBoundaries = bookmarkBoundaries;
            EstimatedBytes = estimatedBytes;
        }

        public int EstimatedBytes { get; }

        public void ValidateAttachments()
        {
            if (_shapeAttachments.Any(attachment => !ReferenceEquals(attachment.Run.Shape, attachment.Shape)))
                throw new InvalidOperationException("A captured run's shape attachment changed before Undo.");
        }

        public static ParagraphSnapshot Capture(Paragraph paragraph)
        {
            var runs = paragraph.Runs.ToList();
            var runSnapshots = runs.Select(RunSnapshot.Capture).ToList();
            return new ParagraphSnapshot(
                paragraph,
                runs,
                runSnapshots,
                paragraph.Formatting,
                paragraph.StyleId,
                paragraph.ParagraphFormatRevision,
                paragraph.MarkRevision,
                paragraph.MarkRevisionAuthor,
                paragraph.MarkRevisionDateXml,
                paragraph.BookmarkNames.ToArray(),
                paragraph.BookmarkBoundaries.ToArray(),
                128 + runs.Count * 2 * IntPtr.Size + runSnapshots.Sum(run => run.EstimatedBytes)
                    + paragraph.BookmarkNames.Sum(name => 24 + name.Length * sizeof(char))
                    + paragraph.BookmarkBoundaries.Count * 64 + IntPtr.Size
                    + (paragraph.StyleId?.Length ?? 0) * sizeof(char));
        }

        public void Restore()
        {
            foreach (var run in _runSnapshots)
                run.Restore();

            _paragraph.Runs.Clear();
            _paragraph.Runs.AddRange(_runs);
            _paragraph.Formatting = _formatting;
            _paragraph.StyleId = _styleId;
            _paragraph.ParagraphFormatRevision = _formatRevision;
            _paragraph.MarkRevision = _markRevision;
            _paragraph.MarkRevisionAuthor = _markAuthor;
            _paragraph.MarkRevisionDateXml = _markDateXml;
            _paragraph.BookmarkNames.Clear(); _paragraph.BookmarkNames.AddRange(_bookmarkNames);
            _paragraph.BookmarkBoundaries.Clear(); _paragraph.BookmarkBoundaries.AddRange(_bookmarkBoundaries);
        }
    }

    private sealed record RunSnapshot(
        Run Run,
        RevisionKind Revision,
        string? Author,
        string? DateXml,
        int? MoveRevisionId,
        FormatRevision? FormatRevision,
        RunFormatting Formatting,
        string? StyleId,
        string? DirectShapeMirror,
        int EstimatedBytes)
    {
        public static RunSnapshot Capture(Run run) => new(
            run,
            run.Revision,
            run.RevisionAuthor,
            run.RevisionDateXml,
            run.MoveRevisionId,
            run.FormatRevision,
            run.Formatting,
            run.StyleId,
            run.Shape is null ? null : run.Text,
            128 + (run.Text.Length + (run.StyleId?.Length ?? 0)
                + (run.FormatRevision?.PreviousStyleId?.Length ?? 0)) * sizeof(char));

        public void Restore()
        {
            Run.Revision = Revision;
            Run.RevisionAuthor = Author;
            Run.RevisionDateXml = DateXml;
            Run.MoveRevisionId = MoveRevisionId;
            Run.FormatRevision = FormatRevision;
            Run.Formatting = Formatting;
            Run.StyleId = StyleId;
            if (DirectShapeMirror is not null) Run.Text = DirectShapeMirror;
        }
    }
}

internal sealed class AcceptAllRevisionsCommand : RevisionResolutionCommand
{
    public override string Label => "Accept All Changes";
    protected override bool ResolvesAllProperties => true;

    protected override bool Resolve(TextDocument document)
    {
        return TrackChanges.Resolve(document, accept: true) > 0;
    }
}

internal sealed class RejectAllRevisionsCommand : RevisionResolutionCommand
{
    public override string Label => "Reject All Changes";
    protected override bool ResolvesAllProperties => true;

    protected override bool Resolve(TextDocument document)
    {
        return TrackChanges.Resolve(document, accept: false) > 0;
    }
}

internal sealed class AcceptRevisionCommand(RevisionEntry entry) : RevisionResolutionCommand
{
    protected override RevisionEntry? RowHistoryTarget => entry.Target == RevisionEntryTarget.TableRow ? entry : null;
    protected override RevisionEntry? ParagraphPropertiesHistoryTarget =>
        entry.Target == RevisionEntryTarget.ParagraphProperties ? entry : null;
    protected override RevisionEntry? GroupedRevisionHistoryTarget => entry.GroupedWitness is null ? null : entry;

    public override string Label => "Accept Change";

    protected override Paragraph? GetTargetParagraph(TextDocument document) =>
        GetEntrySnapshotParagraph(document, entry);

    protected override bool Resolve(TextDocument document) =>
        RevisionList.CanResolve(document, entry, accept: true) && RevisionList.Accept(document, entry);
}

internal sealed class RejectRevisionCommand(RevisionEntry entry) : RevisionResolutionCommand
{
    protected override RevisionEntry? RowHistoryTarget => entry.Target == RevisionEntryTarget.TableRow ? entry : null;
    protected override bool RowHistoryAccept => false;
    protected override RevisionEntry? ParagraphPropertiesHistoryTarget =>
        entry.Target == RevisionEntryTarget.ParagraphProperties ? entry : null;
    protected override RevisionEntry? GroupedRevisionHistoryTarget => entry.GroupedWitness is null ? null : entry;

    public override string Label => "Reject Change";

    protected override Paragraph? GetTargetParagraph(TextDocument document) =>
        GetEntrySnapshotParagraph(document, entry);

    protected override bool Resolve(TextDocument document) =>
        RevisionList.CanResolve(document, entry, accept: false) && RevisionList.Reject(document, entry);
}

/// <summary>
/// Shared entry point used by both renderers. It prevents stale/no-op actions from entering undo history
/// and guarantees the same command labels, mutation classification and undo semantics on both hosts.
/// </summary>
public static class RevisionResolutionCoordinator
{
    public static bool Accept(DocumentCommandBus commandBus, TextDocument document, RevisionEntry? entry) =>
        ExecuteOne(commandBus, document, entry, accept: true);

    public static bool Reject(DocumentCommandBus commandBus, TextDocument document, RevisionEntry? entry) =>
        ExecuteOne(commandBus, document, entry, accept: false);

    public static bool AcceptAll(DocumentCommandBus commandBus, TextDocument document) =>
        ExecuteAll(commandBus, document, accept: true);

    public static bool RejectAll(DocumentCommandBus commandBus, TextDocument document) =>
        ExecuteAll(commandBus, document, accept: false);

    private static bool ExecuteOne(
        DocumentCommandBus commandBus,
        TextDocument document,
        RevisionEntry? entry,
        bool accept)
    {
        if (entry is null || !RevisionList.CanResolve(document, entry, accept))
            return false;

        RevisionResolutionCommand command = accept
            ? new AcceptRevisionCommand(entry!)
            : new RejectRevisionCommand(entry!);
        commandBus.Execute(command);
        return command.WasResolved;
    }

    private static bool ExecuteAll(DocumentCommandBus commandBus, TextDocument document, bool accept)
    {
        if (!TrackChanges.HasRevisions(document) || !TrackChanges.HasResolvableRevisions(document, accept))
            return false;

        RevisionResolutionCommand command = accept
            ? new AcceptAllRevisionsCommand()
            : new RejectAllRevisionsCommand();
        commandBus.Execute(command);
        return command.WasResolved;
    }
}
