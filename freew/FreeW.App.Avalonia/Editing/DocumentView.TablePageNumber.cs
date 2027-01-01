using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // The WPF host inserts the field after the containing root table, even when
    // the caret is in a nested table. Reuse the table-break caret history so
    // typing after redo targets the new body paragraph.
    private void InsertPageNumberAfterCaretTable(Paragraph paragraph)
    {
        var block = _nestedCaret is { } nested
            ? ResolveNestedTable(nested) is null ? -1 : nested.Block
            : _cellCaret?.TableBlock ?? -1;
        if (block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Table table)
            return;

        var command = new InsertBlockCommand(block + 1, paragraph);
        _tablePageBreakHistory.Add(command, new(table, paragraph, _cellCaret, _cellAnchor,
            _nestedCaret, _nestedBlockAnchor, _nestedAnchor, _nestedAnchorParagraph, _caret));
        MutationBus.Execute(command);
        ClearTablePageBreakStoryState();
        _caret = new DocPosition(block + 1, 0);
        _selectionAnchor = _caret;
        InvalidateVisual();
        CaretMoved?.Invoke();
    }
}
