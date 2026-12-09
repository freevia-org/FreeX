namespace FreeW.Core.Model;

// Detached paragraph composition. It creates no authority and writes no canonical model.
internal sealed record QuickPartBodyRangePlan(Block[] Blocks, int CaretBlockIndex, int CaretOffset)
{
    internal StoryParagraphRangePoint? CaretPoint { get; init; }
    internal static bool TryPlan(IReadOnlyList<Paragraph> sources, StoryParagraphRangePoint start,
        StoryParagraphRangePoint end, QuickPartMaterializedFragment fragment, QuickPartResourceDelta resources,
        out QuickPartBodyRangePlan? result, out string? refusal)
    {
        result = null; refusal = null;
        if (fragment.Document.Blocks.Count > 0 && fragment.Document.Blocks.All(block => block is Table))
            return TryPlanWholeTables(sources, start, end, fragment, resources, out result, out refusal);
        var incoming = fragment.Document.Blocks.OfType<Paragraph>().ToArray();
        var marks = fragment.Document.Blocks.Select((block, index) => (block, index)).Where(item => item.block is Paragraph)
            .Select(item => fragment.SelectedMarks[item.index]).ToArray();
        if (incoming.Length == 0 || fragment.SelectedMarks.Count != fragment.Document.Blocks.Count
            || fragment.Document.Blocks[0] is not Paragraph || fragment.Document.Blocks[^1] is not Paragraph
            || fragment.Document.Blocks.Any(block => block is not (Paragraph or Table))
            || marks.Take(incoming.Length - 1).Any(mark => mark is null))
        { refusal = "The Quick Part has no contiguous paragraph/selected-mark fragment."; return false; }
        var terminalBreak = marks[^1] is not null;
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
            var mark = index < incoming.Length ? marks[index] : null;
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
        // Canonical source-run affinity, as in StoryParagraphRangeEditPlanner.MapBookmarks.
        // Unlike a UTF16 re-projection, physical prefix/caret/suffix boundaries retain both sides
        // of a zero-cache atomic node. No accepted cached text is changed for mapping.
        var collapsed = sources.Count == 1 && Boundary(start) == Boundary(end);
        var collapsedPairs = collapsed ? sources[0].BookmarkBoundaries.GroupBy(marker => marker.PairKey, StringComparer.Ordinal)
            .Where(group => group.Any(marker => marker.Kind == BookmarkBoundaryKind.Start)
                && group.Any(marker => marker.Kind == BookmarkBoundaryKind.End)
                && group.All(marker => CompareBoundary(marker.RunIndex, start) == 0))
            .Select(group => group.Key).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
        var beforeInsertion = prefix[0].Runs.Count;
        var caretBoundary = caretRun is null ? 0 : output[^1].Runs.FindIndex(run => ReferenceEquals(run, caretRun)) + 1;
        for (var index = 0; index < sources.Count; index++)
        foreach (var marker in sources[index].BookmarkBoundaries)
        {
            var from = index == 0 ? CompareBoundary(marker.RunIndex, start) : 1;
            var to = index == sources.Count - 1 ? CompareBoundary(marker.RunIndex, end) : -1;
            Paragraph owner; int mapped;
            if (from < 0 || from == 0 && (!collapsed || marker.Kind == BookmarkBoundaryKind.End && !collapsedPairs.Contains(marker.PairKey)))
            {
                owner = output[0]; mapped = from < 0 ? marker.RunIndex : beforeInsertion;
            }
            else if (to > 0)
            {
                owner = output[^1]; mapped = caretBoundary + marker.RunIndex - (sources[^1].Runs.Count - suffix[1].Runs.Count);
            }
            else { owner = output[^1]; mapped = caretBoundary; }
            if (mapped < 0 || mapped > owner.Runs.Count)
            { refusal = "A retained bookmark has no physical rich-run boundary."; return false; }
            owner.BookmarkBoundaries.Add(marker with { RunIndex = mapped });
        }
        foreach (var name in sources.SelectMany(paragraph => paragraph.BookmarkNames))
            if (!output[0].BookmarkNames.Contains(name, StringComparer.Ordinal)) output[0].BookmarkNames.Add(name);
        var actual = output[caretParagraph];
        var caretIndex = caretRun is null ? 0 : actual.Runs.FindIndex(run => ReferenceEquals(run, caretRun));
        if (caretIndex < 0) { refusal = "The accepted Quick Part caret lost its exact source run."; return false; }
        StoryParagraphRangePoint point = caretRun is not null ? new StoryParagraphRangePoint(caretRun, caretIndex, caretRun.Text.Length,
                StoryParagraphRunEditPlanner.IsAtomic(caretRun))
            : actual.Runs.Count == 0 ? default : new(actual.Runs[0], 0, 0);
        var blocks = new List<Block>(); var paragraphIndex = 0;
        foreach (var block in fragment.Document.Blocks)
        {
            if (block is Paragraph) blocks.Add(output[paragraphIndex++]);
            else if (block is Table table)
            {
                if (!resources.TryProjectTable(fragment.Document, table, out var imported, out refusal)) return false;
                blocks.Add(imported!);
            }
        }
        if (terminalBreak) blocks.Add(output[^1]);
        var caretBlock = blocks.FindIndex(block => ReferenceEquals(block, actual));
        if (caretBlock < 0) { refusal = "The accepted structural fragment lost its paragraph caret."; return false; }
        result = new(blocks.ToArray(), caretBlock, caretOffset) { CaretPoint = point }; return true;
    }
    private static bool TryPlanWholeTables(IReadOnlyList<Paragraph> sources, StoryParagraphRangePoint start,
        StoryParagraphRangePoint end, QuickPartMaterializedFragment fragment, QuickPartResourceDelta resources,
        out QuickPartBodyRangePlan? result, out string? refusal)
    {
        result = null; refusal = null;
        // A tagged whole table owns both physical block sides. There are no incoming text
        // endpoints or synthetic paragraph payloads. Split only the original destination range;
        // its real prefix/suffix paragraphs bracket the imported blocks and retain bookmark affinity.
        if (fragment.SelectedMarks.Count != fragment.Document.Blocks.Count || fragment.SelectedMarks.Any(mark => mark is not null))
        { refusal = "A whole-table fragment cannot carry paragraph-mark selection metadata."; return false; }
        var boundary = StoryParagraphRangeEditPlanner.Plan(sources, start, end, "\n");
        if (boundary.Outcome != StoryParagraphRangeEditOutcome.Planned || boundary.Paragraphs.Count != 2)
        { refusal = boundary.RefusalReason ?? "The original range cannot be split around whole blocks."; return false; }
        var blocks = new List<Block> { boundary.Paragraphs[0] };
        foreach (var table in fragment.Document.Blocks.Cast<Table>())
        {
            if (!resources.TryProjectTable(fragment.Document, table, out var imported, out refusal)) return false;
            blocks.Add(imported!);
        }
        blocks.Add(boundary.Paragraphs[1]);
        result = new(blocks.ToArray(), blocks.Count - 1, boundary.CaretTextOffset) { CaretPoint = boundary.Caret };
        return true;
    }
    private static (int Index, int Offset) Boundary(StoryParagraphRangePoint point) => point.SourceRun is not { } run ? (0, 0)
        : StoryParagraphRunEditPlanner.IsAtomic(run) ? (point.RunIndex + (point.AfterAtomic ? 1 : 0), 0)
        : point.Offset == run.Text.Length && run.Text.Length > 0 ? (point.RunIndex + 1, 0) : (point.RunIndex, point.Offset);
    private static int CompareBoundary(int boundary, StoryParagraphRangePoint point)
    {
        var cut = Boundary(point); var order = boundary.CompareTo(cut.Index);
        return order != 0 ? order : -cut.Offset.CompareTo(0);
    }
}
