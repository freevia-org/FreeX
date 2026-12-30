using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>
/// Snapshots revision-bearing model state so resolution remains one undoable edit.
/// TrackChanges.AcceptAll/RejectAll doesn't just clear marks in place — it can structurally remove
/// content: a paragraph whose tracked paragraph-mark resolves to "removed" is merged into (and vanishes
/// from) its containing block/cell-paragraph list, and a table row whose tracked RowRevision resolves to
/// "removed" is dropped from its table entirely (including anywhere this happens inside a header, footer,
/// footnote or endnote, now that TrackChanges walks those too). Undo must put exactly those paragraphs and
/// rows back, not just restore field values on objects that are still there — so this snapshots every
/// paragraph/row-bearing *list* the resolve pass can structurally mutate (by reference, before resolving)
/// alongside each paragraph's and row's own revision-bearing fields, and restores both wholesale on
/// Revert. Restoring the list contents from the pre-resolve snapshot re-inserts any paragraph/row that was
/// merged away or dropped, at its original position, using the SAME object instances (so other state that
/// may reference them, e.g. an active selection, keeps working after undo).
/// </summary>
internal abstract class RevisionResolveCommandBase : IDocumentCommand
{
    private sealed record RunMarks(
        RevisionKind Revision,
        string? Author,
        string? DateXml,
        int? MoveId,
        FormatRevision? FormatRevision,
        RunFormatting Formatting);

    private sealed record ParagraphSnapshot(
        Paragraph Paragraph,
        List<Run> Runs,
        List<RunMarks> Marks,
        List<BookmarkBoundary> Bookmarks,
        List<string> BookmarkNames,
        ParagraphFormatting Formatting,
        ParagraphFormatRevision? FormatRevision,
        RevisionKind MarkRevision,
        string? MarkRevisionAuthor,
        string? MarkRevisionDateXml);

    private sealed record RowSnapshot(
        TableRow Row,
        RevisionKind RowRevision,
        string? RowRevisionAuthor,
        string? RowRevisionDateXml);

    private sealed record ListSnapshot<T>(IList<T> Container, List<T> OriginalContents);

    private List<ParagraphSnapshot>? _paragraphSnapshots;
    private List<RowSnapshot>? _rowSnapshots;
    private List<ListSnapshot<Block>>? _blockListSnapshots;
    private List<ListSnapshot<TableRow>>? _rowListSnapshots;
    private List<ListSnapshot<Paragraph>>? _paragraphListSnapshots;
    private List<(TableCell Cell, List<int> Offsets)>? _cellOffsetSnapshots;
    private HashSet<Paragraph>? _capturedParagraphs;
    private HashSet<IList<Paragraph>>? _capturedContainers;
    private HashSet<Table>? _capturedTables;
    private int _estimatedBytes = 256;

    public abstract string Label { get; }
    public int EstimatedBytes => _estimatedBytes;

    /// <summary>
    /// Single-entry resolution (<see cref="ResolveOneRevisionCommand"/>) only ever mutates the paragraph(s)
    /// this returns -- <see cref="RevisionList"/>.Accept/Reject never merges paragraphs away or drops table
    /// rows the way <see cref="TrackChanges"/>.AcceptAll/RejectAll can -- so undo only needs those
    /// paragraphs' fields snapshotted, not a full-document walk. Normally that's just the entry's own
    /// paragraph, but a tracked move (<see cref="Run.MoveRevisionId"/>) resolves in a linked pair possibly
    /// living in a DIFFERENT paragraph (see <see cref="RevisionList.FindMovePairParagraph"/>), so
    /// <see cref="ResolveOneRevisionCommand"/> includes that paragraph too when there is one. Bulk commands
    /// (Accept All/Reject All) leave this null and fall back to the full structural snapshot below, since
    /// those DO resolve via <see cref="TrackChanges"/> and can merge/drop content anywhere in the document.
    /// </summary>
    protected virtual IReadOnlyList<Paragraph>? TargetParagraphs(TextDocument document) => null;

    protected abstract bool Resolve(TextDocument document);

    public void Apply(IDocumentCommandContext context)
    {
        _paragraphSnapshots = [];
        _rowSnapshots = [];
        _blockListSnapshots = [];
        _rowListSnapshots = [];
        _paragraphListSnapshots = [];
        _cellOffsetSnapshots = [];
        _capturedParagraphs = new(ReferenceEqualityComparer.Instance);
        _capturedContainers = new(ReferenceEqualityComparer.Instance);
        _capturedTables = new(ReferenceEqualityComparer.Instance);

        var document = context.Document;
        if (TargetParagraphs(document) is { } targetParagraphs)
        {
            foreach (var targetParagraph in targetParagraphs)
                CaptureParagraph(targetParagraph);
        }
        else
        {
            CaptureBlockList(document.Blocks);
            foreach (var section in document.Sections)
            {
                var headersFooters = section.HeadersFooters;
                CaptureHeaderFooter(headersFooters.Header);
                CaptureHeaderFooter(headersFooters.Footer);
                CaptureHeaderFooter(headersFooters.EvenHeader);
                CaptureHeaderFooter(headersFooters.EvenFooter);
                CaptureHeaderFooter(headersFooters.FirstHeader);
                CaptureHeaderFooter(headersFooters.FirstFooter);
            }
            foreach (var footnote in document.Footnotes.Values)
                CaptureParagraphContainer(footnote.Content);
            foreach (var endnote in document.Endnotes.Values)
                CaptureParagraphContainer(endnote.Content);
        }

        // Count each captured paragraph once, including recursively captured shape text.
        var bytes = 128L
            + _paragraphSnapshots.Sum(p => 128L + p.Runs.Sum(r => 128L + r.Text.Length * 2L)
                + p.Bookmarks.Count * 32L + p.BookmarkNames.Count * 16L)
            + _paragraphListSnapshots.Sum(s => 32L + s.OriginalContents.Count * 16L)
            + _blockListSnapshots.Sum(s => 32L + s.OriginalContents.Count * 16L)
            + _rowListSnapshots.Sum(s => 32L + s.OriginalContents.Count * 16L)
            + _rowSnapshots.Count * 128L;
        _estimatedBytes = (int)Math.Min(int.MaxValue, bytes);
        if (!Resolve(document))
        {
            _estimatedBytes = 256;
            ClearSnapshots();
        }
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_paragraphSnapshots is null)
            return;

        // Restore structural list membership/order first (deepest containers first, though order across
        // distinct list instances doesn't matter — each list is restored independently), so every
        // paragraph/row that resolution merged away or dropped is back before field values are reapplied.
        foreach (var snapshot in _paragraphListSnapshots!)
            ReplaceContents(snapshot.Container, snapshot.OriginalContents);
        foreach (var snapshot in _rowListSnapshots!)
            ReplaceContents(snapshot.Container, snapshot.OriginalContents);
        foreach (var snapshot in _blockListSnapshots!)
            ReplaceContents(snapshot.Container, snapshot.OriginalContents);
        foreach (var snapshot in _cellOffsetSnapshots!)
            ReplaceContents(snapshot.Cell.NestedTableParagraphOffsets, snapshot.Offsets);

        foreach (var rowSnapshot in _rowSnapshots!)
        {
            rowSnapshot.Row.RowRevision = rowSnapshot.RowRevision;
            rowSnapshot.Row.RowRevisionAuthor = rowSnapshot.RowRevisionAuthor;
            rowSnapshot.Row.RowRevisionDateXml = rowSnapshot.RowRevisionDateXml;
        }

        foreach (var snapshot in _paragraphSnapshots)
        {
            for (var index = 0; index < snapshot.Runs.Count; index++)
            {
                var run = snapshot.Runs[index];
                var marks = snapshot.Marks[index];
                run.Revision = marks.Revision;
                run.RevisionAuthor = marks.Author;
                run.RevisionDateXml = marks.DateXml;
                run.MoveRevisionId = marks.MoveId;
                run.FormatRevision = marks.FormatRevision;
                run.Formatting = marks.Formatting;
            }

            snapshot.Paragraph.Runs.Clear();
            snapshot.Paragraph.Runs.AddRange(snapshot.Runs);
            ReplaceContents(snapshot.Paragraph.BookmarkBoundaries, snapshot.Bookmarks);
            ReplaceContents(snapshot.Paragraph.BookmarkNames, snapshot.BookmarkNames);
            snapshot.Paragraph.Formatting = snapshot.Formatting;
            snapshot.Paragraph.ParagraphFormatRevision = snapshot.FormatRevision;
            snapshot.Paragraph.MarkRevision = snapshot.MarkRevision;
            snapshot.Paragraph.MarkRevisionAuthor = snapshot.MarkRevisionAuthor;
            snapshot.Paragraph.MarkRevisionDateXml = snapshot.MarkRevisionDateXml;
        }

        ClearSnapshots();
    }

    private static void ReplaceContents<T>(IList<T> container, List<T> originalContents)
    {
        container.Clear();
        foreach (var item in originalContents)
            container.Add(item);
    }

    private void ClearSnapshots()
    {
        _paragraphSnapshots = null;
        _rowSnapshots = null;
        _blockListSnapshots = null;
        _rowListSnapshots = null;
        _paragraphListSnapshots = null;
        _cellOffsetSnapshots = null;
        _capturedParagraphs = null;
        _capturedContainers = null;
        _capturedTables = null;
    }

    private void CaptureBlockList(IList<Block> blocks)
    {
        _blockListSnapshots!.Add(new ListSnapshot<Block>(blocks, blocks.ToList()));
        foreach (var block in blocks)
        {
            if (block is Paragraph paragraph)
                CaptureParagraph(paragraph);
            else if (block is Table table)
                CaptureTable(table);
        }
    }

    private void CaptureTable(Table table)
    {
        if (!_capturedTables!.Add(table))
            return;
        _rowListSnapshots!.Add(new ListSnapshot<TableRow>(table.Rows, table.Rows.ToList()));
        foreach (var row in table.Rows)
        {
            _rowSnapshots!.Add(new RowSnapshot(row, row.RowRevision, row.RowRevisionAuthor, row.RowRevisionDateXml));
            foreach (var cell in row.Cells)
            {
                _cellOffsetSnapshots!.Add((cell, cell.NestedTableParagraphOffsets.ToList()));
                CaptureParagraphContainer(cell.Paragraphs);
                foreach (var nestedTable in cell.NestedTables)
                    CaptureTable(nestedTable);
            }
        }
    }

    private void CaptureHeaderFooter(HeaderFooter? headerFooter)
    {
        if (headerFooter is null)
            return;

        CaptureParagraphContainer(headerFooter.Paragraphs);
        if (headerFooter.Table is { } table)
            CaptureTable(table);
    }

    private void CaptureParagraphContainer(IList<Paragraph> paragraphs)
    {
        if (!_capturedContainers!.Add(paragraphs))
            return;
        _paragraphListSnapshots!.Add(new ListSnapshot<Paragraph>(paragraphs, paragraphs.ToList()));
        foreach (var paragraph in paragraphs)
            CaptureParagraph(paragraph);
    }

    private void CaptureParagraph(Paragraph paragraph)
    {
        if (!_capturedParagraphs!.Add(paragraph))
            return;
        _paragraphSnapshots!.Add(new ParagraphSnapshot(
            paragraph,
            paragraph.Runs.ToList(),
            paragraph.Runs.Select(run => new RunMarks(
                run.Revision,
                run.RevisionAuthor,
                run.RevisionDateXml,
                run.MoveRevisionId,
                run.FormatRevision,
                run.Formatting)).ToList(),
            paragraph.BookmarkBoundaries.ToList(),
            paragraph.BookmarkNames.ToList(),
            paragraph.Formatting,
            paragraph.ParagraphFormatRevision,
            paragraph.MarkRevision,
            paragraph.MarkRevisionAuthor,
            paragraph.MarkRevisionDateXml));
        foreach (var run in paragraph.Runs)
        {
            if (run.Shape is { } shape)
                CaptureParagraphContainer(shape.TextParagraphs);
            if (run.DrawingGroup is { } group)
                foreach (var child in group.Children.OfType<Shape>())
                    CaptureParagraphContainer(child.TextParagraphs);
        }
    }
}

internal sealed class AcceptAllRevisionsCommand : RevisionResolveCommandBase
{
    public override string Label => "Accept All Changes";

    protected override bool Resolve(TextDocument document)
    {
        if (!TrackChanges.HasRevisions(document))
            return false;
        TrackChanges.AcceptAll(document);
        return true;
    }
}

internal sealed class RejectAllRevisionsCommand : RevisionResolveCommandBase
{
    public override string Label => "Reject All Changes";

    protected override bool Resolve(TextDocument document)
    {
        if (!TrackChanges.HasRevisions(document))
            return false;
        TrackChanges.RejectAll(document);
        return true;
    }
}

internal sealed class ResolveOneRevisionCommand(
    RevisionTargetDecision target,
    RevisionResolutionAction action) : RevisionResolveCommandBase
{
    public override string Label => action == RevisionResolutionAction.Accept
        ? "Accept Change"
        : "Reject Change";

    protected override IReadOnlyList<Paragraph>? TargetParagraphs(TextDocument document)
    {
        if (target.Entry.Run is null)
            return null;
        var paragraph = target.Entry.Paragraph;
        if (target.Entry.Run is { } run
            && RevisionList.FindMovePairParagraph(document, run) is { } pairParagraph
            && !ReferenceEquals(pairParagraph, paragraph))
        {
            return [paragraph, pairParagraph];
        }

        return [paragraph];
    }

    protected override bool Resolve(TextDocument document) => target.TryApply(document, action);
}

internal sealed class MarkRevisionRangeCommand(
    int blockIndex,
    int startOffset,
    int endOffset,
    RevisionKind kind,
    string author,
    string? dateXml) : IDocumentCommand
{
    private List<Run>? _savedRuns;

    public string Label => kind == RevisionKind.Deleted ? "Mark Deletion" : "Mark Insertion";

    public void Apply(IDocumentCommandContext context)
    {
        if (kind == RevisionKind.None
            || context.Document.Blocks.ElementAtOrDefault(blockIndex) is not Paragraph paragraph)
        {
            return;
        }

        var savedRuns = paragraph.Runs
            .Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text))
            .ToList();
        if (!RevisionEditPlanner.MarkRevisionRange(
                paragraph,
                startOffset,
                endOffset,
                kind,
                author,
                dateXml))
        {
            return;
        }

        _savedRuns = savedRuns;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_savedRuns is null
            || context.Document.Blocks.ElementAtOrDefault(blockIndex) is not Paragraph paragraph)
        {
            return;
        }

        paragraph.Runs.Clear();
        paragraph.Runs.AddRange(_savedRuns);
        _savedRuns = null;
    }
}
