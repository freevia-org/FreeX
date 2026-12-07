using FreeW.Core.Model;

namespace FreeW.App.Presentation.Editing;

/// <summary>
/// Stable nonvisual editing authority for one canonical document. Hosts serialize access, as with
/// DocumentEditingSession. File state, autosave, top-level close decisions and native windows are not
/// owned here; editor leases are a prerequisite for those adapters, not New Window implementation.
/// </summary>
public sealed class OpenDocumentEditingSession : IDisposable
{
    private readonly DocumentEditingSession _authority;
    private readonly Dictionary<DocumentEditingSession, DocumentEditingViewLease> _views = new();
    private readonly HashSet<CommittedSubscription> _committedSubscriptions = [];
    private bool _disposed;

    public OpenDocumentEditingSession(TextDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        _authority = new DocumentEditingSession();
        _authority.LoadDocument(document);
        _authority.Commands.Changed += OnAuthorityChanged;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public TextDocument Document => _authority.Document;
    public int AttachedViewCount => _views.Count;
    /// <summary>Forwards each authority publication once, without echoing bound-view notifications.
    /// Quiet scopes/groups publish at commit; explicitly per-command groups retain the bus's existing
    /// intermediate-publication contract. Attaching or releasing a view is not a content mutation.</summary>
    public event Action? Changed;

    /// <summary>Queries the nonvisual canonical authority; historical receipt snapshots need not
    /// describe the live source when a later observer runs.</summary>
    public DocumentCommittedStateSnapshot GetCommittedState()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _authority.Commands.GetCommittedState();
    }

    /// <summary>Owns one canonical subscription until the caller or this document session disposes
    /// it. Editor attachment, replacement and retirement do not retarget this subscription.</summary>
    public IDisposable ObserveCommittedTransitions(Action<DocumentCommittedTransition> onTransition,
        Action<DocumentCommittedObserverFault> onObserverFault)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var inner = _authority.Commands.ObserveCommittedTransitions(onTransition, onObserverFault);
        var subscription = new CommittedSubscription(this, inner);
        _committedSubscriptions.Add(subscription);
        return subscription;
    }

    /// <summary>Trusted host attestation after a stable nonhistory edit. This does not detect raw
    /// writes or publish the legacy visual Changed event; hosts still invalidate their projections.</summary>
    public void RecordExternalMutation()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _authority.Commands.RecordExternalMutation();
    }

    /// <summary>Reports an unproven external source failure without attesting a saved-state identity.
    /// Hosts still refresh surviving projections; this does not echo the legacy visual Changed event.</summary>
    public void RecordUnprovenExternalMutation()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _authority.Commands.RecordUnprovenExternalMutation();
    }

    private sealed class CommittedSubscription(OpenDocumentEditingSession owner, IDisposable inner) : IDisposable
    {
        private OpenDocumentEditingSession? _owner = owner;
        private IDisposable? _inner = inner;
        public void Dispose()
        {
            var registeredOwner = _owner;
            _owner = null;
            var subscription = _inner;
            _inner = null;
            subscription?.Dispose();
            registeredOwner?._committedSubscriptions.Remove(this);
        }
    }

    /// <summary>Refreshes attached projections after an already reported external source change.
    /// Hosts serialize this cache-only operation. It publishes no authority Changed event or
    /// committed transition and does not create history or a new source identity.</summary>
    public void RefreshAttachedViews()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        List<Exception>? failures = null;
        foreach (var lease in _views.Values.ToArray())
        {
            try { lease.RefreshProjection(); }
            catch (Exception error) { (failures ??= []).Add(error); }
        }
        if (failures is { Count: 1 }) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is { Count: > 1 }) throw new AggregateException("Attached projection refresh failed.", failures);
    }

    public DocumentEditingViewLease AttachBodyView(DocumentEditingSession view)
    {
        ValidateAttach(view);
        view.BindSharedDocument(_authority, () => !_disposed);
        return Register(view);
    }

    public DocumentEditingViewLease AttachNoteView(DocumentEditingSession view, TextDocument projection,
        int noteId, bool footnote)
    {
        ValidateAttach(view);
        ArgumentNullException.ThrowIfNull(projection);
        view.BindNoteDocument(projection, _authority, noteId, footnote, () => !_disposed);
        return Register(view);
    }

    private void ValidateAttach(DocumentEditingSession view)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(view);
        if (_views.ContainsKey(view)
            || view.Commands.IsDocumentBindingCurrent || view.Commands.IsNoteBindingCurrent)
            throw new InvalidOperationException("Release the current editor lease before attaching it to a document.");
    }

    private DocumentEditingViewLease Register(DocumentEditingSession view)
    {
        var lease = new DocumentEditingViewLease(this, view);
        _views.Add(view, lease);
        return lease;
    }

    internal bool IsCurrent(DocumentEditingViewLease lease, DocumentEditingSession view, DocumentCommandBus commands) =>
        !_disposed && _views.TryGetValue(view, out var current) && ReferenceEquals(current, lease)
        && ReferenceEquals(view.Commands, commands)
        && (commands.IsDocumentBindingCurrent || commands.IsNoteBindingCurrent);

    internal void Release(DocumentEditingViewLease lease, DocumentEditingSession view)
    {
        if (_views.TryGetValue(view, out var current) && ReferenceEquals(current, lease)) _views.Remove(view);
    }

    private void OnAuthorityChanged() => Changed?.Invoke();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var subscription in _committedSubscriptions.ToArray()) subscription.Dispose();
        _authority.Commands.Changed -= OnAuthorityChanged;
        foreach (var lease in _views.Values.ToArray()) lease.Dispose();
        Changed = null;
    }
}

/// <summary>
/// Owns only a view's binding and state callbacks. Disposing it revokes new commands and projection
/// notifications, while accepted source commands remain in the stable authority's shared history.
/// </summary>
public sealed class DocumentEditingViewLease : IDisposable
{
    private readonly OpenDocumentEditingSession _owner;
    private DocumentEditingSession? _view;
    private DocumentCommandBus? _commands;
    private readonly HashSet<IDisposable> _stateRecipients = [];

    internal DocumentEditingViewLease(OpenDocumentEditingSession owner, DocumentEditingSession view)
    {
        _owner = owner; _view = view; _commands = view.Commands;
        view.BindingReplaced += OnBindingReplaced;
    }

    public Guid Id { get; } = Guid.NewGuid();
    public Guid DocumentId => _owner.Id;
    public bool IsCurrent => _view is { } view && _commands is { } commands && _owner.IsCurrent(this, view, commands);

    public DocumentViewStateRecipient<TState> CreateStateRecipient<TState>(Action<TState> restore)
    {
        ArgumentNullException.ThrowIfNull(restore);
        if (!IsCurrent) throw new InvalidOperationException("The editor lease is no longer current.");
        var recipient = new DocumentViewStateRecipient<TState>(this, restore);
        _stateRecipients.Add(recipient);
        return recipient;
    }

    internal void RefreshProjection()
    {
        var view = _view;
        if (view is not null && IsCurrent) view.NotifyChanged();
    }

    internal void ReleaseRecipient(IDisposable recipient) => _stateRecipients.Remove(recipient);
    private void OnBindingReplaced() => Dispose();

    public void Dispose()
    {
        if (_view is not { } view) return;
        var commands = _commands;
        _view = null; _commands = null;
        view.BindingReplaced -= OnBindingReplaced;
        commands?.DetachBinding();
        foreach (var recipient in _stateRecipients.ToArray()) recipient.Dispose();
        _stateRecipients.Clear();
        _owner.Release(this, view);
    }
}

/// <summary>
/// A detachable state recipient: history holds this small capability instead of the renderer's
/// restoration delegate. State values and source commands must independently avoid retaining UI.
/// </summary>
public sealed class DocumentViewStateRecipient<TState> : IDisposable
{
    private DocumentEditingViewLease? _lease;
    private Action<TState>? _restore;
    internal DocumentViewStateRecipient(DocumentEditingViewLease lease, Action<TState> restore)
    { _lease = lease; _restore = restore; }

    internal void Restore(TState state)
    {
        if (_lease?.IsCurrent != true) return;
        _restore?.Invoke(state);
    }

    public void Dispose()
    {
        var lease = _lease;
        _lease = null; _restore = null;
        lease?.ReleaseRecipient(this);
    }
}
