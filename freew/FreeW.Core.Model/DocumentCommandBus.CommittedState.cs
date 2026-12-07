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
    private int _committedMutationDepth;
    private bool _committedSourceKnown = true;
    private Guid _committedBarrierId = Guid.NewGuid();
    private long _committedUnprovenMutationSequence;
    private CommittedCheckpoint? _batchCommittedCheckpoint;

    // Conservative retained-payload allowance, not a claim about exact managed object size.
    // Keep the existing generic stack's depth/budget/newest-entry policies.
    private const int CommittedHistoryPayloadBytes = 96;
    private sealed record CommittedHistoryPosition(Guid Before, Guid After, Guid Barrier, bool Known);
    private readonly record struct CommittedCheckpoint(Guid Position, Guid Barrier, bool Known,
        long ChangeSequence, long UnprovenMutationSequence);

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
        if (_batch is not null || _commandScope is not null || _committedMutationDepth != 0)
            return new(DocumentCommittedStateAvailability.PendingMutation, null, _committedChangeSequence);
        if (!_committedSourceKnown)
            return new(DocumentCommittedStateAvailability.Uncertain, null, _committedChangeSequence);
        return new(DocumentCommittedStateAvailability.Available,
            new(_committedAuthorityId, _committedPositionId), _committedChangeSequence);
    }

    /// <summary>Explicit trusted host attestation of an accepted, stable nonhistory mutation.
    /// All mutations must be routed through this bus or reported; this is not automatic detection
    /// or validation of arbitrary raw model writes. It does not publish the legacy Changed event.</summary>
    public void RecordExternalMutation()
    {
        if (HasOwnerBinding) { RequireOwner().RecordExternalMutation(); return; }
        using var transitionBoundary = BeginCommittedTransitionBoundary();
        EnsureOutsideCommandScopeCallback();
        if (_batch is not null || _commandScope is not null || _committedMutationDepth != 0)
            throw new InvalidOperationException("External mutations require a stable command boundary.");
        if (GetCommittedState().Availability == DocumentCommittedStateAvailability.InvalidOwner)
            throw new InvalidOperationException("The original canonical source is no longer current.");
        // This is a new trusted checkpoint, not evidence that old history is valid across the edit.
        _committedBarrierId = Guid.NewGuid();
        _committedPositionId = Guid.NewGuid();
        _committedSourceKnown = true;
        AdvanceCommittedSequence();
        QueueCommittedTransition(DocumentCommittedTransitionKind.ExternalMutation);
    }

    /// <summary>Reports a host mutation whose source restoration cannot be proved. This explicit
    /// failure report never attests a trusted checkpoint or publishes the legacy Changed event.</summary>
    public void RecordUnprovenExternalMutation()
    {
        if (HasOwnerBinding) { RequireOwner().RecordUnprovenExternalMutation(); return; }
        using var transitionBoundary = BeginCommittedTransitionBoundary();
        EnsureOutsideCommandScopeCallback();
        if (_batch is not null || _commandScope is not null || _committedMutationDepth != 0)
            throw new InvalidOperationException("External mutation failures require a stable command boundary.");
        if (GetCommittedState().Availability == DocumentCommittedStateAvailability.InvalidOwner)
            throw new InvalidOperationException("The original canonical source is no longer current.");
        // A failure receipt is deliberately not a checkpoint. Only a later explicit trusted
        // attestation can recover availability, and old history cannot cross this barrier as clean.
        InvalidateCommittedSource();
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

    private bool IsOriginalCommittedSource()
    {
        if (!TryReadCommittedSource(out var source)) return false;
        _committedSourceDocument ??= source;
        return ReferenceEquals(source, _committedSourceDocument);
    }

    private CommittedCheckpoint CaptureCommittedCheckpoint()
    {
        // Establishing the first source reference is bookkeeping only, including for empty scopes.
        IsOriginalCommittedSource();
        return new(_committedPositionId, _committedBarrierId, _committedSourceKnown,
            _committedChangeSequence, _committedUnprovenMutationSequence);
    }

    private void RestoreCommittedCheckpoint(CommittedCheckpoint checkpoint, bool hadCommands)
    {
        if (!hadCommands) return;
        if (checkpoint.UnprovenMutationSequence != _committedUnprovenMutationSequence
            || checkpoint.ChangeSequence != _committedChangeSequence
            || checkpoint.Position != _committedPositionId || checkpoint.Barrier != _committedBarrierId
            || checkpoint.Known != _committedSourceKnown || !IsOriginalCommittedSource())
        {
            InvalidateCommittedSource();
            return;
        }
        _committedPositionId = checkpoint.Position;
        _committedBarrierId = checkpoint.Barrier;
        _committedSourceKnown = checkpoint.Known;
    }

    private CommittedOperation BeginCommittedOperation() => new(this);

    private sealed class CommittedOperation : IDisposable
    {
        private readonly DocumentCommandBus _owner;
        private readonly bool _sourceWasCurrent;
        private readonly bool _nested;
        private bool _disposed;
        private bool _riskRecorded;
        internal CommittedOperation(DocumentCommandBus owner)
        {
            _owner = owner;
            _sourceWasCurrent = owner.IsOriginalCommittedSource();
            _nested = owner._committedMutationDepth++ != 0;
        }
        internal void CheckAcceptedSource(bool historyTransition = true)
        {
            if (!_riskRecorded && (!_sourceWasCurrent || _nested || !_owner.IsOriginalCommittedSource()))
            {
                _riskRecorded = true;
                _owner.InvalidateCommittedSource(advanceSequence: !historyTransition);
            }
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _owner._committedMutationDepth--;
        }
    }

    private void InvalidateCommittedSource(bool advanceSequence = true)
    {
        _committedUncertaintyPending = true;
        _committedSourceKnown = false;
        _committedBarrierId = Guid.NewGuid();
        if (_committedUnprovenMutationSequence != long.MaxValue) _committedUnprovenMutationSequence++;
        if (advanceSequence) AdvanceCommittedSequence();
    }

    private void AdvanceCommittedSequence()
    {
        // Saturation is conservative ordering exhaustion, never position equivalence.
        if (_committedChangeSequence != long.MaxValue) _committedChangeSequence++;
    }

    private CommittedHistoryPosition CreateCommittedHistoryPosition() =>
        new(_committedPositionId, Guid.NewGuid(), _committedBarrierId, _committedSourceKnown);

    private static int WithCommittedPayloadBytes(int bytes) =>
        (int)Math.Min(int.MaxValue, Math.Max(0L, bytes) + CommittedHistoryPayloadBytes);

    private void AcceptCommittedHistoryPosition(CommittedHistoryPosition position, bool apply)
    {
        if (_committedSourceKnown && position.Known && position.Barrier == _committedBarrierId
            && _committedPositionId == (apply ? position.Before : position.After))
            _committedPositionId = apply ? position.After : position.Before;
        else
            _committedSourceKnown = false;
        AdvanceCommittedSequence();
    }

    private static bool FailureProvesNoSourceWork(IDocumentCommand command) =>
        command is IDocumentCommandFailureProof { LastFailureLeftSourceUnchanged: true };
}
