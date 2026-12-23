namespace FreeW.Core.Model;

/// <summary>Prunes unreferenced note and comment records as part of an undoable edit.</summary>
public sealed class PruneOrphanedNoteAndCommentAnchorsCommand : IDocumentCommand
{
    private Dictionary<int, Footnote> _footnotes = [];
    private Dictionary<int, Endnote> _endnotes = [];
    private Dictionary<int, Comment> _comments = [];

    public string Label => "Remove Orphaned Notes and Comments";

    public bool HasEffect(IDocumentCommandContext context)
    {
        var document = context.Document;
        var footnotes = document.Footnotes.Keys.ToHashSet();
        var endnotes = document.Endnotes.Keys.ToHashSet();
        var comments = document.Comments.Keys.ToHashSet();
        foreach (var paragraph in TextDocumentStoryTraversal.EnumerateParagraphs(
                     document, TextDocumentStorySubset.All,
                     TextDocumentStoryTraversalOptions.IncludeNestedTables |
                     TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs))
        {
            foreach (var run in paragraph.Runs)
            {
                if (run.FootnoteId is { } footnoteId) footnotes.Remove(footnoteId);
                if (run.EndnoteId is { } endnoteId) endnotes.Remove(endnoteId);
                if (run.CommentId is { } commentId) comments.Remove(commentId);
            }
        }
        return footnotes.Count != 0 || endnotes.Count != 0 || comments.Count != 0;
    }

    public void Apply(IDocumentCommandContext context)
    {
        var document = context.Document;
        var footnotes = new Dictionary<int, Footnote>(document.Footnotes);
        var endnotes = new Dictionary<int, Endnote>(document.Endnotes);
        var comments = new Dictionary<int, Comment>(document.Comments);
        DocumentInspector.PruneOrphanedNoteAndCommentAnchors(document);
        _footnotes = footnotes.Where(pair => !document.Footnotes.ContainsKey(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        _endnotes = endnotes.Where(pair => !document.Endnotes.ContainsKey(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        _comments = comments.Where(pair => !document.Comments.ContainsKey(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    public void Revert(IDocumentCommandContext context)
    {
        foreach (var (id, note) in _footnotes)
            context.Document.Footnotes[id] = note;
        foreach (var (id, note) in _endnotes)
            context.Document.Endnotes[id] = note;
        foreach (var (id, comment) in _comments)
            context.Document.Comments[id] = comment;
    }
}
