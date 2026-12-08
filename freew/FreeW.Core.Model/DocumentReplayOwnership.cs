namespace FreeW.Core.Model;

// Deliberately opt-in. Unknown commands and public/manual composites keep strict ordinary
// preflight. This describes ownership, not a second Apply/Revert or a graph retargeting policy.
// Only known commands describe their canonical write owners. Public/manual composites and
// unknown user commands never gain authority from a superficially similar document graph.
internal interface IDocumentReplayRecordable
{
    bool CanRecordReplay => true;
    void CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context);
    void ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply);
}

internal interface IRecordedDocumentReplay
{
    IReadOnlyList<RecordedDocumentReplayStep>? ReplaySteps { get; }
}

internal sealed class DocumentOwnershipCapture
{
    private readonly record struct PendingRevision(RevisionKind Mark, bool ParagraphFormatting);
    internal readonly record struct Edge(object Owner, string Member);
    internal sealed class EdgeComparer : IEqualityComparer<Edge>
    {
        public bool Equals(Edge x, Edge y) => ReferenceEquals(x.Owner, y.Owner) && x.Member == y.Member;
        public int GetHashCode(Edge x) => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(x.Owner), x.Member);
    }
    internal sealed record Entry(Func<object?[]> Read, object?[] Values, bool CheckCurrent = true);
    private readonly Dictionary<Edge, Entry> _entries = new(new EdgeComparer());
    private readonly HashSet<object> _seen = new(ReferenceEqualityComparer.Instance);

    internal void Add(object owner, string member, Func<object?[]> read)
    {
        var key = new Edge(owner, member);
        if (!_entries.ContainsKey(key)) _entries.Add(key, new(read, read()));
    }
    internal void Context(IDocumentCommandContext context) => Add(context, "document", () => [context.Document]);
    internal void Blocks(TextDocument document) => Add(document, "blocks", () => document.Blocks.Cast<object?>().ToArray());
    internal void BlockAt(TextDocument document, int index) => Add(document, "block:" + index, () => [document.Blocks.ElementAtOrDefault(index)]);
    private void BlockOwner(Block block)
    {
        Add(block, "wrapper", () => [new HeaderFooterWrapperOwnership(block)]);
        Add(block, "block-control", () => [block.BlockContentControl]);
    }
    internal void Cell(Table table, TableRow row, TableCell cell)
    {
        BlockOwner(table);
        Add(table, "rows", () => table.Rows.Cast<object?>().ToArray());
        Add(row, "cells", () => row.Cells.Cast<object?>().ToArray());
        Add(row, "control", () => [row.RowContentControl]);
        Add(row, "grid", () => [row.GridBefore, row.GridAfter]);
        Add(cell, "paragraphs", () => cell.Paragraphs.Cast<object?>().ToArray());
        Add(cell, "tables", () => cell.NestedTables.Cast<object?>().ToArray());
        Add(cell, "offsets", () => cell.NestedTableParagraphOffsets.Cast<object?>().ToArray());
        Add(cell, "control", () => [cell.CellContentControl]);
        foreach (var member in row.Cells) Add(member, "span", () => [member.GridSpan, member.VerticalMerge]);
    }
    internal void Block(Block block)
    {
        BlockOwner(block);
        if (!_seen.Add(block)) return;
        if (block is Paragraph paragraph)
        {
            Add(paragraph, "paragraph-policy", () => [new ParagraphReplayPolicyToken(paragraph)]);
            Add(paragraph, "runs", () => paragraph.Runs.Cast<object?>().ToArray());
            Add(paragraph, "controls", () => paragraph.Runs.Select(run => (object?)run.Control).ToArray());
            Add(paragraph, "note-runs", () => paragraph.Runs.Select(run => (object?)new NoteRunState(run)).ToArray());
            Add(paragraph, "note-bookmarks", () => paragraph.BookmarkBoundaries.Cast<object?>().ToArray());
            Add(paragraph, "pending-revision", () => [new PendingRevision(paragraph.MarkRevision, paragraph.ParagraphFormatRevision is not null)]);
            Add(paragraph, "shapes", () => paragraph.Runs.Where(run => run.Shape is not null).Select(run => (object?)run.Shape).ToArray());
            Add(paragraph, "section", () => [paragraph.SectionBreak]);
        }
        else if (block is Table table)
        {
            Add(table, "rows", () => table.Rows.Cast<object?>().ToArray());
            Add(table, "widths", () => table.ColumnWidthsPt.Cast<object?>().ToArray());
            foreach (var row in table.Rows)
            {
                Add(row, "cells", () => row.Cells.Cast<object?>().ToArray());
                Add(row, "control", () => [row.RowContentControl]);
                Add(row, "revision", () => [row.RowRevision]);
                Add(row, "grid", () => [row.GridBefore, row.GridAfter]);
                foreach (var cell in row.Cells)
                {
                    Add(cell, "paragraphs", () => cell.Paragraphs.Cast<object?>().ToArray());
                    Add(cell, "tables", () => cell.NestedTables.Cast<object?>().ToArray());
                    Add(cell, "offsets", () => cell.NestedTableParagraphOffsets.Cast<object?>().ToArray());
                    Add(cell, "span", () => [cell.GridSpan, cell.VerticalMerge]);
                    Add(cell, "control", () => [cell.CellContentControl]);
                    foreach (var cellParagraph in cell.Paragraphs) Block(cellParagraph);
                    foreach (var nested in cell.NestedTables) Block(nested);
                }
            }
        }
    }
    // A note projection block list is a derived cache, not the canonical note owner. Keep its
    // observed stage for pure membership checks; fence the canonical note root edges instead.
    internal void DerivedBlocks(TextDocument document)
    {
        foreach (var key in _entries.Keys.Where(key => ReferenceEquals(key.Owner, document)
            && (key.Member == "blocks" || key.Member.StartsWith("block:", StringComparison.Ordinal))).ToArray())
            _entries[key] = _entries[key] with { CheckCurrent = false };
    }
    internal DocumentOwnershipView Finish() => new(_entries);
}

internal sealed class DocumentOwnershipView
{
    internal readonly Dictionary<DocumentOwnershipCapture.Edge, DocumentOwnershipCapture.Entry> Entries;
    internal DocumentOwnershipView(Dictionary<DocumentOwnershipCapture.Edge, DocumentOwnershipCapture.Entry> entries) => Entries = entries;
    internal int EstimatedBytes => (int)Math.Min(int.MaxValue, 64L + Entries.Values.Sum(entry => 80L
        + entry.Values.LongLength * IntPtr.Size + entry.Values.OfType<NoteRunState>().Sum(state => (long)state.EstimatedBytes)
            + entry.Values.OfType<ParagraphReplayPolicyToken>().Sum(state => state.EstimatedBytes)));
    internal T[] Read<T>(object owner, string member) => Entries.TryGetValue(new(owner, member), out var entry)
        ? entry.Values.Cast<T>().ToArray() : throw Stale();
    internal Block? BlockAt(TextDocument document, int index) => Entries.TryGetValue(new(document, "block:" + index), out var entry)
        ? entry.Values[0] as Block : Read<Block>(document, "blocks").ElementAtOrDefault(index);
    internal TableCell? CellAt(Table table, int rowIndex, int column)
    {
        var row = Read<TableRow>(table, "rows").ElementAtOrDefault(rowIndex);
        if (row is null || column < 0) return null;
        var start = TableGridProjection.NormalizeGridSkip(Read<int>(row, "grid")[0]);
        foreach (var cell in Read<TableCell>(row, "cells"))
        {
            if (start == column) return cell;
            start += TableGridProjection.NormalizeSpan((int)Read<object>(cell, "span")[0]);
        }
        return null;
    }
    internal HeaderFooterWrapperOwnership Wrapper(Block block) => Read<HeaderFooterWrapperOwnership>(block, "wrapper")[0];
    internal void ValidateCurrent()
    {
        foreach (var entry in Entries.Values)
            if (entry.CheckCurrent && !SameValues(entry.Values, entry.Read())) throw Stale();
    }
    internal static bool SameValues(object?[] expected, object?[] actual) => expected.Length == actual.Length
        && expected.Zip(actual).All(pair => SameValue(pair.First, pair.Second));
    private static bool SameValue(object? a, object? b) => ReferenceEquals(a, b)
        || a is HeaderFooterWrapperOwnership left && b is HeaderFooterWrapperOwnership right && left.SameOwner(right)
        || a is not null && b is not null && a.GetType().IsValueType && a.GetType() == b.GetType() && a.Equals(b);
    internal static InvalidOperationException Stale() => new("The recorded edit group no longer has its exact ownership boundary.");
}

// Only the bus creates these after an actual successful sequential Execute. Before/after arrays
// never authorize another same-data node. Retained entries also fence nodes detached by Undo.
internal sealed class RecordedDocumentReplayStep : IDocumentCommand, IDocumentCommandOwnershipPreflight,
    IDocumentCommandAvailabilityPreflight, IRecordedDocumentReplay
{
    private readonly IDocumentCommand _command;
    private readonly IDocumentCommandContext _context;
    internal TextDocument OwnerDocument { get; }
    internal IDocumentCommandContext OwnerContext => _context;
    internal DocumentOwnershipView Before { get; }
    internal DocumentOwnershipView After { get; }
    internal RecordedDocumentReplayStep(IDocumentCommand command, IDocumentCommandContext context,
        DocumentOwnershipView before, DocumentOwnershipView after)
    { _command = command; _context = context; OwnerDocument = context.Document; Before = before; After = after; }
    public IReadOnlyList<RecordedDocumentReplayStep> ReplaySteps => [this];
    public string Label => _command.Label;
    public int EstimatedBytes => (int)Math.Min(int.MaxValue, (long)_command.EstimatedBytes + Before.EstimatedBytes + After.EstimatedBytes);
    public DocumentCommandMutationKind MutationKind => _command.MutationKind;
    public bool HasEffect(IDocumentCommandContext context) => _command.HasEffect(context);
    public void Apply(IDocumentCommandContext context) { ValidateDocument(context); Before.ValidateCurrent(); _command.Apply(context); }
    public void Revert(IDocumentCommandContext context) { ValidateDocument(context); After.ValidateCurrent(); _command.Revert(context); }
    private void ValidateDocument(IDocumentCommandContext context)
    { if (!ReferenceEquals(context, _context) || !ReferenceEquals(context.Document, OwnerDocument)) throw DocumentOwnershipView.Stale(); }
    public void ValidateApplyOwnership(IDocumentCommandContext context)
    { ValidateDocument(context); if (_command is IDocumentCommandOwnershipPreflight guarded) guarded.ValidateApplyOwnership(context); }
    public void ValidateRevertOwnership(IDocumentCommandContext context)
    { ValidateDocument(context); if (_command is IDocumentCommandOwnershipPreflight guarded) guarded.ValidateRevertOwnership(context); }
    public void ValidateApplyAvailability(IDocumentCommandContext context)
    { ValidateDocument(context); if (_command is IDocumentCommandAvailabilityPreflight guarded) guarded.ValidateApplyAvailability(context); }
    public void ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
    internal void ValidateStage(bool apply) => ((IDocumentReplayRecordable)_command)
        .ValidateReplayStage(_context, apply ? Before : After, apply);
    internal static DocumentOwnershipView? Capture(IDocumentCommand command, IDocumentCommandContext context)
    {
        if (command is not IDocumentReplayRecordable { CanRecordReplay: true } supported) return null;
        var capture = new DocumentOwnershipCapture(); capture.Context(context);
        supported.CaptureReplayOwnership(capture, context); return capture.Finish();
    }
}

internal sealed class RecordedDocumentReplayGroup
{
    internal IReadOnlyList<RecordedDocumentReplayStep> Steps { get; }
    internal int EstimatedBytes => (int)Math.Min(int.MaxValue, 128L + (long)Steps.Count * IntPtr.Size + (_before.Entries.Count + (long)_after.Entries.Count) * 80);
    private readonly DocumentOwnershipView _before;
    private readonly DocumentOwnershipView _after;
    private RecordedDocumentReplayGroup(IReadOnlyList<RecordedDocumentReplayStep> steps)
    {
        Steps = steps;
        var before = new Dictionary<DocumentOwnershipCapture.Edge, DocumentOwnershipCapture.Entry>(new DocumentOwnershipCapture.EdgeComparer());
        var after = new Dictionary<DocumentOwnershipCapture.Edge, DocumentOwnershipCapture.Entry>(new DocumentOwnershipCapture.EdgeComparer());
        foreach (var step in steps)
        {
            foreach (var entry in step.Before.Entries) { before.TryAdd(entry.Key, entry.Value); after[entry.Key] = entry.Value; }
            foreach (var entry in step.After.Entries) { before.TryAdd(entry.Key, entry.Value); after[entry.Key] = entry.Value; }
        }
        // A genuine body splice records the full block edge. Project its boundary onto any
        // later introduced point edge, instead of mistaking an intermediate position for input.
        CoalesceBlockPositions(before); CoalesceBlockPositions(after);
        _before = new(before); _after = new(after);
    }
    private static void CoalesceBlockPositions(Dictionary<DocumentOwnershipCapture.Edge, DocumentOwnershipCapture.Entry> entries)
    {
        foreach (var pair in entries.ToArray())
            if (pair.Key.Member.StartsWith("block:", StringComparison.Ordinal)
                && int.TryParse(pair.Key.Member.AsSpan(6), out var index)
                && entries.TryGetValue(new(pair.Key.Owner, "blocks"), out var blocks))
                entries[pair.Key] = pair.Value with { Values = [blocks.Values.ElementAtOrDefault(index)] };
    }
    internal static RecordedDocumentReplayGroup? FromApplied(IReadOnlyList<IDocumentCommand> children)
    {
        var steps = new List<RecordedDocumentReplayStep>();
        foreach (var child in children)
        {
            if (child is not IRecordedDocumentReplay { ReplaySteps: { } recorded }) return null;
            steps.AddRange(recorded);
        }
        return steps.Count == 0 ? null : new(steps.ToArray());
    }
    internal void Validate(IDocumentCommandContext context, bool apply)
    {
        if (Steps.Any(step => !ReferenceEquals(step.OwnerContext, context) || !ReferenceEquals(step.OwnerDocument, context.Document))) throw DocumentOwnershipView.Stale();
        var boundary = apply ? _before : _after;
        boundary.ValidateCurrent();
        DocumentReplayParentFence.Validate(context.Document, boundary);
        foreach (var step in Steps) step.ValidateStage(apply);
    }
}
