using System.Text;
using Avalonia;
using Avalonia.Media;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record TableDocumentEdgeSelection(
        int Block, Paragraph Paragraph, int Offset, bool ToEnd, DocPosition Anchor,
        string Text, IReadOnlyDictionary<Paragraph, int> ParagraphStarts, int Start, int End);

    private TableDocumentEdgeSelection? _tableDocumentEdgeSelection;

    private TableDocumentEdgeSelection? ActiveTableDocumentEdgeSelection =>
        _tableDocumentEdgeSelection is { } selection && _cellCaret is null && _nestedCaret is null
            && _hfCaret is null && _shapeCaret is null && _selectionAnchor == selection.Anchor
            && _doc.Blocks.Count > 0
            && _caret == (selection.ToEnd
                ? new DocPosition(_doc.Blocks.Count - 1, _doc.Blocks[^1] is Table ? 1 : BlockLength(_doc.Blocks.Count - 1))
                : new DocPosition(0, 0))
            && NormalizedSelection() is not null ? selection : null;

    private bool SelectTableCaretToDocumentEdge(bool toEnd)
    {
        var prior = ActiveTableDocumentEdgeSelection;
        var block = prior?.Block ?? _nestedCaret?.Block ?? _cellCaret?.TableBlock;
        var paragraph = prior?.Paragraph
            ?? (_nestedCaret is { } nested ? ResolveNestedParagraph(nested) : null)
            ?? (_cellCaret is { } cell ? GetCellParagraph(cell.TableBlock, cell.Row, cell.Col, cell.ParaIdx) : null);
        var offset = prior?.Offset ?? _nestedCaret?.Offset ?? _cellCaret?.Offset ?? 0;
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
        Focus();
        InvalidateVisual();
        CaretMoved?.Invoke();
        ScrollToCaretRequested?.Invoke();
        return true;
    }

    private void CollapseTableDocumentEdgeSelection(bool toEnd)
    {
        if (ActiveTableDocumentEdgeSelection is not { } edge) return;
        _tableDocumentEdgeSelection = null;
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

    private bool DeleteTableDocumentEdgeSelection(TableDocumentEdgeSelection selection)
    {
        // A structural replacement cannot represent a tracked deletion. Keep the selection intact
        // when the edit cannot be made without losing revision or protection information.
        if (IsEditingLocked || TrackChangesEnabled || !HasVerbatimRunText(selection.Paragraph))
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

        _bus.Execute(new ReplaceBlocksCommand(first, last - first + 1, [clone]));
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
