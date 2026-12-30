using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record TableDocumentEdgeSelection(
        int Block, Paragraph Paragraph, int Offset, bool ToEnd, DocPosition Anchor,
        string Text, IReadOnlyDictionary<Paragraph, int> ParagraphStarts, int Start, int End,
        int? FocusIndex = null, double? PreferredX = null, Rect? VisualCaret = null, bool PageSelection = false);

    private TableDocumentEdgeSelection? _tableDocumentEdgeSelection;

    private TableDocumentEdgeSelection? ActiveTableDocumentEdgeSelection =>
        _tableDocumentEdgeSelection is { } selection && _cellCaret is null && _nestedCaret is null
            && _hfCaret is null && _shapeCaret is null && _selectionAnchor == selection.Anchor
            && _doc.Blocks.Count > 0
            && _caret == (selection.ToEnd
                ? new DocPosition(_doc.Blocks.Count - 1, _doc.Blocks[^1] is Table ? 1 : BlockLength(_doc.Blocks.Count - 1))
                : new DocPosition(0, 0))
            && NormalizedSelection() is not null ? selection : null;

    // The body editor represents a table as a single block. Keep the actual
    // text endpoint while extending back from the document edge into that block.
    private bool ExtendTableDocumentEdgeHorizontally(Key key, bool byWord)
    {
        if (ActiveTableDocumentEdgeSelection is not { } edge
            || key is not (Key.Left or Key.Right)
            || !edge.ParagraphStarts.TryGetValue(edge.Paragraph, out var start))
            return false;

        var anchor = start + edge.Offset;
        var focus = edge.FocusIndex ?? (edge.ToEnd ? edge.End : edge.Start);
        var forward = key == Key.Right;
        var next = byWord
            ? DocumentTextElements.WordBoundary(edge.Text, focus, forward)
            : forward ? DocumentTextElements.Next(edge.Text, focus)
                : DocumentTextElements.Previous(edge.Text, focus);
        next = Math.Clamp(next, 0, edge.Text.Length);
        SetProjectedEdgeFocus(edge, anchor, next);
        return true;
    }

    private void SetProjectedEdgeFocus(TableDocumentEdgeSelection edge, int anchor, int next,
        double? preferredX = null, Rect? visualCaret = null)
    {
        if (next == anchor)
        {
            CollapseTableDocumentEdgeSelection(anchor == edge.End);
            return;
        }

        _tableDocumentEdgeSelection = edge with
        {
            Start = Math.Min(anchor, next),
            End = Math.Max(anchor, next),
            FocusIndex = next,
            PreferredX = preferredX,
            VisualCaret = visualCaret
        };
        InvalidateVisual();
        CaretMoved?.Invoke();
        ScrollToCaretRequested?.Invoke();
    }

    // Use the rendered caret stops for vertical movement, retaining the original
    // horizontal coordinate across short lines. Do not treat a table block as
    // a single caret position.
    private bool ExtendTableDocumentEdgeVertically(bool down)
    {
        if (ActiveTableDocumentEdgeSelection is not { } edge
            || !edge.ParagraphStarts.TryGetValue(edge.Paragraph, out var anchorStart)
            || !TryProjectedEdgeCaretRect(edge, out var current))
            return false;

        var x = edge.PreferredX ?? current.X;
        var center = current.Y + current.Height / 2;
        var candidates = ProjectedEdgeCaretStops(edge)
            .Where(stop => down
                ? stop.Rect.Y + stop.Rect.Height / 2 > center + Math.Max(2, Math.Min(current.Height, stop.Rect.Height) * 0.45)
                : stop.Rect.Y + stop.Rect.Height / 2 < center - Math.Max(2, Math.Min(current.Height, stop.Rect.Height) * 0.45))
            .ToArray();
        if (candidates.Length == 0) return true;
        var nearestY = candidates.Min(stop => Math.Abs(stop.Rect.Y + stop.Rect.Height / 2 - center));
        var target = candidates
            .Where(stop => Math.Abs(stop.Rect.Y + stop.Rect.Height / 2 - center) <= nearestY + 1)
            .OrderBy(stop => Math.Abs(stop.Rect.X - x)).First();
        SetProjectedEdgeFocus(edge, anchorStart + edge.Offset, target.Index, x, target.Rect);
        return true;
    }

    // Paragraph navigation uses document order, including paragraphs in cells
    // and nested tables, independent of wrapping or the visual column layout.
    private bool ExtendTableDocumentEdgeByParagraph(bool forward)
    {
        if (ActiveTableDocumentEdgeSelection is not { } edge
            || !edge.ParagraphStarts.TryGetValue(edge.Paragraph, out var anchorStart)) return false;
        var focus = edge.FocusIndex ?? (edge.ToEnd ? edge.End : edge.Start);
        var paragraphs = edge.ParagraphStarts.OrderBy(pair => pair.Value).ToArray();
        var index = Array.FindLastIndex(paragraphs, pair => pair.Value <= focus);
        if (index < 0) return true;
        var current = paragraphs[index];
        int next;
        if (!forward && focus > current.Value)
            next = current.Value;
        else if (forward)
            next = index + 1 < paragraphs.Length ? paragraphs[index + 1].Value : edge.Text.Length;
        else
            next = index > 0 ? paragraphs[index - 1].Value : 0;
        SetProjectedEdgeFocus(edge, anchorStart + edge.Offset, next);
        return true;
    }

    private bool ExtendTableDocumentEdgeToLineEdge(bool toEnd)
    {
        if (ActiveTableDocumentEdgeSelection is not { } edge
            || !edge.ParagraphStarts.TryGetValue(edge.Paragraph, out var anchorStart)
            || !TryProjectedEdgeCaretRect(edge, out var current)) return false;
        var focus = edge.FocusIndex ?? (edge.ToEnd ? edge.End : edge.Start);
        var owner = edge.ParagraphStarts.FirstOrDefault(pair =>
            focus >= pair.Value && focus <= pair.Value + pair.Key.PlainText.Length);
        if (owner.Key is null) return true;
        var end = owner.Value + owner.Key.PlainText.Length;
        var stops = ProjectedEdgeCaretStops(edge)
            .Where(stop => stop.Index >= owner.Value && stop.Index <= end
                && Math.Abs(stop.Rect.Center.Y - current.Center.Y) < Math.Max(2, Math.Min(stop.Rect.Height, current.Height) * 0.4))
            .ToArray();
        if (stops.Length == 0) return true;
        var target = toEnd ? stops.MaxBy(stop => stop.Index) : stops.MinBy(stop => stop.Index);
        SetProjectedEdgeFocus(edge, anchorStart + edge.Offset, target.Index, visualCaret: target.Rect);
        return true;
    }

    private bool ExtendTableDocumentEdgeByPage(bool forward)
    {
        if (ActiveTableDocumentEdgeSelection is not { } edge
            || !edge.ParagraphStarts.TryGetValue(edge.Paragraph, out var anchorStart)
            || !TryProjectedEdgeCaretRect(edge, out var current)) return false;
        var stops = ProjectedEdgeCaretStops(edge).ToArray();
        (int Index, Rect Rect) target;
        if (_viewMode == DocumentViewMode.PrintLayout)
        {
            var page = RenderedPageIndexForPoint(current.X, current.Y);
            var step = forward ? 1 : -1;
            var nextPage = page + step;
            while (nextPage >= 0 && nextPage < _pageCount
                && !stops.Any(stop => RenderedPageIndexForPoint(stop.Rect.X, stop.Rect.Y) == nextPage))
                nextPage += step;
            var pageStops = stops.Where(stop => RenderedPageIndexForPoint(stop.Rect.X, stop.Rect.Y) == nextPage).ToArray();
            if (nextPage < 0 || nextPage >= _pageCount || pageStops.Length == 0)
            {
                SetProjectedEdgeFocus(edge, anchorStart + edge.Offset, forward ? edge.Text.Length : 0);
                return true;
            }
            target = pageStops.MinBy(stop => stop.Index);
        }
        else
        {
            var scroller = this.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault();
            var distance = PageLayout.PageSizeDip(_doc.Page).Height;
            if (scroller is not null && scroller.Viewport.Height > 0
                && scroller.TranslatePoint(new Point(0, 0), this) is { } top
                && scroller.TranslatePoint(new Point(0, scroller.Viewport.Height), this) is { } bottom)
                distance = Math.Abs(bottom.Y - top.Y);
            var y = current.Center.Y + (forward ? distance : -distance);
            var candidates = stops.Where(stop => forward
                ? stop.Rect.Center.Y > current.Center.Y + 2
                : stop.Rect.Center.Y < current.Center.Y - 2).ToArray();
            if (candidates.Length == 0) return true;
            var nearest = candidates.Min(stop => Math.Abs(stop.Rect.Center.Y - y));
            target = candidates.Where(stop => Math.Abs(stop.Rect.Center.Y - y) <= nearest + 1)
                .MinBy(stop => Math.Abs(stop.Rect.X - (edge.PreferredX ?? current.X)));
            if (scroller is not null)
                scroller.Offset += new Vector(0, forward ? scroller.Viewport.Height : -scroller.Viewport.Height);
        }
        SetProjectedEdgeFocus(edge, anchorStart + edge.Offset, target.Index, edge.PreferredX ?? current.X, target.Rect);
        return true;
    }

    private IEnumerable<(int Index, Rect Rect)> ProjectedEdgeCaretStops(TableDocumentEdgeSelection edge)
    {
        var lengths = new Dictionary<Paragraph, int>(ReferenceEqualityComparer.Instance);
        foreach (var stop in _nestedCaretStops)
            if (edge.ParagraphStarts.TryGetValue(stop.Paragraph, out var start)
                && stop.Offset >= 0 && stop.Offset <= stop.Paragraph.PlainText.Length)
                yield return (start + stop.Offset, stop.Caret);

        foreach (var glyph in _placed)
        {
            if (glyph.IsTextElementContinuation) continue;
            var paragraph = glyph.IsCell
                ? GetCellParagraph(glyph.Block, glyph.CellRow, glyph.CellCol, glyph.CellParaIdx)
                : glyph.Block >= 0 && glyph.Block < _doc.Blocks.Count ? _doc.Blocks[glyph.Block] as Paragraph : null;
            if (paragraph is null || !edge.ParagraphStarts.TryGetValue(paragraph, out var start)) continue;
            var offset = glyph.IsCell ? glyph.CellParaOffset : glyph.Offset;
            if (!lengths.TryGetValue(paragraph, out var length))
                lengths[paragraph] = length = paragraph.PlainText.Length;
            // Layout already marks continuation code units within a text element.
            if (offset < 0 || offset > length) continue;
            var rect = new Rect(glyph.CaretX, glyph.Y, 1.5, glyph.LineHeight);
            if (glyph.IsCell) rect = RotateCellTextRect(rect, glyph);
            if (rect.Height > 0) yield return (start + offset, rect);
            if (!glyph.Sentinel && !glyph.ManualBreak)
            {
                var next = offset + (glyph.TextElement?.Length ?? 1);
                if (next <= length)
                {
                    var trailing = new Rect(glyph.IsRightToLeft ? glyph.X : glyph.X + glyph.W,
                        glyph.Y, 1.5, glyph.LineHeight);
                    if (glyph.IsCell) trailing = RotateCellTextRect(trailing, glyph);
                    if (trailing.Height > 0) yield return (start + next, trailing);
                }
            }
        }
    }

    private bool TryProjectedEdgeCaretRect(TableDocumentEdgeSelection edge, out Rect rect)
    {
        if (edge.VisualCaret is { } visual)
        {
            rect = visual;
            return true;
        }
        var focus = edge.FocusIndex ?? (edge.ToEnd ? edge.End : edge.Start);
        foreach (var stop in ProjectedEdgeCaretStops(edge))
        {
            if (stop.Index == focus)
            {
                rect = stop.Rect;
                return true;
            }
        }
        rect = default;
        return false;
    }

    private bool SelectTableCaretToDocumentEdge(bool toEnd, bool notify = true)
    {
        var prior = ActiveTableDocumentEdgeSelection;
        int? block = prior?.Block;
        Paragraph? paragraph = prior?.Paragraph;
        var offset = prior?.Offset ?? 0;
        if (prior is null && _nestedCaret is { } nested)
        {
            // A rectangular selection or a selection across an intervening nested table
            // cannot be represented by one paragraph anchor. Leave it intact.
            if (_nestedBlockAnchor is not null || ResolveNestedTable(nested) is not { } table)
                return true;
            var leaf = NestedLeaf(nested.Address);
            var index = _nestedAnchorParagraph ?? leaf.ParagraphIndex;
            var nestedCell = table.Rows[leaf.RowIndex].Cells[leaf.CellIndex];
            if (index < 0 || index >= nestedCell.Paragraphs.Count)
                return true;
            paragraph = nestedCell.Paragraphs[index];
            var nestedAnchor = nested with
            {
                Address = WithNestedParagraph(nested.Address, index),
                Paragraph = paragraph,
                Offset = _nestedAnchor
            };
            if (!CanSelectNestedParagraphs(nestedAnchor, nested))
                return true;
            block = nested.Block;
            offset = _nestedAnchor;
        }
        else if (prior is null && _cellCaret is { } cell)
        {
            var cellAnchor = _cellAnchor ?? cell;
            if (SelectedCellRange is not null || cellAnchor.TableBlock != cell.TableBlock
                || cellAnchor.Row != cell.Row || cellAnchor.Col != cell.Col)
                return true;
            block = cellAnchor.TableBlock;
            paragraph = GetCellParagraph(cellAnchor.TableBlock, cellAnchor.Row, cellAnchor.Col, cellAnchor.ParaIdx);
            offset = cellAnchor.Offset;
        }
        if (block is null || paragraph is null || _doc.Blocks.Count == 0)
            return false;

        var (text, starts) = prior is null ? ProjectDocumentEdgeText() : (prior.Text, prior.ParagraphStarts);
        if (!starts.TryGetValue(paragraph, out var paragraphStart))
            return false;
        var origin = paragraphStart + Math.Clamp(offset, 0, paragraph.PlainText.Length);
        var anchor = new DocPosition(block.Value, toEnd ? 0 : 1);
        var last = _doc.Blocks.Count - 1;
        _tableDocumentEdgeSelection = new(block.Value, paragraph, offset, toEnd, anchor,
            text, starts, toEnd ? origin : 0, toEnd ? text.Length : origin);
        _cellCaret = null;
        _cellAnchor = null;
        _nestedCaret = null;
        _nestedBlockAnchor = null;
        _nestedAnchorParagraph = null;
        ClearCellBlockSelection();
        _selectionAnchor = anchor;
        _caret = toEnd
            ? new DocPosition(last, _doc.Blocks[last] is Table ? 1 : BlockLength(last))
            : new DocPosition(0, 0);
        if (notify)
        {
            Focus();
            InvalidateVisual();
            CaretMoved?.Invoke();
            ScrollToCaretRequested?.Invoke();
        }
        return true;
    }

    private void CollapseTableDocumentEdgeSelection(bool toEnd)
    {
        if (ActiveTableDocumentEdgeSelection is not { } edge) return;
        _tableDocumentEdgeSelection = null;
        var anchorIndex = edge.ParagraphStarts[edge.Paragraph] + edge.Offset;
        var destination = toEnd ? edge.End : edge.Start;
        if (destination != anchorIndex && PlaceProjectedTableEdgeCaret(edge, destination))
            return;
        if (toEnd == edge.ToEnd)
        {
            _selectionAnchor = _caret;
            InvalidateVisual();
            return;
        }

        if (FindNestedParagraph(edge.Paragraph, edge.Offset) is { } nested)
        {
            MoveCaretToBlock(edge.Block, 0);
            ClearCellBlockSelection();
            _nestedCaret = nested;
            _nestedAnchor = edge.Offset;
            _nestedAnchorParagraph = null;
            _nestedBlockAnchor = null;
        }
        else if (_doc.Blocks[edge.Block] is Table table)
        {
            for (var row = 0; row < table.Rows.Count; row++)
            foreach (var cell in TableGridProjection.ProjectRow(table.Rows[row]))
            {
                var paragraph = cell.Cell.Paragraphs.FindIndex(p => ReferenceEquals(p, edge.Paragraph));
                if (paragraph >= 0)
                {
                    PlaceCaretInCell(edge.Block, row, cell.StartColumn, paragraph, edge.Offset);
                    return;
                }
            }
        }
        CaretMoved?.Invoke();
        InvalidateVisual();
    }

    private bool PlaceProjectedTableEdgeCaret(TableDocumentEdgeSelection edge, int position)
    {
        foreach (var (paragraph, start) in edge.ParagraphStarts)
        {
            var offset = position - start;
            if (offset < 0 || offset > paragraph.PlainText.Length) continue;
            for (var block = 0; block < _doc.Blocks.Count; block++)
            {
                if (ReferenceEquals(_doc.Blocks[block], paragraph))
                {
                    PlacePageNavigationBodyCaret(new DocPosition(block, offset));
                    return true;
                }
                if (_doc.Blocks[block] is not Table table
                    || !TableContentProjection.Paragraphs(table).Any(p => ReferenceEquals(p, paragraph))) continue;
                if (FindNestedParagraph(paragraph, offset) is { } nested)
                {
                    PlacePageNavigationBodyCaret(new DocPosition(block, 0));
                    _nestedCaret = nested;
                    _nestedAnchor = offset;
                    _nestedAnchorParagraph = null;
                    _nestedBlockAnchor = null;
                    return true;
                }
                for (var row = 0; row < table.Rows.Count; row++)
                foreach (var cell in TableGridProjection.ProjectRow(table.Rows[row]))
                {
                    var index = cell.Cell.Paragraphs.FindIndex(p => ReferenceEquals(p, paragraph));
                    if (index < 0) continue;
                    PlaceCaretInCell(block, row, cell.StartColumn, index, offset);
                    return true;
                }
            }
        }
        return false;
    }

    private (string Text, IReadOnlyDictionary<Paragraph, int> Starts) ProjectDocumentEdgeText()
    {
        var text = new StringBuilder();
        var starts = new Dictionary<Paragraph, int>(ReferenceEqualityComparer.Instance);
        void ParagraphText(Paragraph paragraph)
        {
            starts[paragraph] = text.Length;
            text.Append(paragraph.PlainText);
        }
        void TableText(Table table, int depth)
        {
            if (depth >= 32) return;
            for (var r = 0; r < table.Rows.Count; r++)
            {
                if (r > 0) text.Append('\n');
                var firstCell = true;
                foreach (var projected in TableGridProjection.ProjectRow(table.Rows[r]))
                {
                    var cell = projected.Cell;
                    if (cell.VerticalMerge == VerticalMergeState.Continue) continue;
                    if (!firstCell) text.Append('\t');
                    firstCell = false;
                    var nested = cell.NestedTables.Select((item, index) => (
                        Table: item, Offset: index < cell.NestedTableParagraphOffsets.Count
                            ? Math.Clamp(cell.NestedTableParagraphOffsets[index], 0, cell.Paragraphs.Count) : 0))
                        .OrderBy(item => item.Offset).ToArray();
                    var firstPart = true;
                    void Part()
                    {
                        if (!firstPart) text.Append('\n');
                        firstPart = false;
                    }
                    for (var p = 0; p <= cell.Paragraphs.Count; p++)
                    {
                        foreach (var item in nested.Where(item => item.Offset == p))
                        {
                            Part();
                            TableText(item.Table, depth + 1);
                        }
                        if (p < cell.Paragraphs.Count)
                        {
                            Part();
                            ParagraphText(cell.Paragraphs[p]);
                        }
                    }
                }
            }
        }
        for (var i = 0; i < _doc.Blocks.Count; i++)
        {
            if (i > 0) text.Append('\n');
            if (_doc.Blocks[i] is Paragraph paragraph) ParagraphText(paragraph);
            else if (_doc.Blocks[i] is Table table) TableText(table, 0);
        }
        return (text.ToString(), starts);
    }

    private IReadOnlyList<DocumentFormattingTextRange> DocumentEdgeFormattingRanges(TableDocumentEdgeSelection selection)
    {
        var ranges = new List<DocumentFormattingTextRange>();
        for (var blockIndex = 0; blockIndex < _doc.Blocks.Count; blockIndex++)
        {
            var block = _doc.Blocks[blockIndex];
            var paragraphs = block switch
            {
                Paragraph paragraph => new[] { paragraph }.AsEnumerable(),
                Table table => TableContentProjection.Paragraphs(table),
                _ => Enumerable.Empty<Paragraph>()
            };
            foreach (var paragraph in paragraphs)
            {
                if (!selection.ParagraphStarts.TryGetValue(paragraph, out var start)) continue;
                var length = paragraph.PlainText.Length;
                var lo = Math.Clamp(selection.Start - start, 0, length);
                var hi = Math.Clamp(selection.End - start, 0, length);
                var includesMark = start + length < selection.End && start + length >= selection.Start;
                if (hi <= lo && !includesMark) continue;
                ranges.Add(new DocumentFormattingTextRange(paragraph, lo, hi, includesMark,
                    blockIndex != selection.Block ? block as Table : null));
            }
        }
        return ranges;
    }

    private static bool EdgeParagraphCharacterSelected(TableDocumentEdgeSelection selection, Paragraph paragraph, int offset) =>
        selection.ParagraphStarts.TryGetValue(paragraph, out var start)
        && start + offset >= selection.Start && start + offset < selection.End;

    private bool IsDocumentEdgeTableGlyphSelected(PlacedChar glyph, TableDocumentEdgeSelection selection) =>
        GetCellParagraph(glyph.Block, glyph.CellRow, glyph.CellCol, glyph.CellParaIdx) is { } paragraph
        && EdgeParagraphCharacterSelected(selection, paragraph, glyph.CellParaOffset);

    private void DrawDocumentEdgeNestedSelection(DrawingContext context, TableDocumentEdgeSelection selection)
    {
        foreach (var visual in _nestedBidiVisuals)
        {
            foreach (var element in visual.Line.Elements)
            {
                if (EdgeParagraphCharacterSelected(selection, visual.Paragraph, visual.StartOffset + element.Start))
                    context.FillRectangle(SelectionBrush, new Rect(visual.X + element.X, visual.Y, element.Width, visual.Height));
            }
        }
        for (var i = 0; i + 1 < _nestedCaretStops.Count; i++)
        {
            var stop = _nestedCaretStops[i];
            var next = _nestedCaretStops[i + 1];
            if (!stop.Bidi && EdgeParagraphCharacterSelected(selection, stop.Paragraph, stop.Offset)
                && ReferenceEquals(next.Paragraph, stop.Paragraph)
                && next.Offset == DocumentTextElements.Next(stop.Paragraph.PlainText, stop.Offset)
                && next.Caret.Y == stop.Caret.Y)
                context.FillRectangle(SelectionBrush, new Rect(Math.Min(stop.Caret.X, next.Caret.X), stop.Caret.Y,
                    Math.Max(1, Math.Abs(next.Caret.X - stop.Caret.X)), stop.Caret.Height));
        }
    }

    // A projected page selection may end inside any paragraph, including another
    // table. Clone the affected blocks first and apply all changes in one command.
    // Preserve the boundary tables and their cell geometry; fully intervening
    // blocks can be removed after the same protection checks.
    private bool ReplaceProjectedPageSelection(TableDocumentEdgeSelection selection, string replacement)
    {
        if (IsEditingLocked || TrackChangesEnabled || selection.Start >= selection.End)
            return false;

        static Paragraph[] Paragraphs(Block block) => block switch
        {
            Paragraph p => [p],
            Table table => TableContentProjection.Paragraphs(table).ToArray(),
            _ => []
        };

        var blocks = new List<(int Index, Block Block, Paragraph[] Paragraphs, int Start, int End)>();
        for (var index = 0; index < _doc.Blocks.Count; index++)
        {
            var block = _doc.Blocks[index];
            var paragraphs = Paragraphs(block);
            if (paragraphs.Length == 0) continue;
            if (paragraphs.Any(p => !selection.ParagraphStarts.ContainsKey(p))) return false;
            var start = paragraphs.Min(p => selection.ParagraphStarts[p]);
            var end = paragraphs.Max(p => selection.ParagraphStarts[p] + p.PlainText.Length);
            if (end >= selection.Start && start <= selection.End)
                blocks.Add((index, block, paragraphs, start, end));
        }
        if (blocks.Count == 0 || blocks.Where((item, index) => item.Index != blocks[0].Index + index).Any())
            return false;

        var result = new List<Block>();
        Paragraph? insertion = null;
        var insertionBlock = -1;
        var insertionOffset = 0;
        foreach (var item in blocks)
        {
            if (!CanDeleteEdgeBlock(item.Block, 0)
                || item.Block is Paragraph { SectionBreak: not null })
                return false;

            var interior = selection.Start < item.Start && selection.End > item.End;
            if (interior && item.Paragraphs.Any(p => p.SectionBreak is not null
                || p.MarkRevision != RevisionKind.None || p.BookmarkBoundaries.Count != 0
                || p.PermissionBoundaries.Count != 0 || p.Runs.Any(r =>
                    RevisionEditPlanner.RunCarriesNonTextContent(r) || r.Revision != RevisionKind.None
                    || r.IsPageBreak || r.IsColumnBreak || r.FootnoteId is not null || r.EndnoteId is not null)))
                return false;
            var clone = DocumentModelCloner.CloneBlock(item.Block, RevisionClonePolicy.Preserve);
            var copies = Paragraphs(clone);
            if (copies.Length != item.Paragraphs.Length) return false;
            for (var i = 0; i < copies.Length; i++)
            {
                var source = item.Paragraphs[i];
                var copy = copies[i];
                var start = selection.ParagraphStarts[source];
                var length = source.PlainText.Length;
                var lo = Math.Clamp(selection.Start - start, 0, length);
                var hi = Math.Clamp(selection.End - start, 0, length);
                var ownsStart = selection.Start >= start && selection.Start <= start + length;
                if (ownsStart && insertion is null)
                {
                    if (interior) return false;
                    insertion = copy;
                    insertionBlock = item.Index;
                    insertionOffset = lo;
                }
                if (hi <= lo) continue;

                // Boundaries, revisions, fields and other non-text runs require
                // specialized edit policies. Leave the live document untouched.
                if (source.SectionBreak is not null || source.MarkRevision != RevisionKind.None
                    || source.BookmarkBoundaries.Count != 0 || source.PermissionBoundaries.Count != 0
                    || source.Runs.Any(r => r.Revision != RevisionKind.None || r.IsPageBreak || r.IsColumnBreak
                        || r.FootnoteId is not null || r.EndnoteId is not null)
                    || !RevisionEditPlanner.TryReplacePlainTextRange(copy, lo, hi - lo, string.Empty))
                    return false;
            }
            if (!interior && item.Block is Table sourceTable && clone is Table copiedTable
                && !MergeSelectedCellParagraphMarks(sourceTable, copiedTable, selection))
                return false;
            if (!interior) result.Add(clone);
        }
        if (insertion is null || insertionBlock < 0 || result.Count == 0)
            return false;
        if (insertion.Runs.Any(RevisionEditPlanner.RunCarriesNonTextContent)
            || insertion.BookmarkBoundaries.Count != 0 || insertion.PermissionBoundaries.Count != 0)
            return false;

        var first = blocks[0].Index;
        var last = blocks[^1].Index;
        var resultIndex = result.FindIndex(block => Paragraphs(block).Any(p => ReferenceEquals(p, insertion)));
        if (resultIndex < 0) return false;
        var format = RevisionEditPlanner.FormattingAtOffset(insertion, insertionOffset);
        var link = RevisionEditPlanner.LinkAtOffset(insertion, insertionOffset);
        var caretOffset = RevisionEditPlanner.InsertText(insertion, insertionOffset, replacement, format, link);

        MutationBus.Execute(new ReplaceBlocksCommand(first, last - first + 1, result));
        _tableDocumentEdgeSelection = null;
        var newBlock = first + resultIndex;
        PlacePageNavigationBodyCaret(new DocPosition(newBlock, 0));
        if (_doc.Blocks[newBlock] is Paragraph)
            MoveCaretToBlock(newBlock, caretOffset);
        else if (FindNestedParagraph(insertion, caretOffset) is { } nested)
        {
            _nestedCaret = nested;
            _nestedAnchor = caretOffset;
            _nestedAnchorParagraph = null;
            _nestedBlockAnchor = null;
        }
        else if (_doc.Blocks[newBlock] is Table table)
        {
            for (var row = 0; row < table.Rows.Count; row++)
            foreach (var cell in TableGridProjection.ProjectRow(table.Rows[row]))
            {
                var index = cell.Cell.Paragraphs.FindIndex(p => ReferenceEquals(p, insertion));
                if (index >= 0)
                {
                    PlaceCaretInCell(newBlock, row, cell.StartColumn, index, caretOffset);
                    InvalidateLayoutAndVisual();
                    return true;
                }
            }
        }
        InvalidateLayoutAndVisual();
        return true;
    }

    // A table's cell geometry remains intact, but a selected paragraph mark
    // inside one cell joins its adjacent paragraphs. Only merge ordinary text
    // paragraphs whose properties can be preserved without a structural policy.
    private static bool MergeSelectedCellParagraphMarks(
        Table source, Table copy, TableDocumentEdgeSelection selection, int depth = 0)
    {
        if (depth >= 32 || source.Rows.Count != copy.Rows.Count) return false;
        for (var row = 0; row < source.Rows.Count; row++)
        {
            var sourceCells = source.Rows[row].Cells;
            var copyCells = copy.Rows[row].Cells;
            if (sourceCells.Count != copyCells.Count) return false;
            for (var column = 0; column < sourceCells.Count; column++)
            {
                var cell = sourceCells[column];
                var target = copyCells[column];
                if (cell.Paragraphs.Count != target.Paragraphs.Count
                    || cell.NestedTables.Count != target.NestedTables.Count) return false;
                for (var n = 0; n < cell.NestedTables.Count; n++)
                    if (!MergeSelectedCellParagraphMarks(cell.NestedTables[n], target.NestedTables[n], selection, depth + 1))
                        return false;

                for (var i = cell.Paragraphs.Count - 2; i >= 0; i--)
                {
                    var first = cell.Paragraphs[i];
                    var second = cell.Paragraphs[i + 1];
                    if (!selection.ParagraphStarts.TryGetValue(first, out var firstStart)
                        || !selection.ParagraphStarts.TryGetValue(second, out var secondStart))
                        continue;
                    var mark = firstStart + first.PlainText.Length;
                    // A nested table between these paragraphs is a structural
                    // boundary, even if it happens to contain no visible text.
                    if (cell.NestedTableParagraphOffsets.Any(offset => offset == i + 1)
                        || secondStart != mark + 1
                        || selection.Start > mark || selection.End <= mark)
                        continue;
                    if (!CanMergeProjectedParagraph(first) || !CanMergeProjectedParagraph(second)
                        || first.Formatting != second.Formatting || first.StyleId != second.StyleId)
                        return false;

                    target.Paragraphs[i].Runs.AddRange(target.Paragraphs[i + 1].Runs);
                    target.Paragraphs.RemoveAt(i + 1);
                    // Nested tables are positioned between paragraphs by index.
                    // Removing the second paragraph shifts every later boundary.
                    for (var n = 0; n < target.NestedTableParagraphOffsets.Count; n++)
                        if (target.NestedTableParagraphOffsets[n] > i + 1)
                            target.NestedTableParagraphOffsets[n]--;
                }
            }
        }
        return true;
    }

    private static bool CanMergeProjectedParagraph(Paragraph paragraph) =>
        paragraph.BlockContentControl is null && paragraph.BlockCustomXml is null
        && paragraph.SectionBreak is null && paragraph.MarkRevision == RevisionKind.None
        && paragraph.MarkFormatting is null && paragraph.ParagraphFormatRevision is null
        && paragraph.SpanningFieldStart is null && paragraph.SpanningFieldOwner is null
        && !paragraph.EndsSpanningField && paragraph.DropCap is null
        && paragraph.Frame is null && paragraph.FrameHorizontalAlignment is null
        && paragraph.LegacyTextBoxFrame is null && paragraph.PreservedNumbering is null
        && paragraph.InheritedNumbering is null && paragraph.BookmarkNames.Count == 0
        && paragraph.BookmarkBoundaries.Count == 0 && paragraph.PermissionBoundaries.Count == 0
        && paragraph.Runs.All(run => !RevisionEditPlanner.RunCarriesNonTextContent(run)
            && run.Revision == RevisionKind.None && run.FormatRevision is null
            && run.NestedRevision is null && run.MoveRevisionId is null && run.Citation is null
            && run.CommentId is null && !run.IsCommentReference
            && !run.IsPageBreak && !run.IsColumnBreak && run.FootnoteId is null && run.EndnoteId is null
            && run.InlineCustomXml is null && run.SmartTag is null && run.BidiScope is null);

    private bool DeleteTableDocumentEdgeSelection(TableDocumentEdgeSelection selection)
    {
        if (selection.PageSelection)
            return ReplaceProjectedPageSelection(selection, string.Empty);

        // A structural replacement cannot represent a tracked deletion. Keep the selection intact
        // when the edit cannot be made without losing revision or protection information.
        // A selection whose active end has moved away from the document edge
        // needs a general multi-block replacement. Preserve it until that
        // operation can be represented without dropping unselected content.
        if ((selection.FocusIndex is { } focus && focus != (selection.ToEnd ? selection.Text.Length : 0))
            || (selection.ToEnd ? selection.End != selection.Text.Length : selection.Start != 0)
            || IsEditingLocked || TrackChangesEnabled || !HasVerbatimRunText(selection.Paragraph))
            return false;
        var first = selection.ToEnd ? selection.Block : 0;
        var last = selection.ToEnd ? _doc.Blocks.Count - 1 : selection.Block;
        for (var i = first; i <= last; i++)
            if (!CanDeleteEdgeBlock(_doc.Blocks[i], 0)) return false;
        if (_doc.Blocks[selection.Block] is not Table original
            || DocumentModelCloner.CloneBlock(original, RevisionClonePolicy.Preserve) is not Table clone)
            return false;

        var originals = TableContentProjection.Paragraphs(original).ToArray();
        var copies = TableContentProjection.Paragraphs(clone).ToArray();
        if (originals.Length != copies.Length) return false;
        Paragraph? target = null;
        for (var i = 0; i < originals.Length; i++)
        {
            var source = originals[i];
            var copy = copies[i];
            if (ReferenceEquals(source, selection.Paragraph)) target = copy;
            if (!selection.ParagraphStarts.TryGetValue(source, out var start)) return false;
            var length = source.PlainText.Length;
            var selectedStart = Math.Clamp(selection.Start - start, 0, length);
            var selectedEnd = Math.Clamp(selection.End - start, 0, length);
            if (selectedEnd <= selectedStart) continue;
            // Selection reaches a document edge, so at most one side of each paragraph survives.
            var keptStart = selectedStart == 0 ? selectedEnd : 0;
            var keptEnd = selectedStart == 0 ? length : selectedStart;
            var kept = DocumentModelCloner.CloneParagraphTextRange(source, keptStart, keptEnd, RevisionClonePolicy.Preserve);
            copy.Runs.Clear();
            copy.Runs.AddRange(kept.Runs);
            copy.BookmarkBoundaries.Clear();
            copy.BookmarkBoundaries.AddRange(kept.BookmarkBoundaries);
            copy.BookmarkNames.Clear();
            copy.BookmarkNames.AddRange(kept.BookmarkNames);
        }
        if (target is null) return false;

        MutationBus.Execute(new ReplaceBlocksCommand(first, last - first + 1, [clone]));
        _tableDocumentEdgeSelection = null;
        var offset = selection.ToEnd ? selection.Offset : 0;
        MoveCaretToBlock(first, 0);
        if (FindNestedParagraph(target, offset) is { } nested)
        {
            _nestedCaret = nested;
            _nestedAnchor = offset;
            _nestedAnchorParagraph = null;
            _nestedBlockAnchor = null;
        }
        else
        {
            for (var r = 0; r < clone.Rows.Count; r++)
            foreach (var cell in TableGridProjection.ProjectRow(clone.Rows[r]))
            {
                var p = cell.Cell.Paragraphs.FindIndex(item => ReferenceEquals(item, target));
                if (p >= 0) PlaceCaretInCell(first, r, cell.StartColumn, p, offset);
            }
        }
        InvalidateLayoutAndVisual();
        return true;
    }

    private static bool CanDeleteEdgeBlock(Block block, int depth)
    {
        if (depth >= 32 || !ContentControlInteractionPlanner.CanDeleteBlockContentControl(block.BlockContentControl)
            || ContentControlInteractionPlanner.IsBlockContentControlLocked(block.BlockContentControl)) return false;
        if (block is Paragraph paragraph)
            return !HasLockedContentControl(paragraph)
                && paragraph.Runs.All(run => ContentControlInteractionPlanner.CanDeleteContentControl(run.Control));
        return block is not Table table || table.Rows.SelectMany(row => row.Cells).All(cell =>
            cell.Paragraphs.All(p => CanDeleteEdgeBlock(p, depth + 1))
            && cell.NestedTables.All(t => CanDeleteEdgeBlock(t, depth + 1)));
    }
}
