namespace FreeW.Core.Model;

/// <summary>
/// Inserts one footnote or endnote and its reference marker into a body paragraph as a single undoable
/// edit. The marker is inserted at the requested plain-text offset, splitting a formatted run when
/// necessary.
/// </summary>
public sealed class InsertNoteCommand(
    int id,
    bool footnote,
    string text,
    int paragraphIndex,
    int textOffset) : IDocumentCommand
{
    private Run[]? _previousRuns;
    private bool _applied;

    public string Label => footnote ? "Insert Footnote" : "Insert Endnote";
    public int EffectiveInsertionOffset { get; private set; }

    public void Apply(IDocumentCommandContext context)
    {
        if (paragraphIndex < 0
            || paragraphIndex >= context.Document.Blocks.Count
            || context.Document.Blocks[paragraphIndex] is not Paragraph paragraph
            || NoteExists(context.Document))
        {
            return;
        }

        _previousRuns = [.. paragraph.Runs];
        if (footnote)
            context.Document.Footnotes[id] = new Footnote(id, text ?? string.Empty);
        else
            context.Document.Endnotes[id] = new Endnote(id, text ?? string.Empty);

        var marker = footnote ? Run.FootnoteReference(id) : Run.EndnoteReference(id);
        EffectiveInsertionOffset = RevisionEditPlanner.InsertRunAtOffset(paragraph, textOffset, marker);
        _applied = true;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied
            || _previousRuns is null
            || paragraphIndex < 0
            || paragraphIndex >= context.Document.Blocks.Count
            || context.Document.Blocks[paragraphIndex] is not Paragraph paragraph)
        {
            return;
        }

        if (footnote)
            context.Document.Footnotes.Remove(id);
        else
            context.Document.Endnotes.Remove(id);

        paragraph.Runs.Clear();
        paragraph.Runs.AddRange(_previousRuns);
        _previousRuns = null;
        _applied = false;
    }

    private bool NoteExists(TextDocument document) =>
        footnote ? document.Footnotes.ContainsKey(id) : document.Endnotes.ContainsKey(id);
}

/// <summary>
/// Inserts one footnote or endnote and its marker into a paragraph inside a table cell. The cell is
/// addressed by model indices so both desktop hosts can use the same undo and package-safe edit.
/// </summary>
public sealed class InsertTableCellNoteCommand(
    int id,
    bool footnote,
    string text,
    int tableBlockIndex,
    int rowIndex,
    int cellIndex,
    int paragraphIndex,
    int textOffset) : IDocumentCommand
{
    private Run[]? _previousRuns;
    private bool _applied;

    public string Label => footnote ? "Insert Footnote" : "Insert Endnote";
    public int EffectiveInsertionOffset { get; private set; }

    public void Apply(IDocumentCommandContext context)
    {
        if (ParagraphAt(context.Document) is not { } paragraph || NoteExists(context.Document))
            return;

        _previousRuns = [.. paragraph.Runs];
        if (footnote)
            context.Document.Footnotes[id] = new Footnote(id, text ?? string.Empty);
        else
            context.Document.Endnotes[id] = new Endnote(id, text ?? string.Empty);

        var marker = footnote ? Run.FootnoteReference(id) : Run.EndnoteReference(id);
        EffectiveInsertionOffset = RevisionEditPlanner.InsertRunAtOffset(paragraph, textOffset, marker);
        _applied = true;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied || _previousRuns is null || ParagraphAt(context.Document) is not { } paragraph)
            return;

        if (footnote)
            context.Document.Footnotes.Remove(id);
        else
            context.Document.Endnotes.Remove(id);

        paragraph.Runs.Clear();
        paragraph.Runs.AddRange(_previousRuns);
        _previousRuns = null;
        _applied = false;
    }

    private Paragraph? ParagraphAt(TextDocument document)
    {
        if (tableBlockIndex < 0
            || tableBlockIndex >= document.Blocks.Count
            || document.Blocks[tableBlockIndex] is not Table table
            || rowIndex < 0
            || rowIndex >= table.Rows.Count
            || cellIndex < 0
            || cellIndex >= table.Rows[rowIndex].Cells.Count)
        {
            return null;
        }

        var paragraphs = table.Rows[rowIndex].Cells[cellIndex].Paragraphs;
        return paragraphIndex >= 0 && paragraphIndex < paragraphs.Count ? paragraphs[paragraphIndex] : null;
    }

    private bool NoteExists(TextDocument document) =>
        footnote ? document.Footnotes.ContainsKey(id) : document.Endnotes.ContainsKey(id);
}

/// <summary>Replaces the rich paragraph content of one footnote or endnote.</summary>
public sealed class ReplaceNoteContentCommand(
    int id,
    bool footnote,
    IReadOnlyList<Paragraph> replacement) : IDocumentCommand, IDocumentCommandOwnershipPreflight
{
    private Paragraph[]? _previous;

    public string Label => footnote ? "Edit Footnote" : "Edit Endnote";

    public void Apply(IDocumentCommandContext context)
    {
        var content = FindContent(context.Document);
        if (content is null)
            return;

        _previous = content.Select(CloneParagraph).ToArray();
        content.Clear();
        if (replacement.Count == 0)
        {
            content.Add(new Paragraph());
            return;
        }

        content.AddRange(replacement.Select(CloneParagraph));
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previous is null || FindContent(context.Document) is not { } content)
            return;

        content.Clear();
        content.AddRange(_previous.Select(CloneParagraph));
        _previous = null;
    }

    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => _ = FindContent(context.Document);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) => _ = FindContent(context.Document);

    private List<Paragraph>? FindContent(TextDocument document)
    {
        if (footnote)
        {
            if (!document.Footnotes.TryGetValue(id, out var note)) return null;
            if (note.HasOrderedBlocks) throw new InvalidOperationException("Paragraph-only note replacement cannot replace ordered roots.");
            return note.Content;
        }
        if (!document.Endnotes.TryGetValue(id, out var endnote)) return null;
        if (endnote.HasOrderedBlocks) throw new InvalidOperationException("Paragraph-only note replacement cannot replace ordered roots.");
        return endnote.Content;
    }

    private static Paragraph CloneParagraph(Paragraph paragraph) =>
        (Paragraph)DocumentMerge.CloneBlock(paragraph);
}

/// <summary>
/// Deletes one footnote or endnote and every matching reference marker in the document body.
/// Undo restores both the rich note content and marker runs, including markers inside table cells
/// (and tables nested inside table cells, to any depth) and inside text boxes (Run.Shape), via the
/// shared <see cref="TextDocumentStoryTraversal"/>.
/// </summary>
public sealed class DeleteNoteCommand(int id, bool footnote) : IDocumentCommand
{
    private Footnote? _footnote;
    private Endnote? _endnote;
    private List<(Paragraph Paragraph, Run[] Runs)>? _paragraphRuns;

    public string Label => footnote ? "Delete Footnote" : "Delete Endnote";

    public void Apply(IDocumentCommandContext context)
    {
        var document = context.Document;
        if (footnote)
        {
            if (!document.Footnotes.Remove(id, out _footnote))
                return;
        }
        else if (!document.Endnotes.Remove(id, out _endnote))
        {
            return;
        }

        _paragraphRuns = [];
        foreach (var paragraph in TextDocumentStoryTraversal.EnumerateParagraphs(
                     document,
                     TextDocumentStorySubset.Body | TextDocumentStorySubset.HeadersFooters,
                     TextDocumentStoryTraversalOptions.IncludeShapeTextBoxes
                     | TextDocumentStoryTraversalOptions.IncludeNestedTables
                     | TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs))
        {
            if (!paragraph.Runs.Any(IsMarker))
                continue;

            _paragraphRuns.Add((paragraph, [.. paragraph.Runs]));
            paragraph.Runs.RemoveAll(IsMarker);
        }
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (footnote && _footnote is not null)
            context.Document.Footnotes[id] = _footnote;
        else if (!footnote && _endnote is not null)
            context.Document.Endnotes[id] = _endnote;

        if (_paragraphRuns is not null)
        {
            foreach (var (paragraph, runs) in _paragraphRuns)
            {
                paragraph.Runs.Clear();
                paragraph.Runs.AddRange(runs);
            }
        }

        _footnote = null;
        _endnote = null;
        _paragraphRuns = null;
    }

    private bool IsMarker(Run run) =>
        footnote ? run.FootnoteId == id : run.EndnoteId == id;

}

/// <summary>Updates footnote and endnote numbering settings as one undoable model edit.</summary>
public sealed class SetNoteNumberingOptionsCommand(
    NoteNumberFormat footnoteFormat,
    int footnoteStartAt,
    NoteNumberRestart footnoteRestart,
    NoteNumberFormat endnoteFormat,
    int endnoteStartAt,
    NoteNumberRestart endnoteRestart) : IDocumentCommand
{
    private (NoteNumberFormat Format, int StartAt, NoteNumberRestart Restart) _previousFootnote;
    private (NoteNumberFormat Format, int StartAt, NoteNumberRestart Restart) _previousEndnote;
    private bool _applied;

    public string Label => "Footnote and Endnote Options";

    public void Apply(IDocumentCommandContext context)
    {
        _previousFootnote = Snapshot(context.Document.FootnoteNumbering);
        _previousEndnote = Snapshot(context.Document.EndnoteNumbering);
        Apply(context.Document.FootnoteNumbering, footnoteFormat, footnoteStartAt, footnoteRestart);
        Apply(context.Document.EndnoteNumbering, endnoteFormat, endnoteStartAt, endnoteRestart);
        _applied = true;
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied)
            return;

        Apply(
            context.Document.FootnoteNumbering,
            _previousFootnote.Format,
            _previousFootnote.StartAt,
            _previousFootnote.Restart);
        Apply(
            context.Document.EndnoteNumbering,
            _previousEndnote.Format,
            _previousEndnote.StartAt,
            _previousEndnote.Restart);
        _applied = false;
    }

    private static (NoteNumberFormat, int, NoteNumberRestart) Snapshot(NoteNumberingOptions options) =>
        (options.NumberFormat, options.StartAt, options.NumberRestart);

    private static void Apply(
        NoteNumberingOptions options,
        NoteNumberFormat format,
        int startAt,
        NoteNumberRestart restart)
    {
        options.NumberFormat = format;
        options.StartAt = startAt;
        options.NumberRestart = restart;
    }
}
