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
        var startPoint = new StoryParagraphRangePoint(from.Source, from.Index, from.Offset, from.AfterAtomic);
        var endPoint = new StoryParagraphRangePoint(to.Source, to.Index, to.Offset, to.AfterAtomic);
        var tracking = TrackChangesEnabled || _doc.TrackRevisions;
        StoryParagraphRangeEditPlan plan;
        if (tracking)
        {
            var document = _doc; var binding = _caretBindingIdentity; var bus = _bus;
            var invocationCaretState = CaptureTextCaretState(); var generation = _clipboardModelGeneration;
            var witnesses = sources.Select(source => new StructuralRevisionSourceWitness(source)).ToArray();
            bool Current() => ReferenceEquals(document, _doc) && ReferenceEquals(binding, _caretBindingIdentity)
                && ReferenceEquals(bus, _bus) && (!HasBoundHistory || IsBoundHistoryCurrent)
                && generation == _clipboardModelGeneration && SameClipboardCaret(invocationCaretState, CaptureTextCaretState()) && BodySelectionWitnessCurrent(selection)
                && !IsEditingLocked && (TrackChangesEnabled || _doc.TrackRevisions) == tracking
                && selection.Paragraphs.All(item => item.Target.Owner.CanFormat)
                && witnesses.All(witness => witness.IsCurrent);
            var author = RevisionAuthor;
            if (!Current()) return true;
            // Own-insertion admission needs the actual author. This detached eligibility
            // proposal precedes the date callback and is never published.
            plan = StoryParagraphRangeEditPlanner.Plan(sources, startPoint, endPoint, text,
                trackRevisions: tracking, revisionAuthor: author);
            if (plan.Outcome != StoryParagraphRangeEditOutcome.Planned || !Current()) return true;
            var date = _editingSession.RevisionDateXmlForEdit();
            if (!Current()) return true;
            plan = StoryParagraphRangeEditPlanner.Plan(sources, startPoint, endPoint, text,
                trackRevisions: tracking, revisionAuthor: author, revisionDateXml: date);
            if (plan.Outcome != StoryParagraphRangeEditOutcome.Planned || !Current()) return true;
        }
        else plan = StoryParagraphRangeEditPlanner.Plan(sources, startPoint, endPoint, text);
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
                for (var index = 0; index <= plan.CaretParagraphIndex; index++)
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

    // A provider can synchronously edit source without moving its caret. Keep exact run owners
    // and the paragraph policy used by the pure plan, independently of notification generations.
    private sealed class StructuralRevisionSourceWitness(Paragraph source)
    {
        private readonly NamedStyleRunWitness[] _runs = source.Runs.Select(NamedStyleRunWitness.Capture).ToArray();
        private readonly ParagraphFormatting _formatting = source.Formatting with { TabStops = source.Formatting.TabStops.ToArray() };
        private readonly ParagraphFormatRevision? _formatRevision = source.ParagraphFormatRevision is { } revision ? revision with
        { PreviousParagraphFormatting = revision.PreviousParagraphFormatting with { TabStops = revision.PreviousParagraphFormatting.TabStops.ToArray() } } : null;
        private readonly object?[] _policy = Policy(source);
        private readonly string[] _names = source.BookmarkNames.ToArray();
        private readonly BookmarkBoundary[] _boundaries = source.BookmarkBoundaries.ToArray();
        public bool IsCurrent => (source.Formatting with { TabStops = _formatting.TabStops }) == _formatting
            && source.Formatting.TabStops.SequenceEqual(_formatting.TabStops)
            && SameFormatRevision(source.ParagraphFormatRevision) && _policy.SequenceEqual(Policy(source))
            && _names.SequenceEqual(source.BookmarkNames)
            && _boundaries.SequenceEqual(source.BookmarkBoundaries) && source.Runs.Count == _runs.Length
            && source.Runs.Zip(_runs).All(pair => ReferenceEquals(pair.First, pair.Second.Source) && pair.Second.IsCurrent);
        private bool SameFormatRevision(ParagraphFormatRevision? current) => _formatRevision is null ? current is null
            : current is not null && (current with { PreviousParagraphFormatting = _formatRevision.PreviousParagraphFormatting }) == _formatRevision
                && (current.PreviousParagraphFormatting with { TabStops = _formatRevision.PreviousParagraphFormatting.TabStops }) == _formatRevision.PreviousParagraphFormatting
                && current.PreviousParagraphFormatting.TabStops.SequenceEqual(_formatRevision.PreviousParagraphFormatting.TabStops);
        private static object?[] Policy(Paragraph paragraph) => [paragraph.StyleId, paragraph.MarkFormatting,
            paragraph.MarkRevision, paragraph.MarkRevisionAuthor, paragraph.MarkRevisionDateXml,
            paragraph.ParagraphFormatRevision, paragraph.SectionBreak, paragraph.SpanningFieldStart,
            paragraph.SpanningFieldOwner, paragraph.EndsSpanningField, paragraph.DropCap, paragraph.Frame,
            paragraph.LegacyTextBoxFrame, paragraph.FrameHorizontalAlignment, paragraph.PreservedNumbering,
            paragraph.BlockContentControl, paragraph.BlockCustomXml];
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
