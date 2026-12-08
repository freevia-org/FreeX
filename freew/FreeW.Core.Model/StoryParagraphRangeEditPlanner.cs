namespace FreeW.Core.Model;

/// <summary>An exact run witness on the first or last paragraph of the caller's canonical slice.</summary>
public readonly record struct StoryParagraphRangePoint(Run? SourceRun, int RunIndex, int Offset, bool AfterAtomic = false);

public enum StoryParagraphRangeEditOutcome { Refused, NoChange, Planned }

/// <summary>A detached edit proposal, never a second editable document or an ownership authorization.</summary>
public sealed record StoryParagraphRangeEditPlan(
    StoryParagraphRangeEditOutcome Outcome,
    IReadOnlyList<Paragraph> Paragraphs,
    int CaretParagraphIndex,
    StoryParagraphRangePoint Caret,
    int CaretTextOffset,
    string? RefusalReason = null);

public static class StoryParagraphRangeEditPlanner
{
    /// <summary>
    /// Replaces a forward range on an already-ordered, contiguous canonical paragraph slice. The caller
    /// owns container/child barriers and must publish with a source-bound command, then recapture the
    /// accepted caret by the returned indices. The plan's run references belong only to detached nodes.
    /// Tracked author/date values are explicit nullable inputs; no context/provider/clock is consulted.
    /// </summary>
    public static StoryParagraphRangeEditPlan Plan(IReadOnlyList<Paragraph> sourceParagraphs,
        StoryParagraphRangePoint start, StoryParagraphRangePoint end, string replacement,
        RunFormatting? typingFormatting = null, bool trackRevisions = false,
        string? revisionAuthor = null, string? revisionDateXml = null)
    {
        ArgumentNullException.ThrowIfNull(sourceParagraphs); ArgumentNullException.ThrowIfNull(replacement);
        if (sourceParagraphs.Count == 0 || sourceParagraphs.Any(paragraph => paragraph is null)
            || sourceParagraphs.Distinct(ReferenceEqualityComparer.Instance).Count() != sourceParagraphs.Count)
            return Refuse("The canonical paragraph slice is empty or aliases a source paragraph.");
        var first = sourceParagraphs[0]; var last = sourceParagraphs[^1];
        if (!ValidPoint(first, start) || !ValidPoint(last, end)) return Refuse("A source-run endpoint is stale or invalid.");
        if (sourceParagraphs.Count == 1 && Compare(start, end) > 0) return Refuse("The range is reversed.");
        var collapsed = sourceParagraphs.Count == 1 && Compare(start, end) == 0;
        if (collapsed && replacement.Length == 0)
            return new(StoryParagraphRangeEditOutcome.NoChange, [], 0, start, RawOffset(first, start));
        if (trackRevisions) return ShapeTextParagraphEditPlanner.Plan(sourceParagraphs, start, end, replacement,
            typingFormatting, revisionAuthor, revisionDateXml);
        if (sourceParagraphs.Any(paragraph => paragraph.SectionBreak is not null
            || paragraph.SpanningFieldStart is not null || paragraph.SpanningFieldOwner is not null || paragraph.EndsSpanningField
            || paragraph.MarkRevision != RevisionKind.None || paragraph.ParagraphFormatRevision is not null
            || paragraph.DropCap is not null || paragraph.Frame is not null || paragraph.LegacyTextBoxFrame is not null
            || paragraph.FrameHorizontalAlignment is not null))
            return Refuse("The range crosses section, spanning-field, or pending paragraph-revision structure.");
        if (sourceParagraphs.Any(paragraph => !ReferenceEquals(paragraph.BlockContentControl, first.BlockContentControl)
            || !ReferenceEquals(paragraph.BlockCustomXml, first.BlockCustomXml)))
            return Refuse("The source paragraphs do not share the same wrapper owners.");
        var seenWrappers = new HashSet<BlockContentControl>(ReferenceEqualityComparer.Instance);
        for (var wrapper = first.BlockContentControl; wrapper is not null; wrapper = wrapper.Parent)
        {
            if (!seenWrappers.Add(wrapper)) return Refuse("The block wrapper ownership chain is cyclic.");
            if (Locked(wrapper.LockMode)) return Refuse("A block wrapper has locked content.");
        }
        if (sourceParagraphs.Any(paragraph => paragraph.BookmarkBoundaries.Any(boundary => boundary.RunIndex < 0
            || boundary.RunIndex > paragraph.Runs.Count || boundary.Kind is not (BookmarkBoundaryKind.Start or BookmarkBoundaryKind.End))))
            return Refuse("A bookmark has no valid source-run boundary.");

        var selected = SelectedRuns(sourceParagraphs, start, end).ToArray();
        if (selected.Any(run => Locked(run.Control?.LockMode)
            || run.Revision != RevisionKind.None || run.MoveRevisionId is not null || run.NestedRevision is not null
            || run.FormatRevision is not null))
            return Refuse("Selected content has a locked owner or pending run revision.");
        // Joining across distinct inline controls would erase their authored ownership boundaries.
        // Retaining cross-paragraph controls needs a structured control edit, not a literal splice.
        if (selected.Any(run => run.Control is not null)
            && (sourceParagraphs.Count > 1 || replacement.IndexOfAny(['\r', '\n']) >= 0
                || selected.Any(run => !ReferenceEquals(run.Control, selected[0].Control))
                || selected[0].Control?.Kind is not (ContentControlKind.PlainText or ContentControlKind.RichText)))
            return Refuse("The selection needs a structured inline-control edit.");

        var left = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(first, start.RunIndex, start.Offset, start.AfterAtomic);
        var right = StoryParagraphRunEditPlanner.PlanSplitAtRunBoundary(last, end.RunIndex, end.Offset, end.AfterAtomic);
        if (left is null || right is null) return Refuse("An endpoint cuts unsupported source structure.");
        var prefix = left[0]; var suffix = right[1];
        var suffixRuns = suffix.Runs.ToArray();
        var prototype = start.SourceRun is { } sourceRun && !StoryParagraphRunEditPlanner.IsAtomic(sourceRun) ? sourceRun
            : prefix.Runs.LastOrDefault() is { } previous && !StoryParagraphRunEditPlanner.IsAtomic(previous) ? previous
            : suffix.Runs.FirstOrDefault() is { } next && !StoryParagraphRunEditPlanner.IsAtomic(next) ? next : null;
        if (collapsed && (Locked(prototype?.Control?.LockMode)
            || prototype?.Control?.Kind is not null and not (ContentControlKind.PlainText or ContentControlKind.RichText)))
            return Refuse("The insertion owner does not accept literal edits.");
        var lines = replacement.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        Run Typed(string text) => new(text, typingFormatting ?? prototype?.Formatting ?? ParagraphMarkFormatting.GetRawSeed(first))
        {
            StyleId = prototype?.StyleId, Control = collapsed ? prototype?.Control : selected.FirstOrDefault()?.Control,
            HyperlinkUrl = prototype?.HyperlinkUrl, HyperlinkAnchor = prototype?.HyperlinkAnchor,
            HyperlinkTooltip = prototype?.HyperlinkTooltip,
        };
        if (sourceParagraphs.Count == 1 && lines.Length == 1 && !collapsed
            && !selected.Any(StoryParagraphRunEditPlanner.IsAtomic)
            && first.PlainText[RawOffset(first, start)..RawOffset(first, end)] == replacement
            && selected.All(run => SameTypingMetadata(run, Typed(replacement))))
            return new(StoryParagraphRangeEditOutcome.NoChange, [], 0, end, RawOffset(last, end));

        var output = new List<Paragraph>();
        for (var index = 0; index < lines.Length; index++)
        {
            var paragraph = index == 0 ? prefix : index == lines.Length - 1 ? suffix
                : DocumentModelCloner.CloneParagraph(first, RevisionClonePolicy.Preserve);
            if (index > 0) paragraph.Runs.Clear();
            paragraph.BookmarkNames.Clear(); paragraph.BookmarkBoundaries.Clear();
            paragraph.SectionBreak = null;
            if (lines[index].Length > 0)
            {
                var insertion = StoryParagraphRunEditPlanner.PlanReplaceRuns(paragraph, paragraph.Runs.Count, 0,
                    [Typed(lines[index])], preserveRunBoundaries: true)!;
                insertion.ApplyTo(paragraph);
            }
            output.Add(paragraph);
        }
        var caretParagraph = output[^1];
        // A fully selected editable inline control retains one empty authored owner when no text replaces it.
        if (selected.FirstOrDefault()?.Control is { } control && lines.Length == 1 && lines[0].Length == 0
            && !prefix.Runs.Concat(suffixRuns).Any(run => ReferenceEquals(run.Control, control)))
            caretParagraph.Runs.Add(RevisionEditPlanner.CloneRunWithText(selected[0], string.Empty));
        var caretBoundary = caretParagraph.Runs.Count;
        var caretTextOffset = caretParagraph.PlainText.Length;
        // The last original paragraph mark survives a join; newly inserted marks retain the first source's seed.
        if (output.Count == 1)
        {
            caretParagraph.MarkFormatting = last.MarkFormatting;
            caretParagraph.MarkRevision = last.MarkRevision;
            caretParagraph.MarkRevisionAuthor = last.MarkRevisionAuthor;
            caretParagraph.MarkRevisionDateXml = last.MarkRevisionDateXml;
        }
        caretParagraph.Runs.AddRange(suffixRuns.Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text)));
        MapBookmarks(sourceParagraphs, start, end, collapsed, output, caretBoundary, suffixRuns.Length);
        foreach (var name in sourceParagraphs.SelectMany(paragraph => paragraph.BookmarkNames))
            if (!output[0].BookmarkNames.Contains(name, StringComparer.Ordinal)) output[0].BookmarkNames.Add(name);
        var caret = PointAtBoundary(caretParagraph, caretBoundary);
        return new(StoryParagraphRangeEditOutcome.Planned, output.AsReadOnly(), output.Count - 1, caret, caretTextOffset);
    }

    private static void MapBookmarks(IReadOnlyList<Paragraph> sources, StoryParagraphRangePoint start,
        StoryParagraphRangePoint end, bool collapsed, IReadOnlyList<Paragraph> output,
        int caretBoundary, int suffixCount)
    {
        var beforeInsertion = StartPrefixRunCount(start);
        var lastIndex = sources.Count - 1;
        var collapsedPairs = collapsed ? sources[0].BookmarkBoundaries.GroupBy(marker => marker.PairKey, StringComparer.Ordinal)
            .Where(group => group.Any(marker => marker.Kind == BookmarkBoundaryKind.Start)
                && group.Any(marker => marker.Kind == BookmarkBoundaryKind.End)
                && group.All(marker => CompareBoundary(marker.RunIndex, start) == 0))
            .Select(group => group.Key).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal);
        for (var index = 0; index < sources.Count; index++)
        foreach (var marker in sources[index].BookmarkBoundaries)
        {
            var from = index == 0 ? CompareBoundary(marker.RunIndex, start) : 1;
            var to = index == lastIndex ? CompareBoundary(marker.RunIndex, end) : -1;
            Paragraph owner; int mapped;
            if (from < 0 || from == 0 && (!collapsed || marker.Kind == BookmarkBoundaryKind.End && !collapsedPairs.Contains(marker.PairKey)))
            {
                owner = output[0]; mapped = from < 0 ? marker.RunIndex : beforeInsertion;
            }
            else if (to > 0)
            {
                owner = output[^1]; mapped = caretBoundary + marker.RunIndex - (sources[^1].Runs.Count - suffixCount);
            }
            else { owner = output[^1]; mapped = caretBoundary; }
            owner.BookmarkBoundaries.Add(marker with { RunIndex = mapped });
        }
    }

    private static bool ValidPoint(Paragraph paragraph, StoryParagraphRangePoint point)
    {
        if (paragraph.Runs.Count == 0) return point.SourceRun is null && point.RunIndex == 0 && point.Offset == 0 && !point.AfterAtomic;
        if (point.RunIndex < 0 || point.RunIndex >= paragraph.Runs.Count
            || !ReferenceEquals(paragraph.Runs[point.RunIndex], point.SourceRun)) return false;
        var run = point.SourceRun!;
        if (point.Offset < 0 || point.Offset > run.Text.Length) return false;
        if (StoryParagraphRunEditPlanner.IsAtomic(run))
            return point.Offset == (point.AfterAtomic ? run.Text.Length : 0);
        return !point.AfterAtomic && !(point.Offset > 0 && point.Offset < run.Text.Length
            && char.IsHighSurrogate(run.Text[point.Offset - 1]) && char.IsLowSurrogate(run.Text[point.Offset]));
    }
    private static int Compare(StoryParagraphRangePoint a, StoryParagraphRangePoint b)
    {
        var ar = Boundary(a); var br = Boundary(b);
        var order = ar.Index.CompareTo(br.Index); return order != 0 ? order : ar.Offset.CompareTo(br.Offset);
    }
    private static (int Index, int Offset) Boundary(StoryParagraphRangePoint point)
    {
        if (point.SourceRun is not { } run) return (0, 0);
        if (StoryParagraphRunEditPlanner.IsAtomic(run)) return (point.RunIndex + (point.AfterAtomic ? 1 : 0), 0);
        return point.Offset == run.Text.Length && run.Text.Length > 0 ? (point.RunIndex + 1, 0) : (point.RunIndex, point.Offset);
    }
    private static int CompareBoundary(int boundary, StoryParagraphRangePoint point)
    {
        var cut = Boundary(point); var order = boundary.CompareTo(cut.Index);
        return order != 0 ? order : -cut.Offset.CompareTo(0);
    }
    internal static int RawOffset(Paragraph paragraph, StoryParagraphRangePoint point) =>
        paragraph.Runs.Take(point.RunIndex).Sum(run => run.Text.Length) + point.Offset;
    private static int StartPrefixRunCount(StoryParagraphRangePoint point)
    {
        var cut = Boundary(point); return cut.Index + (cut.Offset > 0 ? 1 : 0);
    }
    internal static IEnumerable<Run> SelectedRuns(IReadOnlyList<Paragraph> paragraphs, StoryParagraphRangePoint start, StoryParagraphRangePoint end)
    {
        for (var p = 0; p < paragraphs.Count; p++)
        for (var r = 0; r < paragraphs[p].Runs.Count; r++)
        {
            var from = p == 0 ? CompareBoundary(r + 1, start) : 1;
            var to = p == paragraphs.Count - 1 ? CompareBoundary(r, end) : -1;
            if (from > 0 && to < 0) yield return paragraphs[p].Runs[r];
        }
    }
    internal static StoryParagraphRangePoint PointAtBoundary(Paragraph paragraph, int boundary) =>
        boundary < paragraph.Runs.Count ? new(paragraph.Runs[boundary], boundary, 0)
        : paragraph.Runs.Count == 0 ? new(null, 0, 0)
        : new(paragraph.Runs[^1], paragraph.Runs.Count - 1, paragraph.Runs[^1].Text.Length, StoryParagraphRunEditPlanner.IsAtomic(paragraph.Runs[^1]));
    private static bool SameTypingMetadata(Run source, Run typed) => source.Formatting == typed.Formatting
        && source.StyleId == typed.StyleId && ReferenceEquals(source.Control, typed.Control)
        && source.HyperlinkUrl == typed.HyperlinkUrl && source.HyperlinkAnchor == typed.HyperlinkAnchor
        && source.HyperlinkTooltip == typed.HyperlinkTooltip && source.CommentId is null && !source.IsCommentReference;
    private static bool Locked(ContentControlLockMode? mode) => mode is ContentControlLockMode.ContentLocked or ContentControlLockMode.ControlAndContentLocked;
    private static StoryParagraphRangeEditPlan Refuse(string reason) => new(StoryParagraphRangeEditOutcome.Refused, [], 0, default, 0, reason);
}
