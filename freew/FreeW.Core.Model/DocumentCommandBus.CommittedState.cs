namespace FreeW.Core.Model;

public enum DocumentCommittedStateAvailability
{
    Available,
    PendingMutation,
    Uncertain,
    InvalidOwner
}

/// <summary>An opaque canonical history position, not an undo depth or change counter.</summary>
public readonly record struct DocumentStateIdentity
{
    internal DocumentStateIdentity(Guid authorityId, Guid positionId)
    { AuthorityId = authorityId; PositionId = positionId; }
    public Guid AuthorityId { get; }
    public Guid PositionId { get; }
}

/// <summary>Identity is supplied only for a stable, known source. ChangeSequence orders accepted
/// transitions and uncertainty invalidations; it is not saved-state equivalence or an event contract.</summary>
public readonly record struct DocumentCommittedStateSnapshot(
    DocumentCommittedStateAvailability Availability,
    DocumentStateIdentity? Identity,
    long ChangeSequence);

public sealed partial class DocumentCommandBus
{
    private readonly Guid _committedAuthorityId = Guid.NewGuid();
    private Guid _committedPositionId = Guid.NewGuid();
    private TextDocument? _committedSourceDocument;
    private long _committedChangeSequence = 0;
    private int _committedSourceReadDepth;

    /// <summary>Queries the canonical authority without publishing or mutating document/history.
    /// The first valid read lazily anchors its source; construction never reads context.Document.
    /// Invalid queries do not retarget an established authority or poison its unchanged identity.
    /// Hosts serialize access, as with the existing command bus.</summary>
    public DocumentCommittedStateSnapshot GetCommittedState()
    {
        if (HasOwnerBinding)
        {
            try
            {
                return IsOwnerBindingCurrent ? _ownerBinding!.Owner.GetCommittedState()
                    : new(DocumentCommittedStateAvailability.InvalidOwner, null, 0);
            }
            catch (Exception) { return new(DocumentCommittedStateAvailability.InvalidOwner, null, 0); }
        }
        if (!TryReadCommittedSource(out var source))
            return new(DocumentCommittedStateAvailability.InvalidOwner, null, _committedChangeSequence);
        _committedSourceDocument ??= source;
        if (!ReferenceEquals(source, _committedSourceDocument))
            return new(DocumentCommittedStateAvailability.InvalidOwner, null, _committedChangeSequence);
        return new(DocumentCommittedStateAvailability.Available,
            new(_committedAuthorityId, _committedPositionId), _committedChangeSequence);
    }

    /// <summary>Explicit trusted host attestation of an accepted, stable nonhistory mutation.
    /// All mutations must be routed through this bus or reported; this is not automatic detection
    /// or validation of arbitrary raw model writes. It does not publish the legacy Changed event.</summary>
    public void RecordExternalMutation()
    {
        if (HasOwnerBinding) { RequireOwner().RecordExternalMutation(); return; }
        EnsureOutsideCommandScopeCallback();
        if (_batch is not null || _commandScope is not null)
            throw new InvalidOperationException("External mutations require a stable command boundary.");
        if (GetCommittedState().Availability == DocumentCommittedStateAvailability.InvalidOwner)
            throw new InvalidOperationException("The original canonical source is no longer current.");
        // Lifecycle integration with accepted operations is introduced separately from this port.
    }

    private bool TryReadCommittedSource(out TextDocument? source)
    {
        source = null;
        if (_committedSourceReadDepth != 0) return false;
        _committedSourceReadDepth++;
        try { source = _context.Document; return source is not null; }
        catch (Exception) { return false; }
        finally { _committedSourceReadDepth--; }
    }
}
