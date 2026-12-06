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
/// model still equals After. Sequence differences are not accepted-edit counts.</summary>
public sealed record DocumentCommittedTransition(
    DocumentCommittedTransitionKind Kind,
    DocumentCommittedStateSnapshot Before,
    DocumentCommittedStateSnapshot After);

public sealed record DocumentCommittedObserverFault(DocumentCommittedTransition Transition, Exception Exception);

public sealed partial class DocumentCommandBus
{
    private readonly List<CommittedObserver> _committedObservers = [];

    /// <summary>Observes the canonical authority chosen at successful subscription, including
    /// when called through a valid bound view. It never follows a later view binding. Dispose
    /// explicitly to stop future callbacks (including remaining callbacks in the current drain).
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
}
