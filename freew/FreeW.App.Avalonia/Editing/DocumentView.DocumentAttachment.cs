namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal void CopyFieldPreparationViewSettingsFrom(DocumentView source)
    {
        ViewMode = source.ViewMode;
        _reviewDisplayState = source._reviewDisplayState;
        ShowMarkupBalloons = source.ShowMarkupBalloons;
    }

    internal bool IsAttachedToDocument(FreeW.App.Presentation.Editing.OpenDocumentEditingSession owner) =>
        ReferenceEquals(_openDocumentSession, owner) && ReferenceEquals(_doc, owner.Document)
        && _documentViewLease?.IsCurrent == true && _bus.IsDocumentBindingCurrent;

    // Invocation-local rollback only. Accepted history never stores this native callback, and its
    // old caret can only be restored in the same canonical source at the unchanged committed state.
    internal Action CaptureDocumentAttachmentRollback()
    {
        var source = _doc; var session = _openDocumentSession; var caret = CaptureTextCaretState();
        var committed = session?.GetCommittedState();
        return () =>
        {
            if (session is not null)
            {
                try
                {
                    var current = session.GetCommittedState();
                    AttachDocument(session);
                    if (current == committed)
                        RestoreTextCaretState(caret with { BindingIdentity = _caretBindingIdentity });
                }
                catch (ObjectDisposedException) { /* An explicitly retired source cannot be resurrected. */ }
            }
            else
            {
                LoadDocument(source);
                RestoreTextCaretState(caret with { BindingIdentity = _caretBindingIdentity });
            }
        };
    }
}
