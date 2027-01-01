using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // The portable body editor declines paragraphs containing fields. Handle
    // only a literal grapheme touching a simple field, leaving the field intact.
    private bool TryDeleteLiteralBesideSimpleField(bool backward)
    {
        if (IsEditingLocked || !AllowsRestrictEditingOperation(RestrictEditingOperationKind.BodyTextEdit)
            || CurrentParagraph() is not { } paragraph
            || HasLockedContentControl(paragraph)
            || ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl))
            return false;

        var text = paragraph.PlainText;
        var caret = _caret.Offset;
        if (caret < 0 || caret > text.Length)
            return false;
        var start = backward ? DocumentTextElements.Previous(text, caret) : DocumentTextElements.Floor(text, caret);
        var end = backward ? DocumentTextElements.Ceiling(text, caret) : DocumentTextElements.Next(text, caret);
        if (start >= end || !RevisionEditPlanner.CanReplacePlainTextRange(paragraph, start, end - start))
            return false;

        var position = 0;
        var touchesField = false;
        foreach (var run in paragraph.Runs)
        {
            var next = position + run.Text.Length;
            if (run.FieldKind != RunFieldKind.None && run.ComplexField is null
                && run.CrossReference is null && run.TableFormula is null && run.Control is null
                && !run.FieldCodeVisible && next > position && (next == start || position == end))
                touchesField = true;
            if (Math.Min(end, next) > Math.Max(start, position)
                && (run.FootnoteId is not null || run.EndnoteId is not null || run.IsCommentReference
                    || run.IsPageBreak || run.IsColumnBreak || run.MoveRevisionId is not null
                    || run.Revision == RevisionKind.Deleted))
                return false;
            position = next;
        }
        if (!touchesField)
            return false;

        var block = _caret.Block;
        var removed = end - start;
        if (TrackChangesEnabled)
        {
            MutationBus.Execute(new ReplaceParagraphRunsCommand(block, p =>
            {
                var oldLength = p.PlainText.Length;
                RevisionEditPlanner.DeleteRangeAsRevision(
                    p, start, end, RevisionAuthor, _editingSession.RevisionDateXmlForEdit());
                removed = oldLength - p.PlainText.Length;
            }));
        }
        else
        {
            MutationBus.Execute(new ReplaceParagraphRunsCommand(block, p =>
            {
                // The command snapshots run references for undo. The range
                // replacer mutates covered runs, so detach them first.
                var copies = p.Runs.Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text)).ToList();
                p.Runs.Clear();
                p.Runs.AddRange(copies);
                RevisionEditPlanner.TryReplacePlainTextRange(p, start, end - start, string.Empty);
            }));
            PruneOrphanedCommentAndNoteAnchorsIfAny();
        }

        // A tracked forward delete advances over retained revision text.
        var nextCaret = !backward && TrackChangesEnabled ? end - removed : start;
        _caret = new DocPosition(block, nextCaret);
        _selectionAnchor = _caret;
        return true;
    }
}
