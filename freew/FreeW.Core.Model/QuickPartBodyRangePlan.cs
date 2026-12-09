namespace FreeW.Core.Model;

// Detached paragraph composition. It creates no authority and writes no canonical model.
internal sealed record QuickPartBodyRangePlan(Paragraph[] Paragraphs, int CaretParagraphIndex, int CaretOffset)
{
    internal StoryParagraphRangePoint? CaretPoint { get; init; }
    internal static bool TryPlan(IReadOnlyList<Paragraph> sources, StoryParagraphRangePoint start,
        StoryParagraphRangePoint end, QuickPartMaterializedFragment fragment, QuickPartResourceDelta resources,
        out QuickPartBodyRangePlan? result, out string? refusal)
    {
        result = null; refusal = null;
        var incoming = fragment.Document.Blocks.OfType<Paragraph>().ToArray();
        if (incoming.Length == 0 || incoming.Length != fragment.Document.Blocks.Count || incoming.Length != fragment.SelectedMarks.Count
            || fragment.SelectedMarks.Take(incoming.Length - 1).Any(mark => mark is null))
        { refusal = "The Quick Part has no contiguous paragraph/selected-mark fragment."; return false; }
        var terminalBreak = fragment.SelectedMarks[^1] is not null;
        var rawStart = sources[0].Runs.Take(start.RunIndex).Sum(run => run.Text.Length) + start.Offset;
        var firstSelected = rawStart < sources[0].PlainText.Length ? sources[0].PlainText[rawStart] : '\0';
        var placeholder = firstSelected == '\uFFFC' ? '\uE000' : '\uFFFC';
        // The mapper needs UTF16 lengths and selected paragraph breaks, not input text. A
        // same-length scalar placeholder keeps authored soft breaks INSIDE a run from becoming
        // paragraph breaks, and cannot trigger its equal-literal no-op for a nonempty selection.
        var text = string.Join("\n", incoming.Select(paragraph => new string(placeholder, paragraph.PlainText.Length)))
            + (terminalBreak ? "\n" : "");
        var boundaryPlan = StoryParagraphRangeEditPlanner.Plan(sources, start, end, text);
        if (boundaryPlan.Outcome == StoryParagraphRangeEditOutcome.Refused)
        { refusal = boundaryPlan.RefusalReason; return false; }
        var prefix = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(sources[0], start.RunIndex, start.Offset, start.AfterAtomic);
        var suffix = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(sources[^1], end.RunIndex, end.Offset, end.AfterAtomic);
        if (prefix is null || suffix is null) { refusal = "A Quick Part endpoint is no longer splittable."; return false; }
        var output = new List<Paragraph>();
        for (var index = 0; index < incoming.Length + (terminalBreak ? 1 : 0); index++)
        {
            var mark = index < incoming.Length ? fragment.SelectedMarks[index] : null;
            var source = mark is not null ? incoming[index] : sources[^1];
            var paragraph = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
            paragraph.Runs.Clear(); paragraph.BookmarkNames.Clear(); paragraph.BookmarkBoundaries.Clear();
            paragraph.Formatting = source.Formatting with { TabStops = source.Formatting.TabStops.ToArray() };
            if (mark is not null)
            {
                paragraph.StyleId = resources.MapStyle(source.StyleId ?? DocumentStyle.FindDefaultParagraphStyleId(fragment.Document));
                paragraph.MarkFormatting = mark.Formatting;
                if (!resources.PrepareSelectedParagraph(fragment.Document, source, paragraph, out refusal)) return false;
            }
            output.Add(paragraph);
        }
        if (output.Count == 1)
        {
            // With no selected incoming mark, no source pPr may restyle the retained prefix.
            var first = sources[0]; output[0].Formatting = first.Formatting with { TabStops = first.Formatting.TabStops.ToArray() };
            output[0].StyleId = first.StyleId;
        }
        output[0].Runs.AddRange(prefix[0].Runs);
        for (var index = 0; index < incoming.Length; index++)
            foreach (var sourceRun in incoming[index].Runs)
            {
                var mapped = resources.MapStyle(sourceRun.StyleId);
                if (!resources.TryProjectRun(fragment.Document, incoming[index], sourceRun,
                        output[index], mapped, out var formatting, out refusal)) return false;
                var run = RevisionEditPlanner.CloneRunWithText(sourceRun, sourceRun.Text);
                run.Formatting = formatting; run.StyleId = mapped; output[index].Runs.Add(run);
            }
        var caretParagraph = output.Count - 1; var caretOffset = output[^1].PlainText.Length;
        Run? caretRun = output[^1].Runs.LastOrDefault();
        output[^1].Runs.AddRange(suffix[1].Runs);
        // The literal boundary planner's actual mapping is translated by semantic offsets, then
        // materialized at exact rich-run boundaries; no unselected bookmark is dropped or clamped.
        if (boundaryPlan.Outcome == StoryParagraphRangeEditOutcome.Planned)
        {
            if (boundaryPlan.Paragraphs.Count != output.Count)
            { refusal = "The rich splice and canonical boundary mapping disagree."; return false; }
            for (var index = 0; index < output.Count; index++)
            {
                var mapped = boundaryPlan.Paragraphs[index];
                var boundaries = mapped.BookmarkBoundaries.Select(boundary => (Boundary: boundary,
                    Offset: mapped.Runs.Take(boundary.RunIndex).Sum(run => run.Text.Length))).ToArray();
                foreach (var offset in boundaries.Select(item => item.Offset).Distinct().Order())
                    if (EnsureBoundary(output[index], offset, ref caretRun) < 0)
                    { refusal = "A mapped bookmark has no scalar rich boundary."; return false; }
                foreach (var item in boundaries)
                    output[index].BookmarkBoundaries.Add(item.Boundary with { RunIndex = EnsureBoundary(output[index], item.Offset, ref caretRun) });
                output[index].BookmarkNames.AddRange(mapped.BookmarkNames);
            }
        }
        else
        {
            // Equal literal text may be a rich formatting replacement; preserve the unchanged
            // bookmark positions instead of treating a literal no-op as loss of their authority.
            if (output.Count != 1 || sources.Count != 1) { refusal = "The rich no-op has no single source boundary."; return false; }
            var boundaries = sources[0].BookmarkBoundaries.Select(boundary => (Boundary: boundary,
                Offset: sources[0].Runs.Take(boundary.RunIndex).Sum(run => run.Text.Length))).ToArray();
            foreach (var offset in boundaries.Select(item => item.Offset).Distinct().Order())
                if (EnsureBoundary(output[0], offset, ref caretRun) < 0)
                { refusal = "A bookmark has no scalar rich boundary."; return false; }
            foreach (var item in boundaries)
                output[0].BookmarkBoundaries.Add(item.Boundary with { RunIndex = EnsureBoundary(output[0], item.Offset, ref caretRun) });
            output[0].BookmarkNames.AddRange(sources[0].BookmarkNames);
        }
        var actual = output[caretParagraph];
        var caretIndex = caretRun is null ? 0 : actual.Runs.FindIndex(run => ReferenceEquals(run, caretRun));
        if (caretIndex < 0) { refusal = "The accepted Quick Part caret lost its exact source run."; return false; }
        var point = caretRun is not null ? new StoryParagraphRangePoint(caretRun, caretIndex, caretRun.Text.Length,
                StoryParagraphRunEditPlanner.IsAtomic(caretRun))
            : actual.Runs.Count == 0 ? default : new(actual.Runs[0], 0, 0);
        result = new(output.ToArray(), caretParagraph, caretOffset) { CaretPoint = point }; return true;
    }
    private static int EnsureBoundary(Paragraph paragraph, int offset, ref Run? caretRun)
    {
        var position = 0;
        for (var index = 0; index < paragraph.Runs.Count; index++)
        {
            var run = paragraph.Runs[index];
            if (position == offset) return index;
            var next = position + run.Text.Length;
            if (offset > position && offset < next)
            {
                if (StoryParagraphRunEditPlanner.IsAtomic(run)) return -1;
                var at = offset - position;
                if (char.IsHighSurrogate(run.Text[at - 1]) && char.IsLowSurrogate(run.Text[at])) return -1;
                paragraph.Runs[index] = RevisionEditPlanner.CloneRunWithText(run, run.Text[..at]);
                var right = RevisionEditPlanner.CloneRunWithText(run, run.Text[at..]);
                paragraph.Runs.Insert(index + 1, right);
                if (ReferenceEquals(caretRun, run)) caretRun = right;
                return index + 1;
            }
            position = next;
        }
        return position == offset ? paragraph.Runs.Count : -1;
    }
}
