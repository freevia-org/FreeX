using Avalonia;
using Avalonia.Input;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record NestedTextDrag(NestedCaretStop Caret, int Anchor, int? AnchorParagraph,
        Point Origin, IPointer? Pointer, TextDocument Document, DocumentCommandBus Bus)
    {
        public bool Active { get; set; }
    }

    private NestedTextDrag? _nestedTextDrag;

    private NestedCaretStop? NestedTextHit(Point point) =>
        _nestedCaretStops.Where(stop => stop.Cell.Contains(point))
            .OrderBy(stop => stop.Cell.Width * stop.Cell.Height)
            .ThenBy(stop => Math.Abs(point.Y - (stop.Caret.Y + stop.Caret.Height / 2)))
            .ThenBy(stop => Math.Abs(point.X - stop.Caret.X)).FirstOrDefault();

    private DocPosition? NestedDragBodyHit(Point point)
    {
        var cell = _cellCaret;
        var anchor = _cellAnchor;
        var body = _caret;
        var bodyAnchor = _selectionAnchor;
        try
        {
            if (!TryHitTest(point, out var hit) || _cellCaret is not null
                || hit.Block < 0 || hit.Block >= _doc.Blocks.Count
                || _doc.Blocks[hit.Block] is not Paragraph paragraph || !IsEditable(paragraph))
                return null;
            return hit;
        }
        finally
        {
            StoreCellCaret(cell);
            _cellAnchor = anchor;
            _caret = body;
            _selectionAnchor = bodyAnchor;
        }
    }

    private (int TableBlock, int Row, int Col, int ParaIdx, int Offset)? NestedDragCellHit(Point point)
    {
        var cell = _cellCaret;
        var anchor = _cellAnchor;
        var body = _caret;
        var bodyAnchor = _selectionAnchor;
        try
        {
            if (!TryHitTest(point, out _) || _cellCaret is not { } hit
                || CellAt(hit.TableBlock, hit.Row, hit.Col) is not { } target || target.NestedTables.Count > 0
                || ParagraphAt(target, hit.ParaIdx) is not { } paragraph || !IsEditable(paragraph)
                || !IsNestedTextParagraph(paragraph)) return null;
            return hit;
        }
        finally
        {
            StoreCellCaret(cell);
            _cellAnchor = anchor;
            _caret = body;
            _selectionAnchor = bodyAnchor;
        }
    }

    private bool TryArmNestedTextDrag(Point point, IPointer? pointer = null)
    {
        if (_nestedCaret is not { } caret || _nestedBlockAnchor is not null
            || NestedSelectionRanges() is not { Count: > 0 } ranges
            || NestedTextHit(point) is not { } hit || hit.Block != caret.Block
            || !SameNestedCell(hit.Address, caret.Address)
            || !ranges.Any(r => r.Address == hit.Address && hit.Offset >= r.Start && hit.Offset < r.End)
            || ranges.Any(r => !IsEditableCellParagraph(r.Paragraph) || !IsNestedTextParagraph(r.Paragraph)))
            return false;
        _nestedTextDrag = new(caret, _nestedAnchor, _nestedAnchorParagraph, point, pointer, _doc, _bus);
        pointer?.Capture(this);
        return true;
    }

    private void UpdateNestedTextDrag(Point point, bool copy)
    {
        if (_nestedTextDrag is not { } drag) return;
        var dx = point.X - drag.Origin.X;
        var dy = point.Y - drag.Origin.Y;
        if (dx * dx + dy * dy >= 16) drag.Active = true;
        if (drag.Active) Cursor = new Cursor(copy ? StandardCursorType.Hand : StandardCursorType.SizeAll);
    }

    private void TryStartNativeNestedTextDrag()
    {
        if (_nestedTextDrag is not { Active: true } drag) return;
        var canMove = !IsEditingLocked && !TrackChangesEnabled && NestedSelectionRanges() is { Count: > 0 } ranges
            && ranges.All(r => IsEditableCellParagraph(r.Paragraph)
                && r.Paragraph.Runs.All(run => run.Control is null));
        TryStartX11SelectionDrag(drag.Pointer, canMove,
            () => ReferenceEquals(_doc, drag.Document) && ReferenceEquals(_bus, drag.Bus)
                && _nestedCaret == drag.Caret && _nestedAnchor == drag.Anchor
                && _nestedAnchorParagraph == drag.AnchorParagraph,
            () => _nestedTextDrag = null,
            () => _nestedTextDrag = drag,
            () => EditNestedText(string.Empty, delete: true),
            CommitNestedTextDrag);
    }

    private void CancelNestedTextDrag()
    {
        if (_nestedTextDrag is null) return;
        _nestedTextDrag = null;
        Cursor = Cursor.Default;
    }

    private bool TryDragBodyTextToNested(
        (DocPosition Start, DocPosition End) source, NestedCaretStop target, bool copy)
    {
        if (_bus.IsUndoGroupOpen || ResolveNestedTable(target) is null
            || !IsEditableCellParagraph(target.Paragraph) || !IsNestedTextParagraph(target.Paragraph)
            || target.Block < 0 || target.Block >= _doc.Blocks.Count || _doc.Blocks[target.Block] is not Table root)
            return false;
        _selectionAnchor = source.Start;
        _caret = source.End;
        var (document, ranges) = GetSelectionRichSnapshot();
        var payload = FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(document, ranges);
        if (payload is null) return false;
        MutationBus.BeginUndoGroup();
        var completed = false;
        try
        {
            if (!copy)
            {
                DeleteSelection();
                if (NormalizedSelection() is not null) return false;
            }
            // Deleting body paragraphs can shift the table's block index, but not its cell address.
            var block = _doc.Blocks.IndexOf(root);
            if (block < 0) return false;
            var destination = target with { Block = block };
            if (ResolveNestedTable(destination) is null) return false;
            StoreCellCaret(null);
            _cellAnchor = null;
            _nestedCaret = destination;
            _nestedAnchor = destination.Offset;
            _nestedAnchorParagraph = null;
            _nestedBlockAnchor = null;
            completed = PasteKeepSourceFormatting(payload);
            return completed;
        }
        finally
        {
            if (completed) MutationBus.CommitUndoGroup(copy ? "Copy Text" : "Move Text");
            else
            {
                MutationBus.RollbackUndoGroup();
                _nestedCaret = null;
                _nestedBlockAnchor = null;
            }
        }
    }

    private void CommitNestedTextDrag(Point point, bool copy)
    {
        if (_nestedTextDrag is not { } drag) return;
        _nestedTextDrag = null;
        drag.Pointer?.Capture(null);
        Cursor = Cursor.Default;
        if (!ReferenceEquals(_doc, drag.Document) || !ReferenceEquals(_bus, drag.Bus)
            || !ReferenceEquals(_nestedCaret, drag.Caret)) return;
        if (!drag.Active)
        {
            TryPlaceNestedCaret(drag.Origin, false);
            return;
        }
        if (IsEditingLocked || _bus.IsUndoGroupOpen
            || NestedSelectionRanges() is not { Count: > 0 } ranges) return;
        var target = NestedTextHit(point);
        var bodyTarget = target is null ? NestedDragBodyHit(point) : null;
        var cellTarget = target is null && bodyTarget is null ? NestedDragCellHit(point) : null;
        var targetCell = cellTarget is { } hit ? CellAt(hit.TableBlock, hit.Row, hit.Col) : null;
        if (target is null && bodyTarget is null && cellTarget is null
            || target is not null && ResolveNestedTable(target) is null) return;
        var first = ranges[0];
        var last = ranges[^1];
        var startIndex = NestedLeaf(first.Address).ParagraphIndex;
        var endIndex = NestedLeaf(last.Address).ParagraphIndex;
        var targetIndex = target is null ? -1 : NestedLeaf(target.Address).ParagraphIndex;
        var sameCell = target is not null && SameNestedTable(target, drag.Caret) && SameNestedCell(target.Address, first.Address);
        if (sameCell && targetIndex >= startIndex && targetIndex <= endIndex
            && (targetIndex != startIndex || target!.Offset >= first.Start)
            && (targetIndex != endIndex || target!.Offset <= last.End)) return;
        if (!copy && TrackChangesEnabled)
        {
            foreach (var range in ranges)
            {
                if (range.Address != last.Address && range.Paragraph.MarkRevision != RevisionKind.None) return;
                var offset = 0;
                foreach (var run in range.Paragraph.Runs)
                {
                    var end = offset + run.Text.Length;
                    if (run.Revision == RevisionKind.Deleted && offset < range.End && end > range.Start) return;
                    offset = end;
                }
            }
        }
        var (document, selection) = GetSelectionRichSnapshot();
        var payload = FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(document, selection);
        if (payload is null && ranges.Count > 1)
        {
            payload = new TextDocument { DefaultRun = document.DefaultRun, Theme = document.Theme };
            foreach (var (id, style) in document.Styles) payload.Styles[id] = style;
        }
        if (payload is null) return;
        if (ranges.Count > 1)
        {
            // The clipboard builder omits empty slices; paragraph breaks must survive a drag.
            payload.Blocks.Clear();
            foreach (var range in ranges)
            {
                var slice = FreeWClipboardApplicationWorkflow.BuildSelectionNativeDocument(document,
                    [new DocumentFormattingTextRange(range.Paragraph, range.Start, range.End, false)]);
                payload.Blocks.Add(slice?.Blocks[0] ?? new Paragraph
                {
                    Formatting = range.Paragraph.Formatting,
                    StyleId = range.Paragraph.StyleId
                });
            }
        }
        var oldLength = first.Paragraph.PlainText.Length;
        var oldEndLength = last.Paragraph.PlainText.Length;
        var oldBodyCaret = _caret;
        var oldBodyAnchor = _selectionAnchor;
        MutationBus.BeginUndoGroup();
        var completed = false;
        try
        {
            if (!copy)
            {
                if (!EditNestedText(string.Empty, delete: true) || HasNestedSelection()
                    || _nestedCaret is not { } current
                    || NestedLeaf(current.Address).ParagraphIndex != startIndex) return;
            }
            if (_nestedCaret is not { } active || ResolveNestedTable(active) is null) return;
            if (cellTarget is { } destinationCell)
            {
                if (!ReferenceEquals(CellAt(destinationCell.TableBlock, destinationCell.Row, destinationCell.Col), targetCell))
                    return;
                _nestedCaret = null;
                _nestedAnchorParagraph = null;
                PlaceCaretInCell(destinationCell.TableBlock, destinationCell.Row, destinationCell.Col,
                    destinationCell.ParaIdx, destinationCell.Offset);
                completed = PasteKeepSourceFormatting(payload);
                return;
            }
            if (bodyTarget is { } body)
            {
                _nestedCaret = null;
                _nestedBlockAnchor = null;
                _nestedAnchorParagraph = null;
                _caret = body;
                _selectionAnchor = body;
                completed = PasteKeepSourceFormatting(payload);
                return;
            }
            if (target is null) return;
            var table = sameCell ? ResolveNestedTable(active) : ResolveNestedTable(target);
            if (table is null) return;
            var leaf = NestedLeaf(target.Address);
            var cell = table.Rows[leaf.RowIndex].Cells[leaf.CellIndex];
            var offset = target.Offset;
            if (!copy && sameCell && TrackChangesEnabled && targetIndex == endIndex && target.Offset > last.End)
            {
                // Ordinary tracked paragraph breaks remain in place; only own inserted text shrinks.
                var removed = oldEndLength - cell.Paragraphs[endIndex].PlainText.Length;
                if (removed < 0 || removed > last.End) return;
                offset -= removed;
            }
            else if (!copy && sameCell && !TrackChangesEnabled && ranges.Count > 1 && targetIndex >= endIndex)
            {
                if (targetIndex == endIndex) offset = first.Start + target.Offset - last.End;
                targetIndex -= endIndex - startIndex;
            }
            else if (!copy && sameCell && ranges.Count == 1)
            {
                var removed = oldLength - first.Paragraph.PlainText.Length;
                if (removed < 0 || removed > first.End - first.Start) return;
                if (targetIndex == startIndex && target.Offset > first.End) offset -= removed;
            }
            if (targetIndex < 0 || targetIndex >= cell.Paragraphs.Count
                || offset < 0 || offset > cell.Paragraphs[targetIndex].PlainText.Length) return;
            _nestedCaret = target with { Address = WithNestedParagraph(target.Address, targetIndex),
                Paragraph = cell.Paragraphs[targetIndex], Offset = offset };
            _nestedAnchor = offset;
            _nestedAnchorParagraph = null;
            completed = PasteKeepSourceFormatting(payload);
        }
        finally
        {
            if (completed) drag.Bus.CommitUndoGroup(copy ? "Copy Text" : "Move Text");
            else
            {
                drag.Bus.RollbackUndoGroup();
                StoreCellCaret(null);
                _cellAnchor = null;
                _nestedCaret = drag.Caret;
                _nestedAnchor = drag.Anchor;
                _nestedAnchorParagraph = drag.AnchorParagraph;
                _caret = oldBodyCaret;
                _selectionAnchor = oldBodyAnchor;
                InvalidateLayoutAndVisual();
            }
        }
    }

}
