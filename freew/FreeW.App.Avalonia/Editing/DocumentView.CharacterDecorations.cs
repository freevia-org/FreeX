using FreeW.Core.Model;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Ribbon;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private void ApplyCharacterDecoration(Func<RunFormatting, RunFormatting> transform)
    {
        if (IsEditingLocked) return;

        if (_nestedCaret is not null)
        {
            if (HasNestedSelection()) ApplyNestedFormatting(transform);
            return;
        }

        if (_shapeCaret is not null)
        {
            if (CurrentShapeTextSelection is not null) ApplyShapeTextFormatting(transform);
            return;
        }

        if (_hfCaret is { } hf)
        {
            if (NormalizedHfSelection() is not { } range) return;
            var target = hf.Target;
            var store = ResolveHfStore(target);
            var story = store is null ? null : HeaderFooterDialogPlanner.GetSlot(store, target.Slot);
            if (story is null) return;
            var edits = new List<(int Paragraph, int Start, int End)>();
            for (var i = range.Start.ParagraphIndex; i <= range.End.ParagraphIndex && i < story.Paragraphs.Count; i++)
            {
                var paragraph = story.Paragraphs[i];
                if (ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl)
                    || HasLockedContentControl(paragraph)) return;
                edits.Add((i, i == range.Start.ParagraphIndex ? range.Start.Offset : 0,
                    i == range.End.ParagraphIndex ? range.End.Offset : paragraph.PlainText.Length));
            }
            ApplyDecorationGroup(() =>
            {
                foreach (var edit in edits.Where(e => e.End > e.Start))
                    MutationBus.Execute(new FreeW.Core.Model.EditHeaderFooterParagraphCommand(target.SectionIndex, target.UseFinalSectionStore,
                        HeaderFooterDialogPlanner.CommandSlotIndexFor(target.Slot), edit.Paragraph,
                        p => RevisionEditPlanner.ApplyFormattingRange(p, edit.Start, edit.End, transform)));
            });
            return;
        }

        if (_cellCaret is { } caret)
        {
            if (_cellAnchor is not { } anchor || anchor.TableBlock != caret.TableBlock
                || CompareCellEndpoints(anchor, caret) == 0
                || caret.TableBlock < 0 || caret.TableBlock >= _doc.Blocks.Count
                || _doc.Blocks[caret.TableBlock] is not Table table) return;
            var start = anchor;
            var end = caret;
            if (CompareCellEndpoints(start, end) > 0) (start, end) = (end, start);
            var first = CanonicalCellEntry(table, caret.TableBlock, start.Row, start.Col);
            var last = CanonicalCellEntry(table, caret.TableBlock, end.Row, end.Col);
            if (first is null || last is null) return;
            var cells = EnumerateLogicalCells(table, caret.TableBlock).ToList();
            var firstIndex = cells.FindIndex(c => ReferenceEquals(c.Cell, first.Value.Cell));
            var lastIndex = cells.FindIndex(c => ReferenceEquals(c.Cell, last.Value.Cell));
            if (firstIndex < 0 || lastIndex < firstIndex) return;
            var edits = new List<(TableCellEntry Cell, int Paragraph, int Start, int End)>();
            for (var i = firstIndex; i <= lastIndex; i++)
            {
                var cell = cells[i];
                for (var j = 0; j < cell.Cell.Paragraphs.Count; j++)
                {
                    if ((i == firstIndex && j < start.ParaIdx) || (i == lastIndex && j > end.ParaIdx)) continue;
                    var paragraph = cell.Cell.Paragraphs[j];
                    if (!IsEditableCellParagraph(paragraph)) return;
                    edits.Add((cell, j, i == firstIndex && j == start.ParaIdx ? start.Offset : 0,
                        i == lastIndex && j == end.ParaIdx ? end.Offset : paragraph.PlainText.Length));
                }
            }
            ApplyDecorationGroup(() =>
            {
                foreach (var edit in edits.Where(e => e.End > e.Start))
                    MutationBus.Execute(new ReplaceCellParagraphRunsCommand(edit.Cell.TableBlock, edit.Cell.Row, edit.Cell.Col,
                        edit.Paragraph, p => RevisionEditPlanner.ApplyFormattingRange(p, edit.Start, edit.End, transform)));
            });
            return;
        }

        if (NormalizedSelection() is { } selection)
            MutationSession.TryApplyRunFormatting(BodyTextRanges(selection), transform);
        else
            MutationSession.FormatParagraphRuns(SelectedParagraphIndices(), transform);
    }

    private void ApplyDecorationGroup(Action action)
    {
        var ownsGroup = !_bus.IsUndoGroupOpen;
        if (ownsGroup) MutationBus.BeginUndoGroup();
        try
        {
            action();
            if (ownsGroup) MutationBus.CommitUndoGroup("Character Formatting");
        }
        catch
        {
            if (ownsGroup) MutationBus.RollbackUndoGroup();
            throw;
        }
        InvalidateLayoutAndVisual();
    }
}
