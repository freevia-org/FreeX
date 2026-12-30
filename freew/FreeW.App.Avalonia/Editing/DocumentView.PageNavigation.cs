using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Print Layout follows the paginated WPF editor: move to the start of the adjacent
    // page, or to the document edge when there is no adjacent page. Continuous views
    // move by a viewport instead, retaining the caret's horizontal position.
    private bool MoveCaretByPage(bool forward, bool extend)
    {
        if (!TryGetCaretRect(out var caretRect))
            return false;

        // A nested paragraph has a real text offset inside a table block. Project it
        // before moving the focus so the page selection retains that offset.
        if (extend && _nestedCaret is { } nested)
        {
            if (!SelectTableCaretToDocumentEdge(forward, notify: false))
                return false;
            if (ActiveTableDocumentEdgeSelection is not { } edge
                || !edge.ParagraphStarts.TryGetValue(nested.Paragraph, out var start))
                return true;
            _tableDocumentEdgeSelection = edge with
            {
                FocusIndex = start + nested.Offset,
                VisualCaret = caretRect,
                PageSelection = true
            };
            return ExtendTableDocumentEdgeByPage(forward);
        }

        var anchor = _selectionAnchor ?? _caret;
        var cell = _cellCaret;
        var cellAnchor = _cellAnchor ?? cell;
        var nestedBlock = _nestedCaret?.Block;
        if (_viewMode == DocumentViewMode.PrintLayout)
        {
            var page = RenderedPageIndexForPoint(caretRect.X, caretRect.Y);
            var step = forward ? 1 : -1;
            var destination = page + step;
            PlacedChar? first = null;
            while (destination >= 0 && destination < _pageCount)
            {
                first = _placed.Where(p => !p.IsTextElementContinuation && !p.ManualBreak
                        && RenderedPageIndexForPoint(p.X, p.Y) == destination)
                    .OrderBy(p => p.Block)
                    .ThenBy(p => p.CellRow)
                    .ThenBy(p => p.CellCol)
                    .ThenBy(p => p.CellParaIdx)
                    .ThenBy(p => p.IsCell ? p.CellParaOffset : p.Offset)
                    .Select(p => (PlacedChar?)p).FirstOrDefault();
                if (first is not null)
                    break;
                destination += step;
            }

            if (first is { } target)
            {
                if (target.IsCell)
                    PlaceCaretInCell(target.Block, target.CellRow, target.CellCol, target.CellParaIdx, target.CellParaOffset);
                else
                    PlacePageNavigationBodyCaret(new DocPosition(target.Block, target.Offset));
            }
            else if (!MoveCaretToDocumentEdge(forward))
                return false;
        }
        else
        {
            var scroller = this.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault();
            // Continuous surfaces use an effectively infinite layout height. A
            // detached view has no viewport, so fall back to the paper height.
            var distance = PageLayout.PageSizeDip(_doc.Page).Height;
            if (scroller is not null && scroller.Viewport.Height > 0
                && scroller.TranslatePoint(new Point(0, 0), this) is { } top
                && scroller.TranslatePoint(new Point(0, scroller.Viewport.Height), this) is { } bottom)
                distance = Math.Abs(bottom.Y - top.Y);
            if (distance <= 0 || !TryHitTest(new Point(caretRect.X, caretRect.Center.Y + (forward ? distance : -distance)), out var target))
                return false;
            if (_cellCaret is null)
                PlacePageNavigationBodyCaret(target);
            else
                _caret = target;
            if (scroller is not null)
                scroller.Offset += new Vector(0, forward ? scroller.Viewport.Height : -scroller.Viewport.Height);
        }

        if (extend)
        {
            if (cellAnchor is { } a && _cellCaret is { } b && a.TableBlock == b.TableBlock)
            {
                if (a.Row != b.Row || a.Col != b.Col)
                    SetCellBlockSelection(a.TableBlock, a.Row, a.Col, b.Row, b.Col);
                else
                    _cellAnchor = a;
            }
            else
            {
                // Body selections represent tables by their outer boundaries.
                // Do not leave a cell caret active with a body anchor: editing
                // would otherwise replace text in that cell instead of the
                // visible mixed selection.
                if (cell is { } sourceCell)
                    anchor = new DocPosition(sourceCell.TableBlock, forward ? 0 : 1);
                else if (nestedBlock is { } sourceTable)
                    anchor = new DocPosition(sourceTable, forward ? 0 : 1);
                if (_cellCaret is { } destinationCell)
                    PlacePageNavigationBodyCaret(new DocPosition(destinationCell.TableBlock, forward ? 0 : 1));
                _selectionAnchor = anchor;
                _cellAnchor = null;
            }
        }
        else
        {
            _selectionAnchor = _caret;
            _cellAnchor = _cellCaret;
        }
        _pendingRunFmt = null;
        InvalidateVisual();
        CaretMoved?.Invoke();
        if (_viewMode == DocumentViewMode.PrintLayout)
            ScrollToCaretRequested?.Invoke();
        return true;
    }

    private void PlacePageNavigationBodyCaret(DocPosition target)
    {
        _nestedCaret = null;
        _nestedBlockAnchor = null;
        _nestedAnchorParagraph = null;
        ClearCellBlockSelection();
        MoveCaretToBlock(target.Block, target.Offset);
    }
}
