namespace FreeW.Core.Model;

/// <summary>Maps one note-bound review action to the existing canonical row resolver. The
/// resolver retains the full graph inverse and physical row replay witnesses, never projection ordinals.</summary>
internal sealed class NoteTableRowRevisionResolutionCommand : IDocumentCommand, INoteOwnedCommand,
    IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable,
    IDocumentCommandFailureProof
{
    private readonly RevisionEntry _entry;
    private readonly bool _accept;
    private readonly RevisionResolutionCommand _resolution;
    private bool _pureRefusal;
    public NoteStoryOwner Owner { get; }

    private NoteTableRowRevisionResolutionCommand(NoteStoryOwner owner, RevisionEntry entry, bool accept)
    {
        Owner = owner; _entry = entry; _accept = accept;
        _resolution = accept ? new AcceptRevisionCommand(entry) : new RejectRevisionCommand(entry);
    }

    internal static NoteTableRowRevisionResolutionCommand? Prepare(NoteStoryOwner owner, RevisionEntry entry, bool accept)
    {
        if (entry.Target != RevisionEntryTarget.TableRow || entry.RowWitness is null) return null;
        var command = new NoteTableRowRevisionResolutionCommand(owner, entry, accept);
        try { command.Validate(owner.Document, apply: true); }
        catch (NoteStoryIntegrityException) { return null; }
        return command;
    }

    public string Label => _resolution.Label;
    public int EstimatedBytes => _resolution.EstimatedBytes + 128;
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.Mixed;
    public bool WasResolved => _resolution.WasResolved;
    bool IDocumentCommandFailureProof.LastFailureLeftSourceUnchanged => _pureRefusal
        || ((IDocumentCommandFailureProof)_resolution).LastFailureLeftSourceUnchanged;

    private void Validate(TextDocument document, bool apply)
    {
        _pureRefusal = true;
        if (!ReferenceEquals(document, Owner.Document)) throw Owner.Error("The note row revision has a foreign document.");
        Owner.Validate(); NoteGraphOwnership.ValidateCurrent(Owner);
        var row = _entry.RowWitness!;
        if (Owner.Story is not { } story || !story.Storage.NoteStructure().Tables.ContainsKey(row.Table)
            || !row.Available(document, _accept, undo: !apply)
            || apply && (!row.IsCurrent(document, _entry) || !row.CanMutate(document, _accept)))
            throw Owner.Error("The note row revision lost its canonical source or editing permission.");
    }

    public bool HasEffect(IDocumentCommandContext context)
    { Validate(context.Document, apply: true); return !WasResolved; }
    public void Apply(IDocumentCommandContext context)
    {
        Validate(context.Document, apply: true);
        _pureRefusal = false;
        _resolution.Apply(context);
    }
    public void Revert(IDocumentCommandContext context)
    {
        if (!WasResolved) return;
        Validate(context.Document, apply: false);
        _pureRefusal = false;
        _resolution.Revert(context);
    }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Validate(context.Document, apply: true);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) => Validate(context.Document, apply: false);
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context) => Validate(context.Document, apply: true);
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context)
    {
        Owner.CaptureReplayOwnership(capture);
        ((IDocumentReplayRecordable)_resolution).CaptureReplayOwnership(capture, context);
    }
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        _pureRefusal = true;
        if (!ReferenceEquals(context.Document, Owner.Document)
            || !ReferenceEquals(view.Read<object?>(Owner.Note, "note-owner")[0], Owner.Note)
            || !ReferenceEquals(view.Read<NoteOrderedStory?>(Owner.Note, "note-mode")[0], Owner.Story))
            throw Owner.Error("The recorded note row revision owner changed.");
        Owner.Validate(); NoteGraphOwnership.ValidateCurrent(Owner);
        ((IDocumentReplayRecordable)_resolution).ValidateReplayStage(context, view, apply);
    }
}
