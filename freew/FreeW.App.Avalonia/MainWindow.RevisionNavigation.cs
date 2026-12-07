using FreeW.App.Avalonia.Editing;

namespace FreeW.App.Avalonia;

public sealed partial class MainWindow
{
    private void OnNoteRevisionNavigationRequested(object? sender, DocumentView.NoteRevisionNavigationRequestedEventArgs request)
    {
        var host = CaptureFileInvocation();
        var target = request.Target;
        bool Current() => ReferenceEquals(sender, _editor) && request.IsCurrent
            && IsFileInvocationCurrent(host) && ReferenceEquals(CanonicalFileDocument, target.Document);
        if (!Current() || target.Note is not { } note) return;
        _notesPane.ShowAndSelect(note.IsFootnote, note.Id);
        if (!Current() || _notesPane.CurrentEditor is not { } editor) return;
        if (!editor.Focus() || !Current() || !ReferenceEquals(_notesPane.CurrentEditor, editor)) return;
        if (!editor.TryPlaceNoteRevisionCaret(target, _editor) || !Current() || !editor.IsFocused) return;
        request.Handled = true;
    }
}
