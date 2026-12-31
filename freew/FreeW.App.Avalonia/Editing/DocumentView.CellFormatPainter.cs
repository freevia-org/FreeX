using FreeW.Core.Model;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private (RunFormatting Run, ParagraphFormatting Paragraph)? CellPainterSourceFormatting()
    {
        if (_nestedCaret is not null) return null;
        if (SelectedCellRange is not null)
        {
            var first = CellParagraphTargets().FirstOrDefault();
            return first is null ? null : (
                EffectiveCellCaretFormatting(first.Block, first.Row, first.Col, first.Paragraph, 0),
                DocumentParagraphFormattingResolver.Resolve(_doc, first.Paragraph));
        }

        if (_cellCaret is not { } caret) return null;
        var start = _cellAnchor is { } anchor && anchor.TableBlock == caret.TableBlock
            && CompareCellEndpoints(anchor, caret) < 0 ? anchor : caret;
        if (GetCellParagraph(start.TableBlock, start.Row, start.Col, start.ParaIdx) is not { } paragraph)
            return null;
        var offset = HasCellTextSelection() && start.Offset < paragraph.PlainText.Length
            ? start.Offset + 1 : start.Offset;
        return (
            EffectiveCellCaretFormatting(start.TableBlock, start.Row, start.Col, paragraph, offset),
            DocumentParagraphFormattingResolver.Resolve(_doc, paragraph));
    }

    private List<CellParagraphTarget> CellPainterParagraphTargets()
    {
        if (SelectedCellRange is not null) return CellParagraphTargets();
        var targets = new List<CellParagraphTarget>();
        if (_cellAnchor is not { } anchor || _cellCaret is not { } caret
            || anchor.TableBlock != caret.TableBlock || caret.TableBlock < 0
            || caret.TableBlock >= _doc.Blocks.Count || _doc.Blocks[caret.TableBlock] is not Table table)
            return targets;

        var (start, end) = CompareCellEndpoints(anchor, caret) <= 0 ? (anchor, caret) : (caret, anchor);
        var first = CanonicalCellEntry(table, caret.TableBlock, start.Row, start.Col);
        var last = CanonicalCellEntry(table, caret.TableBlock, end.Row, end.Col);
        if (first is null || last is null) return targets;
        var cells = EnumerateLogicalCells(table, caret.TableBlock).ToList();
        var firstIndex = cells.FindIndex(c => ReferenceEquals(c.Cell, first.Value.Cell));
        var lastIndex = cells.FindIndex(c => ReferenceEquals(c.Cell, last.Value.Cell));
        if (firstIndex < 0 || lastIndex < firstIndex) return targets;
        for (var i = firstIndex; i <= lastIndex; i++)
        {
            var cell = cells[i];
            for (var j = 0; j < cell.Cell.Paragraphs.Count; j++)
            {
                if (i == firstIndex && j < start.ParaIdx || i == lastIndex && j > end.ParaIdx)
                    continue;
                if (i == lastIndex && j == end.ParaIdx && end.Offset == 0
                    && (i != firstIndex || j != start.ParaIdx))
                    continue;
                targets.Add(new(cell.TableBlock, cell.Row, cell.Col, j, cell.Cell.Paragraphs[j]));
            }
        }
        return targets;
    }

    private bool TryApplyCellFormatPainter(FormatPainterClipboard painter)
    {
        if (IsEditingLocked || _nestedCaret is not null
            || (SelectedCellRange is null && !HasCellTextSelection()))
            return false;

        var targets = CellPainterParagraphTargets();
        if (targets.Count == 0 || targets.Any(t => !IsEditableCellParagraph(t.Paragraph)
            || t.Block < 0 || t.Block >= _doc.Blocks.Count || _doc.Blocks[t.Block] is not Table table
            || ContentControlInteractionPlanner.IsBlockContentControlLocked(table.BlockContentControl)))
            return false;
        foreach (var target in targets)
        {
            var projected = DocumentModelCloner.CloneParagraph(target.Paragraph, RevisionClonePolicy.Preserve);
            projected.Formatting = painter.ApplyTo(projected.Formatting);
            if (DocumentParagraphFormattingResolver.Resolve(_doc, projected) != painter.Paragraph)
                return false;
        }
        var ranges = CellFormattingRanges();
        if (SelectedCellRange is null && ranges.Count == 0)
            return false;
        if (ranges.Any(range => !CanApplyCellPainterRun(range, painter)))
            return false;

        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) MutationBus.BeginUndoGroup();
        try
        {
            foreach (var range in ranges)
                ApplyCellPainterRange(range, painter);
            foreach (var target in targets)
                MutationBus.Execute(new SetCellParagraphFormattingCommand(
                    target.Block, target.Row, target.Col, target.Index, painter.ApplyTo(target.Paragraph.Formatting)));
            if (ownsGroup) MutationBus.CommitUndoGroup("Format Painter");
        }
        catch
        {
            if (ownsGroup) MutationBus.RollbackUndoGroup();
            throw;
        }
        InvalidateLayoutAndVisual();
        return true;
    }

    private bool CanApplyCellPainterRun(CellFormatRange range, FormatPainterClipboard painter)
    {
        var style = CellRunStyle(range.Block, range.Row, range.Col);
        var offset = 0;
        foreach (var run in range.Paragraph.Runs)
        {
            var end = offset + run.Text.Length;
            if (end > range.Start && offset < range.End)
            {
                var direct = ApplyCellPainterRun(painter.ApplyTo(run.Formatting));
                var effective = DocumentRunFormattingResolver.Resolve(
                    _doc, range.Paragraph, direct, run.StyleId, style);
                var expected = painter.Run with { ExplicitlyOff = RunToggleOverrides.None };
                if (effective != expected)
                {
                    // Character styles can be removed from selected runs alone. A tracked
                    // formatting revision cannot restore a style id, so refuse that case.
                    if (run.StyleId is null || TrackChangesEnabled || run.FormatRevision is not null
                        || DocumentRunFormattingResolver.Resolve(_doc, range.Paragraph, direct, null, style) != expected)
                        return false;
                }
            }
            offset = end;
        }
        return true;
    }

    private void ApplyCellPainterRange(CellFormatRange range, FormatPainterClipboard painter)
    {
        MutationBus.Execute(new ReplaceCellParagraphRunsCommand(
            range.Block, range.Row, range.Col, range.ParagraphIndex, paragraph =>
            {
                var clone = DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve);
                paragraph.Runs.Clear();
                paragraph.Runs.AddRange(clone.Runs);
                RevisionEditPlanner.ApplyFormattingRange(paragraph, range.Start, range.End,
                    direct => ApplyCellPainterRun(painter.ApplyTo(direct)),
                    TrackChangesEnabled ? _doc : null,
                    TrackChangesEnabled ? RevisionAuthor : null,
                    TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null);
                var style = CellRunStyle(range.Block, range.Row, range.Col);
                var offset = 0;
                foreach (var run in paragraph.Runs)
                {
                    var end = offset + run.Text.Length;
                    if (end > range.Start && offset < range.End && run.StyleId is not null
                        && DocumentRunFormattingResolver.Resolve(_doc, paragraph, run.Formatting, run.StyleId, style)
                            != (painter.Run with { ExplicitlyOff = RunToggleOverrides.None }))
                        run.StyleId = null;
                    offset = end;
                }
            }));
    }

    private static RunFormatting ApplyCellPainterRun(RunFormatting formatting)
    {
        // A target table or character style can turn toggles on even when the captured source
        // has them off. Write explicit off values so the stamped appearance survives the cascade.
        void Set(Func<RunFormatting, bool> get, Func<RunFormatting, bool, RunFormatting> set)
        {
            if (!get(formatting))
                formatting = RunFormattingTogglePlanner.Apply(formatting, set, false);
        }

        Set(f => f.Bold, (f, v) => f with { Bold = v });
        Set(f => f.Italic, (f, v) => f with { Italic = v });
        Set(f => f.Underline, (f, v) => f with { Underline = v });
        Set(f => f.Strikethrough, (f, v) => f with { Strikethrough = v });
        Set(f => f.AllCaps, (f, v) => f with { AllCaps = v });
        Set(f => f.SmallCaps, (f, v) => f with { SmallCaps = v });
        return formatting;
    }
}
