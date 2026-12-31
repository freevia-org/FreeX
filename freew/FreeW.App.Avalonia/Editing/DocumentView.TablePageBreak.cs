using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // The WPF host inserts a break after the containing top-level table. Nested
    // tables share that same block, so they must never become insertion anchors.
    private void InsertPageBreakAfterCaretTable()
    {
        var block = _nestedCaret is { } nested
            ? ResolveNestedTable(nested) is null ? -1 : nested.Block
            : _cellCaret?.TableBlock ?? -1;
        if (block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Table)
            return;

        var inserted = MutationSession.InsertBlockAfter(block, DocumentOps.CreatePageBreak());
        _cellCaret = null;
        _cellAnchor = null;
        ClearCellBlockSelection();
        _nestedCaret = null;
        _nestedBlockAnchor = null;
        _nestedAnchorParagraph = null;
        _caret = new DocPosition(inserted, 0);
        _selectionAnchor = _caret;
        InvalidateVisual();
        CaretMoved?.Invoke();
    }
}
