using FreeW.App.Presentation.Dialogs;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    // Handled and applied are separate: an unsupported/stale body range must never fall
    // through to the legacy containing-cell coordinates after declining its own operation.
    private bool TryEditNativeBodyRange(string text, string label, out bool applied)
    {
        applied = false;
        if (_bodyNestedCaret is not { } caret || _bodyNestedAnchor is not { } anchor
            || ReferenceEquals(caret.Target.Source, anchor.Target.Source)) return false;
        if (!TryGetBodySelection(out var selection) || IsEditingLocked
            || selection.Paragraphs.Any(item => !item.Target.Owner.CanFormat)) return true;
        var first = selection.Paragraphs[0].Target; var last = selection.Paragraphs[^1].Target;
        if (!TryBodyRunPoint(BodyNestedKeyboardParagraph(first), selection.Start, out var from)
            || !TryBodyRunPoint(BodyNestedKeyboardParagraph(last), selection.End, out var to)) return true;
        var sources = selection.Paragraphs.Select(item => item.Target.Source).ToArray();
        var plan = StoryParagraphRangeEditPlanner.Plan(sources,
            new(from.Source, from.Index, from.Offset, from.AfterAtomic), new(to.Source, to.Index, to.Offset, to.AfterAtomic),
            text, trackRevisions: TrackChangesEnabled || _doc.TrackRevisions);
        if (plan.Outcome != StoryParagraphRangeEditOutcome.Planned) return true;
        if (text.Length > 0)
        {
            var startOffset = sources[0].Runs.Take(from.Index).Sum(run => run.Text.Length) + from.Offset;
            var endOffset = sources[^1].Runs.Take(to.Index).Sum(run => run.Text.Length) + to.Offset;
            var ranges = sources.Select((source, index) => (Paragraph: source,
                Start: index == 0 ? startOffset : 0,
                End: index == sources.Length - 1 ? endOffset : source.PlainText.Length)).ToArray();
            var commentId = AnnotationCleanupDocumentCommand.RangeReplacementCommentId(_doc, ranges);
            if (commentId is not null)
            {
                // The range plan preserves insertion boundaries. Annotate only its new literal
                // runs; retained prefix/suffix runs keep their original, possibly different owners.
                for (var index = 0; index < plan.Paragraphs.Count; index++)
                {
                    var paragraph = plan.Paragraphs[index]; var position = 0;
                    var start = index == 0 ? startOffset : 0;
                    var end = index == plan.CaretParagraphIndex ? plan.CaretTextOffset : paragraph.PlainText.Length;
                    foreach (var run in paragraph.Runs)
                    {
                        var after = position + run.Text.Length;
                        if (position >= start && after <= end && run.Text.Length > 0) run.CommentId = commentId;
                        position = after;
                    }
                }
            }
        }
        applied = ApplyBodyParagraphSplice(first, plan.Paragraphs, plan.CaretParagraphIndex, plan.CaretTextOffset,
            label, sources, plan.Caret) == FindReplaceEditDisposition.Applied;
        return true;
    }

    private void RefreshBodyNestedCaretAtRunBoundary(BodyNestedParagraph target, StoryParagraphRangePoint point)
    {
        if (!BodyNestedCurrent(target)) throw new InvalidOperationException("The accepted caret lost its canonical paragraph.");
        if (_laidOutWidth < 0) Relayout(_textGestureActive ? _textGestureLayoutWidth : FallbackWidth);
        if (target.Source.Runs.Count == 0 && point.SourceRun is null && point.RunIndex == 0 && point.Offset == 0)
        {
            _bodyFindCueEndpoint = null; PlaceBodyNestedCaret(target, 0); return;
        }
        if (point.RunIndex < 0 || point.RunIndex >= target.Source.Runs.Count)
            throw new InvalidOperationException("The accepted caret has no source-run index.");
        // Never keep the plan's detached SourceRun as a live witness. The source-bound command
        // cloned its proposal, so recapture the run on the accepted paragraph by the exact index.
        var source = target.Source.Runs[point.RunIndex]; var address = BodyNestedKeyboardParagraph(target); var position = 0;
        foreach (var span in BuildDisplaySelectionSpans(address))
        {
            if (span.SourceRunIndex == point.RunIndex && ReferenceEquals(span.SourceRun, source))
            {
                int local;
                if (span.IsAtomic)
                {
                    if (point.Offset != (point.AfterAtomic ? source.Text.Length : 0))
                        throw new InvalidOperationException("The accepted atomic caret has no exact side.");
                    local = point.AfterAtomic ? span.DisplayText.Length : 0;
                }
                else
                {
                    var projection = ResolveRunDisplayProjection(target.Source, source, point.RunIndex, target.Block, isTableCell: true);
                    if (point.AfterAtomic || !TryLiteralDisplayBoundary(source, projection, point.Offset, out local))
                        throw new InvalidOperationException("The accepted literal caret has no exact display boundary.");
                }
                _bodyFindCueEndpoint = null; PlaceBodyNestedCaret(target, position + local); return;
            }
            position += span.DisplayText.Length;
        }
        throw new InvalidOperationException("The accepted caret has no native display span.");
    }
}
