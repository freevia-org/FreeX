using Avalonia.Controls;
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
        // A newly visible pane's ScrollViewer has not necessarily materialized its content
        // presenter yet. Attach the actual editor before asking its input root for focus.
        UpdateLayout();
        bool EditorCurrent() => Current() && ReferenceEquals(_notesPane.CurrentEditor, editor)
            && ReferenceEquals(TopLevel.GetTopLevel(editor), this);
        if (!EditorCurrent() || !editor.Focus() || !EditorCurrent()) return;
        if (!editor.TryPlaceNoteRevisionCaret(target, _editor) || !EditorCurrent() || !editor.IsFocused) return;
        request.Handled = true;
    }
}
