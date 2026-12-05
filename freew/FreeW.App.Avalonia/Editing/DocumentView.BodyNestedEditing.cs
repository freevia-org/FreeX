using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private FindReplaceEditDisposition ReplaceCurrentBodySelection(FindReplaceReplaceRequest request)
    {
        if (_bodyNestedCaret is not { } caret || _bodyNestedAnchor is not { } anchor
            || !BodyNestedCurrent(caret.Target) || !BodyNestedCurrent(anchor.Target)
            || !ReferenceEquals(caret.Target.Source, anchor.Target.Source)) return FindReplaceEditDisposition.Refused;
        if (caret.Offset == anchor.Offset) return FindReplaceEditDisposition.NotSelected;
        var address = BodyNestedKeyboardParagraph(caret.Target);
        if (!TryMapCellFindBoundary(address, Math.Min(caret.Offset, anchor.Offset), false, out var start)
            || !TryMapCellFindBoundary(address, Math.Max(caret.Offset, anchor.Offset), false, out var end))
            return FindReplaceEditDisposition.Refused;
        // Undo restores the actual source selection, not a cached Find request. Revalidate that
        // current selection against the current query instead of replaying its old search state.
        var match = FindReplaceBodyPlanner.FindNextOrdered(_doc, request.ToSearchRequest(),
            caret.Target.Block, caret.Target.Source, start)?.Nested;
        if (match is null || !ReferenceEquals(match.SourceFirstParagraph, caret.Target.Source)
            || !ReferenceEquals(match.SourceLastParagraph, caret.Target.Source)
            || match.Start != start || match.EndOffset != end) return FindReplaceEditDisposition.NotSelected;
        var tracked = TrackChangesEnabled
            ? new FindReplaceRevisionContext(RevisionAuthor, _editingSession.RevisionDateXmlForEdit()) : null;
        return ApplyBodyFindReplacement(request, match, tracked, caret.Target);
    }

    private FindReplaceEditDisposition ApplyBodyFindReplacement(FindReplaceReplaceRequest request,
        FindReplaceNestedMatch match, FindReplaceRevisionContext? tracked, BodyNestedParagraph target)
    {
        if (!BodyNestedCurrent(target) || !target.Owner.CanFormat || IsEditingLocked
            || !ReferenceEquals(match.SourceFirstParagraph, target.Source)
            || !ReferenceEquals(match.SourceLastParagraph, target.Source)) return FindReplaceEditDisposition.Refused;
        var edit = FindReplaceBodyPlanner.PlanParagraphMatch(_doc, target.Source, request, match.Start, match.EndOffset, tracked);
        if (edit is null) return FindReplaceEditDisposition.Refused;
        if (!edit.HasEffect) return FindReplaceEditDisposition.Unchanged;
        if (edit.Paragraphs.Count != 1) return FindReplaceEditDisposition.Refused; // Bound structural command follows this run-edit adapter.
        var after = edit.Paragraphs[0];
        var runs = new StoryParagraphRunEditPlan(after.Runs, after.BookmarkBoundaries, match.Start, match.EndOffset, edit.CaretOffset);
        var command = SourceBoundParagraphRunEditCommand.ForCellPath(_doc, target.Block, target.Ancestors,
            target.Row, target.Column, target.ParagraphIndex, target.Source, runs, "Replace");
        RunTextGesture("Replace", () =>
        {
            _bus.Execute(command);
            if (after.Formatting != target.Source.Formatting || after.StyleId != target.Source.StyleId)
                _bus.Execute(new SourceBoundParagraphFormattingCommand(target.Owner, after.Formatting, after.StyleId));
            RefreshBodyNestedCaret(target, edit.CaretOffset);
        });
        return FindReplaceEditDisposition.Applied;
    }

    private void RefreshBodyNestedCaret(BodyNestedParagraph target, int sourceOffset)
    {
        if (_laidOutWidth < 0) Relayout(_textGestureActive ? _textGestureLayoutWidth : FallbackWidth);
        if (!TryMapCellFindBoundary(BodyNestedKeyboardParagraph(target), sourceOffset, true, out var displayOffset))
            throw new InvalidOperationException("The accepted body edit has no exact display caret boundary.");
        _bodyFindCueEndpoint = null;
        PlaceBodyNestedCaret(target, displayOffset);
    }
}
