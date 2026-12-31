using FreeW.Core.Model;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool IsCellHyperlinkTableEditable(int block) => block >= 0 && block < _doc.Blocks.Count
        && _doc.Blocks[block] is Table table
        && !ContentControlInteractionPlanner.IsBlockContentControlLocked(table.BlockContentControl);

    private sealed record CellHyperlinkSpan(
        int TableBlock, int Row, int Col, int ParagraphIndex,
        List<Cell> Cells, int Start, int End, LinkInfo Link);

    private bool TryGetCellHyperlinkContext(out List<Cell> cells, out int start, out int end)
    {
        cells = [];
        start = end = 0;
        if (_cellCaret is not { } caret || _nestedCaret is not null || SelectedCellRange is not null)
            return false;
        if (_cellAnchor is { } anchor && (anchor.TableBlock != caret.TableBlock
            || anchor.Row != caret.Row || anchor.Col != caret.Col || anchor.ParaIdx != caret.ParaIdx))
            return false;
        if (GetCellParagraph(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx) is not { } paragraph)
            return false;

        cells = ParaCells(paragraph);
        if (cells.Count == 0)
            return false;
        var anchorOffset = _cellAnchor?.Offset ?? caret.Offset;
        start = Math.Clamp(Math.Min(anchorOffset, caret.Offset), 0, cells.Count);
        end = Math.Clamp(Math.Max(anchorOffset, caret.Offset), start, cells.Count);
        if (start == end)
            start = end = Math.Clamp(caret.Offset - 1, 0, cells.Count - 1);
        else
            end--;
        return true;
    }

    private IReadOnlyList<(string? Url, string? Anchor, string? Tooltip)> CellHyperlinksAtCaret()
    {
        if (!TryGetCellHyperlinkContext(out var cells, out var start, out var end))
            return [];
        var found = new List<(string?, string?, string?)>();
        var seen = new HashSet<LinkInfo>();
        for (var i = start; i <= end; i++)
            if (cells[i].Link is { HasTarget: true } link && seen.Add(link))
                found.Add((link.Url, link.Anchor, link.Tooltip));
        return found;
    }

    private bool TryFindCellHyperlinkSpan(out CellHyperlinkSpan span)
    {
        span = null!;
        if (_cellCaret is not { } caret || !TryGetCellHyperlinkContext(out var cells, out var index, out _)
            || cells[index].Link is not { HasTarget: true } link)
            return false;

        var start = index;
        var end = index + 1;
        while (start > 0 && cells[start - 1].Link == link) start--;
        while (end < cells.Count && cells[end].Link == link) end++;
        span = new(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx, cells, start, end, link);
        return true;
    }

    private void ApplyCellHyperlinkSpan(
        CellHyperlinkSpan span, Func<LinkInfo, LinkInfo?> transform, string? displayText = null)
    {
        var paragraph = GetCellParagraph(span.TableBlock, span.Row, span.Col, span.ParagraphIndex);
        // SetRuns rebuilds the whole paragraph. Refuse structures whose ownership cannot
        // survive the character projection, including metadata outside the linked span.
        if (!IsCellHyperlinkTableEditable(span.TableBlock) || paragraph is null || !IsEditableCellParagraph(paragraph)
            || paragraph.Runs.Any(run => run.Shape is not null || run.Chart is not null
                || run.WordArt is not null || run.SmartArt is not null || run.DrawingGroup is not null
                || run.EmbeddedObject is not null || run.Equation is not null
                || run.PreservedDrawing is not null || run.PreservedDrawingPreview is not null
                || run.SubDocument is not null || run.TableFormula is not null || run.Citation is not null
                || run.CrossReference is not null || run.Ruby is not null || run.PositionalTab is not null
                || run.NestedRevision is not null || run.MoveRevisionId is not null))
            return;

        var oldText = string.Concat(span.Cells.Skip(span.Start).Take(span.End - span.Start).Select(cell => cell.Ch));
        var replaceText = !string.IsNullOrEmpty(displayText) && !string.Equals(displayText, oldText, StringComparison.Ordinal);
        // Display replacement needs tracked deletion/insertion semantics when tracking is active.
        // Leave the link unchanged until that path can use the tracked text planner.
        if (replaceText && TrackChangesEnabled)
            return;
        // Replacing a display string must not discard revision, comment or control ownership.
        if (replaceText && span.Cells.Skip(span.Start).Take(span.End - span.Start).Any(cell =>
                cell.Revision != RevisionKind.None || cell.FormatRevision is not null || cell.CommentId is not null
                || cell.Control is not null || cell.InlineCustomXml is not null || cell.SmartTag is not null
                || cell.BidiScope is not null || cell.RubyRun is not null || cell.SourceRun is not null
                || cell.IsPageBreak || cell.IsColumnBreak))
            return;

        var witness = CaptureCellCaretWitness();
        var next = transform(span.Link);
        var nextOffset = Math.Clamp(_cellCaret!.Value.Offset, span.Start, span.End);
        MutationBus.Execute(new ReplaceCellParagraphRunsCommand(
            span.TableBlock, span.Row, span.Col, span.ParagraphIndex, p =>
            {
                var cells = ParaCells(p);
                var start = Math.Clamp(span.Start, 0, cells.Count);
                var end = Math.Clamp(span.End, start, cells.Count);
                if (replaceText)
                {
                    var first = cells[start];
                    var replacement = displayText!.Select(ch => first with { Ch = ch, Link = next }).ToList();
                    cells.RemoveRange(start, end - start);
                    cells.InsertRange(start, replacement);
                    nextOffset = start + replacement.Count;
                }
                else
                {
                    for (var i = start; i < end; i++)
                        cells[i] = cells[i] with { Link = next };
                }
                SetRuns(p, cells);
            }));
        if (!IsCellCaretWitnessCurrent(witness) || _cellCaret is not { } caret)
            return;
        _cellCaret = caret with { Offset = nextOffset };
        _cellAnchor = _cellCaret;
        _caret = new DocPosition(caret.TableBlock,
            FindCellGlyphOffset(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx, nextOffset));
        _selectionAnchor = _caret;
        Focus();
    }
}
