using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Display offsets may differ from a field's cached model text. Delete a
    // complete field as one run and leave partial/unsupported field edits alone.
    private bool TryDeleteWholeSimpleField(bool backward, bool pruneAnchors = true)
    {
        if (_hfCaret is not null || _cellCaret is not null || _nestedCaret is not null
            || _shapeCaret is not null || CurrentParagraph() is not { } paragraph)
            return false;

        var selection = NormalizedSelection();
        if (selection is { } selected && selected.Start.Block != selected.End.Block)
            return false;
        var block = selection?.Start.Block ?? _caret.Block;
        var offset = _caret.Offset;
        var hasOtherStructuredContent = paragraph.Runs.Any(run => run.FieldKind == RunFieldKind.None
            && (RevisionEditPlanner.RunCarriesNonTextContent(run) || run.FootnoteId is not null
                || run.EndnoteId is not null || run.IsCommentReference || run.IsPageBreak
                || run.IsColumnBreak || run.PositionalTab is not null));
        var displayOffset = 0;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            var field = run.FieldKind != RunFieldKind.None || run.ComplexField is not null
                || run.CrossReference is not null || run.TableFormula is not null;
            var length = run.ComplexField is not null
                ? BuildBodyComplexFieldDisplayPlan(block, run).Text.Length
                : field ? ResolveSimpleFieldDisplayText(run).Length : run.Text.Length;
            var end = displayOffset + length;
            var touches = selection is { } range
                ? range.Start.Offset < end && range.End.Offset > displayOffset
                : backward ? offset > displayOffset && offset <= end
                    : offset >= displayOffset && offset < end;
            if (!field || length == 0 || !touches)
            {
                displayOffset = end;
                continue;
            }

            var whole = selection is { } s
                ? s.Start.Offset == displayOffset && s.End.Offset == end
                : backward ? offset == end : offset == displayOffset;
            if (!whole || hasOtherStructuredContent || IsEditingLocked
                || !AllowsRestrictEditingOperation(RestrictEditingOperationKind.BodyTextEdit)
                || HasLockedContentControl(paragraph)
                || ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl)
                || run.FieldKind == RunFieldKind.None || run.FieldLocked || run.FieldCodeVisible
                || run.ComplexField is not null || run.CrossReference is not null || run.TableFormula is not null
                || run.Control is not null || run.Citation is not null || run.MoveRevisionId is not null
                || run.Image is not null || run.Equation is not null || run.Shape is not null
                || run.WordArt is not null || run.Chart is not null || run.SmartArt is not null
                || run.EmbeddedObject is not null || run.DrawingGroup is not null || run.PositionalTab is not null
                || run.Ruby is not null || run.PreservedDrawing is not null || run.SubDocument is not null
                || run.IsPageBreak || run.IsColumnBreak || run.NestedRevision is not null
                || run.FootnoteId is not null || run.EndnoteId is not null || run.IsCommentReference
                || run.Revision == RevisionKind.Deleted)
                return true;

            var fieldIndex = index;
            var track = TrackChangesEnabled;
            var remove = !track || run.Revision == RevisionKind.Inserted
                && string.Equals(run.RevisionAuthor, RevisionAuthor, StringComparison.Ordinal);
            var edit = new ReplaceParagraphRunsCommand(block, p =>
            {
                if (!remove)
                {
                    var marked = RevisionEditPlanner.CloneRunWithText(p.Runs[fieldIndex], p.Runs[fieldIndex].Text);
                    marked.Revision = RevisionKind.Deleted;
                    marked.RevisionAuthor = RevisionAuthor;
                    marked.RevisionDateXml = _editingSession.RevisionDateXmlForEdit();
                    p.Runs[fieldIndex] = marked;
                    return;
                }

                p.Runs.RemoveAt(fieldIndex);
                for (var i = 0; i < p.BookmarkBoundaries.Count; i++)
                {
                    var boundary = p.BookmarkBoundaries[i];
                    if (boundary.RunIndex > fieldIndex)
                        p.BookmarkBoundaries[i] = boundary with { RunIndex = boundary.RunIndex - 1 };
                }
                for (var i = 0; i < p.PermissionBoundaries.Count; i++)
                {
                    var boundary = p.PermissionBoundaries[i];
                    if (boundary.RunIndex > fieldIndex)
                        p.PermissionBoundaries[i] = boundary with { RunIndex = boundary.RunIndex - 1 };
                }
            });
            if (pruneAnchors && (_doc.Footnotes.Count != 0 || _doc.Endnotes.Count != 0 || _doc.Comments.Count != 0))
                MutationBus.Execute(new CompositeDocumentCommand("Delete Field", [edit, new PruneOrphanedNoteAndCommentAnchorsCommand()]));
            else
                MutationBus.Execute(edit);
            var caret = selection is not null || backward || remove ? displayOffset : end;
            _caret = new DocPosition(block, caret);
            _selectionAnchor = _caret;
            return true;
        }
        return false;
    }
}
