using FreeW.Core.Model;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private bool IsCellPictureTableEditable(int block) =>
        block >= 0 && block < _doc.Blocks.Count && _doc.Blocks[block] is Table table
        && !ContentControlInteractionPlanner.IsBlockContentControlLocked(table.BlockContentControl);

    private void InsertCellPicture(Run picture)
    {
        if (_cellCaret is not { } caret
            || _nestedCaret is not null
            || !IsCellPictureTableEditable(caret.TableBlock)
            || SelectedCellRange is not null
            || _cellAnchor is { } anchor
                && (anchor.TableBlock != caret.TableBlock || anchor.Row != caret.Row
                    || anchor.Col != caret.Col || anchor.ParaIdx != caret.ParaIdx)
            || GetCellParagraph(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx) is not { } paragraph
            || !IsEditableCellParagraph(paragraph))
            return;

        var hasSelection = HasCellTextSelection();
        var ownsGroup = hasSelection && !_bus.IsUndoGroupOpen;
        var bus = MutationBus;
        var witness = CaptureCellCaretWitness();
        if (ownsGroup) bus.BeginUndoGroup();
        var completed = false;
        try
        {
            if (hasSelection && !DeleteCellSelection(caret, beginUndoGroup: false))
                return;
            if (!IsCellCaretWitnessCurrent(witness) || _cellCaret is not { } current)
                return;

            var offset = current.Offset;
            var nextOffset = offset;
            bus.Execute(new ReplaceCellParagraphRunsCommand(
                current.TableBlock, current.Row, current.Col, current.ParaIdx,
                p => nextOffset = RevisionEditPlanner.InsertRunAtOffset(p, offset, picture)));
            completed = true;
            if (!IsCellCaretWitnessCurrent(witness))
                return;

            _cellCaret = current with { Offset = nextOffset };
            _cellAnchor = _cellCaret;
            _caret = new DocPosition(current.TableBlock, FindCellGlyphOffset(
                current.TableBlock, current.Row, current.Col, current.ParaIdx, nextOffset));
            _selectionAnchor = _caret;
            InvalidateVisual();
            CaretMoved?.Invoke();
        }
        finally
        {
            if (ownsGroup)
            {
                if (completed) bus.CommitUndoGroup("Insert picture");
                else if (ReferenceEquals(_bus, bus)) bus.RollbackUndoGroup();
                else bus.AbortUndoGroup();
            }
        }
    }
}
