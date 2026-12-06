namespace FreeW.Core.Model;

public enum DocumentCommittedTransitionKind
{
    HistoryCommit,
    Undo,
    Redo,
    ExternalMutation,
    UncertainMutation
}

/// <summary>Immutable committed-boundary metadata, not a promise that a later observer's live
/// model still equals After. A legacy history replay inside an ordinary open group can carry
/// PendingMutation even when delivery waits for that group's close: query the current state for
/// persistence eligibility; never rewrite the historical receipt. Sequence differences are not
/// accepted-edit counts.</summary>
public sealed record DocumentCommittedTransition(
    DocumentCommittedTransitionKind Kind,
    DocumentCommittedStateSnapshot Before,
    DocumentCommittedStateSnapshot After);

public sealed record DocumentCommittedObserverFault(DocumentCommittedTransition Transition, Exception Exception);

public sealed partial class DocumentCommandBus
{
    private readonly List<CommittedObserver> _committedObservers = [];
    private readonly Queue<QueuedCommittedTransition> _committedTransitions = new();
    private sealed record QueuedCommittedTransition(DocumentCommittedTransition Transition, CommittedObserver[] Observers);
    private DocumentCommittedStateSnapshot? _lastQueuedCommittedState;
    private int _committedTransitionCallDepth;
    private bool _drainingCommittedTransitions;
    private bool _committedUncertaintyPending;

    /// <summary>Observes the canonical authority chosen at successful subscription, including
    /// when called through a valid bound view. It never follows a later view binding. Dispose
    /// explicitly to stop future callbacks (including remaining callbacks in the current drain).
    /// A callback already executing may finish, including its captured fault reporter. Both new
    /// observer and reporter exceptions are isolated; they never replace legacy command failures.
    /// Membership is captured when a receipt is queued; later subscribers never receive it.
    /// Hosts serialize access. No initial notification is manufactured.</summary>
    public IDisposable ObserveCommittedTransitions(Action<DocumentCommittedTransition> onTransition,
        Action<DocumentCommittedObserverFault> onObserverFault)
    {
        ArgumentNullException.ThrowIfNull(onTransition);
        ArgumentNullException.ThrowIfNull(onObserverFault);
        if (HasOwnerBinding) return RequireOwner().ObserveCommittedTransitions(onTransition, onObserverFault);
        var observer = new CommittedObserver(this, onTransition, onObserverFault);
        _committedObservers.Add(observer);
        return observer;
    }

    private sealed class CommittedObserver(DocumentCommandBus owner,
        Action<DocumentCommittedTransition> onTransition,
        Action<DocumentCommittedObserverFault> onObserverFault) : IDisposable
    {
        private DocumentCommandBus? _owner = owner;
        internal Action<DocumentCommittedTransition>? OnTransition { get; private set; } = onTransition;
        internal Action<DocumentCommittedObserverFault>? OnObserverFault { get; private set; } = onObserverFault;
        public void Dispose()
        {
            OnTransition = null; OnObserverFault = null;
            var registeredOwner = _owner;
            _owner = null;
            registeredOwner?._committedObservers.Remove(this);
        }
    }

    private CommittedTransitionBoundary BeginCommittedTransitionBoundary() => new(this);

    private sealed class CommittedTransitionBoundary : IDisposable
    {
        private DocumentCommandBus? _owner;
        internal CommittedTransitionBoundary(DocumentCommandBus owner)
        {
            _owner = owner;
            // A prior receipt can legitimately contain Pending/InvalidOwner. At a new stable root
            // call, capture its actual starting boundary rather than treating historical After as
            // the live state. This reads no command properties or binding admission predicates.
            if (owner._committedTransitionCallDepth == 0 && owner.HasStableCommittedBoundary
                && !owner._committedUncertaintyPending)
                owner._lastQueuedCommittedState = owner.GetCommittedState();
            else
                owner._lastQueuedCommittedState ??= owner.GetCommittedState();
            owner._committedTransitionCallDepth++;
        }
        public void Dispose()
        {
            if (_owner is not { } owner) return;
            _owner = null;
            if (--owner._committedTransitionCallDepth != 0) return;
            owner.FlushCommittedUncertainty();
            owner.DrainCommittedTransitions();
        }
    }

    private bool HasStableCommittedBoundary =>
        _committedMutationDepth == 0 && _batch is null && _commandScope is null;

    private void QueueCommittedTransition(DocumentCommittedTransitionKind kind)
    {
        var after = GetCommittedState();
        var before = _lastQueuedCommittedState ?? after;
        _committedTransitions.Enqueue(new(new(kind, before, after), _committedObservers.ToArray()));
        _lastQueuedCommittedState = after;
        if (HasStableCommittedBoundary) _committedUncertaintyPending = false;
    }

    private void FlushCommittedUncertainty()
    {
        // A failed Apply may never have entered the scope's recorded command list. Its empty
        // outer rollback still closes a genuine unstable-source interval and must notify once.
        if (_committedUncertaintyPending && HasStableCommittedBoundary)
            QueueCommittedTransition(DocumentCommittedTransitionKind.UncertainMutation);
    }

    private void DrainCommittedTransitions()
    {
        if (_drainingCommittedTransitions || !HasStableCommittedBoundary) return;
        _drainingCommittedTransitions = true;
        try
        {
            while (_committedTransitions.Count > 0)
            {
                var queued = _committedTransitions.Dequeue();
                var transition = queued.Transition;
                foreach (var observer in queued.Observers)
                {
                    // Disposal before this observer's turn revokes even an already queued receipt.
                    if (observer.OnTransition is not { } notify || observer.OnObserverFault is not { } fault) continue;
                    try { notify(transition); }
                    catch (Exception exception)
                    {
                        try { fault(new(transition, exception)); }
                        catch (Exception) { /* A diagnostic observer cannot alter accepted source work. */ }
                    }
                }
            }
        }
        finally { _drainingCommittedTransitions = false; }
    }
}
