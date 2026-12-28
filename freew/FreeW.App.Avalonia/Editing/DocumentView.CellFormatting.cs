using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record CellFormatRange(
        int Block, int Row, int Col, int ParagraphIndex, Paragraph Paragraph, int Start, int End);

    private List<CellFormatRange> CellFormattingRanges()
    {
        var ranges = new List<CellFormatRange>();
        var rectangle = SelectedCellRange;
        if (rectangle is { } rect && rect.TableBlock >= 0 && rect.TableBlock < _doc.Blocks.Count
            && _doc.Blocks[rect.TableBlock] is Table selectedTable)
        {
            foreach (var cell in EnumerateLogicalCells(selectedTable, rect.TableBlock))
            {
                if (cell.Row < rect.MinRow || cell.Row > rect.MaxRow || cell.Col < rect.MinCol || cell.Col > rect.MaxCol)
                    continue;
                for (var i = 0; i < cell.Cell.Paragraphs.Count; i++)
                {
                    var p = cell.Cell.Paragraphs[i];
                    if (p.PlainText.Length > 0) ranges.Add(new(rect.TableBlock, cell.Row, cell.Col, i, p, 0, p.PlainText.Length));
                }
            }
            return ranges;
        }

        if (!HasCellTextSelection() || _cellAnchor is not { } anchor || _cellCaret is not { } caret
            || anchor.TableBlock != caret.TableBlock || caret.TableBlock < 0 || caret.TableBlock >= _doc.Blocks.Count
            || _doc.Blocks[caret.TableBlock] is not Table table)
            return ranges;

        var (start, end) = CompareCellEndpoints(anchor, caret) <= 0 ? (anchor, caret) : (caret, anchor);
        foreach (var cell in EnumerateLogicalCells(table, caret.TableBlock))
        for (var i = 0; i < cell.Cell.Paragraphs.Count; i++)
        {
            var p = cell.Cell.Paragraphs[i];
            var lo = (caret.TableBlock, cell.Row, cell.Col, i, 0);
            var hi = (caret.TableBlock, cell.Row, cell.Col, i, p.PlainText.Length);
            if (CompareCellEndpoints(hi, start) <= 0 || CompareCellEndpoints(lo, end) >= 0) continue;
            var from = CompareCellEndpoints(lo, start) < 0 ? start.Offset : 0;
            var to = CompareCellEndpoints(hi, end) > 0 ? end.Offset : p.PlainText.Length;
            if (to > from) ranges.Add(new(caret.TableBlock, cell.Row, cell.Col, i, p, from, to));
        }
        return ranges;
    }

    private void ApplyCellRunFormatting(Func<RunFormatting, RunFormatting> transform, bool expandCaretWord = false)
    {
        if (IsEditingLocked) return;
        var ranges = CellFormattingRanges();
        if (ranges.Count == 0 && SelectedCellRange is null && !HasCellTextSelection() && _cellCaret is { } caret
            && GetCellParagraph(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx) is { } paragraph
            && IsEditableCellParagraph(paragraph))
        {
            if (!expandCaretWord)
            {
                _pendingRunFmt = transform(_pendingRunFmt ?? ActiveFormatting(paragraph, caret.Offset));
                return;
            }
            var plan = ProofingLanguageApplyPlanner.BuildForCaretWord(null, caret.TableBlock, caret.Offset, paragraph.PlainText);
            if (plan.Ranges.Count > 0)
            {
                var word = plan.Ranges[0];
                ranges.Add(new(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx, paragraph, word.StartOffset, word.EndOffset));
            }
        }

        if (ranges.Count == 0 || ranges.Any(r => !IsEditableCellParagraph(r.Paragraph))) return;
        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) _bus.BeginUndoGroup();
        try
        {
            foreach (var r in ranges)
                _bus.Execute(new ReplaceCellParagraphRunsCommand(r.Block, r.Row, r.Col, r.ParagraphIndex, p =>
                {
                    var clone = DocumentModelCloner.CloneParagraph(p, RevisionClonePolicy.Preserve);
                    p.Runs.Clear();
                    p.Runs.AddRange(clone.Runs);
                    RevisionEditPlanner.ApplyFormattingRange(p, r.Start, r.End, transform,
                        TrackChangesEnabled ? _doc : null, TrackChangesEnabled ? RevisionAuthor : null,
                        TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null);
                }));
            if (ownsGroup) _bus.CommitUndoGroup("Format table text");
        }
        catch
        {
            if (ownsGroup) _bus.RollbackUndoGroup();
            throw;
        }
        InvalidateLayoutAndVisual();
    }
}
