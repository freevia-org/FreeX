namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Only physical text input participates. Paste, commands, selections and edits in other
    // stories retain their own undo boundaries.
    private void InsertUserText(string text)
    {
        // Replacing a body selection starts a new typing sequence. Subsequent
        // characters can join that replacement without merging with earlier edits.
        if (text.Length == 1 && !char.IsControl(text[0]) && !char.IsSurrogate(text[0])
            && _nestedCaret is null && _shapeCaret is null && _hfCaret is null
            && _cellCaret is null && CurrentShapeTextSelection is null
            && !IsWholeBodyTableSelection && !IsTableBoundaryBodySelection
            && !CanEditContentControlTextAtCaret() && !_bus.IsUndoGroupOpen
            && NormalizedSelection() is { } selection
            && selection.Start.Block == selection.End.Block)
        {
            _bus.EndTypingGroup();
            var version = _bus.HistoryVersion;
            InsertText(text);
            if (_bus.HistoryVersion != version && _caret.Block == selection.Start.Block
                && _caret.Offset == selection.Start.Offset + 1)
                _bus.AdoptInitialTypingEdit(_caret.Block, _caret.Offset);
            return;
        }

        if (text.Length != 1 || char.IsControl(text[0]) || char.IsSurrogate(text[0])
            || _nestedCaret is not null || _shapeCaret is not null || _hfCaret is not null
            || _cellCaret is not null || CurrentShapeTextSelection is not null
            || NormalizedSelection() is not null || CanEditContentControlTextAtCaret()
            || _bus.IsUndoGroupOpen)
        {
            _bus.EndTypingGroup();
            InsertText(text);
            return;
        }

        var start = _caret;
        _bus.BeginUndoGroup();
        try
        {
            InsertText(text);
            if (_caret.Block == start.Block && _caret.Offset == start.Offset + 1)
                _bus.CommitTypingUndoGroup(start.Block, start.Offset, _caret.Offset);
            else
            {
                _bus.CommitUndoGroup("Insert text");
                _bus.EndTypingGroup();
            }
        }
        catch
        {
            if (_bus.IsUndoGroupOpen)
                _bus.RollbackUndoGroup();
            _bus.EndTypingGroup();
            throw;
        }
    }
}
