namespace FreeW.Core.Model;

/// <summary>
/// Base command for undoable tracked-change resolution. The snapshot covers every structure
/// <see cref="TrackChanges"/> can mutate: top-level blocks, table rows, table-cell paragraphs,
/// paragraph marks and formatting, and run membership/marks/formatting across body, header/footer,
/// note and recursively nested shape stories. Original objects and aliased memberships are retained.
/// </summary>
internal abstract class RevisionResolutionCommand : IDocumentCommand
{
    private IRevisionSnapshot? _snapshot;
    private int _estimatedBytes = 256;

    public abstract string Label { get; }
    public int EstimatedBytes => _estimatedBytes;
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.Mixed;

    /// <summary>True immediately after this command resolved at least one pending revision.</summary>
    public bool WasResolved { get; private set; }

    protected abstract bool Resolve(TextDocument document);

    /// <summary>
    /// Single-entry commands only mutate one paragraph, so they can retain a small focused undo snapshot.
    /// Bulk commands and move pairs spanning paragraphs capture the complete story graph that resolution
    /// may merge or remove. Ordinary single-entry commands keep their focused snapshot.
    /// </summary>
    protected virtual Paragraph? GetTargetParagraph(TextDocument document) => null;

    protected static Paragraph? GetEntrySnapshotParagraph(TextDocument document, RevisionEntry entry)
    {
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
        IRevisionSnapshot snapshot = GetTargetParagraph(context.Document) is { } paragraph
            ? ParagraphCommandSnapshot.Capture(paragraph)
            : DocumentSnapshot.Capture(context.Document);
        WasResolved = Resolve(context.Document);
        if (WasResolved) snapshot.SealAfterResolution();
        _snapshot = WasResolved ? snapshot : null;
        _estimatedBytes = WasResolved ? snapshot.EstimatedBytes : 256;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (!WasResolved || _snapshot is null)
            return;

        _snapshot.Restore(context.Document);
        WasResolved = false;
    }

    /// <summary>
    /// Returns whether <paramref name="entry"/> still identifies a pending revision inside
    /// <paramref name="document"/>. Reviewing-pane entries are snapshots and may become stale.
    /// </summary>
    public static bool CanResolve(TextDocument document, RevisionEntry? entry)
    {
        // A null Run means entry describes a paragraph-mark revision (Paragraph.MarkRevision) rather than
        // a run. Resolving one can merge this paragraph's runs into the next paragraph in its container
        // (RevisionList.ResolveMarkRevision), which this command's focused snapshot (one
        // paragraph's own runs/formatting/marks) is too narrow to undo correctly -- so this legacy
        // undoable-command path deliberately does not support it yet, exactly as it could not before
        // RevisionEntry.Run became nullable (there was no way to construct such an entry at all).
        if (entry is null || entry.Run is not { } run || !ContainsParagraph(document, entry.Paragraph) || !entry.Paragraph.Runs.Contains(run))
            return false;

        return entry.Kind switch
        {
            RevisionEntryKind.Insertion => run.Revision == RevisionKind.Inserted,
            RevisionEntryKind.Deletion => run.Revision == RevisionKind.Deleted,
            RevisionEntryKind.Formatting => run.FormatRevision is not null,
            _ => false
        };
    }

    private static bool ContainsParagraph(TextDocument document, Paragraph target)
    {
        foreach (var block in document.Blocks)
        {
            if (block is Paragraph paragraph && ReferenceEquals(paragraph, target))
                return true;
            if (block is Table table && TableContainsParagraph(table, target))
                return true;
        }

        return false;
    }

    private static bool TableContainsParagraph(Table table, Paragraph target)
    {
        foreach (var row in table.Rows)
        {
            foreach (var cell in row.Cells)
            {
                if (cell.Paragraphs.Any(paragraph => ReferenceEquals(paragraph, target)))
                    return true;
                if (cell.NestedTables.Any(nested => TableContainsParagraph(nested, target)))
                    return true;
            }
        }

        return false;
    }

    private interface IRevisionSnapshot
    {
        int EstimatedBytes { get; }
        void SealAfterResolution() { }
        void Restore(TextDocument document);
    }

    private sealed class ParagraphCommandSnapshot : IRevisionSnapshot
    {
        private readonly ParagraphSnapshot _paragraph;

        private ParagraphCommandSnapshot(ParagraphSnapshot paragraph)
        {
            _paragraph = paragraph;
        }

        public int EstimatedBytes => _paragraph.EstimatedBytes;

        public static ParagraphCommandSnapshot Capture(Paragraph paragraph) =>
            new(ParagraphSnapshot.Capture(paragraph));

        public void Restore(TextDocument document) => _paragraph.Restore();
    }

    private sealed class DocumentSnapshot : IRevisionSnapshot
    {
        private readonly TextDocument _document;
        private readonly List<Block> _blocks;
        private readonly StorySnapshotGraph _graph;
        private Block[]? _appliedBlocks;

        private DocumentSnapshot(TextDocument document, List<Block> blocks, StorySnapshotGraph graph)
        {
            _document = document;
            _blocks = blocks;
            _graph = graph;
        }

        public int EstimatedBytes => 128 + _blocks.Count * 16 + (_appliedBlocks?.Length ?? 0) * IntPtr.Size + _graph.EstimatedBytes;

        public static DocumentSnapshot Capture(TextDocument document)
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
                graph.CaptureContainer(note.Content);
            foreach (var note in document.Endnotes.Values)
                graph.CaptureContainer(note.Content);

            return new DocumentSnapshot(document, blocks, graph);
        }

        public void SealAfterResolution()
        {
            _graph.SealAfterResolution();
            _appliedBlocks = _document.Blocks.ToArray();
        }

        public void Restore(TextDocument document)
        {
            if (!ReferenceEquals(document, _document) || _appliedBlocks is null
                || document.Blocks.Count != _appliedBlocks.Length
                || _appliedBlocks.Where((block, index) => !ReferenceEquals(document.Blocks[index], block)).Any())
                throw new InvalidOperationException("The resolved document's applied root ownership changed before Undo.");
            _graph.Restore();
            document.Blocks.Clear();
            document.Blocks.AddRange(_blocks);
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

        public int EstimatedBytes => _paragraphs.Sum(item => item.EstimatedBytes)
            + _tables.Sum(item => item.EstimatedBytes) + _containers.Sum(item => item.EstimatedBytes)
            + _orderedStructures.Sum(item => item.EstimatedBytes) + _orderedRows.Count * 128
            + _tableControls.Sum(item => item.EstimatedBytes) + _cellOrders.Sum(item => item.EstimatedBytes)
            + _ordinaryTableOwners.Sum(item => item.EstimatedBytes);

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

    private sealed class ParagraphSnapshot
    {
        private readonly Paragraph _paragraph;
        private readonly List<Run> _runs;
        private readonly List<RunSnapshot> _runSnapshots;
        private readonly ParagraphFormatting _formatting;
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
            _formatting = formatting;
            _formatRevision = formatRevision;
            _markRevision = markRevision;
            _markAuthor = markAuthor;
            _markDateXml = markDateXml;
            _bookmarkNames = bookmarkNames;
            _bookmarkBoundaries = bookmarkBoundaries;
            EstimatedBytes = estimatedBytes;
        }

        public int EstimatedBytes { get; }

        public static ParagraphSnapshot Capture(Paragraph paragraph)
        {
            var runs = paragraph.Runs.ToList();
            var runSnapshots = runs.Select(RunSnapshot.Capture).ToList();
            return new ParagraphSnapshot(
                paragraph,
                runs,
                runSnapshots,
                paragraph.Formatting,
                paragraph.ParagraphFormatRevision,
                paragraph.MarkRevision,
                paragraph.MarkRevisionAuthor,
                paragraph.MarkRevisionDateXml,
                paragraph.BookmarkNames.ToArray(),
                paragraph.BookmarkBoundaries.ToArray(),
                128 + runSnapshots.Sum(run => run.EstimatedBytes)
                    + paragraph.BookmarkNames.Sum(name => 24 + name.Length * sizeof(char))
                    + paragraph.BookmarkBoundaries.Count * 64);
        }

        public void Restore()
        {
            foreach (var run in _runSnapshots)
                run.Restore();

            _paragraph.Runs.Clear();
            _paragraph.Runs.AddRange(_runs);
            _paragraph.Formatting = _formatting;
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
            128 + run.Text.Length * sizeof(char));

        public void Restore()
        {
            Run.Revision = Revision;
            Run.RevisionAuthor = Author;
            Run.RevisionDateXml = DateXml;
            Run.MoveRevisionId = MoveRevisionId;
            Run.FormatRevision = FormatRevision;
            Run.Formatting = Formatting;
        }
    }
}

internal sealed class AcceptAllRevisionsCommand : RevisionResolutionCommand
{
    public override string Label => "Accept All Changes";

    protected override bool Resolve(TextDocument document)
    {
        return TrackChanges.Resolve(document, accept: true) > 0;
    }
}

internal sealed class RejectAllRevisionsCommand : RevisionResolutionCommand
{
    public override string Label => "Reject All Changes";

    protected override bool Resolve(TextDocument document)
    {
        return TrackChanges.Resolve(document, accept: false) > 0;
    }
}

internal sealed class AcceptRevisionCommand(RevisionEntry entry) : RevisionResolutionCommand
{
    public override string Label => "Accept Change";

    protected override Paragraph? GetTargetParagraph(TextDocument document) =>
        GetEntrySnapshotParagraph(document, entry);

    protected override bool Resolve(TextDocument document) =>
        CanResolve(document, entry) && RevisionList.Accept(document, entry);
}

internal sealed class RejectRevisionCommand(RevisionEntry entry) : RevisionResolutionCommand
{
    public override string Label => "Reject Change";

    protected override Paragraph? GetTargetParagraph(TextDocument document) =>
        GetEntrySnapshotParagraph(document, entry);

    protected override bool Resolve(TextDocument document) =>
        CanResolve(document, entry) && RevisionList.Reject(document, entry);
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
        if (!RevisionResolutionCommand.CanResolve(document, entry))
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
