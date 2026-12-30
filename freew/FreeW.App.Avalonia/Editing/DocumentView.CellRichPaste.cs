using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool PasteCellDocument(TextDocument source)
    {
        if (source is null || source.Blocks.Count == 0 || source.Blocks.Any(b => b is not Paragraph and not Table)
            || IsEditingLocked)
            return false;

        _session.BeginMutation(this);
        if (TryPasteMatchingCellRectangle(source) is { } rectangleResult)
            return rectangleResult;

        var bus = MutationBus;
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
        if (SelectedCellRange is not { } selection
            || source.Blocks.Count != 1 || source.Blocks[0] is not Table incoming
            || selection.TableBlock < 0 || selection.TableBlock >= _doc.Blocks.Count
            || _doc.Blocks[selection.TableBlock] is not Table destination)
            return null;

        var height = selection.MaxRow - selection.MinRow + 1;
        var width = selection.MaxCol - selection.MinCol + 1;
        if (height <= 0 || width <= 0 || incoming.Rows.Count != height
            || selection.MinRow < 0 || selection.MaxRow >= destination.Rows.Count)
            return null;

        var targets = new List<(int Row, int CellIndex, TableCell Destination, int SourceRow, int SourceIndex)>();
        for (var row = 0; row < height; row++)
        {
            var sourceRow = TableGridProjection.ProjectRow(incoming.Rows[row]);
            if (sourceRow.Count == 0 || sourceRow[0].StartColumn != 0
                || sourceRow[^1].EndColumnExclusive != width)
                return null;
            foreach (var sourceCell in sourceRow)
            {
                var column = selection.MinCol + sourceCell.StartColumn;
                var projected = TableGridProjection.At(destination.Rows[selection.MinRow + row], column);
                if (projected is not { } cell || cell.StartColumn != column || cell.Span != sourceCell.Span
                    || cell.Cell.VerticalMerge != sourceCell.Cell.VerticalMerge)
                    return null;
                // A continuation at the top or below the selection belongs to a cell outside the paste.
                if (row == 0 && cell.Cell.VerticalMerge == VerticalMergeState.Continue)
                    return false;
                if (row == height - 1 && selection.MaxRow + 1 < destination.Rows.Count
                    && TableGridProjection.At(destination.Rows[selection.MaxRow + 1], column) is { } below
                    && below.Cell.VerticalMerge == VerticalMergeState.Continue)
                    return false;
                if (cell.Cell.VerticalMerge == VerticalMergeState.Continue)
                {
                    var above = TableGridProjection.At(incoming.Rows[row - 1], sourceCell.StartColumn);
                    if (above is not { } parent || parent.StartColumn != sourceCell.StartColumn
                        || parent.Span != sourceCell.Span || parent.Cell.VerticalMerge == VerticalMergeState.None)
                        return null;
                    continue;
                }
                if (cell.Cell.Paragraphs.Any(p => !IsEditable(p))) return false;
                // Removing nested table structure requires structural revisions, not just run deletions.
                if (TrackChangesEnabled && cell.Cell.NestedTables.Count > 0) return false;
                targets.Add((selection.MinRow + row, cell.CellIndex, cell.Cell, row, sourceCell.CellIndex));
            }
        }
        if (targets.Count == 0) return null;

        var bus = MutationBus;
        var document = _doc;
        var cloned = (Table)DocumentMerge.CloneBlocksForInsertion(document, source)[0];
        var replacements = targets.Select(target => (target.Row, target.CellIndex, target.Destination,
            Source: cloned.Rows[target.SourceRow].Cells[target.SourceIndex])).ToArray();
        if (TrackChangesEnabled)
        {
            var ownsGroup = !bus.IsUndoGroupOpen;
            if (ownsGroup) bus.BeginUndoGroup();
            var completed = false;
            try
            {
                foreach (var target in replacements)
                {
                    if (!ReferenceEquals(bus, _bus) || !ReferenceEquals(document, _doc)
                        || selection.TableBlock >= document.Blocks.Count
                        || !ReferenceEquals(document.Blocks[selection.TableBlock], destination)
                        || !ReferenceEquals(destination.Rows[target.Row].Cells[target.CellIndex], target.Destination))
                        return false;
                    var column = TableGridProjection.StartColumn(destination.Rows[target.Row], target.CellIndex);
                    DeleteWholeCell(new TableCellEntry(selection.TableBlock, target.Row, column, target.Destination));
                    var blocks = CellContentsInReadingOrder(target.Source);
                    foreach (var block in blocks) MarkPastedBlockAsInserted(block);
                    var command = new PasteTableCellBlocksCommand(selection.TableBlock,
                        new TableParagraphAddress(target.Row, target.CellIndex, 0), 0, blocks,
                        RevisionAuthor, _editingSession.RevisionDateXmlForEdit());
                    if (!command.Prepare(document)) return false;
                    bus.Execute(command);
                }
                completed = true;
            }
            finally
            {
                if (ownsGroup && bus.IsUndoGroupOpen)
                {
                    if (completed) bus.CommitUndoGroup("Paste table cells");
                    else bus.RollbackUndoGroup();
                }
            }
        }
        else
            bus.Execute(new PasteTableCellContentsCommand(selection.TableBlock, replacements));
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

    private static IReadOnlyList<Block> CellContentsInReadingOrder(TableCell cell)
    {
        var blocks = new List<Block>();
        for (var index = 0; index <= cell.Paragraphs.Count; index++)
        {
            for (var table = 0; table < cell.NestedTables.Count; table++)
                if ((table < cell.NestedTableParagraphOffsets.Count ? cell.NestedTableParagraphOffsets[table] : 0) == index)
                    blocks.Add(cell.NestedTables[table]);
            if (index < cell.Paragraphs.Count) blocks.Add(cell.Paragraphs[index]);
        }
        if (blocks.Count == 0) blocks.Add(new Paragraph());
        return blocks;
    }
}
