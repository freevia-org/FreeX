namespace FreeW.Core.Model;

/// <summary>Canonical note authority around the existing single-run review engine. The inverse
/// keeps exact run objects and all raw source metadata; no projection callback becomes history.</summary>
internal sealed class NoteTextRevisionResolutionCommand : IDocumentCommand, INoteOwnedCommand,
    IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable,
    IDocumentCommandFailureProof
{
    private readonly NoteParagraphAddress _address;
    private readonly RevisionEntry _entry;
    private readonly RevisionResolutionCommand _resolution;
    private readonly Run[] _beforeRuns, _afterRuns;
    private readonly NoteRunState[] _before, _after;
    private readonly NoteRunState _detachedSource;
    private readonly ParagraphReplayPolicyToken _paragraph;
    private readonly ParagraphFormatting _formatting;
    private readonly RunFormatting? _markFormatting;
    private readonly bool _drop;
    private bool _applied, _pureRefusal;

    private NoteTextRevisionResolutionCommand(NoteParagraphAddress address, RevisionEntry entry, bool accept)
    {
        _address = address; _entry = entry; var target = entry.Run!;
        _beforeRuns = address.Paragraph.Runs.ToArray(); _before = _beforeRuns.Select(run => new NoteRunState(run)).ToArray();
        _drop = target.Revision == (accept ? RevisionKind.Deleted : RevisionKind.Inserted);
        _afterRuns = _drop ? _beforeRuns.Where(run => !ReferenceEquals(run, target)).ToArray() : _beforeRuns;
        var settled = RevisionEditPlanner.CloneRunWithText(target, target.Text);
        settled.Revision = RevisionKind.None; settled.RevisionAuthor = null; settled.RevisionDateXml = null;
        _after = _afterRuns.Select(run => new NoteRunState(ReferenceEquals(run, target) ? settled : run)).ToArray();
        _detachedSource = new(target); _paragraph = new(address.Paragraph);
        _formatting = address.Paragraph.Formatting; _markFormatting = address.Paragraph.MarkFormatting;
        _resolution = accept ? new AcceptRevisionCommand(entry) : new RejectRevisionCommand(entry);
    }

    internal static bool Supports(RevisionEntry entry) => entry.Target == RevisionEntryTarget.Run
        && entry.GroupedWitness is null && entry.Run is { } run && !StoryParagraphRunEditPlanner.IsAtomic(run)
        && run.Control is null && run.MoveRevisionId is null && run.NestedRevision is null
        && run.CommentId is null && !run.IsCommentReference
        && run.Revision is RevisionKind.Inserted or RevisionKind.Deleted
        && entry.Kind == (run.Revision == RevisionKind.Inserted ? RevisionEntryKind.Insertion : RevisionEntryKind.Deletion)
        && entry.Author == run.RevisionAuthor && entry.DateXml == run.RevisionDateXml && entry.Text == run.Text;

    internal static NoteTextRevisionResolutionCommand? Prepare(NoteParagraphAddress address, RevisionEntry entry, bool accept)
    {
        if (!Supports(entry) || !ReferenceEquals(address.Paragraph, entry.Paragraph)
            || address.Paragraph.SpanningFieldStart is not null || address.Paragraph.SpanningFieldOwner is not null
            || address.Paragraph.EndsSpanningField
            || address.Paragraph.Runs.Any(run => run.Control is not null
                || StoryParagraphRunEditPlanner.IsAtomic(run) && run.NoteReferenceMark is null)) return null;
        var command = new NoteTextRevisionResolutionCommand(address, entry, accept);
        // The existing run resolver does not relocate physical bookmark boundaries when dropping a run.
        if (command._drop && address.Paragraph.BookmarkBoundaries.Count != 0) return null;
        try { command.Validate(address.Owner.Document, undo: false); }
        catch (NoteStoryIntegrityException) { return null; }
        return command;
    }
    public NoteStoryOwner Owner => _address.Owner;
    public string Label => _resolution.Label;
    public int EstimatedBytes => (int)Math.Min(int.MaxValue, (long)_resolution.EstimatedBytes + _paragraph.EstimatedBytes
        + _before.Sum(value => (long)value.EstimatedBytes) + _after.Sum(value => (long)value.EstimatedBytes)
        + (_beforeRuns.LongLength + _afterRuns.LongLength) * IntPtr.Size + 256);
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.Mixed;
    public bool WasResolved => _applied;
    bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _pureRefusal;

    private void ValidateAvailability(bool undo)
    {
        if (Owner.Document.MarkedAsFinal || Owner.Document.Protection.Mode != ProtectionMode.None
            && !(undo && Owner.Document.Protection.Mode == ProtectionMode.TrackChangesOnly))
            throw Owner.Error("The note text revision is unavailable under the current policy.");
        _address.ValidateContentLocks();
    }
    private void ValidateRunAttachment(bool undo, DocumentOwnershipView? stage = null)
    {
        // Paragraph ownership does not imply Run ownership: a public run list can alias another story.
        var active = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var count = TextDocumentStoryTraversal.EnumerateParagraphs(Owner.Document,
            Owner.Document.Comments.Values.SelectMany(comment => comment.ThreadInOrder()).SelectMany(comment => comment.Content),
            TextDocumentStoryTraversalOptions.IncludeNestedTables | TextDocumentStoryTraversalOptions.PreserveDuplicateParagraphs)
            .Sum(paragraph => CountParagraph(paragraph, 0));
        int CountParagraph(Paragraph paragraph, int depth)
        {
            if (depth > 64 || !active.Add(paragraph)) throw Owner.Error("The document text ownership graph is cyclic or too deep.");
            IEnumerable<Run> runs = stage is not null && ReferenceEquals(paragraph, _address.Paragraph)
                ? stage.Read<Run>(paragraph, "runs") : paragraph.Runs;
            var total = runs.Count(run => ReferenceEquals(run, _entry.Run));
            foreach (var run in paragraph.Runs)
            {
                if (run.Shape is { } shape) total += CountDrawing(shape, depth + 1);
                if (run.DrawingGroup is { } group) total += CountDrawing(group, depth + 1);
            }
            active.Remove(paragraph); return total;
        }
        int CountDrawing(object drawing, int depth)
        {
            if (depth > 64 || !active.Add(drawing)) throw Owner.Error("The document drawing ownership graph is cyclic or too deep.");
            var total = drawing switch
            {
                Shape shape => shape.TextParagraphs.Sum(paragraph => CountParagraph(paragraph, depth + 1)),
                DrawingGroup group => group.Children.Sum(child => CountDrawing(child, depth + 1)),
                _ => 0,
            };
            active.Remove(drawing); return total;
        }
        if (count != (undo && _drop ? 0 : 1) || undo && _drop && !_detachedSource.IsCurrent)
            throw Owner.Error("The note revision run acquired another owner or its detached source changed.");
    }
    private void Validate(TextDocument document, bool undo)
    {
        _pureRefusal = true;
        if (!ReferenceEquals(document, Owner.Document)) throw Owner.Error("The note text revision has a foreign document.");
        _address.Validate(); NoteGraphOwnership.ValidateCurrent(Owner); ValidateAvailability(undo); ValidateRunAttachment(undo);
        var paragraph = _address.Paragraph;
        if (!HeaderFooterStoryStructure.SameReferences(paragraph.Runs, undo ? _afterRuns : _beforeRuns)
            || !paragraph.Runs.Select(run => new NoteRunState(run)).SequenceEqual(undo ? _after : _before)
            || !_paragraph.Equals(new ParagraphReplayPolicyToken(paragraph))
            || !ReferenceEquals(paragraph.Formatting, _formatting) || !ReferenceEquals(paragraph.MarkFormatting, _markFormatting)
            || !undo && (!Supports(_entry) || !RevisionList.CanResolve(document, _entry, _resolution is AcceptRevisionCommand)))
            throw Owner.Error("The note text revision lost its exact pending or accepted source.");
    }
    public bool HasEffect(IDocumentCommandContext context) { Validate(context.Document, undo: false); return !_applied; }
    public void Apply(IDocumentCommandContext context)
    {
        if (_applied) throw Owner.Error("The note text revision is already resolved.");
        Validate(context.Document, undo: false); _pureRefusal = false;
        _resolution.Apply(context); _applied = _resolution.WasResolved;
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied) return;
        Validate(context.Document, undo: true); _pureRefusal = false;
        _resolution.Revert(context); _applied = false;
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Validate(context.Document, undo: false);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) => Validate(context.Document, undo: true);
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context) => Validate(context.Document, undo: false);
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        _address.Capture(capture);
        capture.Add(_address.Paragraph, "note-text-review-format", () => [_address.Paragraph.Formatting, _address.Paragraph.MarkFormatting]);
    }
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        _pureRefusal = true;
        if (!ReferenceEquals(context.Document, Owner.Document)) throw Owner.Error("The recorded note revision has a foreign document.");
        _address.ValidateStage(view); NoteGraphOwnership.ValidateCurrent(Owner); ValidateAvailability(undo: !apply);
        ValidateRunAttachment(undo: !apply, stage: view);
        var paragraph = _address.Paragraph; var raw = view.Read<object?>(paragraph, "note-text-review-format");
        if (!view.Read<Run>(paragraph, "runs").SequenceEqual(apply ? _beforeRuns : _afterRuns, ReferenceEqualityComparer.Instance)
            || !view.Read<NoteRunState>(paragraph, "note-runs").SequenceEqual(apply ? _before : _after)
            || !view.Read<ParagraphReplayPolicyToken>(paragraph, "paragraph-policy")[0].Equals(_paragraph)
            || !ReferenceEquals(raw[0], _formatting) || !ReferenceEquals(raw[1], _markFormatting))
            throw Owner.Error("The recorded note text revision source changed.");
    }
}
