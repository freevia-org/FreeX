using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal AccessibleDocumentSnapshot AutomationSnapshot()
    {
        if (_shapeCaret is { } shapeCaret
            && TryGetShapeTextTarget(
                shapeCaret.BlockIndex,
                shapeCaret.RunIndex,
                _activeShapeTextChildPath,
                out _,
                out var shape))
        {
            AccessibleShapeTextPosition? shapeSelectionAnchor = _shapeSelectionAnchor is { } shapeAnchor
                ? new AccessibleShapeTextPosition(
                    shapeAnchor.TextParagraphIndex,
                    shapeAnchor.TextRunIndex,
                    shapeAnchor.Offset)
                : null;
            var label = string.IsNullOrWhiteSpace(shape.AltText)
                ? "Shape text"
                : $"Shape text: {shape.AltText.Trim()}";
            return AccessibleDocumentSnapshotPlanner.BuildShapeText(
                shape.TextParagraphs,
                new AccessibleShapeTextPosition(
                    shapeCaret.TextParagraphIndex,
                    shapeCaret.TextRunIndex,
                    shapeCaret.Offset),
                shapeSelectionAnchor,
                label);
        }

        if (_hfCaret is { } headerFooterCaret
            && ResolveHfStore(headerFooterCaret.Target) is { } store
            && HeaderFooterDialogPlanner.GetSlot(store, headerFooterCaret.Target.Slot) is { } story)
        {
            var sectionNumber = Math.Max(0, headerFooterCaret.Target.SectionIndex) + 1;
            return AccessibleDocumentSnapshotPlanner.BuildHeaderFooter(
                story,
                new HeaderFooterTextPosition(
                    headerFooterCaret.Target.ParaIdx,
                    headerFooterCaret.Offset),
                _hfSelectionAnchor is { } headerFooterAnchor
                    && SameHfStory(headerFooterCaret.Target, headerFooterAnchor.Target)
                        ? new HeaderFooterTextPosition(
                            headerFooterAnchor.Target.ParaIdx,
                            headerFooterAnchor.Offset)
                        : null,
                $"Section {sectionNumber} {StoryName(headerFooterCaret.Target.Slot)}");
        }

        // A table-to-document-edge selection uses projected text offsets. The body
        // caret and anchor are synthetic table boundaries and cannot describe it.
        if (ActiveTableDocumentEdgeSelection is { } edge
            && edge.ParagraphStarts.TryGetValue(edge.Paragraph, out var paragraphStart))
        {
            var paragraphs = edge.ParagraphStarts
                .OrderBy(pair => pair.Value)
                .Select(pair => new AccessibleTextRange(pair.Value, pair.Key.PlainText.Length))
                .ToArray();
            var projectedAnchor = paragraphStart + edge.Offset;
            var focus = edge.FocusIndex ?? (edge.ToEnd ? edge.End : edge.Start);
            return AccessibleDocumentSnapshotPlanner.BuildProjected(edge.Text, paragraphs, focus, projectedAnchor);
        }

        // Nested cells have their own caret and selection addresses. The outer body/cell
        // caret can remain at the insertion point that originally contained the table.
        if (_nestedCaret is { } nested && ResolveNestedTable(nested) is { } nestedTable)
        {
            var leaf = NestedLeaf(nested.Address);
            var row = nestedTable.Rows[leaf.RowIndex];
            var column = TableGridProjection.StartColumn(row, leaf.CellIndex);
            var caretLocation = AccessibleDocumentLocation.TableCell(
                0, leaf.RowIndex, column, leaf.ParagraphIndex, nested.Offset);
            AccessibleDocumentLocation? anchorLocation = null;
            if (_nestedBlockAnchor is { } blockAnchor && SameNestedTable(blockAnchor, nested))
            {
                var anchorLeaf = NestedLeaf(blockAnchor.Address);
                var anchorColumn = TableGridProjection.StartColumn(
                    nestedTable.Rows[anchorLeaf.RowIndex], anchorLeaf.CellIndex);
                anchorLocation = AccessibleDocumentLocation.TableCell(
                    0, anchorLeaf.RowIndex, anchorColumn, anchorLeaf.ParagraphIndex, blockAnchor.Offset);
            }
            else if (_nestedBlockAnchor is null)
            {
                anchorLocation = AccessibleDocumentLocation.TableCell(
                    0, leaf.RowIndex, column, _nestedAnchorParagraph ?? leaf.ParagraphIndex, _nestedAnchor);
            }

            var tableDocument = new TextDocument();
            tableDocument.Blocks.Add(nestedTable);
            var snapshot = AccessibleDocumentSnapshotPlanner.Build(tableDocument, caretLocation, anchorLocation);
            if (_nestedBlockAnchor is { } selectionAnchor && SameNestedTable(selectionAnchor, nested))
            {
                var anchorLeaf = NestedLeaf(selectionAnchor.Address);
                var anchorColumn = TableGridProjection.StartColumn(
                    nestedTable.Rows[anchorLeaf.RowIndex], anchorLeaf.CellIndex);
                var selectionStatus = AccessibleDocumentSnapshotPlanner.BuildTableSelectionStatus(
                    tableDocument, 0, anchorLeaf.RowIndex, anchorColumn, leaf.RowIndex, column);
                return snapshot with { Status = $"Nested table; {selectionStatus}" };
            }
            return snapshot with { Status = $"Nested table; {snapshot.Status}" };
        }

        var caret = _cellCaret is { } cell
            ? AccessibleDocumentLocation.TableCell(cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx, cell.Offset)
            : AccessibleDocumentLocation.Body(_caret.Block, _caret.Offset);
        AccessibleDocumentLocation? anchor = null;
        if (_cellCaret is not null && _cellAnchor is { } cellAnchor && !cellAnchor.Equals(_cellCaret.Value))
        {
            anchor = AccessibleDocumentLocation.TableCell(
                cellAnchor.TableBlock,
                cellAnchor.Row,
                cellAnchor.Col,
                cellAnchor.ParaIdx,
                cellAnchor.Offset);
        }
        else if (_cellCaret is null && _selectionAnchor is { } bodyAnchor && !bodyAnchor.Equals(_caret))
        {
            anchor = AccessibleDocumentLocation.Body(bodyAnchor.Block, bodyAnchor.Offset);
        }
        return AccessibleDocumentSnapshotPlanner.Build(_doc, caret, anchor);
    }

    internal DocumentAccessibilityTree AutomationSemanticTree() =>
        DocumentAccessibilityNodePlanner.Build(_doc);

    internal Rect AutomationNodeBounds(DocumentAccessibilityNode node)
    {
        if (_laidOutWidth < 0)
            Relayout(FallbackWidth);
        var local = AutomationNodeBoundsLocal(node);
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null || local.Width <= 0 || local.Height <= 0)
            return local;
        var topLeft = this.TranslatePoint(local.TopLeft, topLevel);
        var bottomRight = this.TranslatePoint(local.BottomRight, topLevel);
        return topLeft is not null && bottomRight is not null
            ? new Rect(topLeft.Value, bottomRight.Value)
            : local;
    }

    internal bool AutomationInvokeNode(DocumentAccessibilityNode node)
    {
        if (node.Kind != DocumentAccessibilityNodeKind.Hyperlink
            || string.IsNullOrWhiteSpace(node.HyperlinkTarget))
            return false;
        if (node.IsInternalHyperlink)
            return GoToBookmark(node.HyperlinkTarget);
        HyperlinkActivated?.Invoke(node.HyperlinkTarget);
        return true;
    }

    internal void AutomationFocusNode(DocumentAccessibilityNode node)
    {
        if (node.StoryKind == DocumentAccessibilityStoryKind.Body && node.TablePath is { Count: > 0 })
        {
            var target = AutomationNestedParagraphNode(node);
            if (target is not null && AutomationNestedParagraph(target) is { } paragraph)
            {
                // Drawing nodes carry a run index rather than a text start. Nested
                // caret stops use authored text offsets (inline images have no text).
                var offset = IsAutomationDrawingNode(target.Kind) && !target.IsFloatingObject
                    ? NestedAutomationRunOffset(paragraph, target.RunIndex)
                    : Math.Max(0, target.TextStart);
                var stop = _nestedCaretStops.Where(item => item.Block == target.BlockIndex
                        && ReferenceEquals(item.Paragraph, paragraph))
                    .OrderBy(item => Math.Abs(item.Offset - offset)).FirstOrDefault();
                if (stop is not null)
                {
                    Focus();
                    _nestedCaret = stop;
                    _nestedAnchor = stop.Offset;
                    _nestedAnchorParagraph = null;
                    _nestedBlockAnchor = null;
                    _nestedPendingFormat = null;
                    _cellCaret = null;
                    _cellAnchor = null;
                    _hfCaret = null;
                    ClearCellBlockSelection();
                    InvalidateVisual();
                    CaretMoved?.Invoke();
                    ScrollToCaretRequested?.Invoke();
                }
            }
            return;
        }
        if (node.StoryKind != DocumentAccessibilityStoryKind.Body
            && AutomationHeaderFooterContext(node) is { } storyContext)
        {
            var paragraph = storyContext.Paragraph ?? storyContext.Story.Paragraphs.FirstOrDefault();
            var paragraphIndex = paragraph is null ? 0 : storyContext.Story.Paragraphs.IndexOf(paragraph);
            if (paragraphIndex < 0)
                paragraphIndex = 0;
            Focus();
            PlaceCaretInHeaderFooter(
                MakeHfTarget(storyContext.Store, storyContext.Slot, paragraphIndex),
                Math.Max(0, node.TextStart));
            ScrollToCaretRequested?.Invoke();
            return;
        }

        if (IsAutomationDrawingNode(node.Kind))
        {
            Focus();
            if (node.IsFloatingObject && node.ObjectPath is { Count: > 0 } objectPath
                && TryGetFloatingGroupChildGeometry(node.BlockIndex, node.RunIndex, objectPath, out var child))
            {
                SelectFloatingGroupChildCore(new FloatingGroupChildSelection(
                    node.BlockIndex,
                    node.RunIndex,
                    objectPath,
                    child.Child.Kind.ToString(),
                    child.Child.Rect));
            }
            else if (node.IsFloatingObject)
            {
                SelectFloating(node.BlockIndex, node.RunIndex);
            }
            else
            {
                var offset = AutomationRunStartOffset(node);
                if (node.RowIndex >= 0 && node.ColumnIndex >= 0)
                    PlaceCaretInCell(node.BlockIndex, node.RowIndex, node.ColumnIndex, Math.Max(0, node.ParagraphIndex), offset);
                else
                {
                    _cellCaret = null;
                    _cellAnchor = null;
                    _caret = new DocPosition(node.BlockIndex, offset);
                    _selectionAnchor = _caret;
                    InvalidateVisual();
                    CaretMoved?.Invoke();
                }
            }
            ScrollToCaretRequested?.Invoke();
            return;
        }

        if (node.RowIndex >= 0 && node.ColumnIndex >= 0)
        {
            Focus();
            PlaceCaretInCell(
                node.BlockIndex,
                node.RowIndex,
                node.ColumnIndex,
                Math.Max(0, node.ParagraphIndex),
                node.Kind == DocumentAccessibilityNodeKind.ContentControl
                    ? AutomationTextLayoutRange(node).Start : Math.Max(0, node.TextStart));
        }
        else if (node.BlockIndex >= 0 && node.BlockIndex < _doc.Blocks.Count)
        {
            _cellCaret = null;
            _cellAnchor = null;
            _caret = new DocPosition(node.BlockIndex, node.Kind == DocumentAccessibilityNodeKind.ContentControl
                ? AutomationTextLayoutRange(node).Start : Math.Max(0, node.TextStart));
            _selectionAnchor = _caret;
            Focus();
            InvalidateVisual();
            CaretMoved?.Invoke();
        }
        ScrollToCaretRequested?.Invoke();
    }

    internal bool AutomationNodeHasKeyboardFocus(DocumentAccessibilityNode node)
    {
        if (!IsKeyboardFocusWithin)
            return false;
        if (node.StoryKind == DocumentAccessibilityStoryKind.Body && node.TablePath is { Count: > 0 })
        {
            if (_nestedCaret is not { } caret || caret.Block != node.BlockIndex)
                return false;
            if (AutomationNestedParagraph(node) is { } paragraph)
                return ReferenceEquals(caret.Paragraph, paragraph)
                    && (IsAutomationDrawingNode(node.Kind) && !node.IsFloatingObject
                        ? caret.Offset == NestedAutomationRunOffset(paragraph, node.RunIndex)
                        : !IsAutomationTextRangeNode(node.Kind)
                            || AutomationCaretWithinTextRange(node, caret.Offset));
            return node.SemanticChildren.Any(child => AutomationNodeHasKeyboardFocus(child));
        }
        if (_nestedCaret is not null && node.Kind is DocumentAccessibilityNodeKind.Table
            or DocumentAccessibilityNodeKind.TableRow or DocumentAccessibilityNodeKind.TableCell)
            return node.SemanticChildren.Any(child => AutomationNodeHasKeyboardFocus(child));
        if (node.StoryKind != DocumentAccessibilityStoryKind.Body)
        {
            if (_hfCaret is not { } headerFooterCaret
                || AutomationHeaderFooterContext(node) is not { } storyContext
                || headerFooterCaret.Target.Slot != storyContext.Slot
                || !ReferenceEquals(ResolveHfStore(headerFooterCaret.Target), storyContext.Store))
                return false;
            if (storyContext.Paragraph is null)
                return true;
            if (storyContext.Story.Paragraphs.IndexOf(storyContext.Paragraph) != headerFooterCaret.Target.ParaIdx)
                return false;
            return !IsAutomationTextRangeNode(node.Kind)
                || AutomationCaretWithinTextRange(node, headerFooterCaret.Offset);
        }
        if (IsAutomationDrawingNode(node.Kind) && node.IsFloatingObject)
        {
            if (_selectedFloating is not { } selected
                || selected.BlockIndex != node.BlockIndex
                || selected.RunIndex != node.RunIndex)
                return false;
            return node.ObjectPath is not { Count: > 0 } objectPath
                ? _selectedFloatingGroupChild is null
                : _selectedFloatingGroupChild is { } child && child.ChildPath.SequenceEqual(objectPath);
        }
        if (IsAutomationDrawingNode(node.Kind))
        {
            var objectOffset = AutomationRunStartOffset(node);
            if (node.RowIndex >= 0 && node.ColumnIndex >= 0)
            {
                return _cellCaret is { } objectCaret
                    && objectCaret.TableBlock == node.BlockIndex
                    && objectCaret.Row == node.RowIndex
                    && objectCaret.Col == node.ColumnIndex
                    && objectCaret.ParaIdx == Math.Max(0, node.ParagraphIndex)
                    && objectCaret.Offset == objectOffset;
            }
            return _cellCaret is null && _caret.Block == node.BlockIndex && _caret.Offset == objectOffset;
        }
        if (node.RowIndex >= 0 && node.ColumnIndex >= 0)
        {
            if (_cellCaret is not { } caret
                || caret.TableBlock != node.BlockIndex
                || caret.Row != node.RowIndex
                || caret.Col != node.ColumnIndex
                || (node.ParagraphIndex >= 0 && caret.ParaIdx != node.ParagraphIndex))
                return false;
            return !IsAutomationTextRangeNode(node.Kind)
                || AutomationCaretWithinTextRange(node, caret.Offset);
        }
        if (_cellCaret is not null || _caret.Block != node.BlockIndex)
            return false;
        return !IsAutomationTextRangeNode(node.Kind)
            || AutomationCaretWithinTextRange(node, _caret.Offset);
    }

    /// <summary>
    /// AV-A11Y: ticks/unticks the check-box field a semantic node describes, through the same public
    /// interaction the mouse uses — so the control's lock and the document's protection still decide,
    /// and the change is undoable. Header/footer tables share their paragraphs with the flat story.
    /// </summary>
    internal bool AutomationToggleContentControl(DocumentAccessibilityNode node)
    {
        if (node.Kind != DocumentAccessibilityNodeKind.ContentControl
            || node.ContentControlKind != FreeW.Core.Model.ContentControlKind.CheckBox
            || node.RunIndex < 0)
        {
            return false;
        }

        if (node.IsLegacyFormField)
        {
            if (AutomationValueParagraph(node) is not { } paragraph || node.RunIndex >= paragraph.Runs.Count
                || paragraph.Runs[node.RunIndex].ComplexField is not { FormField: { } legacy } field
                || !LegacyFormFieldInteractionPlanner.CanFill(legacy, RestrictEditingPolicy)
                || ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl)
                || LegacyFormFieldInteractionPlanner.ToggleCheckBox(legacy) is not { } toggled)
                return false;
            MutationBus.Execute(new SetLegacyFormFieldCommand(field, toggled.Text, toggled.Field));
            InvalidateLayoutAndVisual();
            return true;
        }

        if (node.StoryKind != DocumentAccessibilityStoryKind.Body)
        {
            if (AutomationHeaderFooterContext(node) is not { Paragraph: { } paragraph } story
                || node.RunIndex >= paragraph.Runs.Count)
                return false;
            var source = paragraph.Runs[node.RunIndex];
            if (!ContentControlInteractionPlanner.CanEditExistingContentControl(source, RestrictEditingPolicy)
                || ContentControlInteractionPlanner.ToggleCheckBox(source) is not { } updated)
                return false;
            var flatIndex = story.Story.Paragraphs.IndexOf(paragraph);
            if (flatIndex < 0)
                return false;
            var target = MakeHfTarget(story.Store, story.Slot, flatIndex);
            MutationBus.Execute(new ReplaceHeaderFooterContentControlRunSpanCommand(
                target.SectionIndex, target.UseFinalSectionStore,
                HeaderFooterDialogPlanner.CommandSlotIndexFor(target.Slot), target.ParaIdx,
                node.RunIndex, 1, [updated]));
            InvalidateLayoutAndVisual();
            return true;
        }

        if (node.BlockIndex < 0)
            return false;
        if (node.TablePath is { Count: > 0 } path)
        {
            if (node.BlockIndex >= _doc.Blocks.Count || _doc.Blocks[node.BlockIndex] is not Table table)
                return false;
            foreach (var step in path)
            {
                if (step.RowIndex < 0 || step.RowIndex >= table.Rows.Count
                    || step.CellIndex < 0 || step.CellIndex >= table.Rows[step.RowIndex].Cells.Count)
                    return false;
                var cell = table.Rows[step.RowIndex].Cells[step.CellIndex];
                if (step.TableIndex < 0 || step.TableIndex >= cell.NestedTables.Count)
                    return false;
                table = cell.NestedTables[step.TableIndex];
            }
            if (TableGridProjection.At(table, node.RowIndex, node.ColumnIndex) is not { } projected
                || node.ParagraphIndex < 0 || node.ParagraphIndex >= projected.Cell.Paragraphs.Count)
                return false;
            var paragraph = projected.Cell.Paragraphs[node.ParagraphIndex];
            if (node.RunIndex >= paragraph.Runs.Count)
                return false;
            var run = paragraph.Runs[node.RunIndex];
            if (!ContentControlInteractionPlanner.CanEditExistingContentControl(run, RestrictEditingPolicy)
                || ContentControlInteractionPlanner.ToggleCheckBox(run) is not { } updated)
                return false;

            var address = new TableParagraphAddress(node.RowIndex, projected.CellIndex, node.ParagraphIndex);
            for (var index = path.Count - 1; index >= 0; index--)
            {
                var step = path[index];
                address = new TableParagraphAddress(step.RowIndex, step.CellIndex, -1, step.TableIndex, address);
            }
            MutationBus.Execute(new ReplaceNestedContentControlRunSpanCommand(
                node.BlockIndex, address, node.RunIndex, 1, [updated]));
            InvalidateLayoutAndVisual();
            return true;
        }

        return node.RowIndex >= 0 && node.ColumnIndex >= 0 && node.ParagraphIndex >= 0
            ? ApplyContentControlInteraction(
                new ContentControlTarget(
                    node.BlockIndex, node.RunIndex, node.RowIndex, node.ColumnIndex, node.ParagraphIndex),
                ContentControlInteractionPlanner.ToggleCheckBox)
            : ToggleContentControl(node.BlockIndex, node.RunIndex);
    }

    internal bool AutomationNodeIsSelected(DocumentAccessibilityNode node)
    {
        if (!node.IsFloatingObject)
            return false;
        if (node.ObjectPath is { Count: > 0 } objectPath)
        {
            return _selectedFloatingGroupChild is { } child
                && child.BlockIndex == node.BlockIndex
                && child.RunIndex == node.RunIndex
                && child.ChildPath.SequenceEqual(objectPath);
        }
        if (_selectedFloatingGroupChild is { } selectedChild
            && selectedChild.BlockIndex == node.BlockIndex
            && selectedChild.RunIndex == node.RunIndex)
            return false;
        return _selectedFloatingObjects.Any(selected =>
            selected.BlockIndex == node.BlockIndex && selected.RunIndex == node.RunIndex);
    }

    internal void AutomationSelectNode(DocumentAccessibilityNode node, bool addToSelection)
    {
        if (!node.IsFloatingObject)
            return;
        Focus();
        if (node.ObjectPath is { Count: > 0 } objectPath
            && TryGetFloatingGroupChildGeometry(node.BlockIndex, node.RunIndex, objectPath, out var child))
        {
            SelectFloatingGroupChildCore(new FloatingGroupChildSelection(
                node.BlockIndex,
                node.RunIndex,
                objectPath,
                child.Child.Kind.ToString(),
                child.Child.Rect));
            return;
        }
        SelectFloating(node.BlockIndex, node.RunIndex, addToSelection);
    }

    internal void AutomationRemoveNodeFromSelection(DocumentAccessibilityNode node)
    {
        if (AutomationNodeIsSelected(node))
            SelectFloating(node.BlockIndex, node.RunIndex, addToMultiSelect: true);
    }

    private static int NestedAutomationRunOffset(Paragraph paragraph, int runIndex)
    {
        if (runIndex < 0 || runIndex >= paragraph.Runs.Count)
            return -1;
        var offset = 0;
        for (var index = 0; index < runIndex; index++)
            offset += paragraph.Runs[index].Text.Length;
        return offset;
    }

    private int AutomationRunStartOffset(DocumentAccessibilityNode node)
    {
        if (AutomationNodeParagraph(node) is not { } paragraph)
            return 0;
        var offset = 0;
        for (var index = 0; index < Math.Min(node.RunIndex, paragraph.Runs.Count); index++)
            offset += AutomationRunLayoutLength(paragraph.Runs[index]);
        return offset;
    }

    private static bool IsAutomationDrawingNode(DocumentAccessibilityNodeKind kind) =>
        kind is DocumentAccessibilityNodeKind.Image
            or DocumentAccessibilityNodeKind.Shape
            or DocumentAccessibilityNodeKind.Chart
            or DocumentAccessibilityNodeKind.WordArt
            or DocumentAccessibilityNodeKind.SmartArt
            or DocumentAccessibilityNodeKind.DrawingGroup
            or DocumentAccessibilityNodeKind.EmbeddedObject;

    private Rect AutomationNodeBoundsLocal(DocumentAccessibilityNode node)
    {
        if (ShapeAutomationTarget(node) is { } shapeText)
        {
            var paragraph = shapeText.Shape.TextParagraphs[shapeText.Paragraph];
            var stops = _shapeTextCaretStops.Where(stop => stop.BlockIndex == shapeText.Block
                && stop.RunIndex == shapeText.Run && stop.TextParagraphIndex == shapeText.Paragraph
                && ShapeChildPathsEqual(stop.ChildPath, shapeText.Path)
                && stop.TextRunIndex >= 0 && stop.TextRunIndex < paragraph.Runs.Count)
                .Where(stop =>
                {
                    var offset = paragraph.Runs.Take(stop.TextRunIndex).Sum(run => run.Text.Length) + stop.Offset;
                    return offset >= shapeText.Start && offset <= shapeText.End;
                });
            var lines = new List<Rect>();
            foreach (var line in stops.GroupBy(stop => stop.LineIndex))
            {
                var first = line.First();
                var left = line.Min(stop => stop.X);
                var right = line.Max(stop => stop.X);
                var top = line.Min(stop => stop.Y);
                var bottom = line.Max(stop => stop.Y + stop.Height);
                var angle = first.RotationRadians;
                var cx = first.RotationCenterX;
                var cy = first.RotationCenterY;
                Point Rotate(double x, double y) => new(cx + (x - cx) * Math.Cos(angle) - (y - cy) * Math.Sin(angle),
                    cy + (x - cx) * Math.Sin(angle) + (y - cy) * Math.Cos(angle));
                var corners = new[] { Rotate(left, top), Rotate(right, top), Rotate(left, bottom), Rotate(right, bottom) };
                lines.Add(new Rect(new Point(corners.Min(p => p.X), corners.Min(p => p.Y)),
                    new Point(corners.Max(p => p.X), corners.Max(p => p.Y))));
            }
            return UnionRectangles(lines);
        }
        if (node.StoryKind == DocumentAccessibilityStoryKind.Body && node.TablePath is { Count: > 0 })
            return AutomationNestedBounds(node);
        var rectangles = new List<Rect>();
        if (node.StoryKind != DocumentAccessibilityStoryKind.Body
            && node.Kind == DocumentAccessibilityNodeKind.ContentControl
            && AutomationHeaderFooterContext(node) is { Paragraph: not null } controlContext
            && node.RunIndex >= 0 && node.RunIndex < controlContext.Paragraph.Runs.Count)
        {
            var run = controlContext.Paragraph.Runs[node.RunIndex];
            var paragraphIndex = controlContext.Story.Paragraphs.IndexOf(controlContext.Paragraph);
            foreach (var item in _headerFooterItems.Where(item => item.OwnerTarget is { } target
                         && target.Slot == controlContext.Slot && target.ParaIdx == paragraphIndex
                         && ReferenceEquals(ResolveHfStore(target), controlContext.Store)
                         && item.ModelStartOffset >= node.TextStart
                         && item.ModelStartOffset < node.TextStart + Math.Max(1, node.TextLength)
                         && (run.Control is not null && ReferenceEquals(item.Control, run.Control)
                             || run.ComplexField is not null && ReferenceEquals(item.LegacyField, run.ComplexField))))
            {
                var width = string.IsNullOrEmpty(item.Text) ? 0
                    : BuildForLayout(item.Text, item.Fmt).WidthIncludingTrailingWhitespace;
                if (width > 0)
                    rectangles.Add(new Rect(item.X + AlignmentOffset(item.Alignment, item.AvailableWidth, width, isLast: true),
                        item.Y, width, Math.Max(1, item.LineHeight)));
            }
            // Header text-run children currently cover their entire paragraph. The rendered
            // control segments give this field's own bounds without that wider union.
            if (rectangles.Count > 0) return UnionRectangles(rectangles);
        }
        if (node.StoryKind != DocumentAccessibilityStoryKind.Body
            && node.Kind is DocumentAccessibilityNodeKind.Paragraph
                or DocumentAccessibilityNodeKind.Heading
                or DocumentAccessibilityNodeKind.TextRun
                or DocumentAccessibilityNodeKind.Hyperlink
            && AutomationHeaderFooterContext(node) is { Paragraph: not null } storyContext)
        {
            var paragraphIndex = storyContext.Story.Paragraphs.IndexOf(storyContext.Paragraph);
            rectangles.AddRange(_headerFooterItems
                .Where(item => item.Target is { } target
                    && target.Slot == storyContext.Slot
                    && target.ParaIdx == paragraphIndex
                    && ReferenceEquals(ResolveHfStore(target), storyContext.Store))
                .Select(item => new Rect(
                    item.X,
                    item.Y,
                    Math.Max(1, item.Width > 0 ? item.Width : item.AvailableWidth),
                    Math.Max(1, item.Height > 0 ? item.Height : item.LineHeight))));
        }
        if (node.StoryKind != DocumentAccessibilityStoryKind.Body
            && node.Kind == DocumentAccessibilityNodeKind.EmbeddedObject
            && AutomationHeaderFooterContext(node) is { Paragraph: not null } embeddedContext)
        {
            var paragraphIndex = embeddedContext.Story.Paragraphs.IndexOf(embeddedContext.Paragraph);
            rectangles.AddRange(_headerFooterItems
                .Where(item => item.OwnerTarget is { } target
                    && target.Slot == embeddedContext.Slot
                    && target.ParaIdx == paragraphIndex
                    && ReferenceEquals(ResolveHfStore(target), embeddedContext.Store)
                    && item.EmbeddedObject is not null
                    && item.RunIndex == node.RunIndex)
                .Select(item => new Rect(item.X, item.Y, Math.Max(1, item.Width), Math.Max(1, item.Height))));
        }
        if (node.ObjectPath is { Count: > 0 } objectPath
            && TryGetFloatingGroupChildGeometry(node.BlockIndex, node.RunIndex, objectPath, out var groupChild))
            rectangles.Add(AutomationFloatingGroupChildBounds(groupChild));

        switch (node.Kind)
        {
            case DocumentAccessibilityNodeKind.Table:
                rectangles.AddRange(_cellHits.Where(hit => hit.Block == node.BlockIndex).Select(hit => hit.Rect));
                break;
            case DocumentAccessibilityNodeKind.TableRow:
                rectangles.AddRange(_cellHits.Where(hit => hit.Block == node.BlockIndex && hit.Row == node.RowIndex).Select(hit => hit.Rect));
                break;
            case DocumentAccessibilityNodeKind.TableCell:
                rectangles.AddRange(_cellHits.Where(hit => hit.Block == node.BlockIndex && hit.Row == node.RowIndex && hit.Col == node.ColumnIndex).Select(hit => hit.Rect));
                break;
            case DocumentAccessibilityNodeKind.Image:
                if (node.ObjectPath is not { Count: > 0 })
                {
                    var imageModel = AutomationNodeImage(node);
                    rectangles.AddRange(_images
                        .Where(image => image.BlockIndex == node.BlockIndex
                            && (imageModel is null || ReferenceEquals(image.Model, imageModel)))
                        .Select(image => RotateAutomationBounds(image.Rect, image.Model.RotationAngle)));
                    rectangles.AddRange(_floatingImages
                        .Where(image => image.BlockIndex == node.BlockIndex
                            && image.RunIndex == node.RunIndex
                            && (imageModel is null || ReferenceEquals(image.Model, imageModel)))
                        .Select(image => RotateAutomationBounds(image.Rect, image.Model.RotationAngle)));
                }
                break;
            case DocumentAccessibilityNodeKind.Shape:
                if (node.ObjectPath is not { Count: > 0 })
                {
                    rectangles.AddRange(_inlineShapes
                        .Where(item => item.BlockIndex == node.BlockIndex && item.RunIndex == node.RunIndex)
                        .Select(item => RotateAutomationBounds(item.Rect, item.RotationAngle)));
                    rectangles.AddRange(_floatingShapes
                        .Where(item => item.BlockIndex == node.BlockIndex && item.RunIndex == node.RunIndex)
                        .Select(item => RotateAutomationBounds(item.Rect, item.RotationAngle)));
                }
                break;
            case DocumentAccessibilityNodeKind.Chart:
                if (node.ObjectPath is not { Count: > 0 })
                {
                    rectangles.AddRange(_inlineCharts.Where(item => item.BlockIndex == node.BlockIndex && item.RunIndex == node.RunIndex)
                        .Select(item => RotateAutomationBounds(item.Rect, item.Model?.RotationAngle ?? 0)));
                    rectangles.AddRange(_floatingCharts.Where(item => item.BlockIndex == node.BlockIndex && item.RunIndex == node.RunIndex)
                        .Select(item => RotateAutomationBounds(item.Rect, item.Model?.RotationAngle ?? 0)));
                }
                break;
            case DocumentAccessibilityNodeKind.WordArt:
                if (node.ObjectPath is not { Count: > 0 })
                {
                    rectangles.AddRange(_inlineWordArts
                        .Where(item => item.BlockIndex == node.BlockIndex && item.RunIndex == node.RunIndex)
                        .Select(item => RotateAutomationBounds(item.Rect, item.RotationAngle)));
                    rectangles.AddRange(_floatingWordArts
                        .Where(item => item.BlockIndex == node.BlockIndex && item.RunIndex == node.RunIndex)
                        .Select(item => RotateAutomationBounds(item.Rect, item.RotationAngle)));
                }
                break;
            case DocumentAccessibilityNodeKind.SmartArt:
                if (node.ObjectPath is not { Count: > 0 })
                {
                    rectangles.AddRange(_inlineSmartArts.Where(item => item.BlockIndex == node.BlockIndex && item.RunIndex == node.RunIndex)
                        .Select(item => RotateAutomationBounds(item.Rect, item.Model?.RotationAngle ?? 0)));
                    rectangles.AddRange(_floatingSmartArts.Where(item => item.BlockIndex == node.BlockIndex && item.RunIndex == node.RunIndex)
                        .Select(item => RotateAutomationBounds(item.Rect, item.Model?.RotationAngle ?? 0)));
                }
                break;
            case DocumentAccessibilityNodeKind.DrawingGroup:
                if (node.ObjectPath is not { Count: > 0 })
                    rectangles.AddRange(_floatingGroups
                        .Where(item => item.BlockIndex == node.BlockIndex && item.RunIndex == node.RunIndex)
                        .Select(item => RotateAutomationBounds(item.Rect, item.RotationAngle)));
                break;
            case DocumentAccessibilityNodeKind.EmbeddedObject:
                rectangles.AddRange(_inlineEmbeddedObjects
                    .Where(item => item.BlockIndex == node.BlockIndex
                        && item.RunIndex == node.RunIndex
                        && item.CellRow == node.RowIndex
                        && item.CellColumn == node.ColumnIndex
                        && item.CellParagraphIndex == node.ParagraphIndex)
                    .Select(item => item.Rect));
                break;
            case DocumentAccessibilityNodeKind.Paragraph:
            case DocumentAccessibilityNodeKind.Heading:
            case DocumentAccessibilityNodeKind.TextRun:
            case DocumentAccessibilityNodeKind.Hyperlink:
            case DocumentAccessibilityNodeKind.ContentControl:
                if (node.StoryKind == DocumentAccessibilityStoryKind.Body)
                {
                    rectangles.AddRange(_placed
                        .Where(placed => AutomationPlacedCharBelongsToNode(placed, node))
                        .Select(placed => RotateCellTextRect(
                            new Rect(placed.X, placed.Y, Math.Max(1, placed.W), Math.Max(1, placed.LineHeight)),
                            placed)));
                }
                break;
        }

        // Drawing bounds describe the object frame, not overflowing text or descendants.
        if (rectangles.Count > 0 && node.Kind is DocumentAccessibilityNodeKind.Shape
            or DocumentAccessibilityNodeKind.DrawingGroup or DocumentAccessibilityNodeKind.Image
            or DocumentAccessibilityNodeKind.Chart or DocumentAccessibilityNodeKind.WordArt or DocumentAccessibilityNodeKind.SmartArt)
            return UnionRectangles(rectangles);

        foreach (var child in node.SemanticChildren)
        {
            var childBounds = AutomationNodeBoundsLocal(child);
            if (childBounds.Width > 0 && childBounds.Height > 0)
                rectangles.Add(childBounds);
        }
        return UnionRectangles(rectangles);
    }

    private static Rect RotateAutomationBounds(Rect rect, double angleDegrees)
    {
        var radians = angleDegrees * Math.PI / 180.0;
        if (!double.IsFinite(radians) || Math.Abs(Math.Sin(radians)) < 1e-10)
            return rect;

        var center = rect.Center;
        var sin = Math.Sin(radians);
        var cos = Math.Cos(radians);
        Point Rotate(Point point)
        {
            var x = point.X - center.X;
            var y = point.Y - center.Y;
            return new Point(center.X + x * cos - y * sin, center.Y + x * sin + y * cos);
        }

        var corners = new[]
        {
            Rotate(rect.TopLeft), Rotate(rect.TopRight), Rotate(rect.BottomLeft), Rotate(rect.BottomRight)
        };
        var left = corners.Min(point => point.X);
        var top = corners.Min(point => point.Y);
        var right = corners.Max(point => point.X);
        var bottom = corners.Max(point => point.Y);
        return new Rect(left, top, right - left, bottom - top);
    }

    private static Rect AutomationFloatingGroupChildBounds(FloatingGroupChildGeometry geometry)
    {
        var child = geometry.Child;
        var rect = child.Rect;
        var plannerRect = ToPlannerRect(rect);
        var points = new[] { rect.TopLeft, rect.TopRight, rect.BottomRight, rect.BottomLeft }
            .Select(point => DocumentViewLayoutPlanner.TransformPointThroughGroupChain(
                ToPlannerPoint(point),
                plannerRect,
                child.RotationAngle,
                child.FlipH,
                child.FlipV,
                geometry.ParentTransforms))
            .ToArray();
        var left = points.Min(point => point.XDip);
        var top = points.Min(point => point.YDip);
        var right = points.Max(point => point.XDip);
        var bottom = points.Max(point => point.YDip);
        return new Rect(left, top, right - left, bottom - top);
    }

    private Paragraph? AutomationNestedParagraph(DocumentAccessibilityNode node)
    {
        if (node.TablePath is not { Count: > 0 } path || node.ParagraphIndex < 0
            || node.BlockIndex < 0 || node.BlockIndex >= _doc.Blocks.Count || _doc.Blocks[node.BlockIndex] is not Table table)
            return null;
        foreach (var step in path)
        {
            if (step.RowIndex < 0 || step.RowIndex >= table.Rows.Count || step.CellIndex < 0
                || step.CellIndex >= table.Rows[step.RowIndex].Cells.Count)
                return null;
            var cell = table.Rows[step.RowIndex].Cells[step.CellIndex];
            if (step.TableIndex < 0 || step.TableIndex >= cell.NestedTables.Count)
                return null;
            table = cell.NestedTables[step.TableIndex];
        }
        if (TableGridProjection.At(table, node.RowIndex, node.ColumnIndex) is not { } projected
            || node.ParagraphIndex >= projected.Cell.Paragraphs.Count)
            return null;
        return projected.Cell.Paragraphs[node.ParagraphIndex];
    }

    private static DocumentAccessibilityNode? AutomationNestedParagraphNode(DocumentAccessibilityNode node)
    {
        if (node.ParagraphIndex >= 0)
            return node;
        foreach (var child in node.SemanticChildren)
            if (AutomationNestedParagraphNode(child) is { } paragraph)
                return paragraph;
        return null;
    }

    private Rect AutomationNestedBounds(DocumentAccessibilityNode node)
    {
        var path = node.TablePath!;
        bool SamePath(IReadOnlyList<NestedCellStep> candidate) => candidate.Count == path.Count
            && candidate.Select((step, index) => step.Row == path[index].RowIndex
                && step.Cell == path[index].CellIndex && step.TableIndex == path[index].TableIndex).All(match => match);
        if (node.Kind is DocumentAccessibilityNodeKind.Table or DocumentAccessibilityNodeKind.TableRow or DocumentAccessibilityNodeKind.TableCell)
            return UnionRectangles(_nestedAutomationCells.Where(cell => cell.Block == node.BlockIndex && SamePath(cell.Path)
                    && (node.RowIndex < 0 || cell.Row == node.RowIndex)
                    && (node.ColumnIndex < 0 || cell.Column == node.ColumnIndex))
                .Select(cell => cell.Bounds).ToList());
        var rectangles = new List<Rect>();
        if (node.Kind is DocumentAccessibilityNodeKind.Paragraph or DocumentAccessibilityNodeKind.Heading
                or DocumentAccessibilityNodeKind.TextRun or DocumentAccessibilityNodeKind.Hyperlink
                or DocumentAccessibilityNodeKind.ContentControl && AutomationNestedParagraph(node) is { } paragraph)
        {
            var start = node.TextStart;
            var end = start + node.TextLength;
            rectangles.AddRange(_nestedAutomationText.Where(text => ReferenceEquals(text.Paragraph, paragraph)
                    && (start < 0 || text.Start < end && text.Start + text.Length > start))
                .Select(text => text.Bounds));
        }
        foreach (var child in node.SemanticChildren)
        {
            var bounds = AutomationNodeBoundsLocal(child);
            if (bounds.Width > 0 && bounds.Height > 0) rectangles.Add(bounds);
        }
        return UnionRectangles(rectangles);
    }

    private bool AutomationPlacedCharBelongsToNode(PlacedChar placed, DocumentAccessibilityNode node)
    {
        if (placed.Block != node.BlockIndex || placed.Sentinel)
            return false;
        if (node.RowIndex >= 0)
        {
            if (!placed.IsCell
                || placed.CellRow != node.RowIndex
                || placed.CellCol != node.ColumnIndex
                || (node.ParagraphIndex >= 0 && placed.CellParaIdx != node.ParagraphIndex))
                return false;
            if (!IsAutomationTextRangeNode(node.Kind))
                return true;
            var range = AutomationTextLayoutRange(node);
            return placed.CellParaOffset >= range.Start && placed.CellParaOffset < range.Start + range.Length;
        }
        if (placed.IsCell)
            return false;
        if (!IsAutomationTextRangeNode(node.Kind))
            return true;
        var bodyRange = AutomationTextLayoutRange(node);
        return placed.Offset >= bodyRange.Start && placed.Offset < bodyRange.Start + bodyRange.Length;
    }

    private InlineImage? AutomationNodeImage(DocumentAccessibilityNode node) =>
        AutomationNodeParagraph(node) is { } paragraph
        && node.RunIndex >= 0
        && node.RunIndex < paragraph.Runs.Count
            ? paragraph.Runs[node.RunIndex].Image
            : null;

    private static bool IsAutomationTextRangeNode(DocumentAccessibilityNodeKind kind) =>
        kind is DocumentAccessibilityNodeKind.TextRun or DocumentAccessibilityNodeKind.Hyperlink
            or DocumentAccessibilityNodeKind.ContentControl;

    private bool AutomationCaretWithinTextRange(DocumentAccessibilityNode node, int offset)
    {
        var (start, length) = node.StoryKind != DocumentAccessibilityStoryKind.Body
            && node.Kind == DocumentAccessibilityNodeKind.ContentControl
            ? (Math.Max(0, node.TextStart), Math.Max(0, node.TextLength))
            : AutomationTextLayoutRange(node);
        return length == 0
            ? offset == start
            : offset >= start && offset < start + length;
    }

    private (int Start, int Length) AutomationTextLayoutRange(DocumentAccessibilityNode node)
    {
        if (node.Kind == DocumentAccessibilityNodeKind.TextRun)
            return (Math.Max(0, node.TextStart), Math.Max(0, node.TextLength));
        if (AutomationValueParagraph(node) is not { } paragraph)
            return (Math.Max(0, node.TextStart), Math.Max(0, node.TextLength));
        var start = 0;
        for (var index = 0; index < Math.Min(node.RunIndex, paragraph.Runs.Count); index++)
            start += AutomationRunLayoutLength(paragraph.Runs[index]);
        var length = 0;
        if (node.Kind == DocumentAccessibilityNodeKind.ContentControl)
        {
            if (node.RunIndex < 0 || node.RunIndex >= paragraph.Runs.Count)
                return (start, 0);
            var first = paragraph.Runs[node.RunIndex];
            if (first.Control is null)
                return (start, AutomationRunLayoutLength(first)); // legacy form field
            for (var index = node.RunIndex; index < paragraph.Runs.Count
                 && ReferenceEquals(paragraph.Runs[index].Control, first.Control); index++)
                length += AutomationRunLayoutLength(paragraph.Runs[index]);
            return (start, length);
        }
        for (var index = Math.Max(0, node.RunIndex); index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            var hasTarget = node.IsInternalHyperlink
                ? run.HyperlinkUrl is null && string.Equals(run.HyperlinkAnchor, node.HyperlinkTarget, StringComparison.Ordinal)
                : run.HyperlinkAnchor is null && string.Equals(run.HyperlinkUrl, node.HyperlinkTarget, StringComparison.Ordinal);
            var expectedTooltip = string.Equals(node.HelpText, node.HyperlinkTarget, StringComparison.Ordinal)
                ? null
                : node.HelpText;
            if (!hasTarget || !string.Equals(run.HyperlinkTooltip, expectedTooltip, StringComparison.Ordinal))
                break;
            length += AutomationRunLayoutLength(run);
        }
        return (start, length);
    }

    private Paragraph? AutomationNodeParagraph(DocumentAccessibilityNode node)
    {
        if (node.StoryKind != DocumentAccessibilityStoryKind.Body)
            return AutomationHeaderFooterContext(node)?.Paragraph;
        if (node.BlockIndex < 0 || node.BlockIndex >= _doc.Blocks.Count)
            return null;
        if (node.RowIndex < 0)
            return _doc.Blocks[node.BlockIndex] as Paragraph;
        var cell = GetCellModel(node.BlockIndex, node.RowIndex, node.ColumnIndex);
        return cell is not null && node.ParagraphIndex >= 0 && node.ParagraphIndex < cell.Paragraphs.Count
            ? cell.Paragraphs[node.ParagraphIndex]
            : null;
    }

    private (SectionHeadersFooters Store, HeaderFooterSlotKind Slot, HeaderFooter Story, Paragraph? Paragraph)?
        AutomationHeaderFooterContext(DocumentAccessibilityNode node)
    {
        if (node.StoryKind == DocumentAccessibilityStoryKind.Body)
            return null;
        var sections = _doc.Sections;
        if (node.SectionIndex < 0 || node.SectionIndex >= sections.Count)
            return null;
        var store = sections[node.SectionIndex].HeadersFooters;
        var slot = node.StoryKind switch
        {
            DocumentAccessibilityStoryKind.Header => HeaderFooterSlotKind.Header,
            DocumentAccessibilityStoryKind.Footer => HeaderFooterSlotKind.Footer,
            DocumentAccessibilityStoryKind.EvenHeader => HeaderFooterSlotKind.EvenHeader,
            DocumentAccessibilityStoryKind.EvenFooter => HeaderFooterSlotKind.EvenFooter,
            DocumentAccessibilityStoryKind.FirstHeader => HeaderFooterSlotKind.FirstHeader,
            DocumentAccessibilityStoryKind.FirstFooter => HeaderFooterSlotKind.FirstFooter,
            _ => throw new ArgumentOutOfRangeException(nameof(node), node.StoryKind, null)
        };
        var story = HeaderFooterDialogPlanner.GetSlot(store, slot);
        if (story is null)
            return null;

        Paragraph? paragraph = null;
        if (node.RowIndex >= 0 && story.Table is { } table)
        {
            var cell = GetCellModelGridCol(table, node.RowIndex, node.ColumnIndex);
            if (cell is not null && node.ParagraphIndex >= 0 && node.ParagraphIndex < cell.Paragraphs.Count)
                paragraph = cell.Paragraphs[node.ParagraphIndex];
        }
        else if (node.ParagraphIndex >= 0 && node.ParagraphIndex < story.Paragraphs.Count)
        {
            paragraph = story.Paragraphs[node.ParagraphIndex];
        }
        return (store, slot, story, paragraph);
    }

    private static int AutomationRunLayoutLength(Run run)
    {
        if (IsFloatingDrawingRun(run))
            return 0;
        if (run.Image is not null
            || run.Shape is not null
            || run.Chart is not null
            || run.WordArt is not null
            || run.SmartArt is not null
            || run.EmbeddedObject is not null)
            return 1;
        return run.Text.Length;
    }

    private static string StoryName(HeaderFooterSlotKind slot) => slot switch
    {
        HeaderFooterSlotKind.Header => "default header",
        HeaderFooterSlotKind.Footer => "default footer",
        HeaderFooterSlotKind.EvenHeader => "even-page header",
        HeaderFooterSlotKind.EvenFooter => "even-page footer",
        HeaderFooterSlotKind.FirstHeader => "first-page header",
        HeaderFooterSlotKind.FirstFooter => "first-page footer",
        _ => "header or footer"
    };

    private static Rect UnionRectangles(IReadOnlyList<Rect> rectangles)
    {
        if (rectangles.Count == 0)
            return default;
        var left = rectangles.Min(rect => rect.Left);
        var top = rectangles.Min(rect => rect.Top);
        var right = rectangles.Max(rect => rect.Right);
        var bottom = rectangles.Max(rect => rect.Bottom);
        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }
}
