using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // The ordinary cell projection contains characters only. Keep inline pictures in the
    // original run sequence and edit only literal runs when that projection would lose them.
    private static bool IsSimpleInlinePicture(Run run) =>
        run.Image is { Wrapping: ImageWrapping.Inline } && run.Text.Length == 0
        && run.Revision == RevisionKind.None && run.FormatRevision is null && run.Control is null
        && run.FieldKind == RunFieldKind.None && run.ComplexField is null && run.Citation is null
        && run.CrossReference is null && run.Ruby is null && run.PreservedDrawing is null
        && run.DrawingGroup is null && run.Shape is null && run.Equation is null && run.SmartArt is null
        && run.Chart is null && run.EmbeddedObject is null && run.FootnoteId is null && run.EndnoteId is null
        && !run.IsPageBreak && !run.IsColumnBreak && !run.IsCommentReference
        && run.InlineCustomXml is null && run.SmartTag is null && run.BidiScope is null;

    private bool TryEditCellTextAroundPicture(string? inserted, bool backward = false)
    {
        if (_cellCaret is not { } caret
            || GetCellParagraph(caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx) is not { } paragraph
            || !paragraph.Runs.Any(run => run.Image is not null))
            return false;

        // Complex stories need the full structured editing path. Refuse them until it
        // can preserve their boundaries together with the picture.
        if (IsEditingLocked || TrackChangesEnabled || SelectedCellRange is not null
            || _nestedCaret is not null || !IsCellPictureTableEditable(caret.TableBlock)
            || ContentControlInteractionPlanner.IsBlockContentControlLocked(paragraph.BlockContentControl)
            || paragraph.BookmarkBoundaries.Count != 0 || paragraph.PermissionBoundaries.Count != 0
            || paragraph.Runs.Any(run => run.NestedRevision is not null || run.MoveRevisionId is not null
                || run.RevisionAuthor is not null || run.RevisionDateXml is not null
                || run.PositionalTab is not null || run.SubDocument is not null
                || !(IsPlainTextRun(run) || IsSimpleInlinePicture(run)))
            || _cellAnchor is { } anchor
                && (anchor.TableBlock != caret.TableBlock || anchor.Row != caret.Row
                    || anchor.Col != caret.Col || anchor.ParaIdx != caret.ParaIdx))
            return true;

        var text = paragraph.PlainText;
        var anchorOffset = _cellAnchor?.Offset ?? caret.Offset;
        var start = Math.Clamp(Math.Min(anchorOffset, caret.Offset), 0, text.Length);
        var end = Math.Clamp(Math.Max(anchorOffset, caret.Offset), start, text.Length);
        if (inserted is null && start == end)
        {
            if (backward) start = DocumentTextElements.Previous(text, start);
            else end = DocumentTextElements.Next(text, end);
        }
        if (start == end && string.IsNullOrEmpty(inserted))
            return true;

        // Text offsets cannot select a zero-width picture. Never delete or move one
        // as a side effect of a range that crosses its anchor.
        var position = 0;
        foreach (var run in paragraph.Runs)
        {
            if (run.Image is not null && start < position && position < end)
                return true;
            position += run.Text.Length;
        }

        var witness = CaptureCellCaretWitness();
        var formatting = _pendingRunFmt ?? ActiveFormatting(paragraph, start);
        var next = start + (inserted?.Length ?? 0);
        MutationBus.Execute(new ReplaceCellParagraphRunsCommand(
            caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx, p =>
            {
                var result = new List<Run>();
                var offset = 0;
                var added = string.IsNullOrEmpty(inserted);

                void AddInsertion()
                {
                    if (added) return;
                    result.Add(new Run(inserted!, formatting));
                    added = true;
                }

                foreach (var run in p.Runs)
                {
                    var limit = offset + run.Text.Length;
                    if (run.Image is not null)
                    {
                        result.Add(run);
                        offset = limit;
                        continue;
                    }

                    var lo = Math.Clamp(start - offset, 0, run.Text.Length);
                    var hi = Math.Clamp(end - offset, lo, run.Text.Length);
                    if (lo == hi && (limit <= start || offset > start || added))
                    {
                        result.Add(run);
                    }
                    else
                    {
                        if (lo > 0) result.Add(RevisionEditPlanner.CloneRunWithText(run, run.Text[..lo]));
                        if (start < limit) AddInsertion();
                        if (hi < run.Text.Length)
                            result.Add(RevisionEditPlanner.CloneRunWithText(run, run.Text[hi..]));
                    }
                    offset = limit;
                }
                AddInsertion();
                p.Runs.Clear();
                p.Runs.AddRange(result);
            }));

        if (!IsCellCaretWitnessCurrent(witness))
            return true;
        _pendingRunFmt = null;
        _cellCaret = caret with { Offset = next };
        _cellAnchor = _cellCaret;
        _caret = new DocPosition(caret.TableBlock, FindCellGlyphOffset(
            caret.TableBlock, caret.Row, caret.Col, caret.ParaIdx, next));
        _selectionAnchor = _caret;
        return true;
    }
}
