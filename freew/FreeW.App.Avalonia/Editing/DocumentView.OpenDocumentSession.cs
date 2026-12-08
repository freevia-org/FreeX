using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private OpenDocumentEditingSession? _openDocumentSession;
    private DocumentEditingViewLease? _documentViewLease;
    private DocumentViewStateRecipient<TextCaretState>? _textStateRecipient;
    private bool _hasOpenDocumentBinding;
    private object _caretBindingIdentity = new();
    private readonly RevisionAuthorContext _revisionAuthorContext = new();

    // Command contexts can outlive a renderer through accepted model history. This data holder
    // deliberately has no back-reference to the native view or any native callback.
    private sealed class RevisionAuthorContext
    {
        public string PreferredAuthor { get; set; } = "FreeW User";
        public TextDocument? Document { get; set; }
        public RevisionAuthorContext? Source { get; set; }
        public string CurrentPreferredAuthor => Source?.CurrentPreferredAuthor ?? PreferredAuthor;
        public string Resolve() => Source?.Resolve() ?? ReviewAuthorIdentityPlanner.ResolveAuthor(
            PreferredAuthor, Document?.Properties.Author, Environment.UserName);
    }

    private TextDocument CommandSourceDocument => _openDocumentSession?.Document
        ?? _liveNoteOwnerDocument ?? CommandOwnerEditor?.Document ?? _doc;
    private object CommandOwnerIdentity => _hasOpenDocumentBinding ? _caretBindingIdentity : (object?)CommandOwnerEditor ?? this;

    private void InstallOpenDocumentLease(OpenDocumentEditingSession session, DocumentEditingViewLease lease)
    {
        _openDocumentSession = session;
        _documentViewLease = lease;
        _hasOpenDocumentBinding = true;
        _textStateRecipient = lease.CreateStateRecipient<TextCaretState>(RestoreTextCaretState);
    }

    private void ReleaseOpenDocumentAttachment(bool replacingBinding)
    {
        RetireTextInputMethodClient();
        ClearHeaderFooterShapeCaret();
        DropDrawingPreview();
        _invalidatedDrawingPreview = null;
        _textStateRecipient?.Dispose(); _textStateRecipient = null;
        _documentViewLease?.Dispose(); _documentViewLease = null;
        _openDocumentSession = null;
        _caretBindingIdentity = new();
        if (replacingBinding) _hasOpenDocumentBinding = false;
    }

    private void RetireNativeDocumentBinding()
    {
        _activeContextMenu?.Close();
        ReleaseOpenDocumentAttachment(replacingBinding: false);
        _bus.DetachBinding();
        _editingSession.Changed -= OnModelChanged;
        ClearBitmapCache();
        ClearNativeNoteCaret();
        ClearBodyNestedCaret();
    }

    /// <summary>Attaches this renderer to the nonvisual authority for one open document.</summary>
    public void AttachDocument(OpenDocumentEditingSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        var state = ValidateOpenDocumentOwner(session);
        if (ReferenceEquals(_openDocumentSession, session) && IsSharedDocumentBindingCurrent) return;
        // The native editor requires an initial paragraph, while Core permits an empty body.
        // Attest this real nonhistory mutation rather than reusing an already observed empty identity.
        if (session.Document.Blocks.Count == 0)
        {
            if (state.Availability is not (DocumentCommittedStateAvailability.Available or DocumentCommittedStateAvailability.Uncertain))
                throw new InvalidOperationException("Initial body normalization requires a stable canonical document.");
            session.Document.Blocks.Add(new Paragraph());
            session.RecordExternalMutation();
            // Committed observers run synchronously and may retire this target. Do not release
            // the renderer's existing good lease until the target is still admissible afterwards.
            ValidateOpenDocumentOwner(session);
        }
        LoadDocumentCore(session.Document, () => InstallOpenDocumentLease(session,
            session.AttachBodyView(_editingSession)), liveNoteOwner: null);
    }

    internal void AttachNoteDocument(TextDocument projection, OpenDocumentEditingSession session,
        int id, bool footnote, string displayNumber)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(displayNumber);
        ValidateOpenDocumentOwner(session);
        if (ReferenceEquals(projection, session.Document) || ReferenceEquals(projection, CommandSourceDocument))
            throw new ArgumentException("A note projection cannot be the target or current canonical body document.", nameof(projection));
        var noteOwner = NoteStoryOwner.Capture(session.Document, id, footnote);
        if (!noteOwner.IsOrdered && projection.Blocks.Any(block => block is not Paragraph))
            throw new InvalidOperationException("A legacy note projection cannot discard unsupported non-paragraph blocks.");
        if (ReferenceEquals(_openDocumentSession, session) && ReferenceEquals(projection, _doc)
            && _liveNoteId == id && _liveNoteIsFootnote == footnote && IsLiveNoteBindingCurrent)
        {
            SetNoteDisplayContext(projection, footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote,
                displayNumber, freshDraft: false);
            return;
        }
        LoadDocumentCore(projection, () =>
        {
            InstallOpenDocumentLease(session, session.AttachNoteView(_editingSession, projection, id, footnote));
            _liveNoteOwnerDocument = session.Document;
            _liveNoteId = id;
            _liveNoteIsFootnote = footnote;
        }, liveNoteOwner: null);
        SetNoteDisplayContext(projection, footnote ? NoteReferenceMarkKind.Footnote : NoteReferenceMarkKind.Endnote,
            displayNumber, freshDraft: true);
        InitializeLiveNoteCaret(projection, footnote);
    }

    // Resolve only the existing authority's metadata before releasing the current good lease.
    // Uncertain and Pending are renderable; only normalization below is a trusted source write.
    private static DocumentCommittedStateSnapshot ValidateOpenDocumentOwner(OpenDocumentEditingSession session)
    {
        var state = session.GetCommittedState(); // also rejects a disposed owner
        if (state.Availability == DocumentCommittedStateAvailability.InvalidOwner)
            throw new InvalidOperationException("The canonical document owner is no longer current.");
        return state;
    }

    private bool TryGetCanonicalPolicyTarget(out OpenDocumentEditingSession session, out TextDocument document)
    {
        session = _openDocumentSession!; document = CommandSourceDocument;
        if (session is null || _documentViewLease?.IsCurrent != true) return false;
        var state = session.GetCommittedState();
        return state.Availability is DocumentCommittedStateAvailability.Available or DocumentCommittedStateAvailability.Uncertain;
    }

    private void PublishCanonicalPolicyMutation(OpenDocumentEditingSession session, bool protectionChanged)
    {
        session.RecordExternalMutation();
        List<Exception>? failures = null;
        try
        {
            // A committed observer can close the owner. Refresh only surviving attachments;
            // the session helper rechecks each lease after every preceding native callback.
            if (session.AttachedViewCount > 0) session.RefreshAttachedViews();
        }
        catch (Exception error) { (failures ??= []).Add(error); }
        try
        {
            if (protectionChanged && ReferenceEquals(session, _openDocumentSession) && _documentViewLease?.IsCurrent == true)
                ProtectionStateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception error) { (failures ??= []).Add(error); }
        if (failures is { Count: 1 }) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        if (failures is { Count: > 1 }) throw new AggregateException("Canonical policy projection refresh failed.", failures);
    }

    private RevisionEditPlanner.InsertOptions CurrentCellInsertionOptions() => TrackChangesEnabled
        ? new RevisionEditPlanner.InsertOptions(RevisionKind.Inserted, RevisionAuthor, _editingSession.RevisionDateXmlForEdit())
        : default;

    // A replayable cell command must retain data, not a closure over the originating renderer.
    private sealed class CellTextInsertion
    {
        private readonly string _text;
        private readonly RunFormatting _formatting;
        private readonly int _offset;
        private readonly RevisionEditPlanner.InsertOptions _options;
        public CellTextInsertion(string text, RunFormatting formatting, int offset, RevisionEditPlanner.InsertOptions options)
        {
            _text = text; _formatting = formatting; _offset = offset; _options = options; CaretOffset = offset;
        }
        public int CaretOffset { get; private set; }
        public void Apply(Paragraph paragraph) =>
            CaretOffset = RevisionEditPlanner.InsertText(paragraph, _offset, _text, _formatting, _options);
    }

    /// <summary>A note view requests navigation in its canonical document from its current host.
    /// No body renderer or window is selected implicitly.</summary>
    public event EventHandler<CanonicalBookmarkNavigationRequestedEventArgs>? CanonicalBookmarkNavigationRequested;

    public sealed class CanonicalBookmarkNavigationRequestedEventArgs(TextDocument document, string anchor) : EventArgs
    {
        public TextDocument Document { get; } = document;
        public string Anchor { get; } = anchor;
        public bool Handled { get; set; }
    }

    private bool FollowCanonicalBookmark(string anchor)
    {
        if (GoToBookmark(anchor)) return true;
        if (_openDocumentSession is not { } session || !IsLiveNoteBindingCurrent) return false;
        var request = new CanonicalBookmarkNavigationRequestedEventArgs(session.Document, anchor);
        CanonicalBookmarkNavigationRequested?.Invoke(this, request);
        return request.Handled;
    }
}
