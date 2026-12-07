using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

// A real post-source resource edit, not a surrogate source command or a scope decorator. Its
// model readers are extracted from the bus's actual applied source certificate and use those
// exact replay keys. It never retains a native view, source composite, replay step or context.
internal sealed class NotePlanAnnotationDeltaCommand : INotePlanPostCommand,
    IDocumentCommandOwnershipPreflight, IDocumentReplayRecordable
{
    private NoteEditorPlan? _expectedPlan;
    private readonly IReadOnlyDictionary<int, Comment> _roots;
    private readonly HashSet<int> _realBefore;
    private readonly Dictionary<int, Comment> _candidates;
    private readonly List<(DocumentOwnershipCapture.Edge Key, Func<object?[]> Read)> _sourceReaders = [];
    private readonly HashSet<Paragraph> _covered = new(ReferenceEqualityComparer.Instance);
    private readonly List<(int Key, Comment Value)> _removed = [];
    private readonly List<AnnotationCommentCleanupPolicy.ReferenceRemoval> _references = [];
    private readonly List<AnnotationReferenceOwnership> _referenceParents = [];
    private readonly HashSet<int> _lost = [];
    private object?[] _beforeOutside = [];
    private object?[] _afterOutside = [];
    private bool[] _removedSlots = [];
    private bool[] _publishedReferences = [];
    private bool _bound;
    private bool _prepared;
    private bool _started;
    private DocumentCommandMutationKind _mutationKind;
    public NoteStoryOwner Owner { get; }
    internal NotePlanAnnotationDeltaCommand(NoteEditorPlan plan, NoteStoryOwner owner, IReadOnlyList<Run> affected)
    {
        _expectedPlan = plan; Owner = owner; owner.Validate();
        var roots = CommentThreadIndex.BuildTopLevelByCommentId(owner.Document);
        var candidates = affected.Select(run => run.CommentId).OfType<int>().Where(roots.ContainsKey)
            .Select(id => roots[id].Id).ToHashSet();
        _realBefore = AnnotationCommentCleanupPolicy.RealRoots(AnnotationCommentCleanupPolicy.Paragraphs(owner.Document), roots);
        _realBefore.IntersectWith(candidates);
        _roots = roots.Where(pair => _realBefore.Contains(pair.Value.Id)).ToDictionary(pair => pair.Key, pair => pair.Value);
        _candidates = _realBefore.Where(owner.Document.Comments.ContainsKey)
            .ToDictionary(id => id, id => owner.Document.Comments[id]);
    }
    public string Label => "Clean note annotation resources";
    public DocumentCommandMutationKind MutationKind => _mutationKind;
    public int EstimatedBytes => (int)Math.Min(int.MaxValue, 512L + _sourceReaders.Count * 96L
        + PruneOrphanedDocumentResourcesCommand.EstimateRetainedResources([], [], _candidates.Values)
        + _referenceParents.Sum(parent => (long)parent.EstimatedBytes)
        + _references.Sum(plan => 128L + (plan.BeforeRuns.Length + (long)plan.AfterRuns.Length) * IntPtr.Size));

    public void ValidatePlanAdmission(NoteEditorPlan plan)
    {
        if (!ReferenceEquals(plan, _expectedPlan)) throw Stale();
        Owner.Validate(); ValidateCatalog(apply: true, partial: false);
        if (plan.AdmittedCommands.Any(command => command is not INoteOwnedCommand owned
            || !ReferenceEquals(owned.Owner.Document, Owner.Document) || !ReferenceEquals(owned.Owner.Note, Owner.Note))) throw Stale();
    }
    public void BindAppliedPlan(NoteEditorPlan plan, IDocumentCommand actualAppliedSource)
    {
        ValidatePlanAdmission(plan);
        if (actualAppliedSource is not IRecordedDocumentReplay { ReplaySteps: { Count: > 0 } steps }) throw Stale();
        var context = steps[0].OwnerContext;
        if (steps.Any(step => !ReferenceEquals(step.OwnerContext, context) || !ReferenceEquals(step.OwnerDocument, Owner.Document))) throw Stale();
        // Use the existing coalescer and actual contexts, not a manufactured post-plan snapshot.
        var proof = RecordedDocumentReplayGroup.FromApplied([actualAppliedSource]) ?? throw Stale();
        proof.Validate(context, apply: false);
        _mutationKind = actualAppliedSource.MutationKind;
        var entries = new Dictionary<DocumentOwnershipCapture.Edge, DocumentOwnershipCapture.Entry>(new DocumentOwnershipCapture.EdgeComparer());
        foreach (var step in steps)
            foreach (var pair in step.Before.Entries.Concat(step.After.Entries))
                if (pair.Value.CheckCurrent && IsModelOwner(pair.Key.Owner)) entries[pair.Key] = pair.Value;
        foreach (var pair in entries)
        {
            _sourceReaders.Add((pair.Key, pair.Value.Read));
            if (pair.Key.Member == "note-runs" && pair.Key.Owner is Paragraph paragraph) _covered.Add(paragraph);
        }
        if (_covered.Count == 0) throw Stale();
        // Discard the original plan/commands as well as the ephemeral certificate. Remaining
        // readers target canonical model nodes; binding/context/cache edges were never retained.
        _expectedPlan = null; _bound = true;
    }
    private static bool IsModelOwner(object owner) => owner is Block or TableRow or TableCell or Footnote or Endnote;
    private static InvalidOperationException Stale() => new("The note annotation delta no longer has its admitted source boundary.");
    private void ValidateContext(IDocumentCommandContext context)
    {
        if (!_bound || !ReferenceEquals(context.Document, Owner.Document)) throw Stale();
        Owner.Validate(); NoteGraphOwnership.ValidateCurrent(Owner);
        // A stable external reference target must still be a canonical paragraph before ANY
        // ordinary sibling replays. Targets covered by the actual source certificate retain
        // their staged membership proof instead of requiring a future note node to be attached.
        if (_prepared && _references.Any(reference => !_covered.Contains(reference.Paragraph)))
        {
            var live = AnnotationCommentCleanupPolicy.Paragraphs(Owner.Document).ToHashSet(ReferenceEqualityComparer.Instance);
            if (_references.Any(reference => !_covered.Contains(reference.Paragraph) && !live.Contains(reference.Paragraph))) throw Stale();
        }
    }
    private void Prepare()
    {
        if (_prepared) return;
        _lost.UnionWith(_realBefore);
        _lost.ExceptWith(AnnotationCommentCleanupPolicy.RealRoots(AnnotationCommentCleanupPolicy.Paragraphs(Owner.Document), _roots));
        foreach (var id in _lost)
            if (_candidates.TryGetValue(id, out var comment)) _removed.Add((id, comment));
        foreach (var paragraph in AnnotationCommentCleanupPolicy.Paragraphs(Owner.Document))
            if (AnnotationCommentCleanupPolicy.PlanReferenceRemoval(paragraph, _roots, _lost) is { } plan) _references.Add(plan);
        foreach (var reference in _references)
            if (!_covered.Contains(reference.Paragraph)) _referenceParents.Add(AnnotationReferenceOwnership.Prepare(Owner.Document, reference.Paragraph));
        _removedSlots = new bool[_removed.Count]; _publishedReferences = new bool[_references.Count];
        _beforeOutside = ReadOutside(); _prepared = true;
    }
    public bool HasEffect(IDocumentCommandContext context)
    { ValidateContext(context); ValidateCatalog(apply: true, partial: false); Prepare(); return _removed.Count != 0 || _references.Count != 0; }
    private void ValidateCatalog(bool apply, bool partial)
    {
        var entries = _prepared ? _removed : _candidates.Select(pair => (Key: pair.Key, Value: pair.Value));
        foreach (var (key, value) in entries)
        {
            var index = _removed.FindIndex(entry => entry.Key == key);
            var absent = !apply && (!partial || index >= 0 && _removedSlots[index]);
            var present = Owner.Document.Comments.TryGetValue(key, out var current);
            if (absent ? present : !present || !ReferenceEquals(current, value)) throw Stale();
        }
    }
    private void ValidateBoundary(IDocumentCommandContext context, bool apply)
    {
        ValidateContext(context); ValidateCatalog(apply, partial: false);
        if (_prepared && !DocumentOwnershipView.SameValues(apply ? _beforeOutside : _afterOutside, ReadOutside())) throw Stale();
    }
    public void ValidateApplyOwnership(IDocumentCommandContext context) => ValidateBoundary(context, apply: true);
    public void ValidateRevertOwnership(IDocumentCommandContext context)
    { if (_started) ValidateBoundary(context, apply: false); }
    public void Apply(IDocumentCommandContext context)
    {
        ValidateBoundary(context, apply: true); Prepare(); _started = true;
        for (var index = 0; index < _references.Count; index++)
        { AnnotationCommentCleanupPolicy.Publish(_references[index], after: true); _publishedReferences[index] = true; }
        for (var index = 0; index < _removed.Count; index++)
        {
            var entry = _removed[index];
            if (!Owner.Document.Comments.Remove(entry.Key, out var current) || !ReferenceEquals(current, entry.Value)) throw Stale();
            _removedSlots[index] = true;
        }
        _afterOutside = ReadOutside();
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!_started) return;
        ValidateContext(context); ValidateCatalog(apply: false, partial: true);
        var live = AnnotationCommentCleanupPolicy.Paragraphs(Owner.Document).ToHashSet(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < _references.Count; index++)
        {
            if (!_publishedReferences[index]) continue;
            var reference = _references[index];
            if (!live.Contains(reference.Paragraph)
                || !reference.Paragraph.Runs.SequenceEqual(reference.AfterRuns, ReferenceEqualityComparer.Instance)
                || !reference.Paragraph.BookmarkBoundaries.SequenceEqual(reference.AfterBookmarks)) throw Stale();
        }
        // All owned slots are proved before a first write, including direct compensation. Reserve
        // inverse capacity now so a resource allocation failure cannot overwrite a foreign slot.
        Owner.Document.Comments.EnsureCapacity(Owner.Document.Comments.Count + _removedSlots.Count(removed => removed));
        for (var index = 0; index < _references.Count; index++)
            if (_publishedReferences[index])
            {
                var reference = _references[index];
                reference.Paragraph.Runs.EnsureCapacity(reference.BeforeRuns.Length);
                reference.Paragraph.BookmarkBoundaries.EnsureCapacity(reference.BeforeBookmarks.Length);
            }
        for (var index = _removed.Count - 1; index >= 0; index--)
            if (_removedSlots[index])
            { Owner.Document.Comments.Add(_removed[index].Key, _removed[index].Value); _removedSlots[index] = false; }
        for (var index = _references.Count - 1; index >= 0; index--)
            if (_publishedReferences[index])
            { AnnotationCommentCleanupPolicy.Publish(_references[index], after: false); _publishedReferences[index] = false; }
        _started = false;
    }
    private object?[] ReadOutside()
    {
        var allowance = new Dictionary<Paragraph, int>(ReferenceEqualityComparer.Instance);
        foreach (var paragraph in Owner.Aliases)
            if (_covered.Contains(paragraph)) allowance.TryAdd(paragraph, 1);
        var result = new List<object?>();
        var storyParagraphs = 0;
        foreach (var paragraph in AnnotationCommentCleanupPolicy.Paragraphs(Owner.Document, preserveDuplicates: true))
        {
            storyParagraphs++;
            if (allowance.TryGetValue(paragraph, out var count) && count > 0) { allowance[paragraph] = count - 1; continue; }
            if (_covered.Contains(paragraph)) { result.Add(paragraph); result.Add("foreign-certified-node"); }
            for (var index = 0; index < paragraph.Runs.Count; index++)
            {
                var run = paragraph.Runs[index];
                if (run.CommentId is not { } id || !_roots.TryGetValue(id, out var root) || !_lost.Contains(root.Id)) continue;
                result.Add(paragraph); result.Add(run); result.Add(index); result.Add(new NoteRunState(run));
            }
        }
        // The canonical overload emits the same story prefix, followed by expanded comment
        // owners. Preserve those occurrences for alias detection without treating comment text
        // as a live annotation range or changing the default cleanup policy.
        foreach (var paragraph in AnnotationCommentCleanupPolicy.OwnershipParagraphsIncludingComments(Owner.Document).Skip(storyParagraphs))
            if (_covered.Contains(paragraph)) { result.Add(paragraph); result.Add("foreign-certified-node"); }
        return result.ToArray();
    }
    public void CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        ValidateContext(context);
        foreach (var (key, read) in _sourceReaders) capture.Add(key.Owner, key.Member, read);
        foreach (var entry in _removed) capture.Add(Owner.Document, "annotation-comment:" + entry.Key,
            () => [Owner.Document.Comments.GetValueOrDefault(entry.Key)]);
        foreach (var reference in _references) capture.Block(reference.Paragraph);
        foreach (var parent in _referenceParents) parent.Capture(capture);
        capture.Add(this, "outside-anchors", ReadOutside);
    }
    public void ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        ValidateContext(context);
        foreach (var entry in _removed)
            if (!ReferenceEquals(view.Read<object?>(Owner.Document, "annotation-comment:" + entry.Key)[0], apply ? entry.Value : null)) throw Stale();
        if (!DocumentOwnershipView.SameValues(view.Read<object?>(this, "outside-anchors"), apply ? _beforeOutside : _afterOutside)) throw Stale();
    }
}
