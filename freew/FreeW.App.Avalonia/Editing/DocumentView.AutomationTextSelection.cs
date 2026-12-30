using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal const string AutomationTextSelectionId = "automation:body-text-selection";

    private sealed record CellAutomationRange(int Block, int Row, int Col, int Paragraph,
        AccessibleBodyTextSelection Text);

    private sealed record ShapeAutomationRange(int Block, int Run, IReadOnlyList<int>? Path,
        FreeW.Core.Model.Shape Shape, int Paragraph, int Start, int End);

    private ShapeAutomationRange? ShapeAutomationTarget(DocumentAccessibilityNode node)
    {
        if (node.ShapeTextParagraphIndex < 0 || node.StoryKind != DocumentAccessibilityStoryKind.Body
            || node.Kind is not (DocumentAccessibilityNodeKind.Paragraph or DocumentAccessibilityNodeKind.TextRun)
            || !TryGetShapeTextTarget(node.BlockIndex, node.RunIndex, node.ObjectPath ?? Array.Empty<int>(), out _, out var shape)
            || node.ShapeTextParagraphIndex >= shape.TextParagraphs.Count)
            return null;
        var text = shape.TextParagraphs[node.ShapeTextParagraphIndex].PlainText;
        var start = node.Kind == DocumentAccessibilityNodeKind.TextRun ? node.TextStart : 0;
        var length = node.Kind == DocumentAccessibilityNodeKind.TextRun ? node.TextLength : text.Length;
        if (start < 0 || length <= 0 || start > text.Length - length
            || node.Kind == DocumentAccessibilityNodeKind.TextRun && !text.AsSpan(start, length).SequenceEqual(node.Value.AsSpan()))
            return null;
        return new(node.BlockIndex, node.RunIndex, node.ObjectPath, shape, node.ShapeTextParagraphIndex, start, start + length);
    }

    internal bool HasAutomationShapeTextSelection => _shapeCaret is { } caret && _shapeSelectionAnchor is { } anchor
        && caret.BlockIndex == anchor.BlockIndex && caret.RunIndex == anchor.RunIndex && caret != anchor;

    private static int ShapeParagraphOffset(FreeW.Core.Model.Shape shape,
        (int BlockIndex, int RunIndex, int TextParagraphIndex, int TextRunIndex, int Offset) position)
    {
        var paragraph = shape.TextParagraphs[position.TextParagraphIndex];
        return paragraph.Runs.Take(position.TextRunIndex).Sum(run => run.Text.Length) + position.Offset;
    }

    private bool IsShapeAutomationSelected(ShapeAutomationRange target)
    {
        if (!HasAutomationShapeTextSelection || _shapeCaret is not { } caret || _shapeSelectionAnchor is not { } anchor
            || caret.BlockIndex != target.Block || caret.RunIndex != target.Run || !ShapeChildPathsEqual(_activeShapeTextChildPath, target.Path)
            || caret.TextParagraphIndex != target.Paragraph || anchor.TextParagraphIndex != target.Paragraph) return false;
        var a = ShapeParagraphOffset(target.Shape, anchor);
        var b = ShapeParagraphOffset(target.Shape, caret);
        return Math.Min(a, b) == target.Start && Math.Max(a, b) == target.End;
    }

    private void SelectShapeAutomationText(ShapeAutomationRange target, bool add, bool remove)
    {
        var start = new AccessibleBodyTextPosition(target.Paragraph, target.Start);
        var end = new AccessibleBodyTextPosition(target.Paragraph, target.End);
        if (remove)
        {
            if (!IsShapeAutomationSelected(target)) return;
            start = end;
        }
        else if (add)
        {
            if (HasAutomationCellTextSelection || HasAutomationNestedTextSelection || HasAutomationStoryTextSelection
                || _selectionAnchor is { } body && body != _caret || _selectedFloating is not null
                || _selectedInlineObject is not null || _selectedFloatingObjects.Count > 0)
                throw new InvalidOperationException("A discontiguous text selection is not supported.");
            if (HasAutomationShapeTextSelection && _shapeCaret is { } caret && _shapeSelectionAnchor is { } anchor)
            {
                if (caret.BlockIndex != target.Block || caret.RunIndex != target.Run || !ShapeChildPathsEqual(_activeShapeTextChildPath, target.Path))
                    throw new InvalidOperationException("A discontiguous text selection is not supported.");
                var shapeDocument = new FreeW.Core.Model.TextDocument();
                foreach (var paragraph in target.Shape.TextParagraphs) shapeDocument.Blocks.Add(paragraph);
                var span = AccessibleTextSelectionPlanner.AddSpan(shapeDocument,
                    new(new(anchor.TextParagraphIndex, ShapeParagraphOffset(target.Shape, anchor)),
                        new(caret.TextParagraphIndex, ShapeParagraphOffset(target.Shape, caret))),
                    new(target.Paragraph, target.Start, target.End))
                    ?? throw new InvalidOperationException("A discontiguous text selection is not supported.");
                start = span.Anchor;
                end = span.Focus;
            }
        }
        _cellCaret = null;
        _cellAnchor = null;
        _nestedCaret = null;
        _nestedBlockAnchor = null;
        _hfCaret = null;
        _hfSelectionAnchor = null;
        _selectionAnchor = _caret;
        _selectedFloating = null;
        _selectedInlineObject = null;
        _selectedFloatingGroupChild = null;
        _selectedFloatingObjects.Clear();
        ClearCellBlockSelection();
        _activeShapeTextChildPath = target.Path;
        _shapeSelectionAnchor = ShapeTextPositionAtOffset(target.Shape, target.Block, target.Run, start.BlockIndex, start.Offset);
        _shapeCaret = ShapeTextPositionAtOffset(target.Shape, target.Block, target.Run, end.BlockIndex, end.Offset);
        _shapeTextSelectionDragState = null;
        Focus();
        InvalidateVisual();
        CaretMoved?.Invoke();
        ScrollToCaretRequested?.Invoke();
    }

    private sealed record StoryAutomationRange(HfTarget Target, FreeW.Core.Model.HeaderFooter Story,
        FreeW.Core.Model.TableCell? Cell, int Start, int End);

    private StoryAutomationRange? StoryAutomationTarget(DocumentAccessibilityNode node)
    {
        if (node.StoryKind == DocumentAccessibilityStoryKind.Body || node.IsFloatingObject || node.TablePath is { Count: > 0 }
            || node.Kind is not (DocumentAccessibilityNodeKind.Paragraph or DocumentAccessibilityNodeKind.Heading
                or DocumentAccessibilityNodeKind.TextRun)
            || AutomationHeaderFooterContext(node) is not { Paragraph: { } paragraph } context)
            return null;
        var index = context.Story.Paragraphs.IndexOf(paragraph);
        if (index < 0) return null;
        var cell = node.RowIndex >= 0 && context.Story.Table is { } table
            ? GetCellModelGridCol(table, node.RowIndex, node.ColumnIndex) : null;
        if (node.RowIndex >= 0 && cell is null) return null;
        var text = paragraph.PlainText;
        var start = node.Kind == DocumentAccessibilityNodeKind.TextRun ? node.TextStart : 0;
        var length = node.Kind == DocumentAccessibilityNodeKind.TextRun ? node.TextLength : text.Length;
        if (start < 0 || length <= 0 || start > text.Length - length
            || node.Kind == DocumentAccessibilityNodeKind.TextRun && !text.AsSpan(start, length).SequenceEqual(node.Value.AsSpan()))
            return null;
        return new(MakeHfTarget(context.Store, context.Slot, index), context.Story, cell, start, start + length);
    }

    internal bool HasAutomationStoryTextSelection => _hfCaret is { } caret && _hfSelectionAnchor is { } anchor
        && SameHfStory(caret.Target, anchor.Target) && (caret.Target.ParaIdx != anchor.Target.ParaIdx || caret.Offset != anchor.Offset);

    private bool IsStoryAutomationSelected(StoryAutomationRange target) =>
        HasAutomationStoryTextSelection && _hfCaret is { } caret && _hfSelectionAnchor is { } anchor
        && SameHfStory(caret.Target, target.Target) && caret.Target.ParaIdx == target.Target.ParaIdx
        && anchor.Target.ParaIdx == target.Target.ParaIdx && Math.Min(anchor.Offset, caret.Offset) == target.Start
        && Math.Max(anchor.Offset, caret.Offset) == target.End;

    private void SelectStoryAutomationText(StoryAutomationRange target, bool add, bool remove)
    {
        var anchorTarget = target.Target;
        var focusTarget = target.Target;
        var anchorOffset = target.Start;
        var focusOffset = target.End;
        if (remove)
        {
            if (!IsStoryAutomationSelected(target)) return;
            anchorOffset = focusOffset;
        }
        else if (add)
        {
            if (HasAutomationCellTextSelection || HasAutomationNestedTextSelection || HasAutomationShapeTextSelection
                || _selectionAnchor is { } body && body != _caret
                || _selectedFloating is not null || _selectedInlineObject is not null || _selectedFloatingObjects.Count > 0)
                throw new InvalidOperationException("A discontiguous text selection is not supported.");
            if (HasAutomationStoryTextSelection && _hfCaret is { } caret && _hfSelectionAnchor is { } anchor)
            {
                if (!SameHfStory(caret.Target, target.Target))
                    throw new InvalidOperationException("A discontiguous text selection is not supported.");
                bool InTargetCell(int index) => index >= 0 && index < target.Story.Paragraphs.Count
                    && (target.Cell is null ? target.Story.Table is null
                        : target.Cell.Paragraphs.Contains(target.Story.Paragraphs[index]));
                if (!InTargetCell(anchor.Target.ParaIdx) || !InTargetCell(caret.Target.ParaIdx))
                    throw new InvalidOperationException("A discontiguous text selection is not supported.");
                var storyDocument = new FreeW.Core.Model.TextDocument();
                foreach (var paragraph in target.Story.Paragraphs) storyDocument.Blocks.Add(paragraph);
                var span = AccessibleTextSelectionPlanner.AddSpan(storyDocument,
                    new(new(anchor.Target.ParaIdx, anchor.Offset), new(caret.Target.ParaIdx, caret.Offset)),
                    new(target.Target.ParaIdx, target.Start, target.End))
                    ?? throw new InvalidOperationException("A discontiguous text selection is not supported.");
                anchorTarget = target.Target with { ParaIdx = span.Anchor.BlockIndex };
                focusTarget = target.Target with { ParaIdx = span.Focus.BlockIndex };
                anchorOffset = span.Anchor.Offset;
                focusOffset = span.Focus.Offset;
            }
        }
        _nestedCaret = null;
        _nestedBlockAnchor = null;
        _shapeCaret = null;
        _shapeSelectionAnchor = null;
        _activeShapeTextChildPath = null;
        _shapeTextSelectionDragState = null;
        PlaceCaretInHeaderFooter(anchorTarget, anchorOffset);
        PlaceCaretInHeaderFooter(focusTarget, focusOffset, extendSelection: true);
        Focus();
        ScrollToCaretRequested?.Invoke();
    }

    private sealed record NestedAutomationRange(NestedCaretStop Start, NestedCaretStop End);

    private NestedAutomationRange? NestedAutomationTarget(DocumentAccessibilityNode node)
    {
        if (node.StoryKind != DocumentAccessibilityStoryKind.Body || node.IsFloatingObject
            || node.TablePath is not { Count: > 0 } || node.Kind is not (DocumentAccessibilityNodeKind.Paragraph
                or DocumentAccessibilityNodeKind.Heading or DocumentAccessibilityNodeKind.TextRun)
            || AutomationNestedParagraph(node) is not { } paragraph)
            return null;
        var text = paragraph.PlainText;
        var start = node.Kind == DocumentAccessibilityNodeKind.TextRun ? node.TextStart : 0;
        var length = node.Kind == DocumentAccessibilityNodeKind.TextRun ? node.TextLength : text.Length;
        if (start < 0 || length <= 0 || start > text.Length - length
            || node.Kind == DocumentAccessibilityNodeKind.TextRun && !text.AsSpan(start, length).SequenceEqual(node.Value.AsSpan()))
            return null;
        if (_laidOutWidth < 0) Relayout(FallbackWidth);
        NestedCaretStop? Stop(int offset) => _nestedCaretStops.FirstOrDefault(stop => stop.Block == node.BlockIndex
            && ReferenceEquals(stop.Paragraph, paragraph) && stop.Offset == offset);
        return Stop(start) is { } first && Stop(start + length) is { } last ? new(first, last) : null;
    }

    internal bool HasAutomationNestedTextSelection => _nestedBlockAnchor is null && _nestedCaret is { } caret
        && ((_nestedAnchorParagraph ?? NestedLeaf(caret.Address).ParagraphIndex) != NestedLeaf(caret.Address).ParagraphIndex
            || _nestedAnchor != caret.Offset);

    private bool IsNestedAutomationSelected(NestedAutomationRange target) =>
        HasAutomationNestedTextSelection && _nestedCaret is { } caret && caret.Block == target.End.Block
        && SameNestedCell(caret.Address, target.End.Address)
        && ((_nestedAnchorParagraph ?? NestedLeaf(caret.Address).ParagraphIndex) == NestedLeaf(target.Start.Address).ParagraphIndex
            && NestedLeaf(caret.Address).ParagraphIndex == NestedLeaf(target.End.Address).ParagraphIndex)
        && Math.Min(_nestedAnchor, caret.Offset) == target.Start.Offset && Math.Max(_nestedAnchor, caret.Offset) == target.End.Offset;

    private void SelectNestedAutomationText(NestedAutomationRange target, bool add, bool remove)
    {
        var anchorStop = target.Start;
        var focusStop = target.End;
        if (remove)
        {
            if (!IsNestedAutomationSelected(target)) return;
            anchorStop = focusStop;
        }
        else if (add)
        {
            if (_cellCaret is not null && HasAutomationCellTextSelection || _hfCaret is not null || _shapeCaret is not null
                || _selectedFloating is not null || _selectedInlineObject is not null || _selectedFloatingObjects.Count > 0
                || _selectionAnchor is { } body && body != _caret)
                throw new InvalidOperationException("A discontiguous text selection is not supported.");
            if (HasAutomationNestedTextSelection && _nestedCaret is { } current)
            {
                if (current.Block != target.Start.Block || !SameNestedCell(current.Address, target.Start.Address)
                    || ResolveNestedTable(current) is not { } table)
                    throw new InvalidOperationException("A discontiguous text selection is not supported.");
                var leaf = NestedLeaf(current.Address);
                var paragraphs = table.Rows[leaf.RowIndex].Cells[leaf.CellIndex].Paragraphs;
                var cellDocument = new FreeW.Core.Model.TextDocument();
                foreach (var paragraph in paragraphs) cellDocument.Blocks.Add(paragraph);
                var span = AccessibleTextSelectionPlanner.AddSpan(cellDocument,
                    new(new(_nestedAnchorParagraph ?? leaf.ParagraphIndex, _nestedAnchor),
                        new(leaf.ParagraphIndex, current.Offset)),
                    new(NestedLeaf(target.Start.Address).ParagraphIndex, target.Start.Offset, target.End.Offset))
                    ?? throw new InvalidOperationException("A discontiguous text selection is not supported.");
                NestedCaretStop Find(AccessibleBodyTextPosition position) => _nestedCaretStops.FirstOrDefault(stop =>
                    stop.Block == current.Block && SameNestedCell(stop.Address, current.Address)
                    && NestedLeaf(stop.Address).ParagraphIndex == position.BlockIndex && stop.Offset == position.Offset)
                    ?? throw new InvalidOperationException("The text position is no longer available.");
                anchorStop = Find(span.Anchor);
                focusStop = Find(span.Focus);
            }
            else if (_nestedBlockAnchor is not null)
                throw new InvalidOperationException("A discontiguous text selection is not supported.");
        }

        _cellCaret = null;
        _cellAnchor = null;
        _hfCaret = null;
        _hfSelectionAnchor = null;
        _shapeCaret = null;
        _shapeSelectionAnchor = null;
        _selectedFloating = null;
        _selectedInlineObject = null;
        _selectedFloatingGroupChild = null;
        _selectedFloatingObjects.Clear();
        ClearCellBlockSelection();
        _selectionAnchor = _caret;
        _nestedBlockAnchor = null;
        _nestedAnchor = anchorStop.Offset;
        _nestedAnchorParagraph = NestedLeaf(anchorStop.Address).ParagraphIndex;
        _nestedCaret = focusStop;
        _nestedPendingFormat = null;
        _nestedPreferredX = null;
        Focus();
        InvalidateVisual();
        CaretMoved?.Invoke();
        ScrollToCaretRequested?.Invoke();
    }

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
        ShapeAutomationTarget(node) is not null || StoryAutomationTarget(node) is not null || NestedAutomationTarget(node) is not null || CellAutomationTarget(node) is not null
        || AccessibleTextSelectionPlanner.ForNode(_doc, node) is { Length: > 0 };

    internal bool IsAutomationTextNodeSelected(DocumentAccessibilityNode node) =>
        ShapeAutomationTarget(node) is { } shape ? IsShapeAutomationSelected(shape)
        : StoryAutomationTarget(node) is { } story ? IsStoryAutomationSelected(story)
        : NestedAutomationTarget(node) is { } nested ? IsNestedAutomationSelected(nested)
        : CellAutomationTarget(node) is { } cell
            ? AccessibleTextSelectionPlanner.IsSameRange(CurrentCellAutomationText(cell), cell.Text)
            : AccessibleTextSelectionPlanner.ForNode(_doc, node) is { } target
                && AccessibleTextSelectionPlanner.IsSameRange(AutomationBodyTextSelection, target);

    internal DocumentAccessibilityNode? AutomationTextSelectionNode()
    {
        if (HasAutomationCellTextSelection || HasAutomationNestedTextSelection || HasAutomationStoryTextSelection || HasAutomationShapeTextSelection)
        {
            var cellSnapshot = AutomationSnapshot();
            return cellSnapshot.Selection is { } cellSelection
                ? new DocumentAccessibilityNode(AutomationTextSelectionId, DocumentAccessibilityNodeKind.TextRun,
                    "Selected text", cellSnapshot.GetText(cellSelection), null, _cellCaret?.TableBlock ?? _nestedCaret?.Block ?? -1)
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
        if (HasAutomationShapeTextSelection) _shapeSelectionAnchor = _shapeCaret;
        else if (HasAutomationStoryTextSelection && _hfCaret is { } story) _hfSelectionAnchor = story;
        else if (HasAutomationNestedTextSelection && _nestedCaret is { } nested)
        {
            _nestedAnchor = nested.Offset;
            _nestedAnchorParagraph = null;
        }
        else if (HasAutomationCellTextSelection) _cellAnchor = _cellCaret;
        else _selectionAnchor = _caret;
        InvalidateVisual();
        CaretMoved?.Invoke();
    }

    internal void SelectAutomationTextNode(DocumentAccessibilityNode node, bool add, bool remove)
    {
        if (ShapeAutomationTarget(node) is { } shape)
        {
            SelectShapeAutomationText(shape, add, remove);
            return;
        }
        if (StoryAutomationTarget(node) is { } story)
        {
            SelectStoryAutomationText(story, add, remove);
            return;
        }
        if (NestedAutomationTarget(node) is { } nested)
        {
            SelectNestedAutomationText(nested, add, remove);
            return;
        }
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
