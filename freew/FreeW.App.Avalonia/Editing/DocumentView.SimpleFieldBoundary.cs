using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public partial class DocumentView
{
    // Body carets use displayed offsets. A simple field's cached text can have a different
    // length from its displayed result, so locate the run boundary before editing the model.
    private bool TryInsertAtSimpleFieldBoundary(Paragraph paragraph, int block, int offset, string text)
    {
        if (string.IsNullOrEmpty(text) || IsEditingLocked
            || !AllowsRestrictEditingOperation(RestrictEditingOperationKind.BodyTextEdit)
            || HasLockedContentControl(paragraph)
            || ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl))
            return false;

        // Only simple fields and literal runs have the display/model mapping below.
        if (paragraph.Runs.Any(run => run.ComplexField is not null || run.TableFormula is not null
            || run.CrossReference is not null || run.Image is not null || run.Equation is not null
            || run.Shape is not null || run.WordArt is not null || run.Chart is not null
            || run.SmartArt is not null || run.EmbeddedObject is not null || run.DrawingGroup is not null
            || run.FootnoteId is not null || run.EndnoteId is not null || IsFloatingDrawingRun(run)
            || run.FieldCodeVisible || run.Control is not null || run.Ruby is not null
            || run.PreservedDrawing is not null || run.SubDocument is not null || run.PositionalTab is not null
            || run.IsCommentReference || run.IsPageBreak || run.IsColumnBreak))
            return false;

        if (!paragraph.Runs.Any(run => run.FieldKind != RunFieldKind.None))
            return false;

        var displayOffset = 0;
        var boundary = -1;
        var modelOffset = 0;
        var literalInterior = false;
        Run? literalSource = null;
        var literalCandidate = -1;
        var literalCandidateBlocked = false;
        var consumedModel = 0;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            var isField = run.FieldKind != RunFieldKind.None;
            var displayLength = isField ? ResolveSimpleFieldDisplayText(run).Length : run.Text.Length;
            if (!isField && displayLength > 0 && offset >= displayOffset
                && offset <= displayOffset + displayLength)
            {
                literalCandidate = consumedModel + offset - displayOffset;
                literalCandidateBlocked = run.NestedRevision is not null || run.MoveRevisionId is not null
                    || run.Revision == RevisionKind.Deleted
                    || TrackChangesEnabled && run.Revision == RevisionKind.Inserted
                        && !string.Equals(run.RevisionAuthor, RevisionAuthor, StringComparison.Ordinal);
            }
            if (!isField && offset > displayOffset && offset < displayOffset + displayLength)
            {
                if (literalCandidateBlocked)
                    return false;
                boundary = index;
                modelOffset = consumedModel + offset - displayOffset;
                literalInterior = true;
                literalSource = run;
                break;
            }
            if (isField && displayLength > 0)
            {
                if (offset == displayOffset)
                {
                    boundary = index;
                    modelOffset = consumedModel;
                    break;
                }
                if (offset == displayOffset + displayLength)
                {
                    boundary = index + 1;
                    modelOffset = consumedModel + run.Text.Length;
                    break;
                }
            }
            displayOffset += displayLength;
            consumedModel += run.Text.Length;
        }

        if (boundary < 0 && literalCandidate >= 0 && !literalCandidateBlocked)
        {
            boundary = 0;
            modelOffset = literalCandidate;
            literalInterior = true;
        }
        if (boundary < 0)
            return false;

        var formatting = _pendingRunFmt ?? ActiveFormatting(paragraph, modelOffset);
        _pendingRunFmt = null;
        var link = ActiveLink(paragraph, modelOffset);
        // At a literal-run seam, character style follows the left caret affinity.
        // A comment extends across the seam only if both sides belong to it.
        Run? left = literalSource;
        Run? right = literalSource;
        if (literalInterior && literalSource is null)
        {
            left = modelOffset > 0 ? RevisionEditPlanner.RunAtOffset(paragraph, modelOffset) : null;
            right = modelOffset < paragraph.PlainText.Length
                ? RevisionEditPlanner.RunAtOffset(paragraph, modelOffset + 1) : null;
            if (left?.FieldKind != RunFieldKind.None) left = null;
            if (right?.FieldKind != RunFieldKind.None) right = null;
        }
        var inserted = new Run(text, formatting)
        {
            Revision = TrackChangesEnabled ? RevisionKind.Inserted : RevisionKind.None,
            RevisionAuthor = TrackChangesEnabled ? RevisionAuthor : null,
            RevisionDateXml = TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null,
            HyperlinkUrl = link?.Url,
            HyperlinkAnchor = link?.Anchor,
            HyperlinkTooltip = link?.Tooltip,
            StyleId = (left ?? right)?.StyleId,
            CommentId = left?.CommentId is { } commentId && right?.CommentId == commentId
                ? commentId : null,
        };
        // Use the same interior-scope policy as ordinary body typing. Model offsets
        // are essential here because a field's displayed and cached lengths differ.
        if (literalInterior && InlineScopeAtInterior(paragraph, modelOffset) is { } scope)
        {
            inserted.InlineCustomXml = scope.InlineCustomXml;
            inserted.SmartTag = scope.SmartTag;
            inserted.BidiScope = scope.BidiScope;
            inserted.BidiOriginalRtl = scope.BidiOriginalRtl;
        }
        MutationBus.Execute(new ReplaceParagraphRunsCommand(block, p =>
        {
            if (literalInterior)
            {
                RevisionEditPlanner.InsertRunWithBoundaries(p, modelOffset, inserted);
                return;
            }
            p.Runs.Insert(boundary, inserted);
            for (var index = 0; index < p.BookmarkBoundaries.Count; index++)
            {
                var mark = p.BookmarkBoundaries[index];
                if (mark.RunIndex > boundary)
                    p.BookmarkBoundaries[index] = mark with { RunIndex = mark.RunIndex + 1 };
            }
            for (var index = 0; index < p.PermissionBoundaries.Count; index++)
            {
                var mark = p.PermissionBoundaries[index];
                if (mark.RunIndex > boundary)
                    p.PermissionBoundaries[index] = mark with { RunIndex = mark.RunIndex + 1 };
            }
        }));
        _caret = new DocPosition(block, offset + text.Length);
        _selectionAnchor = _caret;
        return true;
    }
}
