using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>
/// Couples a model edit with dependent note/comment cleanup in one reversible command. Existing
/// point comments and unrelated unreferenced entries remain intact; lost substantive ranges remove
/// their references across stories. Reference snapshots restore before the wrapped edit's snapshot.
/// </summary>
public sealed class AnnotationCleanupDocumentCommand(
    IDocumentCommand inner,
    IReadOnlyList<Run> affected,
    string label) : IDocumentCommand, IDocumentCommandOwnershipPreflight,
    IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable
{
    private readonly int[] _footnoteCandidates = affected.Select(run => run.FootnoteId).OfType<int>().Distinct().ToArray();
    private readonly int[] _endnoteCandidates = affected.Select(run => run.EndnoteId).OfType<int>().Distinct().ToArray();
    private readonly List<Footnote> _removedFootnotes = [];
    private readonly List<Endnote> _removedEndnotes = [];
    private readonly List<Comment> _removedComments = [];
    private readonly List<ReferenceParagraphSnapshot> _referenceParagraphs = [];
    private sealed record ReferenceParagraphSnapshot(Paragraph Paragraph, Run[] Runs, BookmarkBoundary[] Bookmarks);
    private TextDocument? _document;
    private Dictionary<(string Kind, int Id), object?>? _beforeOwners;
    private Dictionary<(string Kind, int Id), object?>? _afterOwners;
    private bool _applied;
    private HashSet<int> _commentCandidates = [];
    private readonly HashSet<Paragraph> _externalReferences = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Paragraph, (Run[] Runs, BookmarkBoundary[] Bookmarks)> _cleanedReferences = new(ReferenceEqualityComparer.Instance);
    public string Label => label;

    private void InitializeOwners(TextDocument document)
    {
        if (_document is not null)
        {
            if (!ReferenceEquals(_document, document)) throw Stale();
            return;
        }
        _document = document;
        _beforeOwners = [];
        foreach (var id in _footnoteCandidates) _beforeOwners.Add(("footnote", id), document.Footnotes.GetValueOrDefault(id));
        foreach (var id in _endnoteCandidates) _beforeOwners.Add(("endnote", id), document.Endnotes.GetValueOrDefault(id));
        var roots = CommentThreadIndex.BuildTopLevelByCommentId(document);
        var paragraphs = DisplaySelectionAnchorParagraphs(document).ToArray();
        var candidateNoteRoots = _footnoteCandidates.Where(document.Footnotes.ContainsKey)
            .SelectMany(id => document.Footnotes[id].HasOrderedBlocks
                ? document.Footnotes[id].OrderedStory!.EnumerateParagraphs(true) : document.Footnotes[id].Content)
            .Concat(_endnoteCandidates.Where(document.Endnotes.ContainsKey)
                .SelectMany(id => document.Endnotes[id].HasOrderedBlocks
                    ? document.Endnotes[id].OrderedStory!.EnumerateParagraphs(true) : document.Endnotes[id].Content));
        var candidateNoteParagraphs = ExpandNoteParagraphs(candidateNoteRoots);
        _commentCandidates = affected.Concat(candidateNoteParagraphs.SelectMany(paragraph => paragraph.Runs))
            .Select(run => run.CommentId).OfType<int>().Where(roots.ContainsKey).Select(id => roots[id].Id).ToHashSet();
        foreach (var id in _commentCandidates) _beforeOwners.Add(("comment", id), document.Comments.GetValueOrDefault(id));
        var affectedOwners = affected.ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var paragraph in paragraphs)
            if (!candidateNoteParagraphs.Contains(paragraph) && !paragraph.Runs.Any(affectedOwners.Contains)
                && paragraph.Runs.Any(run => run.IsCommentReference && run.CommentId is { } id
                    && roots.TryGetValue(id, out var root) && _commentCandidates.Contains(root.Id)))
                _externalReferences.Add(paragraph);
    }

    private static HashSet<Paragraph> ExpandNoteParagraphs(IEnumerable<Paragraph> roots)
    {
        var seen = new HashSet<Paragraph>(ReferenceEqualityComparer.Instance);
        var work = new Stack<Paragraph>(roots);
        while (work.TryPop(out var paragraph))
        {
            if (!seen.Add(paragraph)) continue;
            foreach (var run in paragraph.Runs)
            {
                if (run.Shape is { } shape) foreach (var child in shape.TextParagraphs) work.Push(child);
                if (run.DrawingGroup is { } group)
                    foreach (var childShape in group.Children.OfType<Shape>())
                        foreach (var child in childShape.TextParagraphs) work.Push(child);
            }
        }
        return seen;
    }

    private static object? ReadOwner(TextDocument document, (string Kind, int Id) key) => key.Kind switch
    {
        "footnote" => document.Footnotes.GetValueOrDefault(key.Id),
        "endnote" => document.Endnotes.GetValueOrDefault(key.Id),
        _ => document.Comments.GetValueOrDefault(key.Id),
    };
    private void ValidateOwners(IDocumentCommandContext context, bool apply)
    {
        InitializeOwners(context.Document);
        var expected = apply ? _beforeOwners! : _afterOwners ?? throw Stale();
        foreach (var pair in expected)
            if (!ReferenceEquals(ReadOwner(context.Document, pair.Key), pair.Value)) throw Stale();
        var live = DisplaySelectionAnchorParagraphs(context.Document).ToHashSet(ReferenceEqualityComparer.Instance);
        if (_externalReferences.Any(paragraph => !live.Contains(paragraph))) throw Stale();
    }
    private void ValidateCleanedReferences(TextDocument document)
    {
        var live = DisplaySelectionAnchorParagraphs(document).ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var pair in _cleanedReferences)
            if (!live.Contains(pair.Key) || !pair.Key.Runs.SequenceEqual(pair.Value.Runs, ReferenceEqualityComparer.Instance)
                || !pair.Key.BookmarkBoundaries.SequenceEqual(pair.Value.Bookmarks)) throw Stale();
    }
    private static InvalidOperationException Stale() => new("The annotation edit no longer has its original annotation ownership boundary.");

    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context)
    {
        ValidateOwners(context, apply: true);
        if (inner is IDocumentCommandOwnershipPreflight guarded) guarded.ValidateApplyOwnership(context);
    }
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context)
    {
        if (!_applied) return;
        ValidateOwners(context, apply: false); ValidateCleanedReferences(context.Document);
        if (inner is IDocumentCommandOwnershipPreflight guarded) guarded.ValidateRevertOwnership(context);
    }
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context)
    {
        if (inner is IDocumentCommandAvailabilityPreflight guarded) guarded.ValidateApplyAvailability(context);
    }
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
    bool IDocumentReplayRecordable.CanRecordReplay => inner is IDocumentReplayRecordable { CanRecordReplay: true };
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        InitializeOwners(context.Document);
        ((IDocumentReplayRecordable)inner).CaptureReplayOwnership(capture, context);
        foreach (var key in _beforeOwners!.Keys)
            capture.Add(context.Document, "annotation-" + key.Kind + ":" + key.Id, () => [ReadOwner(context.Document, key)]);
        foreach (var paragraph in _externalReferences)
        {
            capture.Add(paragraph, "annotation-present", () => [DisplaySelectionAnchorParagraphs(context.Document).Any(item => ReferenceEquals(item, paragraph))]);
            capture.Add(paragraph, "annotation-runs", () => paragraph.Runs.Cast<object?>().ToArray());
            capture.Add(paragraph, "annotation-bookmarks", () => paragraph.BookmarkBoundaries.Cast<object?>().ToArray());
        }
    }
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        if (!ReferenceEquals(context.Document, _document)) throw Stale();
        ((IDocumentReplayRecordable)inner).ValidateReplayStage(context, view, apply);
        foreach (var pair in (apply ? _beforeOwners! : _afterOwners!))
            if (!ReferenceEquals(view.Read<object?>(context.Document, "annotation-" + pair.Key.Kind + ":" + pair.Key.Id)[0], pair.Value)) throw Stale();
    }

    public DocumentCommandMutationKind MutationKind => inner.MutationKind;
    public bool HasEffect(IDocumentCommandContext context) => inner.HasEffect(context);
    public int EstimatedBytes => (int)Math.Min(int.MaxValue, (long)inner.EstimatedBytes + 128
        + EstimateParagraphs(_removedFootnotes.SelectMany(note => note.Content))
        + EstimateParagraphs(_removedEndnotes.SelectMany(note => note.Content))
        + EstimateParagraphs(_removedComments.SelectMany(comment => comment.ThreadInOrder()).SelectMany(comment => comment.Content))
        + _referenceParagraphs.Sum(snapshot => 128L + snapshot.Runs.Sum(run => 128L + run.Text.Length * sizeof(char))));

    private static long EstimateParagraphs(IEnumerable<Paragraph> paragraphs) =>
        paragraphs.Sum(paragraph => 128L + paragraph.Runs.Sum(run => 128L + run.Text.Length * sizeof(char)));

    public void Apply(IDocumentCommandContext context)
    {
        ((IDocumentCommandOwnershipPreflight)this).ValidateApplyOwnership(context);
        ((IDocumentCommandAvailabilityPreflight)this).ValidateApplyAvailability(context);
        _removedFootnotes.Clear();
        _removedEndnotes.Clear();
        _removedComments.Clear();
        _referenceParagraphs.Clear();
        _cleanedReferences.Clear();
        var document = context.Document;
        var roots = CommentThreadIndex.BuildTopLevelByCommentId(document);
        var rootsWithTextBefore = RealCommentRoots(DisplaySelectionAnchorParagraphs(document), roots);
        rootsWithTextBefore.IntersectWith(_commentCandidates);
        inner.Apply(context);
        var remaining = DisplaySelectionAnchorParagraphs(document).SelectMany(paragraph => paragraph.Runs).ToArray();
        foreach (var id in _footnoteCandidates)
            if (!remaining.Any(run => run.FootnoteId == id) && document.Footnotes.Remove(id, out var note))
                _removedFootnotes.Add(note);
        foreach (var id in _endnoteCandidates)
            if (!remaining.Any(run => run.EndnoteId == id) && document.Endnotes.Remove(id, out var note))
                _removedEndnotes.Add(note);
        var paragraphs = DisplaySelectionAnchorParagraphs(document).ToArray();
        rootsWithTextBefore.ExceptWith(RealCommentRoots(paragraphs, roots));
        foreach (var paragraph in paragraphs)
            RemoveReferencesForLostRanges(paragraph, roots, rootsWithTextBefore);
        foreach (var id in rootsWithTextBefore)
            if (document.Comments.Remove(id, out var comment))
                _removedComments.Add(comment);
        _afterOwners = _beforeOwners!.Keys.ToDictionary(key => key, key => ReadOwner(document, key));
        foreach (var snapshot in _referenceParagraphs)
            _cleanedReferences.Add(snapshot.Paragraph, (snapshot.Paragraph.Runs.ToArray(), snapshot.Paragraph.BookmarkBoundaries.ToArray()));
        _applied = true;
    }

    private static HashSet<int> RealCommentRoots(IEnumerable<Paragraph> paragraphs, IReadOnlyDictionary<int, Comment> roots) =>
        paragraphs.SelectMany(paragraph => paragraph.Runs).Where(IsRealDisplayCommentAnchor)
            .Select(run => run.CommentId).OfType<int>().Where(roots.ContainsKey).Select(id => roots[id].Id).ToHashSet();

    private void RemoveReferencesForLostRanges(Paragraph paragraph, IReadOnlyDictionary<int, Comment> roots, HashSet<int> lostRoots)
    {
        bool IsLostReference(Run run) => run.IsCommentReference && run.CommentId is { } id
            && roots.TryGetValue(id, out var root) && lostRoots.Contains(root.Id);
        if (!paragraph.Runs.Any(IsLostReference))
            return;
        _referenceParagraphs.Add(new(paragraph, paragraph.Runs.ToArray(), paragraph.BookmarkBoundaries.ToArray()));
        var kept = new List<Run>();
        var boundaryIndexes = new int[paragraph.Runs.Count + 1];
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            boundaryIndexes[index] = kept.Count;
            if (!IsLostReference(paragraph.Runs[index]))
                kept.Add(paragraph.Runs[index]);
        }
        boundaryIndexes[^1] = kept.Count;
        var bookmarks = paragraph.BookmarkBoundaries.Select(boundary => boundary with
        {
            RunIndex = boundaryIndexes[Math.Clamp(boundary.RunIndex, 0, paragraph.Runs.Count)]
        }).ToArray();
        paragraph.Runs.Clear();
        paragraph.Runs.AddRange(kept);
        paragraph.BookmarkBoundaries.Clear();
        paragraph.BookmarkBoundaries.AddRange(bookmarks);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied) return;
        ((IDocumentCommandOwnershipPreflight)this).ValidateRevertOwnership(context);
        // These snapshots describe post-inner-edit reference cleanup. Restore them FIRST: the
        // inner command's pre-edit source paragraph/bookmarks must win when both touch it.
        foreach (var snapshot in _referenceParagraphs)
        {
            snapshot.Paragraph.Runs.Clear();
            snapshot.Paragraph.Runs.AddRange(snapshot.Runs);
            snapshot.Paragraph.BookmarkBoundaries.Clear();
            snapshot.Paragraph.BookmarkBoundaries.AddRange(snapshot.Bookmarks);
        }
        inner.Revert(context);
        foreach (var note in _removedFootnotes) context.Document.Footnotes[note.Id] = note;
        foreach (var note in _removedEndnotes) context.Document.Endnotes[note.Id] = note;
        foreach (var comment in _removedComments) context.Document.Comments[comment.Id] = comment;
        _applied = false;
    }

    private static IEnumerable<Paragraph> DisplaySelectionAnchorParagraphs(TextDocument document) =>
        TextDocumentStoryTraversal.EnumerateParagraphs(document, TextDocumentStorySubset.All,
            TextDocumentStoryTraversalOptions.IncludeTextBoxes | TextDocumentStoryTraversalOptions.IncludeShapeTextBoxes
            | TextDocumentStoryTraversalOptions.IncludeNestedTables);

    private static bool IsRealDisplayCommentAnchor(Run run) => !run.IsCommentReference
        && (run.Text.Length > 0 || RevisionEditPlanner.RunCarriesNonTextContent(run));

    /// <summary>The first selected range's comment survives only while some original anchor survives.</summary>
    public static int? RangeReplacementCommentId(TextDocument document,
        IReadOnlyList<(Paragraph Paragraph, int Start, int End)> ranges)
    {
        if (ranges.Count == 0) return null;
        var first = ranges[0]; var position = 0; Run? prototype = null;
        foreach (var run in first.Paragraph.Runs)
        {
            var end = position + run.Text.Length;
            if (end > first.Start && position < first.End) { prototype = run; break; }
            position = end;
        }
        if (prototype?.CommentId is not { } commentId) return null;
        var roots = CommentThreadIndex.BuildTopLevelByCommentId(document);
        if (!roots.TryGetValue(commentId, out var selectedRoot)) return commentId;
        foreach (var paragraph in DisplaySelectionAnchorParagraphs(document))
        {
            var selected = ranges.FirstOrDefault(range => ReferenceEquals(range.Paragraph, paragraph));
            position = 0;
            foreach (var run in paragraph.Runs)
            {
                var end = position + run.Text.Length;
                if (IsRealDisplayCommentAnchor(run) && run.CommentId is { } id
                    && roots.TryGetValue(id, out var root) && root.Id == selectedRoot.Id
                    && (selected.Paragraph is null || position < selected.Start || end > selected.End
                        || run.Control is not null)) return commentId;
                position = end;
            }
        }
        return null;
    }

    /// <summary>Whether replacement text remains in an original range that survives the planned deletion.</summary>
    public static bool ReplacementKeepsExistingCommentAnchor(TextDocument document, Paragraph target,
        DocumentDisplaySelectionPlan plan, bool tracked, string author)
    {
        var literalRanges = plan.LiteralRanges.ToDictionary(slice => slice.Span.SourceRunIndex);
        var atomicIndexes = plan.WholeAtomicRuns.Select(span => span.SourceRunIndex).ToHashSet();
        var firstIndex = literalRanges.Keys.Concat(atomicIndexes).Min();
        if (target.Runs[firstIndex].CommentId is not { } commentId)
            return true;
        var roots = CommentThreadIndex.BuildTopLevelByCommentId(document);
        if (!roots.TryGetValue(commentId, out var selectedRoot))
            return true;
        foreach (var paragraph in DisplaySelectionAnchorParagraphs(document))
        {
            for (var index = 0; index < paragraph.Runs.Count; index++)
            {
                var run = paragraph.Runs[index];
                if (!IsRealDisplayCommentAnchor(run) || run.CommentId is not { } id
                    || !roots.TryGetValue(id, out var root) || root.Id != selectedRoot.Id)
                    continue;
                if (!ReferenceEquals(paragraph, target))
                    return true;
                if (atomicIndexes.Contains(index))
                    continue;
                if (!literalRanges.TryGetValue(index, out var slice)
                    || slice.ModelLength < run.Text.Length || run.Control is not null
                    || tracked && !(run.Revision == RevisionKind.Inserted
                        && string.Equals(run.RevisionAuthor, author, StringComparison.Ordinal)))
                    return true;
            }
        }
        // Replacing the complete original range removes its comment, rather than making the newly
        // typed text a fresh anchor. A partial replacement still belongs to the surviving range.
        return false;
    }
}
