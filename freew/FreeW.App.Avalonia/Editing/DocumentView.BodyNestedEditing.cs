using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private FindReplaceEditDisposition ReplaceCurrentBodySelection(FindReplaceReplaceRequest request)
    {
        if (_bodyNestedCaret is not { } caret || _bodyNestedAnchor is not { } anchor
            || !BodyNestedSelectionOwnersCurrent() || !BodyNestedCurrent(caret.Target) || !BodyNestedCurrent(anchor.Target)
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
        if (edit.Paragraphs.Count != 1)
            return ApplyBodyParagraphSplice(target, edit.Paragraphs, edit.CaretParagraph, edit.CaretOffset, "Replace");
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

    private FindReplaceEditDisposition ApplyBodyFindRangeReplacement(FindReplaceReplaceRequest request,
        FindReplaceNestedMatch match, FindReplaceRevisionContext? tracked)
    {
        if (_bodyFindCueEndpoint is not { } endpoint || !BodyFindCueCurrent(endpoint)
            || !ReferenceEquals(endpoint.First.Source, match.SourceFirstParagraph)
            || !ReferenceEquals(endpoint.Last.Source, match.SourceLastParagraph)
            || !ReferenceEquals(endpoint.First.Cell, endpoint.Last.Cell))
            return FindReplaceEditDisposition.Refused;
        var first = endpoint.First; var last = endpoint.Last;
        if (last.ParagraphIndex < first.ParagraphIndex) return FindReplaceEditDisposition.Refused;
        // Retain the owners observed by Find; the current cell is never allowed to nominate a
        // same-text replacement paragraph as a new authority for the old selection.
        var sources = endpoint.Paragraphs.Select(witness => witness.Target.Source).ToArray();
        if (sources.Length != last.ParagraphIndex - first.ParagraphIndex + 1
            || !ReferenceEquals(sources[0], first.Source) || !ReferenceEquals(sources[^1], last.Source)
            || !BodyTableCellOrder.TryMapParagraphSpliceHints(first.Cell, first.ParagraphIndex, sources.Length, sources.Length, out _))
            return FindReplaceEditDisposition.Refused;
        var edit = FindReplaceBodyPlanner.PlanParagraphRangeMatch(_doc, sources, request, match.Start, match.EndOffset, tracked);
        if (edit is null) return FindReplaceEditDisposition.Refused;
        if (!edit.HasEffect) return FindReplaceEditDisposition.Unchanged;
        return ApplyBodyParagraphSplice(first, edit.Paragraphs, edit.CaretParagraph, edit.CaretOffset, "Replace", sources);
    }

    private FindReplaceEditDisposition ApplyBodyParagraphSplice(BodyNestedParagraph target,
        IReadOnlyList<Paragraph> paragraphs, int caretParagraph, int sourceOffset, string label,
        IReadOnlyList<Paragraph>? expectedSources = null, StoryParagraphRangePoint? acceptedCaret = null)
    {
        if (!BodyNestedCurrent(target) || !target.Owner.CanFormat || IsEditingLocked
            || caretParagraph < 0 || caretParagraph >= paragraphs.Count) return FindReplaceEditDisposition.Refused;
        var command = SourceBoundCellParagraphSpliceCommand.TryCreate(_doc, target.Block, target.Ancestors,
            target.Row, target.Column, target.ParagraphIndex, expectedSources ?? [target.Source], paragraphs, label);
        if (command is null) return FindReplaceEditDisposition.Refused;
        RunTextGesture(label, () =>
        {
            var affected = (expectedSources ?? [target.Source]).SelectMany(source => source.Runs).ToArray();
            IDocumentCommand edit = affected.Any(run => run.FootnoteId is not null || run.EndnoteId is not null || run.CommentId is not null)
                ? new AnnotationCleanupDocumentCommand(command, affected, label) : command;
            _bus.Execute(edit);
            // The command accepts its own detached clones. Only the now-live paragraph may own
            // the caret and its Undo/Redo state; planned paragraphs are never live source witnesses.
            var accepted = CaptureBodyNestedParagraph(target.Block, target.Table, target.Cell,
                target.Row, target.Column, target.ParagraphIndex + caretParagraph, target.Ancestors);
            if (acceptedCaret is { } exact) RefreshBodyNestedCaretAtRunBoundary(accepted, exact);
            else RefreshBodyNestedCaret(accepted, sourceOffset);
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
