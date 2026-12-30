using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal const string AutomationTextSelectionId = "automation:body-text-selection";

    internal AccessibleBodyTextSelection? AutomationBodyTextSelection =>
        _cellCaret is null && _nestedCaret is null && _hfCaret is null && _shapeCaret is null
        && _selectionAnchor is { } anchor && anchor.Block == _caret.Block && anchor.Offset != _caret.Offset
            ? new AccessibleBodyTextSelection(anchor.Block, anchor.Offset, _caret.Offset)
            : null;

    internal bool CanSelectAutomationTextNode(DocumentAccessibilityNode node) =>
        AccessibleTextSelectionPlanner.ForNode(_doc, node) is { Length: > 0 };

    internal bool IsAutomationTextNodeSelected(DocumentAccessibilityNode node) =>
        AccessibleTextSelectionPlanner.ForNode(_doc, node) is { } target
        && AccessibleTextSelectionPlanner.IsSameRange(AutomationBodyTextSelection, target);

    internal DocumentAccessibilityNode? AutomationTextSelectionNode()
    {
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
        _selectionAnchor = _caret;
        InvalidateVisual();
        CaretMoved?.Invoke();
    }

    internal void SelectAutomationTextNode(DocumentAccessibilityNode node, bool add, bool remove)
    {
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
