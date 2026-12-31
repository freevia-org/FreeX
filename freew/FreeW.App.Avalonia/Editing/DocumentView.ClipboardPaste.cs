using FreeW.App.Presentation.Editing;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    internal bool ApplyClipboardPastePlan(FreeWClipboardPastePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.RichDocument is not { } richDocument)
        {
            return plan.TextKind == DocumentPasteTextKind.TextOnly
                ? PastePlainText(plan.Text)
                : PasteMergeFormatting(plan.Text);
        }

        // A synthesized image does not contain the clipboard's independent text.
        // Group the two insertions so one undo reverses the complete paste.
        var textPlan = _editingSession.Interaction.PlanPasteText(plan.Text, DocumentPasteTextKind.MergeFormatting);
        var groupPaste = plan.RichDocumentIsSynthesizedImage && textPlan.HasText;
        if (!groupPaste)
            return PasteKeepSourceFormatting(richDocument, plan.MergeRichFormatting)
                || PasteMergeFormatting(plan.Text);

        var ownsGroup = !MutationBus.IsUndoGroupOpen;
        var caret = _caret;
        var anchor = _selectionAnchor;
        var cellCaret = _cellCaret;
        var cellAnchor = _cellAnchor;
        var nestedCaret = _nestedCaret;
        var nestedAnchor = _nestedAnchor;
        var nestedAnchorParagraph = _nestedAnchorParagraph;
        var nestedBlockAnchor = _nestedBlockAnchor;
        var hfCaret = _hfCaret;
        var hfAnchor = _hfSelectionAnchor;
        var shapeCaret = _shapeCaret;
        var shapeAnchor = _shapeSelectionAnchor;
        var tableEdgeSelection = _tableDocumentEdgeSelection;
        if (ownsGroup) MutationBus.BeginUndoGroup();

        void Rollback()
        {
            MutationBus.RollbackUndoGroup();
            _caret = caret;
            _selectionAnchor = anchor;
            _cellCaret = cellCaret;
            _cellAnchor = cellAnchor;
            _nestedCaret = nestedCaret;
            _nestedAnchor = nestedAnchor;
            _nestedAnchorParagraph = nestedAnchorParagraph;
            _nestedBlockAnchor = nestedBlockAnchor;
            _hfCaret = hfCaret;
            _hfSelectionAnchor = hfAnchor;
            _shapeCaret = shapeCaret;
            _shapeSelectionAnchor = shapeAnchor;
            _tableDocumentEdgeSelection = tableEdgeSelection;
            InvalidateLayoutAndVisual();
        }

        try
        {
            if (PasteKeepSourceFormatting(richDocument, plan.MergeRichFormatting))
            {
                PasteMergeFormatting(plan.Text);
                if (ownsGroup) MutationBus.CommitUndoGroup("Paste");
                return true;
            }
            if (ownsGroup) Rollback();
        }
        catch
        {
            if (ownsGroup && MutationBus.IsUndoGroupOpen) Rollback();
            throw;
        }

        return PasteMergeFormatting(plan.Text);
    }
}
