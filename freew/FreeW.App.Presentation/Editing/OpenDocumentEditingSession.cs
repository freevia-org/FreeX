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
