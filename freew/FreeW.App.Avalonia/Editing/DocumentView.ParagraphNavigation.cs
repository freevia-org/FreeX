using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // A cross-cell selection uses the existing rectangular selection representation.
    // Retain its text endpoints while repeated paragraph-navigation keys are pressed.
    private (int TableBlock, int Row, int Col, int ParaIdx, int Offset)? _paragraphCellAnchor;
    private (int TableBlock, int Row, int Col, int ParaIdx, int Offset)? _paragraphCellFocus;

    // Paragraph navigation follows document order, independently of visual wrapping.
    private bool MoveCaretByParagraph(bool forward, bool extend)
    {
        if (_nestedCaret is { } nested)
            return MoveNestedCaretByParagraph(nested, forward, extend);

        if (SelectedCellRange is not null && _paragraphCellAnchor is { } savedAnchor
            && _paragraphCellFocus is { } savedFocus && _cellBlockAnchor is { } blockAnchor
            && _cellBlockFocus is { } blockFocus
            && blockAnchor == (savedAnchor.TableBlock, savedAnchor.Row, savedAnchor.Col)
            && blockFocus == (savedFocus.TableBlock, savedFocus.Row, savedFocus.Col))
        {
            PlaceCaretInCell(savedFocus.TableBlock, savedFocus.Row, savedFocus.Col, savedFocus.ParaIdx, savedFocus.Offset);
            if (extend)
                _cellAnchor = savedAnchor;
        }
        else
        {
            _paragraphCellAnchor = null;
            _paragraphCellFocus = null;
        }

        if (_cellCaret is null && _caret.Block >= 0 && _caret.Block < _doc.Blocks.Count
            && _doc.Blocks[_caret.Block] is Table && extend)
            return MoveParagraphFromTableBoundary(forward);

        var cell = _cellCaret;
        var paragraph = cell is { } c
            ? GetCellParagraph(c.TableBlock, c.Row, c.Col, c.ParaIdx)
            : CurrentParagraph();
        if (paragraph is null)
            return false;

        var offset = cell?.Offset ?? _caret.Offset;
        var length = paragraph.PlainText.Length;
        DocumentCaretNavigationResult target;
        if (!forward && offset > 0)
        {
            target = cell is { } current
                ? new DocumentCaretNavigationResult(default, new DocumentTableCaretPosition(
                    current.TableBlock, current.Row, current.Col, current.ParaIdx, 0))
                : new DocumentCaretNavigationResult(new DocumentTextPosition(_caret.Block, 0));
        }
        else if (cell is { } current)
        {
            // The horizontal navigator already knows about cell order and merged cells.
            // Move to the next paragraph start without appending rows.
            var edge = ToPortableCaret(current) with { Offset = forward ? length : 0 };
            target = _editingSession.Interaction.NavigateTableHorizontal(edge, forward ? 1 : -1);
            if (target.TableCaret is { } destination)
                target = new DocumentCaretNavigationResult(default, destination with { Offset = 0 });
            else if (target.Handled && target.BodyCaret.BlockIndex == current.TableBlock)
                // There is no body paragraph beyond the table. Stay at the
                // editable edge instead of leaving a caret on the table block.
                target = new DocumentCaretNavigationResult(default, ToPortableCaret(current) with
                {
                    Offset = forward ? length : 0
                });
        }
        else
        {
            var block = _caret.Block;
            var step = forward ? 1 : -1;
            var next = block + step;
            while (next >= 0 && next < _doc.Blocks.Count
                && _doc.Blocks[next] is not (Paragraph or Table))
                next += step;

            if (next >= 0 && next < _doc.Blocks.Count && _doc.Blocks[next] is Table table
                && DocumentTableEdge(table, !forward) is { } edge)
            {
                if (extend)
                {
                    var anchor = _selectionAnchor ?? _caret;
                    PlacePageNavigationBodyCaret(new DocPosition(next, forward ? 0 : 1));
                    _selectionAnchor = anchor;
                    InvalidateVisual();
                    CaretMoved?.Invoke();
                    ScrollToCaretRequested?.Invoke();
                    return true;
                }
                if (edge.Nested)
                {
                    if (FindNestedParagraph(edge.Paragraph, 0) is not { } nestedEdge)
                        return true;
                    PlacePageNavigationBodyCaret(new DocPosition(next, 0));
                    _nestedCaret = nestedEdge;
                    _nestedAnchor = 0;
                    _nestedAnchorParagraph = null;
                }
                else
                    PlaceCaretInCell(next, edge.Row, edge.Column, edge.ParagraphIndex, 0);
                InvalidateVisual();
                CaretMoved?.Invoke();
                ScrollToCaretRequested?.Invoke();
                return true;
            }

            target = next >= 0 && next < _doc.Blocks.Count && _doc.Blocks[next] is Paragraph
                ? new DocumentCaretNavigationResult(new DocumentTextPosition(next, 0))
                : new DocumentCaretNavigationResult(new DocumentTextPosition(block, forward ? length : 0));
        }

        if (!target.Handled)
            return true;

        if (extend)
        {
            if (cell is { } source && target.TableCaret is { } destination
                && source.TableBlock == destination.TableBlockIndex)
            {
                var anchor = _cellAnchor ?? source;
                if (anchor.Row != destination.RowIndex || anchor.Col != destination.GridColumnIndex)
                {
                    _paragraphCellAnchor = anchor;
                    _paragraphCellFocus = (destination.TableBlockIndex, destination.RowIndex,
                        destination.GridColumnIndex, destination.ParagraphIndex, destination.Offset);
                    SetCellBlockSelection(source.TableBlock, anchor.Row, anchor.Col,
                        destination.RowIndex, destination.GridColumnIndex);
                    return true;
                }
            }
            if (cell is { } sourceCell && target.TableCaret is null)
            {
                var anchor = new DocPosition(sourceCell.TableBlock, forward ? 0 : 1);
                var body = target.BodyCaret;
                PlacePageNavigationBodyCaret(new DocPosition(body.BlockIndex, body.Offset));
                _selectionAnchor = anchor;
                InvalidateVisual();
                CaretMoved?.Invoke();
                ScrollToCaretRequested?.Invoke();
                return true;
            }
            _selectionAnchor ??= _caret;
            _cellAnchor ??= cell;
        }

        _paragraphCellAnchor = null;
        _paragraphCellFocus = null;
        _pendingRunFmt = null;
        ApplyCaretNavigation(target, extend);
        ScrollToCaretRequested?.Invoke();
        return true;
    }

    // Shift navigation crossing a body/table boundary selects the table as a
    // whole, using the same body-boundary positions as page navigation.
    private bool MoveParagraphFromTableBoundary(bool forward)
    {
        var anchor = _selectionAnchor ?? _caret;
        var block = _caret.Block;
        var offset = _caret.Offset;
        DocPosition target;
        if (forward && offset == 0 || !forward && offset == 1)
            target = new DocPosition(block, forward ? 1 : 0);
        else
        {
            var step = forward ? 1 : -1;
            var next = block + step;
            while (next >= 0 && next < _doc.Blocks.Count
                && _doc.Blocks[next] is not (Paragraph or Table))
                next += step;
            target = next >= 0 && next < _doc.Blocks.Count
                ? new DocPosition(next, _doc.Blocks[next] is Table
                    ? forward ? 0 : 1
                    : 0)
                : new DocPosition(block, forward ? 1 : 0);
        }
        PlacePageNavigationBodyCaret(target);
        _selectionAnchor = anchor;
        InvalidateVisual();
        CaretMoved?.Invoke();
        ScrollToCaretRequested?.Invoke();
        return true;
    }

    private bool MoveNestedCaretByParagraph(NestedCaretStop caret, bool forward, bool extend)
    {
        if (ResolveNestedParagraph(caret) is not { } paragraph || ResolveNestedTable(caret) is not { } table)
            return false;

        NestedCaretStop? target;
        if (!forward && caret.Offset > 0)
            target = caret with { Offset = 0 };
        else if (AdjacentNestedParagraph(caret, forward ? 1 : -1) is { } adjacent)
            target = adjacent with { Offset = 0 };
        else
        {
            var leaf = NestedLeaf(caret.Address);
            var cells = table.Rows.SelectMany((row, rowIndex) => TableGridProjection.ProjectRow(row)
                .Where(cell => cell.Cell.VerticalMerge != VerticalMergeState.Continue && cell.Cell.Paragraphs.Count > 0)
                .Select(cell => (Row: rowIndex, Cell: cell.CellIndex))).ToList();
            var index = cells.IndexOf((leaf.RowIndex, leaf.CellIndex));
            var next = index + (forward ? 1 : -1);
            if (index < 0 || next < 0 || next >= cells.Count)
                target = caret with { Offset = forward ? paragraph.PlainText.Length : 0 };
            else
            {
                var cell = cells[next];
                var paragraphs = table.Rows[cell.Row].Cells[cell.Cell].Paragraphs;
                var indexInCell = forward ? 0 : paragraphs.Count - 1;
                target = caret with
                {
                    Address = WithNestedParagraph(WithNestedCell(caret.Address, cell.Row, cell.Cell), indexInCell),
                    Paragraph = paragraphs[indexInCell],
                    Offset = 0
                };
            }
        }

        var anchor = _nestedBlockAnchor ?? caret;
        if (extend && _nestedBlockAnchor is null)
        {
            var leaf = NestedLeaf(caret.Address);
            var anchorParagraph = _nestedAnchorParagraph ?? leaf.ParagraphIndex;
            var paragraphs = table.Rows[leaf.RowIndex].Cells[leaf.CellIndex].Paragraphs;
            if (anchorParagraph >= 0 && anchorParagraph < paragraphs.Count)
                anchor = caret with
                {
                    Address = WithNestedParagraph(caret.Address, anchorParagraph),
                    Paragraph = paragraphs[anchorParagraph],
                    Offset = _nestedAnchor
                };
        }
        if (extend && SameNestedTable(anchor, target) && !SameNestedCell(anchor.Address, target.Address))
        {
            MoveNestedTo(target, false);
            _nestedBlockAnchor = anchor;
            _nestedAnchor = target.Offset;
            _nestedAnchorParagraph = null;
        }
        else if (extend && _nestedBlockAnchor is { } blockAnchor
            && SameNestedCell(blockAnchor.Address, target.Address) && CanSelectNestedParagraphs(blockAnchor, target))
        {
            MoveNestedTo(target, false);
            _nestedAnchor = blockAnchor.Offset;
            _nestedAnchorParagraph = NestedLeaf(blockAnchor.Address).ParagraphIndex;
        }
        else if (!extend || CanSelectNestedParagraphs(caret, target))
            MoveNestedTo(target, extend);
        _nestedPendingFormat = null;
        _nestedPreferredX = null;
        InvalidateVisual();
        CaretMoved?.Invoke();
        ScrollToCaretRequested?.Invoke();
        return true;
    }
}
