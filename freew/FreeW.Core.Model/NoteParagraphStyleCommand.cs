namespace FreeW.Core.Model;

/// <summary>A named paragraph style on one captured canonical note paragraph. The accepted command
/// retains its note/path and scalar style IDs, never a native editor or a projection callback.</summary>
public sealed class NoteParagraphStyleCommand : IDocumentCommand, INoteOwnedCommand,
    IDocumentCommandOwnershipPreflight, IDocumentCommandAvailabilityPreflight, IDocumentReplayRecordable
{
    private readonly NoteParagraphAddress _address;
    private readonly string _styleId;
    private string? _previous;
    private bool _applied;

    public NoteParagraphStyleCommand(NoteParagraphAddress address, string styleId)
    {
        ArgumentNullException.ThrowIfNull(address); ArgumentException.ThrowIfNullOrWhiteSpace(styleId);
        _address = address; _styleId = styleId; address.Validate();
    }
    public NoteStoryOwner Owner => _address.Container.Owner;
    public bool IsAvailable
    {
        get { try { _address.Validate(); ValidateAvailability(); return true; } catch (InvalidOperationException) { return false; } }
    }
    public string Label => "Apply Style";
    public DocumentCommandMutationKind MutationKind => DocumentCommandMutationKind.BodyFormatting;
    public bool HasEffect(IDocumentCommandContext context)
    { Validate(context); return _address.Paragraph.StyleId != _styleId; }
    private void Validate(IDocumentCommandContext context)
    {
        if (!ReferenceEquals(context.Document, Owner.Document))
            throw Owner.Error("The note style belongs to a different document.");
        _address.Validate(); NoteGraphOwnership.ValidateCurrent(Owner);
    }
    private void ValidateAvailability()
    {
        if (Owner.Document.TrackRevisions || Owner.Document.Protection.Mode == ProtectionMode.TrackChangesOnly)
            throw Owner.Error("Tracked note style changes have no revision adapter.");
        _address.ValidateContentLocks();
        if (_address.Paragraph.Runs.Any(run => run.Control?.LockMode is
                ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked))
            throw Owner.Error("The note paragraph is locked against formatting edits.");
    }
    public void Apply(IDocumentCommandContext context)
    {
        Validate(context); ValidateAvailability(); _previous = _address.Paragraph.StyleId;
        _address.Paragraph.StyleId = _styleId; _applied = true;
    }
    public void Revert(IDocumentCommandContext context)
    { Validate(context); if (_applied) { _address.Paragraph.StyleId = _previous; _applied = false; } }
    void IDocumentCommandOwnershipPreflight.ValidateApplyOwnership(IDocumentCommandContext context) => Validate(context);
    void IDocumentCommandOwnershipPreflight.ValidateRevertOwnership(IDocumentCommandContext context) => Validate(context);
    void IDocumentCommandAvailabilityPreflight.ValidateApplyAvailability(IDocumentCommandContext context)
    { Validate(context); ValidateAvailability(); }
    void IDocumentCommandAvailabilityPreflight.ApplyAfterAvailabilityPreflight(IDocumentCommandContext context) => Apply(context);
    void IDocumentReplayRecordable.CaptureReplayOwnership(DocumentOwnershipCapture capture, IDocumentCommandContext context) =>
        _address.Capture(capture);
    void IDocumentReplayRecordable.ValidateReplayStage(IDocumentCommandContext context, DocumentOwnershipView view, bool apply)
    {
        if (!ReferenceEquals(context.Document, Owner.Document)) throw Owner.Error("The note style has a foreign owner.");
        _address.ValidateStage(view);
        if (apply) ValidateAvailability();
    }
}
