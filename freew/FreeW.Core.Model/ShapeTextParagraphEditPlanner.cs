namespace FreeW.Core.Model;

/// <summary>Detached tracked paragraph structure. Caller-supplied policy/data grants no source ownership.</summary>
internal static class ShapeTextParagraphEditPlanner
{
    // The public entrypoint has already validated exact source-run endpoints, order and no-change.
    internal static StoryParagraphRangeEditPlan Plan(IReadOnlyList<Paragraph> sources,
        StoryParagraphRangePoint start, StoryParagraphRangePoint end, string replacement,
        RunFormatting? formatting, string? author, string? date)
    {
        var first = sources[0]; var last = sources[^1];
        if (sources.Any(paragraph => paragraph.SectionBreak is not null || paragraph.SpanningFieldStart is not null
            || paragraph.SpanningFieldOwner is not null || paragraph.EndsSpanningField || paragraph.DropCap is not null
            || paragraph.Frame is not null || paragraph.LegacyTextBoxFrame is not null || paragraph.FrameHorizontalAlignment is not null))
            return Refuse("The tracked range crosses unsupported section, spanning-field or frame structure.");
        if (sources.Any(paragraph => !ReferenceEquals(paragraph.BlockContentControl, first.BlockContentControl)
            || !ReferenceEquals(paragraph.BlockCustomXml, first.BlockCustomXml))) return Refuse("The source paragraphs do not share the same wrapper owners.");
        var seen = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
        for (var wrapper = first.BlockContentControl; wrapper is not null; wrapper = wrapper.Parent)
            if (!seen.Add(wrapper) || Locked(wrapper.LockMode)) return Refuse("The block wrapper chain is cyclic or has locked content.");
        if (sources.Any(paragraph => paragraph.BookmarkBoundaries.Any(boundary => boundary.RunIndex < 0 || boundary.RunIndex > paragraph.Runs.Count
            || boundary.Kind is not (BookmarkBoundaryKind.Start or BookmarkBoundaryKind.End)))) return Refuse("A bookmark has no valid source-run boundary.");
        // Replacing an already inserted pilcrow cannot overwrite its original revision/author.
        // Withdrawal and nested-author mark history require a separate explicit policy.
        if (sources.Take(sources.Count - 1).Any(paragraph => paragraph.MarkRevision == RevisionKind.Inserted))
            return Refuse("A pending inserted paragraph mark cannot be replaced by a new deletion.");
        var selected = StoryParagraphRangeEditPlanner.SelectedRuns(sources, start, end).ToArray();
        if (selected.Any(run => Locked(run.Control?.LockMode) || run.Control is not null || run.MoveRevisionId is not null || run.NestedRevision is not null))
            return Refuse("Selected content needs a structured control or move-revision plan.");
        if (selected.Any(StoryParagraphRunEditPlanner.IsAtomic)) return Refuse("Tracked atomic field/object deletion needs an explicit atomic revision plan.");
        if (selected.Any(run => run.Revision == RevisionKind.Inserted
            && (author is null || !string.Equals(run.RevisionAuthor, author, StringComparison.Ordinal))))
            return Refuse("The selection contains another or unknown author's pending insertion.");
        var lines = replacement.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        if (lines.Length > 1 && start.SourceRun?.Control is not null) return Refuse("A paragraph break needs an explicit inline-control boundary plan.");
        var prefix = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(first, start.RunIndex, start.Offset, start.AfterAtomic);
        if (prefix is null) return Refuse("The insertion endpoint cuts unsupported source structure.");
        var boundary = prefix[0].Runs.Count;
        var startOffset = StoryParagraphRangeEditPlanner.RawOffset(first, start);
        var endOffset = StoryParagraphRangeEditPlanner.RawOffset(last, end);
        var working = sources.Select(Clone).ToList();
        for (var index = 0; index < working.Count; index++)
        {
            var from = index == 0 ? startOffset : 0;
            var to = index == working.Count - 1 ? endOffset : sources[index].PlainText.Length;
            if (to > from)
                // Null means exactly "no supplied author"; admission above prevents treating
                // unknown pending insertions as the current author's own text.
                RevisionEditPlanner.DeleteRangeAsRevision(working[index], from, to, author!, date);
            if (index + 1 < working.Count && working[index].MarkRevision == RevisionKind.None)
                Mark(working[index], RevisionKind.Deleted, author, date);
        }
        var template = StoryParagraphRunEditPlanner.TypingRun(first, startOffset, string.Empty);
        if (formatting is not null) template.Formatting = formatting;
        Run Typed(string text)
        {
            var run = RevisionEditPlanner.CloneRunWithText(template, text);
            run.Revision = RevisionKind.Inserted; run.RevisionAuthor = author; run.RevisionDateXml = date;
            return run;
        }
        List<Paragraph> output;
        int caretParagraph, caretBoundary, caretOffset;
        if (lines.Length == 1)
        {
            var paragraph = working[0];
            if (lines[0].Length > 0) Insert(paragraph, boundary, Typed(lines[0]));
            output = working; caretParagraph = 0; caretBoundary = boundary + (lines[0].Length > 0 ? 1 : 0);
            caretOffset = startOffset + lines[0].Length;
        }
        else
        {
            var paragraph = working[0]; var point = StoryParagraphRangeEditPlanner.PointAtBoundary(paragraph, boundary);
            var split = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(paragraph, point.RunIndex, point.Offset, point.AfterAtomic);
            if (split is null) return Refuse("The tracked insertion endpoint has no exact detached run boundary.");
            var head = split[0]; var tail = split[1]; DetachPolicy(head); DetachPolicy(tail);
            Mark(head, RevisionKind.Inserted, author, date);
            if (lines[0].Length > 0) Insert(head, head.Runs.Count, Typed(lines[0]));
            output = [head];
            for (var index = 1; index + 1 < lines.Length; index++)
            {
                var middle = Clone(first); middle.Runs.Clear(); middle.BookmarkNames.Clear(); middle.BookmarkBoundaries.Clear();
                Mark(middle, RevisionKind.Inserted, author, date);
                if (lines[index].Length > 0) Insert(middle, 0, Typed(lines[index]));
                output.Add(middle);
            }
            if (lines[^1].Length > 0) Insert(tail, 0, Typed(lines[^1]));
            output.Add(tail); output.AddRange(working.Skip(1));
            caretParagraph = lines.Length - 1; caretBoundary = lines[^1].Length > 0 ? 1 : 0; caretOffset = lines[^1].Length;
        }
        if (output.Count == sources.Count && output.Select((paragraph, index) => new ShapeTextParagraphState(paragraph)
            .SameValues(new ShapeTextParagraphState(sources[index]))).All(same => same))
            return new(StoryParagraphRangeEditOutcome.NoChange, [], 0, start, startOffset);
        var caret = StoryParagraphRangeEditPlanner.PointAtBoundary(output[caretParagraph], caretBoundary);
        return new(StoryParagraphRangeEditOutcome.Planned, output.AsReadOnly(), caretParagraph, caret, caretOffset);
    }

    private static void Insert(Paragraph paragraph, int boundary, Run run) =>
        StoryParagraphRunEditPlanner.PlanReplaceRuns(paragraph, boundary, 0, [run], preserveRunBoundaries: true)!.ApplyTo(paragraph);
    private static Paragraph Clone(Paragraph source)
    {
        var clone = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve); DetachPolicy(clone); return clone;
    }
    private static void DetachPolicy(Paragraph paragraph)
    {
        paragraph.Formatting = paragraph.Formatting with { TabStops = paragraph.Formatting.TabStops.ToArray() };
        if (paragraph.ParagraphFormatRevision is { } revision) paragraph.ParagraphFormatRevision = revision with
        { PreviousParagraphFormatting = revision.PreviousParagraphFormatting with { TabStops = revision.PreviousParagraphFormatting.TabStops.ToArray() } };
    }
    private static void Mark(Paragraph paragraph, RevisionKind kind, string? author, string? date)
    { paragraph.MarkRevision = kind; paragraph.MarkRevisionAuthor = author; paragraph.MarkRevisionDateXml = date; }
    private static bool Locked(ContentControlLockMode? mode) => mode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked;
    private static StoryParagraphRangeEditPlan Refuse(string reason) => new(StoryParagraphRangeEditOutcome.Refused, [], 0, default, 0, reason);
}
