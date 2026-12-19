using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool PasteCellDocument(TextDocument source)
    {
        if (source is null || source.Blocks.Count == 0 || source.Blocks.Any(b => b is not Paragraph and not Table)
            || IsEditingLocked)
            return false;

        var bus = _bus;
        var document = _doc;
        var ownsGroup = !bus.IsUndoGroupOpen;
        if (ownsGroup) bus.BeginUndoGroup();
        var completed = false;
        try
        {
            if (SelectedCellRange is { } selection)
            {
                if (selection.TableBlock < 0 || selection.TableBlock >= document.Blocks.Count
                    || document.Blocks[selection.TableBlock] is not Table selectedTable
                    || Enumerable.Range(selection.MinRow, selection.MaxRow - selection.MinRow + 1)
                        .SelectMany(row => TableGridProjection.ProjectRow(selectedTable.Rows[row]))
                        .Where(c => c.StartColumn <= selection.MaxCol && c.EndColumnExclusive > selection.MinCol)
                        .Any(c => c.Cell.Paragraphs.Any(p => !IsEditable(p)))
                    || !DeleteSelectedCellBlock(beginUndoGroup: false))
                    return false;
            }
            else if (HasCellTextSelection())
            {
                if (_cellCaret is not { } selected || !DeleteCellSelection(selected, beginUndoGroup: false)
                    || HasCellTextSelection())
                    return false;
            }

            if (!ReferenceEquals(bus, _bus) || !ReferenceEquals(document, _doc)
                || _cellCaret is not { } caret
                || caret.TableBlock < 0 || caret.TableBlock >= document.Blocks.Count
                || document.Blocks[caret.TableBlock] is not Table table
                || TableGridProjection.At(table, caret.Row, caret.Col) is not { } projected
                || ParagraphAt(projected.Cell, caret.ParaIdx) is not { } paragraph
                || !IsEditable(paragraph) || !IsNestedTextParagraph(paragraph))
                return false;

            var blocks = DocumentMerge.CloneBlocksForInsertion(document, source);
            if (TrackChangesEnabled)
                foreach (var block in blocks) MarkPastedBlockAsInserted(block);
            var command = new PasteTableCellBlocksCommand(caret.TableBlock,
                new TableParagraphAddress(caret.Row, projected.CellIndex, caret.ParaIdx), caret.Offset, blocks,
                TrackChangesEnabled ? RevisionAuthor : null,
                TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null);
            if (!command.Prepare(document) || command.FirstReplacement is not { } first)
                return false;

            var witness = CaptureCellCaretWitness();
            // Changed listeners can inspect the caret synchronously after the splice.
            _storedCellCaret = caret;
            _cellCaretParagraph = first;
            bus.Execute(command);
            if (!IsCellCaretWitnessCurrent(witness))
                return false;
            _cellCaret = caret with { ParaIdx = command.ResultParagraphIndex, Offset = command.ResultOffset };
            _cellAnchor = _cellCaret;
            _caret = new DocPosition(caret.TableBlock, FindCellGlyphOffset(caret.TableBlock, caret.Row,
                caret.Col, command.ResultParagraphIndex, command.ResultOffset));
            _selectionAnchor = _caret;
            completed = true;
        }
        finally
        {
            if (ownsGroup && bus.IsUndoGroupOpen)
            {
                if (completed) bus.CommitUndoGroup("Paste");
                else bus.RollbackUndoGroup();
            }
        }
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
        Focus();
        return completed;
    }
}
