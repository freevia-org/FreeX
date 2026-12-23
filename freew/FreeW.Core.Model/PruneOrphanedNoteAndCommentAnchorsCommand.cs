namespace FreeW.Core.Model;

/// <summary>Prunes unreferenced note and comment records as part of an undoable edit.</summary>
public sealed class PruneOrphanedNoteAndCommentAnchorsCommand : IDocumentCommand
{
    private Dictionary<int, Footnote> _footnotes = [];
    private Dictionary<int, Endnote> _endnotes = [];
    private Dictionary<int, Comment> _comments = [];

    public string Label => "Remove Orphaned Notes and Comments";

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
