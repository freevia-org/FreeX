namespace FreeW.Core.Model;

/// <summary>One run-formatting review action on a captured canonical note path. The existing
/// focused resolver owns the inverse data; the wrapper supplies the note and source authority
/// that a projection revision ordinal cannot provide.</summary>
internal sealed class NoteFormattingRevisionResolutionCommand : IDocumentCommand, INoteOwnedCommand,
    IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable,
    IDocumentCommandFailureProof
{
    private readonly NoteParagraphAddress _address;
    private readonly RevisionEntry _entry;
    private readonly FormatRevision _pending;
    private readonly RevisionResolutionCommand _resolution;
    private readonly Run[] _runs;
    private readonly NoteRunState[] _before, _after;
    private readonly ParagraphReplayPolicyToken _paragraph;
    private bool _applied, _pureRefusal;

    private NoteFormattingRevisionResolutionCommand(NoteParagraphAddress address, RevisionEntry entry, bool accept)
    {
        _address = address; _entry = entry; _pending = entry.Run!.FormatRevision!;
        _runs = address.Paragraph.Runs.ToArray();
        _before = _runs.Select(run => new NoteRunState(run)).ToArray();
        // Compute the accepted after witness before touching the source, without retaining a
        // provider or mutating the canonical run. Formatting resolution never changes membership.
        var afterRun = RevisionEditPlanner.CloneRunWithText(entry.Run, entry.Run.Text);
        if (!accept) { afterRun.Formatting = _pending.PreviousFormatting; afterRun.StyleId = _pending.PreviousStyleId; }
        afterRun.FormatRevision = null;
        _after = _runs.Select(run => new NoteRunState(ReferenceEquals(run, entry.Run) ? afterRun : run)).ToArray();
        _paragraph = new(address.Paragraph);
        _resolution = accept ? new AcceptRevisionCommand(entry) : new RejectRevisionCommand(entry);
    }

    internal static bool Supports(RevisionEntry entry) => entry.Target == RevisionEntryTarget.Run
        && entry.Kind == RevisionEntryKind.Formatting && entry.GroupedWitness is null && entry.Run?.FormatRevision is not null;

    internal static NoteFormattingRevisionResolutionCommand? Prepare(NoteParagraphAddress address, RevisionEntry entry, bool accept)
    {
        if (!Supports(entry) || !ReferenceEquals(address.Paragraph, entry.Paragraph)) return null;
        var command = new NoteFormattingRevisionResolutionCommand(address, entry, accept);
        // Only this concrete adapter's pure admission guards are translated into an unavailable
        // action. Execution/resolver exceptions are never caught or relabeled as a refusal.
        try { command.Validate(address.Owner.Document, undo: false); }
        catch (NoteStoryIntegrityException) { return null; }
        return command;
    }

    public NoteStoryOwner Owner => _address.Owner;
    public string Label => _resolution.Label;
    public int EstimatedBytes => (int)Math.Min(int.MaxValue, (long)_resolution.EstimatedBytes
        + _paragraph.EstimatedBytes + _before.Sum(state => (long)state.EstimatedBytes)
        + _after.Sum(state => (long)state.EstimatedBytes) + _runs.LongLength * IntPtr.Size);
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.Mixed;
    public bool WasResolved => _applied;
    bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _pureRefusal;

    private void ValidateAvailability(bool undo)
    {
        // Revision settlement is forbidden by every protected mode, including locked tracking.
        if (Owner.Document.MarkedAsFinal || Owner.Document.Protection.Mode != ProtectionMode.None
            && !(undo && Owner.Document.Protection.Mode == ProtectionMode.TrackChangesOnly))
            throw Owner.Error("The note formatting revision cannot be resolved under the current policy.");
        _address.ValidateContentLocks();
        if (_entry.Run!.Control?.LockMode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked)
            throw Owner.Error("The note formatting revision is content locked.");
    }

    private void Validate(TextDocument document, bool undo)
    {
        _pureRefusal = true;
        if (!ReferenceEquals(document, Owner.Document)) throw Owner.Error("The note formatting revision has a foreign document.");
        _address.Validate(); NoteGraphOwnership.ValidateCurrent(Owner); ValidateAvailability(undo);
        if (!HeaderFooterStoryStructure.SameReferences(_address.Paragraph.Runs, _runs)
            || !_address.Paragraph.Runs.Select(run => new NoteRunState(run)).SequenceEqual(undo ? _after : _before)
            || !_paragraph.Equals(new ParagraphReplayPolicyToken(_address.Paragraph))
            || !undo && (!ReferenceEquals(_entry.Run!.FormatRevision, _pending)
                || !RevisionList.CanResolve(document, _entry, _resolution is AcceptRevisionCommand)))
            throw Owner.Error("The note formatting revision lost its exact source or accepted after state.");
    }

    public bool HasEffect(IDocumentCommandContext context)
    { Validate(context.Document, undo: false); return !_applied; }
    public void Apply(IDocumentCommandContext context)
    {
        if (_applied) throw Owner.Error("The note formatting revision is already resolved.");
        Validate(context.Document, undo: false);
        _pureRefusal = false;
        _resolution.Apply(context);
        _applied = _resolution.WasResolved;
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!_applied) return;
        Validate(context.Document, undo: true);
        _pureRefusal = false;
        _resolution.Revert(context); _applied = false;
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Validate(context.Document, undo: false);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) => Validate(context.Document, undo: true);
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context) => Validate(context.Document, undo: false);
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context) => _address.Capture(capture);
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        _pureRefusal = true;
        if (!ReferenceEquals(context.Document, Owner.Document)) throw Owner.Error("The note formatting revision replay has a foreign document.");
        _address.ValidateStage(view); NoteGraphOwnership.ValidateCurrent(Owner); ValidateAvailability(undo: !apply);
        if (!view.Read<Run>(_address.Paragraph, "runs").SequenceEqual(_runs, ReferenceEqualityComparer.Instance)
            || !view.Read<NoteRunState>(_address.Paragraph, "note-runs").SequenceEqual(apply ? _before : _after)
            || !view.Read<ParagraphReplayPolicyToken>(_address.Paragraph, "paragraph-policy")[0].Equals(_paragraph))
            throw Owner.Error("The recorded note formatting revision source changed.");
    }
}
