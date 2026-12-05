using FreeW.App.Presentation.Dialogs;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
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
