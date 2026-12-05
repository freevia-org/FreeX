using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private void InitializeBodyTableCaret()
    {
        // Note drafts establish their own source-bound entry point after binding. For a body
        // starting with a table, initialize context without laying out the whole document or
        // recording a navigation/edit command against a previous document's glyphs.
        if (HasLiveNoteBinding || _doc.Blocks.FirstOrDefault() is not Table)
            return;
        var first = EnumerateKeyboardParagraphs().FirstOrDefault();
        if (first is null || first.RowIndex < 0)
            return;
        if (first.BodyTarget is { } nested)
        {
            _bodyNestedCaret = new(nested, 0);
            _bodyNestedAnchor = _bodyNestedCaret;
        }
        else
        {
            _cellCaret = (first.BlockIndex, first.RowIndex, first.GridColumnIndex, first.ParagraphIndex, 0);
            _cellAnchor = _cellCaret;
        }
        _caret = new(first.BlockIndex, 0);
        _selectionAnchor = _caret;
    }
}
