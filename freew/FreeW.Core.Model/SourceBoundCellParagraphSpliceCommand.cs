namespace FreeW.Core.Model;

/// <summary>
/// Replaces one exact body-cell paragraph range, including its authored child-table boundaries.
/// Source membership authorizes the operation; numeric indices never acquire a replacement owner.
/// </summary>
public sealed class SourceBoundCellParagraphSpliceCommand : IDocumentCommand,
    IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable
{
    private readonly TextDocument _document;
    private readonly int _tableIndex;
    private readonly BodyTableParagraphOwnerPath _path;
    private readonly Table _table;
    private readonly TableRow _row;
    private readonly TableCell _cell;
    private readonly int _rowIndex;
    private readonly int _column;
    private readonly TableRow[] _rows;
    private readonly TableCell[] _cells;
    private readonly (int Span, VerticalMergeState Merge)[] _grid;
    private readonly int _gridBefore;
    private readonly int _gridAfter;
    private readonly HeaderFooterWrapperOwnership _tableWrapper;
    private readonly TableContentControl? _rowControl;
    private readonly TableContentControl? _cellControl;
    private readonly Table[] _children;
    private readonly Paragraph[] _before;
    private readonly Paragraph[] _after;
    private readonly int[] _beforeOffsets;
    private readonly int[] _afterOffsets;
    private readonly Paragraph[] _removed;
    private readonly Paragraph[] _inserted;
    private readonly Paragraph[] _beforeTemplates;
    private readonly Paragraph[] _afterTemplates;
    private readonly RetainedRunSnapshot[] _beforeRuns;
    private readonly RetainedRunSnapshot[] _afterRuns;
    private readonly Dictionary<Paragraph, ParagraphOwner> _paragraphOwners = new(ReferenceEqualityComparer.Instance);
    private bool _applied;

    private sealed record ParagraphOwner(HeaderFooterWrapperOwnership Wrapper, ContentControl?[] Controls);

    private SourceBoundCellParagraphSpliceCommand(TextDocument document, int tableIndex,
        BodyTableParagraphOwnerPath path, Table table, int rowIndex, int column, TableCell cell,
        int first, IReadOnlyList<Paragraph> expectedSources, IReadOnlyList<Paragraph> replacement,
        int[] afterOffsets, string label)
    {
        _document = document; _tableIndex = tableIndex; _path = path; _table = table;
        _rowIndex = rowIndex; _column = column; _row = table.Rows[rowIndex]; _cell = cell;
        _rows = table.Rows.ToArray(); _cells = _row.Cells.ToArray();
        _grid = _cells.Select(member => (member.GridSpan, member.VerticalMerge)).ToArray();
        _gridBefore = _row.GridBefore; _gridAfter = _row.GridAfter;
        _tableWrapper = new(table); _rowControl = _row.RowContentControl; _cellControl = cell.CellContentControl;
        _children = cell.NestedTables.ToArray(); _before = cell.Paragraphs.ToArray();
        _beforeOffsets = cell.NestedTableParagraphOffsets.ToArray(); _afterOffsets = afterOffsets.ToArray();
        _removed = expectedSources.ToArray(); _beforeTemplates = _removed.Select(Detach).ToArray();
        _afterTemplates = replacement.Select(Detach).ToArray(); _inserted = _afterTemplates.Select(Detach).ToArray();
        _beforeRuns = _removed.Select(paragraph => new RetainedRunSnapshot(paragraph.Runs)).ToArray();
        _afterRuns = _inserted.Select(paragraph => new RetainedRunSnapshot(paragraph.Runs)).ToArray();
        _after = _before.Take(first).Concat(_inserted).Concat(_before.Skip(first + _removed.Length)).ToArray();
        foreach (var paragraph in _before.Concat(_after))
            _paragraphOwners.TryAdd(paragraph, new(new(paragraph), paragraph.Runs.Select(run => run.Control).ToArray()));
        Label = label;
    }

    /// <summary>
    /// Captures a source-owned splice, or returns null for an unavailable/destructive range or an
    /// explicit same-node no-op. Each ancestor uses a logical grid start and stored child index.
    /// </summary>
    public static SourceBoundCellParagraphSpliceCommand? TryCreate(TextDocument document, int tableIndex,
        IReadOnlyList<(int RowIndex, int CellStartColumn, int NestedTableIndex)> ancestors,
        int rowIndex, int cellStartColumn, int firstParagraphIndex,
        IReadOnlyList<Paragraph> expectedSources, IReadOnlyList<Paragraph> replacement,
        string label = "Edit nested table paragraphs")
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(ancestors);
        ArgumentNullException.ThrowIfNull(expectedSources); ArgumentNullException.ThrowIfNull(replacement);
        ArgumentNullException.ThrowIfNull(label);
        if (expectedSources.Any(paragraph => paragraph is null) || replacement.Any(paragraph => paragraph is null)) return null;
        try
        {
            var path = BodyTableParagraphOwnerPath.Capture(document, tableIndex, ancestors);
            var table = path.Resolve(document, tableIndex);
            var cell = BodyTableParagraphOwnerPath.CellAt(table, rowIndex, cellStartColumn);
            if (cell is null || firstParagraphIndex < 0 || firstParagraphIndex > cell.Paragraphs.Count
                || expectedSources.Count > cell.Paragraphs.Count - firstParagraphIndex) return null;
            var uniqueParagraphs = new HashSet<Paragraph>(ReferenceEqualityComparer.Instance);
            if (cell.Paragraphs.Any(paragraph => !uniqueParagraphs.Add(paragraph))) return null;
            for (var index = 0; index < expectedSources.Count; index++)
                if (!ReferenceEquals(cell.Paragraphs[firstParagraphIndex + index], expectedSources[index])) return null;
            if (!BodyTableCellOrder.TryMapParagraphSpliceHints(cell, firstParagraphIndex,
                    expectedSources.Count, replacement.Count, out var offsets)) return null;
            if (SameReferences(expectedSources, replacement)) return null;
            var command = new SourceBoundCellParagraphSpliceCommand(document, tableIndex, path, table,
                rowIndex, cellStartColumn, cell, firstParagraphIndex, expectedSources, replacement, offsets, label);
            command.ValidateLive(document, apply: true); command.ValidateAvailability(apply: true);
            return command;
        }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>Whether this concrete accepted splice is currently published on its original cell.</summary>
    public bool IsApplied => _applied;

    public string Label { get; }
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.BodyText;
    public int EstimatedBytes => (int)Math.Min(int.MaxValue, 512L + (_before.Length + (long)_after.Length) * IntPtr.Size
        + _beforeTemplates.Concat(_afterTemplates).Sum(paragraph => 192L + paragraph.Runs.Sum(run => 128L + run.Text.Length * 2L))
        + _beforeRuns.Concat(_afterRuns).Sum(snapshot => snapshot.EstimatedBytes));

    public bool HasEffect(IDocumentCommandContext context)
    {
        ValidateLive(context.Document, apply: true); ValidateAvailability(apply: true);
        return true;
    }

    public void Apply(IDocumentCommandContext context)
    {
        ValidateLive(context.Document, apply: true); ValidateAvailability(apply: true);
        Restore(_inserted, _afterTemplates, _afterRuns);
        Publish(_after, _afterOffsets); _applied = true;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (!ReferenceEquals(context.Document, _document)) throw Stale();
        if (!_applied) return;
        ValidateLive(context.Document, apply: false); ValidateAvailability(apply: false);
        Restore(_removed, _beforeTemplates, _beforeRuns);
        Publish(_before, _beforeOffsets); _applied = false;
    }

    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) =>
        ValidateLive(context.Document, apply: true);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context)
    {
        if (!ReferenceEquals(context.Document, _document)) throw Stale();
        if (_applied) ValidateLive(context.Document, apply: false);
    }
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context)
    {
        ValidateLive(context.Document, apply: true); ValidateAvailability(apply: true);
    }
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);

    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        capture.BlockAt(_document, _tableIndex); _path.CaptureReplayOwnership(capture); capture.Cell(_table, _row, _cell);
        foreach (var paragraph in _paragraphOwners.Keys) capture.Block(paragraph);
    }

    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        if (!ReferenceEquals(context.Document, _document)
            || !ReferenceEquals(_path.ResolveReplay(_document, _tableIndex, view), _table)
            || !_tableWrapper.SameOwner(view.Wrapper(_table))
            || !SameReferences(view.Read<TableRow>(_table, "rows"), _rows)
            || !SameReferences(view.Read<TableCell>(_row, "cells"), _cells)
            || !ReferenceEquals(view.CellAt(_table, _rowIndex, _column), _cell)
            || !ReferenceEquals(view.Read<TableContentControl?>(_row, "control")[0], _rowControl)
            || !ReferenceEquals(view.Read<TableContentControl?>(_cell, "control")[0], _cellControl)
            || !SameReferences(view.Read<Paragraph>(_cell, "paragraphs"), apply ? _before : _after)
            || !SameReferences(view.Read<Table>(_cell, "tables"), _children)
            || !view.Read<int>(_cell, "offsets").SequenceEqual(apply ? _beforeOffsets : _afterOffsets)) throw Stale();
        var rowGrid = view.Read<int>(_row, "grid");
        if (rowGrid[0] != _gridBefore || rowGrid[1] != _gridAfter) throw Stale();
        for (var index = 0; index < _cells.Length; index++)
        {
            var span = view.Read<object>(_cells[index], "span");
            if ((int)span[0] != _grid[index].Span || (VerticalMergeState)span[1] != _grid[index].Merge) throw Stale();
        }
        foreach (var pair in _paragraphOwners)
            if (!pair.Value.Wrapper.SameOwner(view.Wrapper(pair.Key))
                || !SameReferences(view.Read<ContentControl?>(pair.Key, "controls"), pair.Value.Controls)) throw Stale();
        _path.ValidateReplayAvailability(view);
        CheckRecordedBlock(_table, view);
        if (Locked(_rowControl?.Properties.LockMode) || Locked(_cellControl?.Properties.LockMode)) throw LockedError();
        foreach (var paragraph in apply ? _removed : _inserted)
        {
            CheckRecordedBlock(paragraph, view);
            if (view.Read<ContentControl?>(paragraph, "controls").Any(control => Locked(control?.LockMode))) throw LockedError();
        }
    }

    private void ValidateLive(TextDocument document, bool apply)
    {
        if (!ReferenceEquals(document, _document) || !ReferenceEquals(_path.Resolve(document, _tableIndex), _table)
            || !_tableWrapper.SameOwner(new(_table))
            || !SameReferences(_table.Rows, _rows) || !SameReferences(_row.Cells, _cells)
            || !ReferenceEquals(BodyTableParagraphOwnerPath.CellAt(_table, _rowIndex, _column), _cell)
            || !ReferenceEquals(_row.RowContentControl, _rowControl) || !ReferenceEquals(_cell.CellContentControl, _cellControl)
            || _row.GridBefore != _gridBefore || _row.GridAfter != _gridAfter
            || !SameReferences(_cell.Paragraphs, apply ? _before : _after)
            || !SameReferences(_cell.NestedTables, _children)
            || !_cell.NestedTableParagraphOffsets.SequenceEqual(apply ? _beforeOffsets : _afterOffsets)) throw Stale();
        for (var index = 0; index < _cells.Length; index++)
            if (_cells[index].GridSpan != _grid[index].Span || _cells[index].VerticalMerge != _grid[index].Merge) throw Stale();
        foreach (var pair in _paragraphOwners)
            if (!pair.Value.Wrapper.SameOwner(new(pair.Key))
                || !SameReferences(pair.Key.Runs.Select(run => run.Control).ToArray(), pair.Value.Controls)) throw Stale();
    }

    private void ValidateAvailability(bool apply)
    {
        _path.ValidateAvailability(); CheckBlock(_table);
        if (Locked(_rowControl?.Properties.LockMode) || Locked(_cellControl?.Properties.LockMode)) throw LockedError();
        foreach (var paragraph in apply ? _removed : _inserted) CheckParagraph(paragraph);
    }

    private static void CheckParagraph(Paragraph paragraph)
    {
        CheckBlock(paragraph);
        if (paragraph.Runs.Any(run => Locked(run.Control?.LockMode))) throw LockedError();
    }
    private static void CheckBlock(Block block)
    {
        var seen = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
        for (var control = block.BlockContentControl; control is not null; control = control.Parent)
            if (!seen.Add(control) || Locked(control.LockMode)) throw LockedError();
    }
    private static void CheckRecordedBlock(Block block, DocumentOwnershipView view)
    {
        var seen = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
        for (var control = view.Read<BlockContentControl?>(block, "block-control")[0]; control is not null; control = control.Parent)
            if (!seen.Add(control) || Locked(control.LockMode)) throw LockedError();
    }
    private static bool Locked(ContentControlLockMode? mode) =>
        mode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked;

    private void Publish(Paragraph[] paragraphs, int[] offsets)
    {
        _cell.Paragraphs.Clear(); _cell.Paragraphs.AddRange(paragraphs);
        _cell.NestedTableParagraphOffsets.Clear(); _cell.NestedTableParagraphOffsets.AddRange(offsets);
    }

    private static Paragraph Detach(Paragraph source)
    {
        var clone = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        clone.Runs.Clear(); clone.Runs.AddRange(source.Runs.Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text)));
        return clone;
    }

    private static void Restore(Paragraph[] paragraphs, Paragraph[] templates, RetainedRunSnapshot[] runs)
    {
        for (var index = 0; index < paragraphs.Length; index++)
        {
            var target = paragraphs[index]; var copy = Detach(templates[index]);
            target.Formatting = copy.Formatting; target.StyleId = copy.StyleId;
            target.SpanningFieldStart = copy.SpanningFieldStart; target.SpanningFieldOwner = copy.SpanningFieldOwner;
            target.EndsSpanningField = copy.EndsSpanningField; target.DropCap = copy.DropCap;
            target.FrameHorizontalAlignment = copy.FrameHorizontalAlignment; target.Frame = copy.Frame;
            target.LegacyTextBoxFrame = copy.LegacyTextBoxFrame; target.SectionBreak = copy.SectionBreak;
            target.PreservedNumbering = copy.PreservedNumbering; target.ParagraphFormatRevision = copy.ParagraphFormatRevision;
            target.MarkRevision = copy.MarkRevision; target.MarkRevisionAuthor = copy.MarkRevisionAuthor;
            target.MarkRevisionDateXml = copy.MarkRevisionDateXml; target.MarkFormatting = copy.MarkFormatting;
            target.BlockContentControl = copy.BlockContentControl; target.BlockCustomXml = copy.BlockCustomXml;
            target.Runs.Clear(); target.Runs.AddRange(runs[index].Restore());
            target.BookmarkNames.Clear(); target.BookmarkNames.AddRange(copy.BookmarkNames);
            target.BookmarkBoundaries.Clear(); target.BookmarkBoundaries.AddRange(copy.BookmarkBoundaries);
        }
    }

    private static bool SameReferences<T>(IReadOnlyList<T> left, IReadOnlyList<T> right) where T : class? =>
        left.Count == right.Count && Enumerable.Range(0, left.Count).All(index => ReferenceEquals(left[index], right[index]));
    private static InvalidOperationException Stale() => new("The paragraph splice no longer has its original body-cell ownership boundary.");
    private static InvalidOperationException LockedError() => new("The paragraph splice has a locked source owner.");
}
