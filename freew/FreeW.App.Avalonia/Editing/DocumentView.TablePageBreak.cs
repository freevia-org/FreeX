using System.Runtime.CompilerServices;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record TablePageBreakHistory(
        Table Table,
        Paragraph Break,
        (int TableBlock, int Row, int Col, int ParaIdx, int Offset)? CellCaret,
        NestedCaretStop? NestedCaret,
        DocPosition BodyCaret);

    // History owns the command. Do not retain discarded redo entries or old documents.
    private readonly ConditionalWeakTable<IDocumentCommand, TablePageBreakHistory> _tablePageBreakHistory = new();

    // The WPF host inserts a break after the containing top-level table. Nested
    // tables share that same block, so they must never become insertion anchors.
    private void InsertPageBreakAfterCaretTable()
    {
        var block = _nestedCaret is { } nested
            ? ResolveNestedTable(nested) is null ? -1 : nested.Block
            : _cellCaret?.TableBlock ?? -1;
        if (block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Table table)
            return;

        var pageBreak = DocumentOps.CreatePageBreak();
        if (TrackChangesEnabled)
        {
            pageBreak.MarkRevision = RevisionKind.Inserted;
            pageBreak.MarkRevisionAuthor = RevisionAuthor;
            pageBreak.MarkRevisionDateXml = _editingSession.RevisionDateXmlForEdit();
        }

        var command = new InsertBlockCommand(block + 1, pageBreak);
        _tablePageBreakHistory.Add(command, new(table, pageBreak, _cellCaret, _nestedCaret, _caret));
        MutationBus.Execute(command);
        _cellCaret = null;
        _cellAnchor = null;
        ClearCellBlockSelection();
        _nestedCaret = null;
        _nestedBlockAnchor = null;
        _nestedAnchorParagraph = null;
        _caret = new DocPosition(block + 1, 0);
        _selectionAnchor = _caret;
        InvalidateVisual();
        CaretMoved?.Invoke();
    }

    private void RestoreTablePageBreakCaret(TablePageBreakHistory? history, bool undo)
    {
        if (history is null)
            return;

        if (!undo)
        {
            var breakIndex = _doc.Blocks.IndexOf(history.Break);
            if (breakIndex >= 0)
            {
                // Undo restored the table caret. Redo returns to the body break,
                // so subsequent typing must no longer route to the nested story.
                _nestedCaret = null;
                _nestedBlockAnchor = null;
                _nestedAnchorParagraph = null;
                _caret = new DocPosition(breakIndex, 0);
                _selectionAnchor = _caret;
                InvalidateVisual();
                CaretMoved?.Invoke();
            }
            return;
        }

        var tableIndex = _doc.Blocks.IndexOf(history.Table);
        if (tableIndex >= 0)
        {
            if (history.NestedCaret is { } nested)
            {
                var restored = nested with { Block = tableIndex };
                if (ReferenceEquals(ResolveNestedParagraph(restored), nested.Paragraph))
                {
                    _caret = history.BodyCaret with { Block = tableIndex };
                    _selectionAnchor = _caret;
                    _nestedCaret = restored;
                    _nestedAnchor = restored.Offset;
                    _nestedAnchorParagraph = null;
                    _nestedBlockAnchor = null;
                    InvalidateVisual();
                    CaretMoved?.Invoke();
                    return;
                }
            }
            if (history.CellCaret is { } cell)
            {
                PlaceCaretInCell(tableIndex, cell.Row, cell.Col, cell.ParaIdx, cell.Offset);
                if (_cellCaret is not null)
                    return;
            }
        }

        // If another structural edit removed the original cell, land in nearby
        // editable body text instead of leaving a body caret on a table block.
        var next = NextEditableBlock(Math.Max(-1, tableIndex));
        if (next < 0)
            next = PreviousEditableBlock(Math.Max(0, tableIndex));
        if (next >= 0)
        {
            _caret = new DocPosition(next, 0);
            _selectionAnchor = _caret;
            InvalidateVisual();
            CaretMoved?.Invoke();
        }
    }
}
