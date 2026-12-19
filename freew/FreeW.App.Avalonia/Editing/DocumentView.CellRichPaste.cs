using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool PasteCellDocument(TextDocument source)
    {
        if (source is null || source.Blocks.Count == 0 || source.Blocks.Any(b => b is not Paragraph and not Table)
            || IsEditingLocked)
            return false;

        if (TryPasteMatchingCellRectangle(source) is { } rectangleResult)
            return rectangleResult;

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

    private bool? TryPasteMatchingCellRectangle(TextDocument source)
    {
        // A tracked replacement needs deletion/insertion revisions, handled by the ordinary paste path.
        if (TrackChangesEnabled || SelectedCellRange is not { } selection
            || source.Blocks.Count != 1 || source.Blocks[0] is not Table incoming
            || selection.TableBlock < 0 || selection.TableBlock >= _doc.Blocks.Count
            || _doc.Blocks[selection.TableBlock] is not Table destination)
            return null;

        var height = selection.MaxRow - selection.MinRow + 1;
        var width = selection.MaxCol - selection.MinCol + 1;
        if (height <= 0 || width <= 0 || incoming.Rows.Count != height
            || selection.MinRow < 0 || selection.MaxRow >= destination.Rows.Count)
            return null;

        var targets = new List<(int Row, int CellIndex, TableCell Destination)>();
        for (var row = 0; row < height; row++)
        {
            var sourceRow = TableGridProjection.ProjectRow(incoming.Rows[row]);
            if (sourceRow.Count != width || sourceRow.Any(c => c.Span != 1
                || c.Cell.VerticalMerge != VerticalMergeState.None) || sourceRow[0].StartColumn != 0)
                return null;
            for (var col = 0; col < width; col++)
            {
                var projected = TableGridProjection.At(destination.Rows[selection.MinRow + row], selection.MinCol + col);
                if (projected is not { Span: 1 } cell || cell.Cell.VerticalMerge != VerticalMergeState.None)
                    return null;
                if (cell.Cell.Paragraphs.Any(p => !IsEditable(p))) return false;
                targets.Add((selection.MinRow + row, cell.CellIndex, cell.Cell));
            }
        }

        var bus = _bus;
        var document = _doc;
        var cloned = (Table)DocumentMerge.CloneBlocksForInsertion(document, source)[0];
        var replacements = targets.Select((target, index) => (target.Row, target.CellIndex, target.Destination,
            Source: cloned.Rows[index / width].Cells[index % width])).ToArray();
        var command = new PasteTableCellContentsCommand(selection.TableBlock, replacements);
        bus.Execute(command);
        if (!ReferenceEquals(bus, _bus) || !ReferenceEquals(document, _doc)
            || selection.TableBlock >= document.Blocks.Count || !ReferenceEquals(document.Blocks[selection.TableBlock], destination))
            return false;
        _cellBlockAnchor = null;
        _cellBlockFocus = null;
        PlaceCaretInCell(selection.TableBlock, selection.MinRow, selection.MinCol, 0, 0);
        InvalidateLayoutAndVisual();
        CaretMoved?.Invoke();
        Focus();
        return true;
    }
}
