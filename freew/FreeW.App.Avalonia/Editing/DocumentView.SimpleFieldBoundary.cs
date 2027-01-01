using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public partial class DocumentView
{
    // Body carets use displayed offsets. A simple field's cached text can have a different
    // length from its displayed result, so locate the run boundary before editing the model.
    private bool TryInsertAtSimpleFieldBoundary(Paragraph paragraph, int block, int offset, string text)
    {
        if (string.IsNullOrEmpty(text) || IsEditingLocked || HasLockedContentControl(paragraph)
            || ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl))
            return false;

        // Leave other structured display mappings to their existing editing paths.
        if (paragraph.Runs.Any(run => run.ComplexField is not null || run.TableFormula is not null
            || run.CrossReference is not null || run.Image is not null || run.Equation is not null
            || run.Shape is not null || run.WordArt is not null || run.Chart is not null
            || run.SmartArt is not null || run.EmbeddedObject is not null || run.DrawingGroup is not null
            || run.FootnoteId is not null || run.EndnoteId is not null || IsFloatingDrawingRun(run)))
            return false;

        var displayOffset = 0;
        var boundary = -1;
        var modelOffset = 0;
        var consumedModel = 0;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            var isField = run.FieldKind != RunFieldKind.None;
            var displayLength = isField ? ResolveSimpleFieldDisplayText(run).Length : run.Text.Length;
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

        if (boundary < 0)
            return false;

        var formatting = _pendingRunFmt ?? ActiveFormatting(paragraph, modelOffset);
        _pendingRunFmt = null;
        var link = ActiveLink(paragraph, modelOffset);
        var inserted = new Run(text, formatting)
        {
            Revision = TrackChangesEnabled ? RevisionKind.Inserted : RevisionKind.None,
            RevisionAuthor = TrackChangesEnabled ? RevisionAuthor : null,
            RevisionDateXml = TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null,
            HyperlinkUrl = link?.Url,
            HyperlinkAnchor = link?.Anchor,
            HyperlinkTooltip = link?.Tooltip,
        };
        MutationBus.Execute(new ReplaceParagraphRunsCommand(block, p =>
        {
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
