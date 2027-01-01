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

        // A PAGE result can render as "1" while its cached model text has
        // another length. Compute the gesture in display coordinates, then map
        // the literal range back to model offsets without entering a field.
        if (paragraph.Runs.Any(run => run.FieldCodeVisible
            || run.FieldKind == RunFieldKind.None && (RevisionEditPlanner.RunCarriesNonTextContent(run)
                || run.FootnoteId is not null || run.EndnoteId is not null
                || run.IsCommentReference || run.IsPageBreak || run.IsColumnBreak)))
            return false;

        var text = string.Concat(paragraph.Runs.Select(run => run.FieldKind != RunFieldKind.None
            ? ResolveSimpleFieldDisplayText(run) : run.Text));
        var caret = _caret.Offset;
        if (caret < 0 || caret > text.Length)
            return false;
        var start = backward ? DocumentTextElements.Previous(text, caret) : DocumentTextElements.Floor(text, caret);
        var end = backward ? DocumentTextElements.Ceiling(text, caret) : DocumentTextElements.Next(text, caret);
        if (start >= end)
            return false;

        var displayPosition = 0;
        var modelPosition = 0;
        var modelStart = -1;
        var modelEnd = -1;
        var touchesField = false;
        foreach (var run in paragraph.Runs)
        {
            var isField = run.FieldKind != RunFieldKind.None;
            var displayLength = isField ? ResolveSimpleFieldDisplayText(run).Length : run.Text.Length;
            var next = displayPosition + displayLength;
            if (isField && run.ComplexField is null && run.CrossReference is null
                && run.TableFormula is null && run.Control is null && displayLength > 0
                && (next == start || displayPosition == end))
                touchesField = true;
            if (Math.Min(end, next) > Math.Max(start, displayPosition))
            {
                if (isField || run.MoveRevisionId is not null || run.Revision == RevisionKind.Deleted)
                    return false;
                if (modelStart < 0)
                    modelStart = modelPosition + Math.Max(start, displayPosition) - displayPosition;
                modelEnd = modelPosition + Math.Min(end, next) - displayPosition;
            }
            displayPosition = next;
            modelPosition += run.Text.Length;
        }
        if (!touchesField || modelStart < 0 || modelEnd <= modelStart
            || !RevisionEditPlanner.CanReplacePlainTextRange(paragraph, modelStart, modelEnd - modelStart))
            return false;

        var block = _caret.Block;
        var removed = modelEnd - modelStart;
        if (TrackChangesEnabled)
        {
            MutationBus.Execute(new ReplaceParagraphRunsCommand(block, p =>
            {
                var oldLength = p.PlainText.Length;
                RevisionEditPlanner.DeleteRangeAsRevision(
                    p, modelStart, modelEnd, RevisionAuthor, _editingSession.RevisionDateXmlForEdit());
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
                RevisionEditPlanner.TryReplacePlainTextRange(p, modelStart, modelEnd - modelStart, string.Empty);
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
