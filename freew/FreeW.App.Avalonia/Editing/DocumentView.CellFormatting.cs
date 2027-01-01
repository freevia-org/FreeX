using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private sealed record CellParagraphTarget(int Block, int Row, int Col, int Index, Paragraph Paragraph);

    private bool HasCellParagraphTarget => _nestedCaret is null && (_cellCaret is not null || SelectedCellRange is not null);
    private bool HasTableParagraphTarget => _nestedCaret is not null || HasCellParagraphTarget;

    private void FormatNestedParagraphs(Func<ParagraphFormatting, ParagraphFormatting> transform)
    {
        if (IsEditingLocked || _nestedCaret is not { } caret) return;
        var ranges = NestedFormattingRanges();
        if (ranges.Count == 0 || ranges.Any(r => !IsEditableCellParagraph(r.Paragraph))) return;
        var commands = ranges.Select(r => (r.Address, Format: transform(r.Paragraph.Formatting), Original: r.Paragraph.Formatting))
            .Where(r => r.Format != r.Original).ToArray();
        if (commands.Length == 0) return;
        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) MutationBus.BeginUndoGroup();
        try
        {
            foreach (var command in commands)
                MutationBus.Execute(new SetTableParagraphFormattingCommand(caret.Block, command.Address, command.Format,
                    forceTracking: TrackChangesEnabled));
            if (ownsGroup) MutationBus.CommitUndoGroup("Format nested table paragraphs");
        }
        catch
        {
            if (ownsGroup) MutationBus.RollbackUndoGroup();
            throw;
        }
        InvalidateLayoutAndVisual();
    }

    private List<CellParagraphTarget> CellParagraphTargets()
    {
        var targets = new List<CellParagraphTarget>();
        if (SelectedCellRange is { } rect && rect.TableBlock >= 0 && rect.TableBlock < _doc.Blocks.Count
            && _doc.Blocks[rect.TableBlock] is Table table)
        {
            foreach (var cell in EnumerateLogicalCells(table, rect.TableBlock))
            {
                if (cell.Row < rect.MinRow || cell.Row > rect.MaxRow || cell.Col < rect.MinCol || cell.Col > rect.MaxCol) continue;
                for (var i = 0; i < cell.Cell.Paragraphs.Count; i++)
                    targets.Add(new(rect.TableBlock, cell.Row, cell.Col, i, cell.Cell.Paragraphs[i]));
            }
        }
        else if (_cellCaret is { } caret)
        {
            if (HasCellTextSelection())
                targets.AddRange(CellFormattingRanges().Select(r => new CellParagraphTarget(r.Block, r.Row, r.Col, r.ParagraphIndex, r.Paragraph)));
            if (targets.Count == 0 && GetCellParagraph(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx) is { } p)
                targets.Add(new(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx, p));
        }
        return targets;
    }

    private void FormatCellParagraphs(Func<ParagraphFormatting, ParagraphFormatting> transform)
    {
        if (IsEditingLocked) return;
        var targets = CellParagraphTargets();
        if (targets.Any(t => !IsEditableCellParagraph(t.Paragraph))) return;
        var commands = targets.Select(t => (Target: t, Format: transform(t.Paragraph.Formatting)))
            .Where(x => x.Format != x.Target.Paragraph.Formatting).ToArray();
        if (commands.Length == 0) return;
        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) MutationBus.BeginUndoGroup();
        try
        {
            foreach (var (target, format) in commands)
                MutationBus.Execute(new SetCellParagraphFormattingCommand(target.Block, target.Row, target.Col, target.Index,
                    format, forceTracking: TrackChangesEnabled));
            if (ownsGroup) MutationBus.CommitUndoGroup("Format table paragraphs");
        }
        catch
        {
            if (ownsGroup) MutationBus.RollbackUndoGroup();
            throw;
        }
        InvalidateLayoutAndVisual();
    }

    private bool TryToggleCellParagraphFlag(Func<ParagraphFormatting, bool> get,
        Func<ParagraphFormatting, bool, ParagraphFormatting> set)
    {
        if (_nestedCaret is not null)
        {
            var ranges = NestedFormattingRanges();
            var nestedValue = !(ranges.Count > 0 && ranges.All(r => get(r.Paragraph.Formatting)));
            FormatNestedParagraphs(f => set(f, nestedValue));
            return true;
        }
        if (!HasCellParagraphTarget) return false;
        var targets = CellParagraphTargets();
        var value = !(targets.Count > 0 && targets.All(t => get(t.Paragraph.Formatting)));
        FormatCellParagraphs(f => set(f, value));
        return true;
    }

    private sealed record CellFormatRange(
        int Block, int Row, int Col, int ParagraphIndex, Paragraph Paragraph, int Start, int End);

    private ImportedTableStyleCellFormat? CellRunStyle(int block, int row, int column)
    {
        if (block < 0 || block >= _doc.Blocks.Count || _doc.Blocks[block] is not Table table
            || row < 0 || row >= table.Rows.Count || TableGridProjection.At(table.Rows[row], column) is not { } cell)
            return null;
        return ResolveImportedCellStyle(ResolveImportedTableStyle(table), table, row, cell.StartColumn,
            TableGridProjection.NormalizeSpan(cell.Cell.GridSpan), Math.Max(1, TableColumnLayoutPlanner.ResolveGridColumnCount(table)));
    }

    private bool CellRangeAllSet(CellFormatRange range, Func<RunFormatting, bool> get)
    {
        var style = CellRunStyle(range.Block, range.Row, range.Col);
        var cells = ParaCells(range.Paragraph);
        var end = Math.Min(range.End, cells.Count);
        if (end <= range.Start) return false;
        for (var index = Math.Max(0, range.Start); index < end; index++)
        {
            var cell = cells[index];
            if (!get(DocumentRunFormattingResolver.Resolve(_doc, range.Paragraph, cell.Fmt, cell.StyleId, style)))
                return false;
        }
        return true;
    }

    private RunFormatting EffectiveCellCaretFormatting(int block, int row, int col, Paragraph paragraph, int offset)
    {
        var cells = ParaCells(paragraph);
        var cell = cells.Count > 0 ? cells[Math.Clamp(offset - 1, 0, cells.Count - 1)] : default;
        var direct = _pendingRunFmt ?? (cells.Count > 0 ? cell.Fmt : ActiveFormatting(paragraph, offset));
        return DocumentRunFormattingResolver.Resolve(_doc, paragraph, direct, cell.StyleId, CellRunStyle(block, row, col));
    }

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

    private void ApplyCellRunFormatting(Func<RunFormatting, RunFormatting> transform, bool expandCaretWord = false, bool clearStyle = false)
    {
        if (IsEditingLocked) return;
        var ranges = CellFormattingRanges();
        if (ranges.Count == 0 && SelectedCellRange is null && !HasCellTextSelection() && _cellCaret is { } caret
            && GetCellParagraph(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx) is { } paragraph
            && IsEditableCellParagraph(paragraph))
        {
            if (clearStyle)
                ranges.Add(new(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx, paragraph, 0, paragraph.PlainText.Length));
            else if (!expandCaretWord)
            {
                _pendingRunFmt = transform(_pendingRunFmt ?? ActiveFormatting(paragraph, caret.Offset));
                return;
            }
            var plan = ProofingLanguageApplyPlanner.BuildForCaretWord(null, caret.TableBlock, caret.Offset, paragraph.PlainText);
            if (!clearStyle && plan.Ranges.Count > 0)
            {
                var word = plan.Ranges[0];
                ranges.Add(new(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx, paragraph, word.StartOffset, word.EndOffset));
            }
        }

        if (ranges.Count == 0 || ranges.Any(r => !IsEditableCellParagraph(r.Paragraph))) return;
        if (clearStyle)
            ranges = ranges.Where(r => NeedsClearRunFormatting(r.Paragraph, r.Start, r.End)).ToList();
        if (ranges.Count == 0) return;
        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) MutationBus.BeginUndoGroup();
        try
        {
            foreach (var r in ranges)
                MutationBus.Execute(new ReplaceCellParagraphRunsCommand(r.Block, r.Row, r.Col, r.ParagraphIndex, p =>
                {
                    var clone = DocumentModelCloner.CloneParagraph(p, RevisionClonePolicy.Preserve);
                    p.Runs.Clear();
                    p.Runs.AddRange(clone.Runs);
                    RevisionEditPlanner.ApplyFormattingRange(p, r.Start, r.End, transform,
                        TrackChangesEnabled ? _doc : null, TrackChangesEnabled ? RevisionAuthor : null,
                        TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null, clearStyle: clearStyle,
                        forceTracking: TrackChangesEnabled);
                }));
            if (ownsGroup) MutationBus.CommitUndoGroup("Format table text");
        }
        catch
        {
            if (ownsGroup) MutationBus.RollbackUndoGroup();
            throw;
        }
        InvalidateLayoutAndVisual();
    }
}
