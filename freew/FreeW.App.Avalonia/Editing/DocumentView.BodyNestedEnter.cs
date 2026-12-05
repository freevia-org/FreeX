using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Avalonia.Editing;

public sealed partial class DocumentView
{
    private readonly record struct BodyRunPoint(Run? Source, int Index, int Offset, bool AfterAtomic = false);

    // A native body owner always consumes Enter, even when its source or boundary has retired.
    // Falling through would reinterpret its cell coordinates as an unrelated containing paragraph.
    private bool TryBodyNestedEnter()
    {
        if (TryEditNativeBodyRange("\n", "Insert paragraph break", out _)) return true;
        if (_bodyNestedCaret is not { } caret) return false;
        var target = caret.Target;
        if (!BodyNestedCurrent(target) || !target.Owner.CanFormat || IsEditingLocked
            || _bodySelectionWitness is { } observed && !BodySelectionWitnessCurrent(observed)
            || _bodyNestedAnchor is not { } anchor || !BodyNestedCurrent(anchor.Target)
            || !ReferenceEquals(target.Source, anchor.Target.Source)) return true;
        var start = Math.Min(caret.Offset, anchor.Offset); var end = Math.Max(caret.Offset, anchor.Offset);
        var address = BodyNestedKeyboardParagraph(target);
        if (!TryBodyRunPoint(address, start, out var from) || !TryBodyRunPoint(address, end, out var to)) return true;
        var rawStart = BodyRunPointOffset(target.Source, from); var rawEnd = BodyRunPointOffset(target.Source, to);
        if (ContentControlSpans(target.Source).Any(span => rawStart > span.Start && rawStart < span.Start + span.Length)) return true;
        var remaining = target.Source;
        IReadOnlyList<Paragraph>? split;
        if (start == end)
            split = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(remaining, from.Index, from.Offset, from.AfterAtomic);
        else
        {
            var selection = DocumentDisplaySelectionPlanner.Plan(BuildDisplaySelectionSpans(address), start, end);
            if (!selection.CanMutate || !CanDeleteDisplaySelection(target.Source, selection)
                || TrackChangesEnabled && selection.WholeAtomicRuns.Count > 0) return true;
            remaining = DocumentModelCloner.CloneParagraph(target.Source, RevisionClonePolicy.Preserve);
            remaining.Runs.Clear();
            remaining.Runs.AddRange(target.Source.Runs.Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text)));
            RevisionEditPlanner.DeleteResult? deletion = TrackChangesEnabled
                ? RevisionEditPlanner.DeleteRangeAsRevision(remaining, rawStart, rawEnd,
                    RevisionAuthor, _editingSession.RevisionDateXmlForEdit()) : null;
            var splitOffset = deletion?.CaretOffset ?? rawStart;
            if (!TrackChangesEnabled)
            {
                var edit = StoryParagraphRunEditPlanner.PlanReplace(remaining, rawStart, rawEnd, []);
                if (edit is null) return true;
                edit.ApplyTo(remaining);
            }
            split = StoryParagraphRunEditPlanner.PlanSplit(remaining, splitOffset);
        }
        if (split is null) return true;
        if (start == end && target.Source.PlainText.Length == 0 && target.Source.Formatting.ListKind != ListKind.None
            && target.Source.Runs.All(run => !StoryParagraphRunEditPlanner.IsAtomic(run)))
        {
            var format = target.Source.Formatting.ListLevel == 0
                ? target.Source.Formatting with { ListKind = ListKind.None, ListLevel = 0 }
                : target.Source.Formatting with { ListLevel = target.Source.Formatting.ListLevel - 1 };
            _bus.Execute(new SourceBoundParagraphFormattingCommand(target.Owner, format));
            RefreshBodyNestedCaret(target, 0); return true;
        }
        if (target.Source.StyleId is { } id && _doc.Styles.TryGetValue(id, out var style)
            && style.NextStyleId is { } next && _doc.Styles.ContainsKey(next)) split[1].StyleId = next;
        // The inserted mark is the head's new paragraph boundary; the original mark stays in the tail.
        split[0].MarkRevision = TrackChangesEnabled ? RevisionKind.Inserted : RevisionKind.None;
        split[0].MarkRevisionAuthor = TrackChangesEnabled ? RevisionAuthor : null;
        split[0].MarkRevisionDateXml = TrackChangesEnabled ? _editingSession.RevisionDateXmlForEdit() : null;
        ApplyBodyParagraphSplice(target, split, 1, 0, "Insert paragraph break");
        return true;
    }

    private static int BodyRunPointOffset(Paragraph source, BodyRunPoint point) =>
        source.Runs.Take(point.Index).Sum(run => run.Text.Length) + point.Offset;

    private bool TryBodyRunPoint(KeyboardParagraph address, int offset, out BodyRunPoint point)
    {
        point = default;
        if (address.BodyTarget is not { } target || !BodyNestedCurrent(target)) return false;
        var spans = BuildDisplaySelectionSpans(address);
        var text = string.Concat(spans.Select(span => span.DisplayText));
        if (offset < 0 || offset > text.Length || SplitsDisplaySelectionSurrogate(text, offset)) return false;
        BodyRunPoint? literal = null; BodyRunPoint? atomic = null; var position = 0;
        foreach (var span in spans)
        {
            if (span.SourceRunIndex < 0 || span.SourceRunIndex >= target.Source.Runs.Count
                || !ReferenceEquals(target.Source.Runs[span.SourceRunIndex], span.SourceRun)) return false;
            var projection = ResolveRunDisplayProjection(address.Model, span.SourceRun, span.SourceRunIndex,
                address.BlockIndex, isTableCell: true);
            var end = position + span.DisplayText.Length;
            if (projection.IsHidden) { position = end; continue; }
            if (span.IsAtomic)
            {
                // The native caret has no run-side affinity for a zero-display object.
                if (span.DisplayText.Length == 0 && offset == position || offset > position && offset < end) return false;
                if (offset == position) atomic ??= new(span.SourceRun, span.SourceRunIndex, 0);
                if (offset == end) atomic = new(span.SourceRun, span.SourceRunIndex, span.SourceRun.Text.Length, true);
            }
            else if (offset >= position && offset <= end)
            {
                var local = span.DisplayToModelBoundaries?[offset - position] ?? offset - position;
                if (!TryLiteralDisplayBoundary(span.SourceRun, projection, local, out _)) return false;
                var candidate = new BodyRunPoint(span.SourceRun, span.SourceRunIndex, local);
                if (span.SourceRun.Text.Length == 0 && span.SourceRun.Control is not null) { point = candidate; return true; }
                literal ??= candidate;
            }
            position = end;
        }
        if ((literal ?? atomic) is { } found) { point = found; return true; }
        if (target.Source.Runs.Count == 0 && offset == 0) { point = new(null, 0, 0); return true; }
        return false;
    }
}
