using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Match the WPF table-caret behavior: the break is a body paragraph after
    // the containing root table, including when the caret is in a nested table.
    private void InsertColumnBreakAfterCaretTable()
    {
        if (!AllowsRestrictEditingOperation(RestrictEditingOperationKind.BodyTextEdit))
            return;

        var block = _nestedCaret is { } nested
            ? ResolveNestedTable(nested) is null ? -1 : nested.Block
            : _cellCaret?.TableBlock ?? -1;
        if (block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Table table)
            return;

        var columnBreak = DocumentOps.CreateColumnBreak();
        if (TrackChangesEnabled)
        {
            columnBreak.MarkRevision = RevisionKind.Inserted;
            columnBreak.MarkRevisionAuthor = RevisionAuthor;
            columnBreak.MarkRevisionDateXml = _editingSession.RevisionDateXmlForEdit();
        }

        var command = new InsertBlockCommand(block + 1, columnBreak);
        // The existing table-break history restores the original cell selection
        // on undo and the inserted body paragraph on redo.
        _tablePageBreakHistory.Add(command, new(table, columnBreak, _cellCaret, _cellAnchor,
            _nestedCaret, _nestedBlockAnchor, _nestedAnchor, _nestedAnchorParagraph, _caret));
        MutationBus.Execute(command);
        ClearTablePageBreakStoryState();
        _caret = new DocPosition(block + 1, 0);
        _selectionAnchor = _caret;
        InvalidateVisual();
        CaretMoved?.Invoke();
    }
}
