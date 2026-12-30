using Avalonia;
using Avalonia.Input;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record CellTextDragState(
        (int TableBlock, int Row, int Col, int ParaIdx, int Offset) Anchor,
        (int TableBlock, int Row, int Col, int ParaIdx, int Offset) Caret,
        (int TableBlock, int Row, int Col, int ParaIdx, int Offset) Press,
        DocPosition BodyCaret, DocPosition? BodyAnchor, Point Origin, IPointer? Pointer,
        TextDocument Document, DocumentCommandBus Bus, TableCell Cell, Paragraph[] Paragraphs)
    {
        public bool Active { get; set; }
    }

    private CellTextDragState? _cellTextDrag;

    private bool TryArmCellTextDrag(Point point, IPointer? pointer = null)
    {
        if (_cellCaret is not { } caret || _cellAnchor is not { } anchor
            || anchor.TableBlock != caret.TableBlock || anchor.Row != caret.Row || anchor.Col != caret.Col
            || CompareCellEndpoints(anchor, caret) == 0
            || CellAt(caret.TableBlock, caret.Row, caret.Col) is not { } cell
            || cell.Paragraphs.Any(p => p.Runs.Any(r => r.Control is not null))
            || TryHitTestFloat(point, out _) || TryHitTestInlineDrawingObject(point, out _))
            return false;

        var bodyCaret = _caret;
        var bodyAnchor = _selectionAnchor;
        var hit = TryHitTest(point, out _) ? _cellCaret : null;
        StoreCellCaret(caret);
        _cellAnchor = anchor;
        _caret = bodyCaret;
        _selectionAnchor = bodyAnchor;
        if (hit is not { } press || press.TableBlock != caret.TableBlock || press.Row != caret.Row || press.Col != caret.Col)
            return false;
        var start = CompareCellEndpoints(anchor, caret) < 0 ? anchor : caret;
        var end = CompareCellEndpoints(anchor, caret) < 0 ? caret : anchor;
        if (CompareCellEndpoints(press, start) < 0 || CompareCellEndpoints(press, end) >= 0)
            return false;
        _cellTextDrag = new(anchor, caret, press, bodyCaret, bodyAnchor, point, pointer,
            _doc, _bus, cell, cell.Paragraphs.ToArray());
        pointer?.Capture(this);
        return true;
    }

    private bool IsCellTextDragCurrent(CellTextDragState drag) =>
        ReferenceEquals(_doc, drag.Document) && ReferenceEquals(_bus, drag.Bus)
        && ReferenceEquals(CellAt(drag.Caret.TableBlock, drag.Caret.Row, drag.Caret.Col), drag.Cell)
        && drag.Cell.Paragraphs.SequenceEqual(drag.Paragraphs);

    private void RestoreCellTextDrag(CellTextDragState drag)
    {
        if (!IsCellTextDragCurrent(drag)) return;
        StoreCellCaret(drag.Caret);
        _cellAnchor = drag.Anchor;
        _caret = drag.BodyCaret;
        _selectionAnchor = drag.BodyAnchor;
        InvalidateVisual();
    }

    private void UpdateCellTextDrag(Point point, bool copy)
    {
        if (_cellTextDrag is not { } drag) return;
        var dx = point.X - drag.Origin.X;
        var dy = point.Y - drag.Origin.Y;
        if (dx * dx + dy * dy >= 16) drag.Active = true;
        if (drag.Active) Cursor = new Cursor(copy ? StandardCursorType.Hand : StandardCursorType.SizeAll);
    }

    private void TryStartNativeCellTextDrag()
    {
        if (_cellTextDrag is not { Active: true } drag) return;
        var canMove = !IsEditingLocked && !TrackChangesEnabled && SelectionFormattingRanges()
            .All(r => IsEditable(r.Paragraph) && r.Paragraph.Runs.All(run => run.Control is null));
        TryStartX11SelectionDrag(drag.Pointer, canMove,
            () => IsCellTextDragCurrent(drag) && _cellCaret == drag.Caret && _cellAnchor == drag.Anchor,
            () => _cellTextDrag = null,
            () => _cellTextDrag = drag,
            () => DeleteCellSelection(drag.Caret),
            CommitCellTextDrag);
    }

    private void CancelCellTextDrag()
    {
        if (_cellTextDrag is not { } drag) return;
        _cellTextDrag = null;
        RestoreCellTextDrag(drag);
        Cursor = Cursor.Default;
    }

    private void CommitCellTextDrag(Point point, bool copy)
    {
        if (_cellTextDrag is not { } drag) return;
        _cellTextDrag = null;
        drag.Pointer?.Capture(null);
        Cursor = Cursor.Default;
        if (!IsCellTextDragCurrent(drag)) return;
        if (!drag.Active)
        {
            PlaceCaretInCell(drag.Press.TableBlock, drag.Press.Row, drag.Press.Col, drag.Press.ParaIdx, drag.Press.Offset);
            return;
        }
        if (IsEditingLocked || _bus.IsUndoGroupOpen || drag.Cell.NestedTables.Count > 0)
            return;

        var start = CompareCellEndpoints(drag.Anchor, drag.Caret) < 0 ? drag.Anchor : drag.Caret;
        var end = CompareCellEndpoints(drag.Anchor, drag.Caret) < 0 ? drag.Caret : drag.Anchor;
        if (start.ParaIdx < 0 || end.ParaIdx >= drag.Cell.Paragraphs.Count
            || drag.Cell.Paragraphs.Skip(start.ParaIdx).Take(end.ParaIdx - start.ParaIdx + 1)
                .Any(p => !IsEditable(p) || !IsNestedTextParagraph(p) || p.Runs.Any(r => r.Control is not null)))
            return;
        if (TrackChangesEnabled && !copy)
        {
            for (var index = start.ParaIdx; index <= end.ParaIdx; index++)
            {
                var paragraph = drag.Cell.Paragraphs[index];
                if (index < end.ParaIdx && paragraph.MarkRevision != RevisionKind.None) return;
                var lo = index == start.ParaIdx ? start.Offset : 0;
                var hi = index == end.ParaIdx ? end.Offset : paragraph.PlainText.Length;
                var offset = 0;
                foreach (var run in paragraph.Runs)
                {
                    var next = offset + run.Text.Length;
                    if (run.Revision == RevisionKind.Deleted && offset < hi && next > lo) return;
                    offset = next;
                }
            }
        }
        var nestedDrop = NestedTextHit(point);
        if (nestedDrop is not null && (ResolveNestedTable(nestedDrop) is null
            || !IsEditableCellParagraph(nestedDrop.Paragraph) || !IsNestedTextParagraph(nestedDrop.Paragraph))) return;
        DocPosition bodyDrop = default;
        if (nestedDrop is null && !TryHitTest(point, out bodyDrop)) { RestoreCellTextDrag(drag); return; }
        var cellDrop = nestedDrop is null ? _cellCaret : null;
        var destinationCell = cellDrop is { } hitCell ? CellAt(hitCell.TableBlock, hitCell.Row, hitCell.Col) : null;
        RestoreCellTextDrag(drag);
        if (cellDrop is { } drop)
        {
            if (destinationCell is null || destinationCell.NestedTables.Count > 0
                || ParagraphAt(destinationCell, drop.ParaIdx) is not { } p || !IsEditable(p)
                || !IsNestedTextParagraph(p) || p.Runs.Any(r => r.Control is not null)) return;
            if (ReferenceEquals(destinationCell, drag.Cell)
                && CompareCellEndpoints(drop, start) >= 0 && CompareCellEndpoints(drop, end) <= 0) return;
        }
        else if (nestedDrop is null && (bodyDrop.Block < 0 || bodyDrop.Block >= _doc.Blocks.Count
                 || _doc.Blocks[bodyDrop.Block] is not Paragraph body || !IsEditable(body))) return;

        var (document, ranges) = GetSelectionRichSnapshot();
        var payload = FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(document, ranges);
        if (payload is null) return;
        var trackedDropLength = TrackChangesEnabled && !copy && cellDrop is { } trackedTarget
            && ReferenceEquals(destinationCell, drag.Cell) && trackedTarget.ParaIdx == end.ParaIdx
            && trackedTarget.Offset > end.Offset
            ? drag.Cell.Paragraphs[end.ParaIdx].PlainText.Length : (int?)null;
        MutationBus.BeginUndoGroup();
        var completed = false;
        try
        {
            if (!copy && (!DeleteCellSelection(drag.Caret, beginUndoGroup: false) || !IsCellTextDragCurrentAfterDelete(drag)))
                return;
            if (!copy && TrackChangesEnabled)
            {
                // Removing prior insertions shrinks the end paragraph without removing its mark.
                if (trackedDropLength is { } oldLength && cellDrop is { } trackedDrop)
                {
                    var removed = oldLength - drag.Cell.Paragraphs[end.ParaIdx].PlainText.Length;
                    if (removed < 0 || removed > end.Offset) return;
                    cellDrop = trackedDrop with { Offset = trackedDrop.Offset - removed };
                }
                // Text deletion retains characters; each selected paragraph break needs its own revision.
                for (var index = start.ParaIdx; index < end.ParaIdx; index++)
                {
                    if (!IsCellTextDragCurrentAfterDelete(drag)) return;
                    drag.Bus.Execute(new SetCellParagraphMarkRevisionCommand(start.TableBlock, start.Row, start.Col,
                        index, RevisionKind.Deleted, RevisionAuthor, _editingSession.RevisionDateXmlForEdit()));
                }
            }
            if (nestedDrop is { } nested)
            {
                if (ResolveNestedTable(nested) is null) return;
                StoreCellCaret(null);
                _cellAnchor = null;
                _nestedCaret = nested;
                _nestedAnchor = nested.Offset;
                _nestedAnchorParagraph = null;
                _nestedBlockAnchor = null;
            }
            else if (cellDrop is { } target)
            {
                if (!ReferenceEquals(CellAt(target.TableBlock, target.Row, target.Col), destinationCell)) return;
                if (!copy && !TrackChangesEnabled && ReferenceEquals(destinationCell, drag.Cell)
                    && CompareCellEndpoints(target, end) > 0)
                {
                    target = target.ParaIdx == end.ParaIdx
                        ? target with { ParaIdx = start.ParaIdx, Offset = start.Offset + target.Offset - end.Offset }
                        : target with { ParaIdx = target.ParaIdx - (end.ParaIdx - start.ParaIdx) };
                }
                PlaceCaretInCell(target.TableBlock, target.Row, target.Col, target.ParaIdx, target.Offset);
            }
            else
            {
                StoreCellCaret(null);
                _cellAnchor = null;
                _caret = bodyDrop;
                _selectionAnchor = bodyDrop;
            }
            completed = PasteKeepSourceFormatting(payload)
                && ReferenceEquals(_doc, drag.Document) && ReferenceEquals(_bus, drag.Bus);
        }
        finally
        {
            if (completed) drag.Bus.CommitUndoGroup(copy ? "Copy Text" : "Move Text");
            else
            {
                drag.Bus.RollbackUndoGroup();
                _nestedCaret = null;
                _nestedBlockAnchor = null;
                RestoreCellTextDrag(drag);
            }
        }
    }

    private bool IsCellTextDragCurrentAfterDelete(CellTextDragState drag) =>
        ReferenceEquals(_doc, drag.Document) && ReferenceEquals(_bus, drag.Bus)
        && ReferenceEquals(CellAt(drag.Caret.TableBlock, drag.Caret.Row, drag.Caret.Col), drag.Cell);
}
