namespace FreeW.Core.Model;

/// <summary>
/// Applies a detached run edit to one exact body or table-cell paragraph. Numeric addresses locate
/// the source; document, paragraph and cell-container identities authorize execution and history.
/// </summary>
public sealed class SourceBoundParagraphRunEditCommand : IDocumentCommand, IDocumentCommandOwnershipPreflight, IDocumentReplayRecordable
{
    private readonly TextDocument _document;
    private readonly Paragraph _source;
    private readonly int _blockIndex;
    private readonly CellTarget? _cell;
    private readonly ParagraphFormattingTarget? _nestedOwner;
    private readonly StoryParagraphRunEditPlan _after;
    private StoryParagraphRunEditPlan? _before;
    private RetainedRunSnapshot? _beforeRuns;
    private readonly RetainedRunSnapshot _afterRuns;

    private sealed record CellTarget(int RowIndex, int CellStartColumn, int ParagraphIndex,
        Table Table, TableRow Row, TableCell Cell);

    private SourceBoundParagraphRunEditCommand(TextDocument document, int blockIndex, Paragraph source,
        CellTarget? cell, StoryParagraphRunEditPlan plan, string label, ParagraphFormattingTarget? nestedOwner = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(label);
        _document = document;
        _source = source;
        _blockIndex = blockIndex;
        _cell = cell;
        _nestedOwner = nestedOwner;
        _after = Copy(plan);
        _afterRuns = new(_after.Runs.Select(Clone).ToArray());
        Label = label;
        ValidateSource();
    }

    public static SourceBoundParagraphRunEditCommand ForBody(TextDocument document, int blockIndex,
        Paragraph source, StoryParagraphRunEditPlan plan, string label = "Edit text") =>
        new(document, blockIndex, source, null, plan, label);

    /// <summary>The column is the cell's logical grid start, not its index in the row's cell list.</summary>
    public static SourceBoundParagraphRunEditCommand ForCell(TextDocument document, int blockIndex,
        int rowIndex, int cellStartColumn, int paragraphIndex, Paragraph source,
        StoryParagraphRunEditPlan plan, string label = "Edit table cell")
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(source);
        if (blockIndex < 0 || blockIndex >= document.Blocks.Count
            || document.Blocks[blockIndex] is not Table table
            || !TableCellCommandAddress.TryGetCell(document, blockIndex, rowIndex, cellStartColumn, out var cell))
            throw new InvalidOperationException("The selected paragraph run edit no longer has its table-cell owner.");
        return new(document, blockIndex, source,
            new(rowIndex, cellStartColumn, paragraphIndex, table, table.Rows[rowIndex], cell), plan, label);
    }

    /// <summary>Edits one exact nested body cell. Ancestors use logical grid starts and authored nested-table indices.</summary>
    public static SourceBoundParagraphRunEditCommand ForCellPath(TextDocument document, int blockIndex,
        IReadOnlyList<(int RowIndex, int CellStartColumn, int NestedTableIndex)> ancestors,
        int rowIndex, int cellStartColumn, int paragraphIndex, Paragraph source,
        StoryParagraphRunEditPlan plan, string label = "Edit nested table cell")
    {
        ArgumentNullException.ThrowIfNull(ancestors);
        if (ancestors.Count == 0)
            return ForCell(document, blockIndex, rowIndex, cellStartColumn, paragraphIndex, source, plan, label);
        var owner = ParagraphFormattingTarget.ForCellPath(document, blockIndex, ancestors,
            rowIndex, cellStartColumn, paragraphIndex, source);
        return new(document, blockIndex, source, null, plan, label, owner);
    }

    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        if (_nestedOwner is { } nested) { nested.CaptureReplayOwnership(capture); return; }
        capture.BlockAt(_document, _blockIndex); capture.Block(_source);
        if (_cell is { } cell) capture.Cell(cell.Table, cell.Row, cell.Cell);
    }
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        ValidateDocument(context);
        if (_nestedOwner is { } nested) { nested.ValidateReplayStage(_document, view, apply: true); return; }
        if (_cell is not { } target)
        {
            if (!ReferenceEquals(view.BlockAt(_document, _blockIndex), _source)) throw ChangedOwner();
            return;
        }
        if (!ReferenceEquals(view.BlockAt(_document, _blockIndex), target.Table)
            || !ReferenceEquals(view.Read<TableRow>(target.Table, "rows").ElementAtOrDefault(target.RowIndex), target.Row)
            || !ReferenceEquals(view.CellAt(target.Table, target.RowIndex, target.CellStartColumn), target.Cell)
            || !ReferenceEquals(view.Read<Paragraph>(target.Cell, "paragraphs").ElementAtOrDefault(target.ParagraphIndex), _source)) throw ChangedOwner();
    }

    public string Label { get; }
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.BodyText;
    public int EstimatedBytes => (int)Math.Min(int.MaxValue, 256L + _after.Runs.Sum(run => run.Text.Length * 2L + 128)
        + (_before?.Runs.Sum(run => run.Text.Length * 2L + 128) ?? 0)
        + _afterRuns.EstimatedBytes + (_beforeRuns?.EstimatedBytes ?? 0));

    public bool HasEffect(IDocumentCommandContext context)
    {
        Validate(context);
        return true;
    }

    public void Apply(IDocumentCommandContext context)
    {
        Validate(context);
        _before = Snapshot(_source);
        _beforeRuns = new(_source.Runs);
        (_after with { Runs = _afterRuns.Restore() }).ApplyTo(_source);
    }

    public void Revert(IDocumentCommandContext context)
    {
        ValidateDocument(context);
        if (_before is null) return;
        ValidateSource();
        (_before with { Runs = _beforeRuns!.Restore() }).ApplyTo(_source);
    }

    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Validate(context);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context)
    {
        ValidateDocument(context);
        if (_before is not null) ValidateSource();
    }

    private void Validate(IDocumentCommandContext context)
    {
        ValidateDocument(context);
        ValidateSource();
    }

    private void ValidateDocument(IDocumentCommandContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!ReferenceEquals(context.Document, _document))
            throw new InvalidOperationException("The paragraph run edit belongs to a different document.");
    }

    private void ValidateSource()
    {
        if (_nestedOwner is { } nested)
        {
            nested.Validate(_document);
            nested.ValidateAvailability();
            return;
        }
        if (_blockIndex < 0 || _blockIndex >= _document.Blocks.Count)
            throw ChangedOwner();
        if (_cell is not { } target)
        {
            if (!ReferenceEquals(_document.Blocks[_blockIndex], _source)) throw ChangedOwner();
            return;
        }
        if (!ReferenceEquals(_document.Blocks[_blockIndex], target.Table)
            || target.RowIndex < 0 || target.RowIndex >= target.Table.Rows.Count
            || !ReferenceEquals(target.Table.Rows[target.RowIndex], target.Row)
            || !TableCellCommandAddress.TryGetCell(_document, _blockIndex, target.RowIndex, target.CellStartColumn, out var cell)
            || !ReferenceEquals(cell, target.Cell)
            || target.ParagraphIndex < 0 || target.ParagraphIndex >= cell.Paragraphs.Count
            || !ReferenceEquals(cell.Paragraphs[target.ParagraphIndex], _source)) throw ChangedOwner();
    }

    private static InvalidOperationException ChangedOwner() =>
        new("The paragraph run edit no longer belongs to its original source owner.");

    private static StoryParagraphRunEditPlan Snapshot(Paragraph source) =>
        new(source.Runs.Select(Clone).ToArray(), source.BookmarkBoundaries.ToArray(), 0, 0, 0);

    private static StoryParagraphRunEditPlan Copy(StoryParagraphRunEditPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan.Runs);
        ArgumentNullException.ThrowIfNull(plan.BookmarkBoundaries);
        return plan with { Runs = plan.Runs.Select(Clone).ToArray(), BookmarkBoundaries = plan.BookmarkBoundaries.ToArray() };
    }

    // Preserve semantic content-control/drawing identities and all raw run metadata, while detaching
    // each mutable Run. Applying or undoing cannot mutate the caller's plan or a retained snapshot.
    private static Run Clone(Run source) => RevisionEditPlanner.CloneRunWithText(source, source.Text);
}
