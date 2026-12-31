using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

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
            // Nested-cell text editing deliberately rejects paragraphs with image runs.
            // Assemble this specific clipboard payload before the structural paste so
            // the text stays after the image without flattening the cell's runs.
            var combined = BuildNestedImageAndTextDocument(richDocument, textPlan.Lines);
            if (PasteKeepSourceFormatting(combined ?? richDocument, combined is null && plan.MergeRichFormatting))
            {
                if (combined is null) PasteMergeFormatting(plan.Text);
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

    private TextDocument? BuildNestedImageAndTextDocument(TextDocument source, IReadOnlyList<string> lines)
    {
        if (_nestedCaret is not { } caret
            || ResolveNestedParagraph(caret) is not { } destination
            || source.Blocks.Count != 1 || source.Blocks[0] is not Paragraph imageParagraph
            || imageParagraph.Runs.Count != 1 || imageParagraph.Runs[0].Image is null
            || imageParagraph.Runs[0].Text.Length != 0 || lines.Count == 0)
            return null;

        var formatting = _nestedPendingFormat ?? ActiveFormatting(destination, caret.Offset);
        var combined = TextDocument.CreateEmpty();
        combined.Blocks.Clear();
        var first = (Paragraph)DocumentMerge.CloneBlock(imageParagraph);
        combined.Blocks.Add(first);
        if (lines[0].Length > 0) first.Runs.Add(new Run(lines[0], formatting));
        for (var index = 1; index < lines.Count; index++)
        {
            var paragraph = new Paragraph { Formatting = destination.Formatting, StyleId = destination.StyleId };
            if (lines[index].Length > 0) paragraph.Runs.Add(new Run(lines[index], formatting));
            combined.Blocks.Add(paragraph);
        }
        return combined;
    }
}
