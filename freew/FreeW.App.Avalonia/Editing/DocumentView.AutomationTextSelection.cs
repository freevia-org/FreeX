using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal const string AutomationTextSelectionId = "automation:body-text-selection";

    private sealed record CellAutomationRange(int Block, int Row, int Col, int Paragraph,
        AccessibleBodyTextSelection Text);

    private CellAutomationRange? CellAutomationTarget(DocumentAccessibilityNode node)
    {
        if (node.StoryKind != DocumentAccessibilityStoryKind.Body || node.IsFloatingObject
            || node.TablePath is { Count: > 0 } || node.RowIndex < 0 || node.ColumnIndex < 0
            || node.ParagraphIndex < 0 || node.Kind is not (DocumentAccessibilityNodeKind.Paragraph
                or DocumentAccessibilityNodeKind.Heading or DocumentAccessibilityNodeKind.TextRun)
            || GetCellModel(node.BlockIndex, node.RowIndex, node.ColumnIndex) is not { } cell
            || node.ParagraphIndex >= cell.Paragraphs.Count)
            return null;
        var text = cell.Paragraphs[node.ParagraphIndex].PlainText;
        var start = node.Kind == DocumentAccessibilityNodeKind.TextRun ? node.TextStart : 0;
        var length = node.Kind == DocumentAccessibilityNodeKind.TextRun ? node.TextLength : text.Length;
        if (start < 0 || length <= 0 || start > text.Length - length
            || node.Kind == DocumentAccessibilityNodeKind.TextRun
                && !text.AsSpan(start, length).SequenceEqual(node.Value.AsSpan()))
            return null;
        return new(node.BlockIndex, node.RowIndex, node.ColumnIndex, node.ParagraphIndex,
            new(node.ParagraphIndex, start, start + length));
    }

    internal bool HasAutomationCellTextSelection => _cellCaret is { } caret && _cellAnchor is { } anchor
        && caret.TableBlock == anchor.TableBlock && caret.Row == anchor.Row && caret.Col == anchor.Col
        && (caret.ParaIdx != anchor.ParaIdx || caret.Offset != anchor.Offset);

    private AccessibleBodyTextSelection? CurrentCellAutomationText(CellAutomationRange target)
    {
        if (_cellCaret is not { } caret || _cellAnchor is not { } anchor
            || caret.TableBlock != target.Block || caret.Row != target.Row || caret.Col != target.Col
            || caret.ParaIdx != target.Paragraph || anchor.TableBlock != caret.TableBlock
            || anchor.Row != caret.Row || anchor.Col != caret.Col || anchor.ParaIdx != caret.ParaIdx)
            return null;
        return new(caret.ParaIdx, anchor.Offset, caret.Offset);
    }

    internal AccessibleBodyTextSelection? AutomationBodyTextSelection =>
        _cellCaret is null && _nestedCaret is null && _hfCaret is null && _shapeCaret is null
        && _selectionAnchor is { } anchor && anchor.Block == _caret.Block && anchor.Offset != _caret.Offset
            ? new AccessibleBodyTextSelection(anchor.Block, anchor.Offset, _caret.Offset)
            : null;

    internal bool CanSelectAutomationTextNode(DocumentAccessibilityNode node) =>
        CellAutomationTarget(node) is not null || AccessibleTextSelectionPlanner.ForNode(_doc, node) is { Length: > 0 };

    internal bool IsAutomationTextNodeSelected(DocumentAccessibilityNode node) =>
        CellAutomationTarget(node) is { } cell
            ? AccessibleTextSelectionPlanner.IsSameRange(CurrentCellAutomationText(cell), cell.Text)
            : AccessibleTextSelectionPlanner.ForNode(_doc, node) is { } target
                && AccessibleTextSelectionPlanner.IsSameRange(AutomationBodyTextSelection, target);

    internal DocumentAccessibilityNode? AutomationTextSelectionNode()
    {
        if (HasAutomationCellTextSelection)
        {
            var cellSnapshot = AutomationSnapshot();
            return cellSnapshot.Selection is { } cellSelection
                ? new DocumentAccessibilityNode(AutomationTextSelectionId, DocumentAccessibilityNodeKind.TextRun,
                    "Selected text", cellSnapshot.GetText(cellSelection), null, _cellCaret!.Value.TableBlock)
                : null;
        }
        if (_cellCaret is not null || _nestedCaret is not null || _hfCaret is not null || _shapeCaret is not null
            || _selectionAnchor is not { } anchor || anchor == _caret
            || anchor.Block < 0 || anchor.Block >= _doc.Blocks.Count
            || _caret.Block < 0 || _caret.Block >= _doc.Blocks.Count
            || _doc.Blocks[anchor.Block] is not FreeW.Core.Model.Paragraph
            || _doc.Blocks[_caret.Block] is not FreeW.Core.Model.Paragraph)
            return null;
        var snapshot = AccessibleDocumentSnapshotPlanner.Build(_doc,
            AccessibleDocumentLocation.Body(_caret.Block, _caret.Offset),
            AccessibleDocumentLocation.Body(anchor.Block, anchor.Offset));
        if (snapshot.Selection is not { } selection)
            return null;
        var local = AutomationBodyTextSelection;
        return new DocumentAccessibilityNode(
            AutomationTextSelectionId, DocumentAccessibilityNodeKind.TextRun,
            "Selected text", snapshot.GetText(selection), null,
            _caret.Block, TextStart: local?.Start ?? _caret.Offset, TextLength: local?.Length ?? 0);
    }

    internal void CollapseAutomationTextSelection()
    {
        if (HasAutomationCellTextSelection) _cellAnchor = _cellCaret;
        else _selectionAnchor = _caret;
        InvalidateVisual();
        CaretMoved?.Invoke();
    }

    internal void SelectAutomationTextNode(DocumentAccessibilityNode node, bool add, bool remove)
    {
        if (CellAutomationTarget(node) is { } cell)
        {
            var currentCell = CurrentCellAutomationText(cell);
            var range = cell.Text;
            AccessibleBodyTextSpan? cellSpan = null;
            if (remove)
            {
                if (!AccessibleTextSelectionPlanner.IsSameRange(currentCell, range)) return;
                range = new(cell.Paragraph, range.End, range.End);
            }
            else if (add)
            {
                if ((currentCell is null && (HasAutomationCellTextSelection || _selectionAnchor is { } body && body != _caret))
                    || _nestedCaret is not null || _hfCaret is not null || _shapeCaret is not null
                    || _selectedFloating is not null || _selectedInlineObject is not null || _selectedFloatingObjects.Count > 0)
                {
                    if (_cellCaret is not { } caret || _cellAnchor is not { } anchor
                        || caret.TableBlock != cell.Block || caret.Row != cell.Row || caret.Col != cell.Col
                        || anchor.TableBlock != cell.Block || anchor.Row != cell.Row || anchor.Col != cell.Col
                        || _nestedCaret is not null || _hfCaret is not null || _shapeCaret is not null
                        || _selectedFloating is not null || _selectedInlineObject is not null || _selectedFloatingObjects.Count > 0)
                        throw new InvalidOperationException("A discontiguous text selection is not supported.");
                    var cellDocument = new FreeW.Core.Model.TextDocument();
                    foreach (var paragraph in GetCellModel(cell.Block, cell.Row, cell.Col)!.Paragraphs)
                        cellDocument.Blocks.Add(paragraph);
                    cellSpan = AccessibleTextSelectionPlanner.AddSpan(cellDocument,
                        new(new(anchor.ParaIdx, anchor.Offset), new(caret.ParaIdx, caret.Offset)), range)
                        ?? throw new InvalidOperationException("A discontiguous text selection is not supported.");
                }
                else
                    range = AccessibleTextSelectionPlanner.Add(currentCell, range)
                        ?? throw new InvalidOperationException("A discontiguous text selection is not supported.");
            }
            _nestedCaret = null;
            _nestedBlockAnchor = null;
            _hfCaret = null;
            _hfSelectionAnchor = null;
            _shapeCaret = null;
            _shapeSelectionAnchor = null;
            _activeShapeTextChildPath = null;
            _shapeTextSelectionDragState = null;
            _selectedFloating = null;
            _selectedInlineObject = null;
            _selectedFloatingGroupChild = null;
            _selectedFloatingObjects.Clear();
            _selectionAnchor = null;
            ClearCellBlockSelection();
            _cellAnchor = (cell.Block, cell.Row, cell.Col, cellSpan?.Anchor.BlockIndex ?? cell.Paragraph,
                cellSpan?.Anchor.Offset ?? range.Anchor);
            StoreCellCaret((cell.Block, cell.Row, cell.Col, cellSpan?.Focus.BlockIndex ?? cell.Paragraph,
                cellSpan?.Focus.Offset ?? range.Focus));
            Focus();
            InvalidateVisual();
            CaretMoved?.Invoke();
            ScrollToCaretRequested?.Invoke();
            return;
        }
        var target = AccessibleTextSelectionPlanner.ForNode(_doc, node);
        if (target is null || target.Length == 0)
            throw new InvalidOperationException("The text element no longer has a selectable body range.");

        var current = AutomationBodyTextSelection;
        AccessibleBodyTextSpan? span = null;
        if (remove)
        {
            if (!AccessibleTextSelectionPlanner.IsSameRange(current, target))
                return;
            target = new AccessibleBodyTextSelection(target.BlockIndex, target.End, target.End);
        }
        else if (add)
        {
            if (_cellCaret is not null || _nestedCaret is not null || _hfCaret is not null || _shapeCaret is not null
                || _selectedFloating is not null || _selectedInlineObject is not null
                || _selectedFloatingObjects.Count > 0)
                throw new InvalidOperationException("A discontiguous text selection is not supported.");
            if (_selectionAnchor is { } anchor && anchor != _caret)
            {
                span = AccessibleTextSelectionPlanner.AddSpan(_doc,
                    new(new(anchor.Block, anchor.Offset), new(_caret.Block, _caret.Offset)), target)
                    ?? throw new InvalidOperationException("A discontiguous text selection is not supported.");
            }
        }

        _nestedCaret = null;
        _nestedBlockAnchor = null;
        _nestedAnchorParagraph = null;
        _cellCaret = null;
        _cellAnchor = null;
        _hfCaret = null;
        _hfSelectionAnchor = null;
        _shapeCaret = null;
        _shapeSelectionAnchor = null;
        _activeShapeTextChildPath = null;
        _shapeTextSelectionDragState = null;
        _selectedFloating = null;
        _selectedInlineObject = null;
        _selectedFloatingGroupChild = null;
        _selectedFloatingObjects.Clear();
        ClearCellBlockSelection();
        _selectionAnchor = span is null ? new DocPosition(target.BlockIndex, target.Anchor)
            : new DocPosition(span.Anchor.BlockIndex, span.Anchor.Offset);
        _caret = span is null ? new DocPosition(target.BlockIndex, target.Focus)
            : new DocPosition(span.Focus.BlockIndex, span.Focus.Offset);
        Focus();
        InvalidateVisual();
        CaretMoved?.Invoke();
        ScrollToCaretRequested?.Invoke();
    }
}
