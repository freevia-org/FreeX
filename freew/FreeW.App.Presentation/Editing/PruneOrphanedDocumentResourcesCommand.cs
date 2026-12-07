using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>One admitted orphan-resource delta, using actual dictionary keys and original resource
/// objects. The source edit and this delta belong to the same genuine command group.</summary>
public sealed class PruneOrphanedDocumentResourcesCommand : IDocumentCommand,
    IDocumentCommandOwnershipPreflight, IDocumentReplayRecordable, IDocumentCommandFailureProof
{
    private readonly TextDocument _document;
    private readonly DocumentInspector.OrphanedResourceIds _ids;
    private readonly Entry<Footnote>[] _footnotes;
    private readonly Entry<Endnote>[] _endnotes;
    private readonly Entry<Comment>[] _comments;
    private readonly bool[] _removedFootnotes;
    private readonly bool[] _removedEndnotes;
    private readonly bool[] _removedComments;
    private bool _started;
    private bool _lastFailureLeftSourceUnchanged;
    private sealed record Entry<T>(int Key, T Value) where T : class;

    public PruneOrphanedDocumentResourcesCommand(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _document = document; _ids = DocumentInspector.FindOrphanedResourceIds(document);
        _footnotes = _ids.Footnotes.Select(key => new Entry<Footnote>(key, document.Footnotes[key])).ToArray();
        _endnotes = _ids.Endnotes.Select(key => new Entry<Endnote>(key, document.Endnotes[key])).ToArray();
        _comments = _ids.Comments.Select(key => new Entry<Comment>(key, document.Comments[key])).ToArray();
        _removedFootnotes = new bool[_footnotes.Length]; _removedEndnotes = new bool[_endnotes.Length];
        _removedComments = new bool[_comments.Length];
    }

    public string Label => "Prune orphaned references";
    public int EstimatedBytes => EstimateRetainedResources(_footnotes.Select(entry => entry.Value),
        _endnotes.Select(entry => entry.Value), _comments.Select(entry => entry.Value));

    internal static int EstimateRetainedResources(IEnumerable<Footnote> footnoteResources,
        IEnumerable<Endnote> endnoteResources, IEnumerable<Comment> commentResources,
        IEnumerable<object>? additionalModelOwners = null)
    {
        var footnotes = footnoteResources.ToArray(); var endnotes = endnoteResources.ToArray();
        var comments = commentResources.ToArray();
        long bytes = 256L + ((long)footnotes.Length + endnotes.Length + comments.Length) * 96;
        var work = new Stack<object>();
        foreach (var note in footnotes)
            foreach (var paragraph in note.OrderedStory is { } story
                ? story.EnumerateParagraphs(true) : note.Content) work.Push(paragraph);
        foreach (var note in endnotes)
            foreach (var paragraph in note.OrderedStory is { } story
                ? story.EnumerateParagraphs(true) : note.Content) work.Push(paragraph);
        foreach (var comment in comments) work.Push(comment);
        if (additionalModelOwners is not null) foreach (var owner in additionalModelOwners) work.Push(owner);
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var buffers = new HashSet<byte[]>(ReferenceEqualityComparer.Instance);
        void Charge(long count) => bytes = Math.Min(int.MaxValue, bytes + count);
        void ChargeBuffer(byte[]? buffer)
        { if (buffer is not null && buffers.Add(buffer)) Charge(buffer.LongLength); }
        // A conservative retained-payload allowance, not an exact managed heap size. The
        // canonical ordered-note walk includes tables; drawing text/groups can retain large
        // image payloads beyond those paragraph aliases and must also count toward the budget.
        while (work.TryPop(out var value))
        {
            if (!seen.Add(value)) continue;
            Charge(512);
            switch (value)
            {
                case Table table:
                    foreach (var row in table.Rows) work.Push(row);
                    break;
                case TableRow row:
                    foreach (var cell in row.Cells) work.Push(cell);
                    break;
                case TableCell cell:
                    foreach (var paragraph in cell.Paragraphs) work.Push(paragraph);
                    foreach (var nested in cell.NestedTables) work.Push(nested);
                    break;
                case HeaderFooter story:
                    foreach (var paragraph in story.Paragraphs) work.Push(paragraph);
                    if (story.Table is { } legacyTable) work.Push(legacyTable);
                    if (story.OrderedBlocks is { } roots) foreach (var block in roots) work.Push(block);
                    break;
                case SectionHeadersFooters store:
                    foreach (var content in new[] { store.Header, store.Footer, store.FirstHeader, store.FirstFooter, store.EvenHeader, store.EvenFooter })
                        if (content is not null) work.Push(content);
                    break;
                case Footnote footnote:
                    foreach (var block in footnote.OrderedBlocks ?? footnote.Content.Cast<Block>().ToArray()) work.Push(block);
                    break;
                case Endnote endnote:
                    foreach (var block in endnote.OrderedBlocks ?? endnote.Content.Cast<Block>().ToArray()) work.Push(block);
                    break;
                case Comment thread:
                    foreach (var paragraph in thread.Content) work.Push(paragraph);
                    foreach (var reply in thread.Replies) work.Push(reply);
                    break;
                case Paragraph paragraph:
                    foreach (var run in paragraph.Runs) work.Push(run);
                    break;
                case Run run:
                    Charge(run.Text.Length * 2L);
                    if (run.Image is { } runImage) work.Push(runImage);
                    if (run.Shape is { } runShape) work.Push(runShape);
                    if (run.DrawingGroup is { } runGroup) work.Push(runGroup);
                    if (run.PreservedDrawingPreview is { } preview) work.Push(preview);
                    if (run.EmbeddedObject is { } runEmbedded) work.Push(runEmbedded);
                    break;
                case Shape shape:
                    foreach (var paragraph in shape.TextParagraphs) work.Push(paragraph);
                    break;
                case DrawingGroup group:
                    foreach (var child in group.Children) work.Push(child);
                    break;
                case InlineImage image:
                    ChargeBuffer(image.Bytes); ChargeBuffer(image.NativeArtisticSourceBytes);
                    ChargeBuffer(image.ResolvedLinkedImageBytes);
                    break;
                case EmbeddedObject embedded:
                    ChargeBuffer(embedded.Payload);
                    if (embedded.Icon is { } icon) work.Push(icon);
                    break;
            }
        }
        return (int)Math.Min(int.MaxValue, bytes);
    }
    public bool HasEffect(IDocumentCommandContext context)
    {
        Validate(context, apply: true);
        return _ids.Any;
    }

    bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _lastFailureLeftSourceUnchanged;
    bool IDocumentCommandFailureProof.LastFailureWasCompensated => false;

    public void Apply(IDocumentCommandContext context)
    {
        _lastFailureLeftSourceUnchanged = true; Validate(context, apply: true);
        _started = true; _lastFailureLeftSourceUnchanged = false;
        Remove(_document.Footnotes, _footnotes, _removedFootnotes);
        Remove(_document.Endnotes, _endnotes, _removedEndnotes);
        Remove(_document.Comments, _comments, _removedComments);
    }

    public void Revert(IDocumentCommandContext context)
    {
        _lastFailureLeftSourceUnchanged = true;
        if (!_started) return;
        Validate(context, apply: false); _lastFailureLeftSourceUnchanged = false;
        Restore(_document.Comments, _comments, _removedComments);
        Restore(_document.Endnotes, _endnotes, _removedEndnotes);
        Restore(_document.Footnotes, _footnotes, _removedFootnotes);
        _started = false;
    }

    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context)
    { _lastFailureLeftSourceUnchanged = true; Validate(context, apply: true); }
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context)
    { _lastFailureLeftSourceUnchanged = true; if (_started) Validate(context, apply: false); }

    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        ValidateDocument(context);
        foreach (var entry in _footnotes) capture.Add(_document, "annotation-footnote:" + entry.Key,
            () => [_document.Footnotes.GetValueOrDefault(entry.Key), _document.Footnotes.ContainsKey(entry.Key)]);
        foreach (var entry in _endnotes) capture.Add(_document, "annotation-endnote:" + entry.Key,
            () => [_document.Endnotes.GetValueOrDefault(entry.Key), _document.Endnotes.ContainsKey(entry.Key)]);
        foreach (var entry in _comments) capture.Add(_document, "annotation-comment:" + entry.Key,
            () => [_document.Comments.GetValueOrDefault(entry.Key), _document.Comments.ContainsKey(entry.Key)]);
    }

    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        ValidateDocument(context);
        foreach (var entry in _footnotes) CheckStage(view.Read<object?>(_document, "annotation-footnote:" + entry.Key), entry.Value, apply);
        foreach (var entry in _endnotes) CheckStage(view.Read<object?>(_document, "annotation-endnote:" + entry.Key), entry.Value, apply);
        foreach (var entry in _comments) CheckStage(view.Read<object?>(_document, "annotation-comment:" + entry.Key), entry.Value, apply);
        ValidateNoLiveAnchors();
    }

    private void Validate(IDocumentCommandContext context, bool apply)
    {
        ValidateDocument(context);
        ValidateEntries(_document.Footnotes, _footnotes, _removedFootnotes, apply);
        ValidateEntries(_document.Endnotes, _endnotes, _removedEndnotes, apply);
        ValidateEntries(_document.Comments, _comments, _removedComments, apply);
        if (_ids.Any) ValidateNoLiveAnchors();
    }

    private void ValidateDocument(IDocumentCommandContext context)
    { if (!ReferenceEquals(context.Document, _document)) throw Stale(); }
    private void ValidateNoLiveAnchors()
    { if (DocumentInspector.HasLiveAnchors(_document, _ids)) throw Stale(); }
    private static void Check(object? current, object? expected)
    { if (!ReferenceEquals(current, expected)) throw Stale(); }
    private static void CheckStage(object?[] slot, object admitted, bool apply)
    {
        if (slot.Length != 2 || slot[1] is not bool present || present != apply) throw Stale();
        Check(slot[0], apply ? admitted : null);
    }
    private static InvalidOperationException Stale() => new("The orphan resource delta no longer has its admitted ownership boundary.");

    private static void ValidateEntries<T>(Dictionary<int, T> store, Entry<T>[] entries, bool[] removed, bool apply) where T : class
    {
        for (var index = 0; index < entries.Length; index++)
        {
            var present = store.TryGetValue(entries[index].Key, out var current);
            var expectedPresent = apply || !removed[index];
            if (present != expectedPresent) throw Stale();
            if (present) Check(current, entries[index].Value);
        }
    }
    private static void Remove<T>(Dictionary<int, T> store, Entry<T>[] entries, bool[] removed) where T : class
    {
        for (var index = 0; index < entries.Length; index++)
        {
            Check(store.GetValueOrDefault(entries[index].Key), entries[index].Value);
            if (!store.Remove(entries[index].Key)) throw Stale();
            removed[index] = true;
        }
    }
    private static void Restore<T>(Dictionary<int, T> store, Entry<T>[] entries, bool[] removed) where T : class
    {
        for (var index = entries.Length - 1; index >= 0; index--)
        {
            if (!removed[index]) continue;
            // Add, never an indexer overwrite: a foreign entry must survive a refused inverse.
            store.Add(entries[index].Key, entries[index].Value); removed[index] = false;
        }
    }
}
