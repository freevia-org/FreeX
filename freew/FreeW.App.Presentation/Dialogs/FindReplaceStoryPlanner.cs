using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Dialogs;

/// <summary>A resume point in the non-body story walk: a paragraph and an offset inside it.</summary>
public readonly record struct FindReplaceStoryPosition(StoryParagraphAddress Address, int Offset)
{
    internal OrderedStoryParagraphOwner? SourceOwner { get; init; }
    internal Func<TextDocument, bool>? SourceCurrent { get; init; }
    internal Paragraph? SourceParagraph { get; init; }
    internal int? RawOffset { get; init; }
    internal int BeforeMarkRun { get; init; } = int.MaxValue;
    public bool Equals(FindReplaceStoryPosition other) => Address == other.Address && Offset == other.Offset;
    public override int GetHashCode() => HashCode.Combine(Address, Offset);
}

/// <summary>A match in a story outside the body (header/footer, note, comment or text box).</summary>
/// <param name="Context">A short excerpt around the match, for a status line.</param>
public sealed record FindReplaceStoryMatch(
    StoryParagraphAddress Address,
    int Start,
    int Length,
    int StoryNumber,
    StoryHeaderFooterSlot Slot,
    string MatchedText,
    string Context)
{
    // Runtime-only provenance travels with generated record copies, but is not match data.
    // Manual/deserialized descriptors remain unbound and retain ordinal compatibility until planned.
    internal OrderedStoryParagraphOwner? SourceOwner { get; init; }
    internal Func<TextDocument, bool>? SourceCurrent { get; init; }
    internal Paragraph? SourceParagraph { get; init; }
    internal int? RawStart { get; init; }
    internal bool Backward { get; init; }
    internal int BeforeMarkRun { get; init; } = int.MaxValue;

    public bool Equals(FindReplaceStoryMatch? other) =>
        ReferenceEquals(this, other) || other is not null
            && Address == other.Address && Start == other.Start && Length == other.Length
            && StoryNumber == other.StoryNumber && Slot == other.Slot
            && MatchedText == other.MatchedText && Context == other.Context;

    public override int GetHashCode() =>
        HashCode.Combine(Address, Start, Length, StoryNumber, Slot, MatchedText, Context);

    public DocumentStoryKind Kind => Address.Kind;

    public FindReplaceStoryPosition End => new(Address, Start + Length);
    [System.Text.Json.Serialization.JsonIgnore]
    public FindReplaceStoryPosition Beginning => new(Address, Start) { SourceOwner = SourceOwner, SourceCurrent = SourceCurrent, SourceParagraph = SourceParagraph, RawOffset = RawStart, BeforeMarkRun = BeforeMarkRun };
}

/// <summary>Who a tracked replacement is attributed to when Track Changes is on.</summary>
public sealed record FindReplaceRevisionContext(string Author, string? DateXml);

/// <summary>The outcome of planning one story replacement.</summary>
/// <param name="Command">The undoable edit, or null when this match must be skipped.</param>
/// <param name="Resume">Where the walk continues afterwards (always past this match).</param>
public readonly record struct FindReplaceStoryReplacement(IDocumentCommand? Command, Func<FindReplaceStoryPosition> Resume);

/// <summary>
/// Find and Replace over every story outside <see cref="TextDocument.Blocks"/>. These stories are not
/// part of a host's editable body surface, so they are searched and edited directly in the model;
/// each edit is an <see cref="EditStoryParagraphCommand"/> the host runs on its command bus.
/// </summary>
/// <remarks>
/// Matching is per paragraph: a paragraph mark is never part of a story match, and a replacement
/// that would insert one is skipped, because splitting or merging paragraphs needs a different
/// structural edit for each story container. A replacement that writes a manual page or column break
/// (<c>^m</c> / <c>^n</c>) is skipped for the same reason: a break is a run of the flow, and a header,
/// note or text box has no page or column of its own to break.
/// </remarks>
public static class FindReplaceStoryPlanner
{
    private const int ContextRadius = 24;
    private const int MaxReplacements = 100_000;

    /// <summary>
    /// The first match at or after <paramref name="from"/> in canonical story order, or the very first
    /// story match when <paramref name="from"/> is null.
    /// </summary>
    public static FindReplaceStoryMatch? FindNext(
        TextDocument document,
        FindReplaceSearchRequest request,
        FindReplaceStoryPosition? from = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(request);

        var criteria = request.ToCriteria();
        if (criteria.IsEmpty)
            return null;

        foreach (var story in DocumentStories.Enumerate(document))
        {
            var minOffset = 0;
            if (from is { } position)
            {
                var order = Compare(story.Address, position.Address);
                if (order < 0)
                    continue;
                if (order == 0)
                    minOffset = Math.Max(0, position.Offset);
            }

            var (text, matches) = MatchesIn(document, story.Paragraph, criteria, out var projected);
            foreach (var (start, length) in matches)
            {
                if (start < minOffset)
                    continue;

                return new FindReplaceStoryMatch(
                    story.Address,
                    start,
                    length,
                    story.StoryNumber,
                    story.Slot,
                    text.Substring(start, length),
                    Excerpt(text, start, length))
                {
                    SourceOwner = OrderedStoryParagraphOwner.Capture(document, story.Address), SourceCurrent = CaptureSourceCurrent(document, story), SourceParagraph = story.Paragraph,
                    RawStart = projected?.First(match => match.HayStart == start && match.HayLength == length).PlainStart ?? start,
                    BeforeMarkRun = projected?.FirstOrDefault(match => match.HayStart == start && match.HayLength == length) is { FirstMarkRunIndex: >= 0 } mark
                        && (FindSpecialCodes.IsStructuralMark(text[start]) || text[start] is FindSpecialCodes.ManualPageBreak or FindSpecialCodes.ColumnBreak)
                        ? mark.FirstMarkRunIndex : int.MaxValue
                };
            }
        }

        return null;
    }

    /// <summary>Searches backward from a selection's beginning through the canonical story walk.
    /// A generated Beginning retains the exact source owner; stale owners refuse without wrapping.</summary>
    public static FindReplaceStoryMatch? FindPrevious(TextDocument document, FindReplaceSearchRequest request,
        FindReplaceStoryPosition? from = null)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(request);
        var criteria = request.ToCriteria(); if (criteria.IsEmpty) return null;
        var stories = DocumentStories.Enumerate(document).ToList();
        var endpoint = stories.Count - 1;
        if (from is { } position)
        {
            if (position.SourceCurrent is { } current && !current(document)) return null;
            StoryParagraph? bound = null;
            try { bound = position.SourceOwner?.Resolve(document); }
            catch (HeaderFooterIntegrityException) { return null; }
            var address = bound?.Address ?? position.Address;
            endpoint = stories.FindIndex(story => story.Address == address
                && (position.SourceParagraph is null || ReferenceEquals(story.Paragraph, position.SourceParagraph)));
            if (endpoint < 0) return null;
        }
        for (var index = endpoint; index >= 0; index--)
        {
            var story = stories[index]; var cut = from is { } limit && index == endpoint ? limit : (FindReplaceStoryPosition?)null;
            var matches = FindReplaceBodyPlanner.MatchParagraphBackward(document, story.Paragraph, criteria, out var text,
                cut?.Offset ?? int.MaxValue, cut?.RawOffset, cut?.BeforeMarkRun ?? int.MaxValue);
            foreach (var match in matches)
                return new(story.Address, match.HayStart, match.HayLength, story.StoryNumber, story.Slot,
                    text.Substring(match.HayStart, match.HayLength), Excerpt(text, match.HayStart, match.HayLength))
                {
                    SourceOwner = OrderedStoryParagraphOwner.Capture(document, story.Address), SourceCurrent = CaptureSourceCurrent(document, story), SourceParagraph = story.Paragraph,
                    RawStart = match.PlainStart, Backward = true,
                    BeforeMarkRun = match.FirstMarkRunIndex >= 0 && (FindSpecialCodes.IsStructuralMark(text[match.HayStart])
                        || text[match.HayStart] is FindSpecialCodes.ManualPageBreak or FindSpecialCodes.ColumnBreak)
                        ? match.FirstMarkRunIndex : int.MaxValue
                };
        }
        return null;
    }

    /// <summary>Counts every story match <see cref="ReplaceAll"/> would visit.</summary>
    internal static int CountMatches(TextDocument document, FindCriteria criteria) =>
        DocumentStories.Enumerate(document).Sum(story => MatchesIn(document, story.Paragraph, criteria).Matches.Count);

    /// <summary>
    /// A story paragraph's matches and the text they index. A paragraph with no object mark in it is
    /// searched as its <see cref="Paragraph.PlainText"/>. One that holds a note or comment reference, an
    /// inline graphic or (for <c>^d</c>) a field is searched in the projected haystack Replace All uses,
    /// where each such mark is one matchable character (<c>^g ^f ^e ^a ^d</c>), so a match is no longer
    /// tied to <see cref="Paragraph.PlainText"/> offsets: <see cref="FindReplaceStoryMatch.Start"/> and
    /// <see cref="FindReplaceStoryMatch.Length"/> then index that haystack.
    /// </summary>
    private static (string Text, IReadOnlyList<(int Start, int Length)> Matches) MatchesIn(
        TextDocument document,
        Paragraph paragraph,
        FindCriteria criteria) => MatchesIn(document, paragraph, criteria, out _);

    private static (string Text, IReadOnlyList<(int Start, int Length)> Matches) MatchesIn(
        TextDocument document, Paragraph paragraph, FindCriteria criteria,
        out IReadOnlyList<FindReplaceBodyPlanner.ParagraphMatch>? projected)
    {
        projected = null;
        if (!FindReplaceBodyPlanner.HasObjectMarks(paragraph, criteria))
            return (paragraph.PlainText, FormattedTextSearch.FindAll(document, paragraph, criteria));

        projected = FindReplaceBodyPlanner.MatchParagraph(document, paragraph, criteria, out var haystack);
        var matches = projected.Select(match => (match.HayStart, match.HayLength))
            .ToList();
        return (haystack, matches);
    }

    /// <summary>Whether <paramref name="match"/> is still exactly a match (the story may have changed).</summary>
    public static bool IsCurrent(TextDocument document, FindReplaceSearchRequest request, FindReplaceStoryMatch match)
    {
        StoryParagraph? story;
        try { story = ResolveMatchSource(document, match); }
        catch (HeaderFooterIntegrityException) { return false; }
        if (story is null) return false;
        var current = match.Backward
            ? FindPrevious(document, request, new FindReplaceStoryPosition(story.Address, match.Start + match.Length)
                { SourceOwner = match.SourceOwner, SourceCurrent = match.SourceCurrent, SourceParagraph = match.SourceParagraph })
            : FindNext(document, request, new FindReplaceStoryPosition(story.Address, match.Start));
        return current is not null && current.Address == story.Address && current.Start == match.Start && current.Length == match.Length;
    }

    private static StoryParagraph? ResolveMatchSource(TextDocument document, FindReplaceStoryMatch match)
    {
        // Planning retains the strict original owner failure. IsCurrent translates that failure
        // to false at its boundary; it must not make a stored planning descriptor silently unbound.
        var story = match.SourceOwner is { } owner ? owner.Resolve(document) : DocumentStories.Resolve(document, match.Address);
        if (match.SourceCurrent is { } current && !current(document)
            || match.SourceParagraph is { } paragraph && !ReferenceEquals(story?.Paragraph, paragraph))
            throw new HeaderFooterIntegrityException("StaleStoryCommandOwner", "The match's original story attachment changed.");
        return story;
    }

    // Reuse the existing exact paragraph/note owners. A reference to the paragraph alone cannot
    // authorize a foreign legacy story, comment thread or frame which reuses that same paragraph.
    private static Func<TextDocument, bool> CaptureSourceCurrent(TextDocument document, StoryParagraph source,
        HashSet<Paragraph>? parents = null)
    {
        parents ??= new(ReferenceEqualityComparer.Instance);
        if (!parents.Add(source.Paragraph)) return _ => false;
        if (OrderedStoryParagraphOwner.Capture(document, source.Address) is { } ordered)
            return current =>
            {
                try { return ReferenceEquals(ordered.Resolve(current).Paragraph, source.Paragraph); }
                catch (InvalidOperationException) { return false; }
            };
        if (source.Kind == DocumentStoryKind.HeaderFooter)
        {
            var sections = document.Sections; var section = source.StoryNumber - 1;
            var region = source.Slot switch
            {
                StoryHeaderFooterSlot.Header => sections[section].HeadersFooters.Header,
                StoryHeaderFooterSlot.Footer => sections[section].HeadersFooters.Footer,
                StoryHeaderFooterSlot.FirstHeader => sections[section].HeadersFooters.FirstHeader,
                StoryHeaderFooterSlot.FirstFooter => sections[section].HeadersFooters.FirstFooter,
                StoryHeaderFooterSlot.EvenHeader => sections[section].HeadersFooters.EvenHeader,
                _ => sections[section].HeadersFooters.EvenFooter,
            };
            var ordinal = region!.Paragraphs.FindIndex(paragraph => ReferenceEquals(paragraph, source.Paragraph));
            var owner = ParagraphFormattingTarget.ForHeaderFooter(document, section, section == sections.Count - 1,
                (int)source.Slot, ordinal, source.Paragraph);
            return current => ReferenceEquals(current, document) && owner.IsCurrent;
        }
        if (source.Kind is DocumentStoryKind.Footnote or DocumentStoryKind.Endnote)
        {
            var address = NoteStoryOwner.Capture(document, source.StoryNumber, source.Kind == DocumentStoryKind.Footnote).ParagraphAddress(source.Paragraph);
            return current => ReferenceEquals(current, document) && address.IsCurrent;
        }
        if (source.Kind == DocumentStoryKind.Comment)
        {
            var root = CommentThreadIndex.BuildTopLevelByCommentId(document)[source.StoryNumber];
            var key = document.Comments.Single(pair => ReferenceEquals(pair.Value, root)).Key;
            var comment = root.ThreadInOrder().Single(item => item.Id == source.StoryNumber);
            return current => ReferenceEquals(current, document) && ReferenceEquals(document.Comments.GetValueOrDefault(key), root)
                && root.ThreadInOrder().Any(item => ReferenceEquals(item, comment))
                && comment.Content.Any(paragraph => ReferenceEquals(paragraph, source.Paragraph));
        }
        var commentParagraphs = document.Comments.Values.SelectMany(root => root.ThreadInOrder()).SelectMany(comment => comment.Content);
        var anchors = TextDocumentStoryTraversal.EnumerateParagraphs(document, commentParagraphs,
                TextDocumentStoryTraversalOptions.IncludeShapeTextBoxes | TextDocumentStoryTraversalOptions.IncludeNestedTables)
            .SelectMany(paragraph => paragraph.Runs.SelectMany(run => ShapeSources(run)
                .Where(shape => shape.Shape.TextParagraphs.Any(child => ReferenceEquals(child, source.Paragraph)))
                .Select(shape => (Paragraph: paragraph, Run: run, shape.Shape, shape.Groups)))).ToList();
        if (anchors.Count != 1) return _ => false;
        var anchor = anchors[0]; var host = FindReplaceBodyPlanner.CaptureParagraphOwner(document, anchor.Paragraph);
        Func<TextDocument, bool> hostCurrent;
        if (host is not null) hostCurrent = current => ReferenceEquals(current, document) && host.IsCurrent;
        else
        {
            var story = DocumentStories.Enumerate(document).FirstOrDefault(item => ReferenceEquals(item.Paragraph, anchor.Paragraph));
            if (story is null) return _ => false;
            hostCurrent = CaptureSourceCurrent(document, story, parents);
        }
        var control = anchor.Run.Control; var blockControl = source.Paragraph.BlockContentControl; var custom = source.Paragraph.BlockCustomXml;
        return current => hostCurrent(current) && anchor.Paragraph.Runs.Any(run => ReferenceEquals(run, anchor.Run))
            && ReferenceEquals(anchor.Run.Control, control) && ReferenceEquals(source.Paragraph.BlockContentControl, blockControl)
            && ReferenceEquals(source.Paragraph.BlockCustomXml, custom)
            && ShapeSources(anchor.Run).Any(shape => ReferenceEquals(shape.Shape, anchor.Shape)
                && shape.Groups.SequenceEqual<DrawingGroup>(anchor.Groups, ReferenceEqualityComparer.Instance)
                && shape.Shape.TextParagraphs.Any(paragraph => ReferenceEquals(paragraph, source.Paragraph)));
    }

    private static IEnumerable<(Shape Shape, DrawingGroup[] Groups)> ShapeSources(Run run)
    {
        if (run.Shape is { } shape) yield return (shape, []);
        if (run.DrawingGroup is { } group)
            foreach (var source in Groups(group, [])) yield return source;
        static IEnumerable<(Shape Shape, DrawingGroup[] Groups)> Groups(DrawingGroup group, DrawingGroup[] path)
        {
            if (path.Any(parent => ReferenceEquals(parent, group))) yield break;
            var next = path.Append(group).ToArray();
            foreach (var child in group.Children)
                if (child is Shape shape) yield return (shape, next);
                else if (child is DrawingGroup nested)
                    foreach (var source in Groups(nested, next)) yield return source;
        }
    }

    private static FindReplaceStoryPosition ResumeAt(TextDocument document, FindReplaceStoryMatch match, int offset) =>
        new(match.SourceOwner is { } owner ? owner.Resolve(document).Address : match.Address, offset);

    /// <summary>
    /// Plans the replacement of one story match. The command is null when the match overlaps a field
    /// or an inline object (rewriting a PAGE field's cached text as if it had been typed would freeze
    /// it), or when the replacement would insert a paragraph mark; the walk still moves past it.
    /// </summary>
    public static FindReplaceStoryReplacement PlanReplacement(
        TextDocument document,
        FindReplaceStoryMatch match,
        FindReplaceReplaceRequest request,
        FindReplaceRevisionContext? tracked = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(request);

        var story = ResolveMatchSource(document, match);
        if (story is not null && match.SourceOwner is not null)
            match = match with { Address = story.Address, StoryNumber = story.StoryNumber, Slot = story.Slot };
        var skip = new FindReplaceStoryPosition(match.Address, match.Start + Math.Max(1, match.Length));
        var plan = FindReplaceDialogPlanner.PlanReplacement(request, match.MatchedText);
        if (story is null || plan.InsertsParagraphMark || plan.InsertsBreak
            || !CanReplaceInOrderedStructuralOwner(document, story))
            return new FindReplaceStoryReplacement(null, () => ResumeAt(document, match, skip.Offset));

        var paragraph = story.Paragraph;
        // The match's offsets index the projected haystack, not PlainText, in a paragraph with object marks.
        if (FindReplaceBodyPlanner.HasObjectMarks(paragraph, request.ToCriteria()))
            return PlanHaystackReplacement(document, paragraph, match, request, tracked, skip);

        if (!InlineRangeUnlocked(paragraph, match.Start, match.Length)
            || (plan.ReplacesText && !RevisionEditPlanner.CanReplacePlainTextRange(paragraph, match.Start, match.Length)))
            return new FindReplaceStoryReplacement(null, () => ResumeAt(document, match, skip.Offset));

        var start = match.Start;
        var length = match.Length;
        var resumeOffset = start + (plan.ReplacesText ? plan.Text.Length : length);
        var command = new EditStoryParagraphCommand(
            document, match.Address,
            target =>
            {
                var formatStart = start;
                var formatEnd = start + length;
                if (plan.ReplacesText)
                {
                    if (tracked is null)
                    {
                        RevisionEditPlanner.TryReplacePlainTextRange(target, start, length, plan.Text);
                        formatEnd = start + plan.Text.Length;
                    }
                    else
                    {
                        // Record the edit as a revision, exactly as the body does: the original is
                        // kept struck through and the replacement is inserted after it.
                        var deleted = RevisionEditPlanner.DeleteRangeAsRevision(
                            target, start, start + length, tracked.Author, tracked.DateXml);
                        var formatting = RevisionEditPlanner.FormattingAtOffset(target, deleted.CaretOffset);
                        var afterInsert = RevisionEditPlanner.InsertTrackedText(
                            target, deleted.CaretOffset, plan.Text, formatting, tracked.Author, tracked.DateXml);
                        formatStart = deleted.CaretOffset;
                        formatEnd = afterInsert;

                        // The struck-through original stays in the paragraph, so the next search has
                        // to start past it too or it re-finds the text it just marked deleted.
                        resumeOffset = afterInsert + (deleted.KeptDeletedText ? length : 0);
                    }
                }

                if (plan.Format is { } format)
                {
                    if (format.HasCharacterFormatting && formatEnd > formatStart)
                    {
                        RevisionEditPlanner.ApplyFormattingRange(
                            target,
                            formatStart,
                            formatEnd,
                            format.ApplyTo,
                            tracked is null ? null : document,
                            tracked?.Author,
                            tracked?.DateXml);
                    }

                    if (format.ParagraphStyleId is { } styleId)
                        target.StyleId = styleId;
                }
            }, sourceOwner: match.SourceOwner,
            applyAvailability: current => CanReplaceInOrderedStructuralOwner(document, current)
                && InlineRangeUnlocked(current.Paragraph, start, length)
                && (!plan.ReplacesText || RevisionEditPlanner.CanReplacePlainTextRange(current.Paragraph, start, length)),
            sourceLockWitness: OrderedStoryParagraphOwner.Capture(document, match.Address) is not null
                ? StoryParagraphContentLockWitness.Capture(paragraph, start, length) : null);

        return new FindReplaceStoryReplacement(
            command,
            () => ResumeAt(document, match, resumeOffset));
    }

    private static bool InlineRangeUnlocked(Paragraph paragraph, int start, int length,
        int firstMark = -1, int lastMark = -1)
    {
        var offset = 0;
        for (var i = 0; i < paragraph.Runs.Count; i++)
        {
            var run = paragraph.Runs[i];
            var covered = Math.Min(start + length, offset + run.Text.Length) > Math.Max(start, offset)
                || (firstMark >= 0 && i >= firstMark && i <= lastMark);
            if (covered && ContentControlInteractionPlanner.IsContentControlLocked(run.Control)) return false;
            offset += run.Text.Length;
        }
        return true;
    }

    private static bool InlineMatchUnlocked(Paragraph paragraph, FindReplaceBodyPlanner.ParagraphMatch match) =>
        InlineRangeUnlocked(paragraph, match.PlainStart, match.PlainLength, match.FirstMarkRunIndex, match.LastMarkRunIndex);

    // Ordered paragraph/table/row/cell locks belong to their source owners, not the run being replaced.
    // Check the current canonical owner before either text or haystack planning. Find still sees
    // locked text. The command also binds ordered header/footer ownership for delayed Apply/Undo.
    // Text-box edits use the same canonical host ancestry and their anchor/paragraph content locks.
    private static bool CanReplaceInOrderedStructuralOwner(TextDocument document, StoryParagraph story)
    {
        if (story.Kind == DocumentStoryKind.TextBox)
        {
            if (DocumentStories.GetOrderedHeaderFooterTextBoxHost(story) is not { } host) return true;
            return CanReplaceInOrderedStructuralOwner(document, host.Story)
                && !ContentControlInteractionPlanner.IsContentControlLocked(host.AnchorRun.Control)
                && !ContentControlInteractionPlanner.IsBlockContentControlLocked(story.Paragraph.BlockContentControl);
        }
        if (story.Kind != DocumentStoryKind.HeaderFooter) return true;
        var sections = document.Sections;
        if (story.StoryNumber <= 0 || story.StoryNumber > sections.Count) return false;
        var slots = sections[story.StoryNumber - 1].HeadersFooters;
        var region = story.Slot switch
        {
            StoryHeaderFooterSlot.Header => slots.Header,
            StoryHeaderFooterSlot.Footer => slots.Footer,
            StoryHeaderFooterSlot.FirstHeader => slots.FirstHeader,
            StoryHeaderFooterSlot.FirstFooter => slots.FirstFooter,
            StoryHeaderFooterSlot.EvenHeader => slots.EvenHeader,
            StoryHeaderFooterSlot.EvenFooter => slots.EvenFooter,
            _ => null,
        };
        if (region is null) return false;
        if (!region.HasOrderedBlocks) return true;
        var flatIndex = region.Paragraphs.FindIndex(paragraph => ReferenceEquals(paragraph, story.Paragraph));
        if (flatIndex < 0) return false;
        var address = region.ResolveParagraph(flatIndex);
        return !ContentControlInteractionPlanner.IsBlockContentControlLocked(story.Paragraph.BlockContentControl)
            && !address.Container.Path.Any(step =>
                ContentControlInteractionPlanner.IsBlockContentControlLocked(step.Table.BlockContentControl)
                || ContentControlInteractionPlanner.IsContentControlLocked(step.Row.RowContentControl?.Properties)
                || ContentControlInteractionPlanner.IsContentControlLocked(step.Cell.CellContentControl?.Properties));
    }

    /// <summary>
    /// Plans a match of a paragraph searched in its projected haystack (it holds an object mark; see
    /// <see cref="MatchesIn"/>): the edit is the body planner's, which consumes the marks the match covers,
    /// and it is tried on a copy first so a match it cannot replace (over a field result, or over an object
    /// while tracking) is skipped rather than counted. The walk resumes past what was written.
    /// </summary>
    private static FindReplaceStoryReplacement PlanHaystackReplacement(
        TextDocument document,
        Paragraph paragraph,
        FindReplaceStoryMatch match,
        FindReplaceReplaceRequest request,
        FindReplaceRevisionContext? tracked,
        FindReplaceStoryPosition skip)
    {
        var criteria = request.ToCriteria();
        var matches = FindReplaceBodyPlanner.MatchParagraph(document, paragraph, criteria, out var before);
        var located = matches.Where(candidate => candidate.HayStart == match.Start && candidate.HayLength == match.Length)
            .Cast<FindReplaceBodyPlanner.ParagraphMatch?>().FirstOrDefault();
        if (located is not { } source || !InlineMatchUnlocked(paragraph, source))
            return new FindReplaceStoryReplacement(null, () => ResumeAt(document, match, skip.Offset));
        var probe = DocumentModelCloner.CloneParagraph(paragraph, RevisionClonePolicy.Preserve);
        if (!FindReplaceBodyPlanner.ReplaceInParagraph(document, probe, request, match.Start, match.Length, tracked))
            return new FindReplaceStoryReplacement(null, () => ResumeAt(document, match, skip.Offset));

        FindReplaceBodyPlanner.MatchParagraph(document, probe, criteria, out var after);
        var resume = new FindReplaceStoryPosition(match.Address, match.Start + match.Length + after.Length - before.Length);
        var command = new EditStoryParagraphCommand(
            document, match.Address,
            target => FindReplaceBodyPlanner.ReplaceInParagraph(
                document, target, request, match.Start, match.Length, tracked), sourceOwner: match.SourceOwner,
            applyAvailability: current => CanReplaceInOrderedStructuralOwner(document, current)
                && FindReplaceBodyPlanner.MatchParagraph(document, current.Paragraph, criteria, out _)
                    .Any(candidate => candidate.HayStart == match.Start && candidate.HayLength == match.Length
                        && InlineMatchUnlocked(current.Paragraph, candidate)),
            sourceLockWitness: OrderedStoryParagraphOwner.Capture(document, match.Address) is not null
                ? StoryParagraphContentLockWitness.Capture(paragraph, source.PlainStart, source.PlainLength,
                    source.FirstMarkRunIndex, source.LastMarkRunIndex) : null);
        return new FindReplaceStoryReplacement(command, () => ResumeAt(document, match, resume.Offset));
    }

    /// <summary>
    /// Plans the replacement of the match at [<paramref name="start"/>, <paramref name="start"/> +
    /// <paramref name="length"/>) of a story paragraph the host holds by reference (for example the
    /// header paragraph its caret is in) -- the same edit, including Replace-with formatting, as
    /// <see cref="PlanReplacement"/> makes for a match the walk found. Null when the paragraph is not part
    /// of any non-body story or the span is no longer a match. A span of length zero names a match that
    /// covers only text-less objects; <paramref name="markRunIndex"/> then says which (the index in the
    /// paragraph's runs of the first object it covers).
    /// </summary>
    public static FindReplaceStoryReplacement? PlanReplacementAt(
        TextDocument document,
        Paragraph paragraph,
        int start,
        int length,
        FindReplaceReplaceRequest request,
        FindReplaceRevisionContext? tracked = null,
        int markRunIndex = -1)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(paragraph);
        ArgumentNullException.ThrowIfNull(request);

        var text = paragraph.PlainText;
        if (start < 0 || length < 0 || start + length > text.Length
            || DocumentStories.Enumerate(document)
                .FirstOrDefault(story => ReferenceEquals(story.Paragraph, paragraph)) is not { } story)
        {
            return null;
        }

        // A paragraph with object marks is searched in its projected haystack: the PlainText span the
        // host selected is the one match whose text extent it is, addressed here by its haystack span.
        var criteria = request.ToCriteria();
        if (FindReplaceBodyPlanner.HasObjectMarks(paragraph, criteria))
        {
            var found = FindReplaceBodyPlanner.MatchParagraph(document, paragraph, criteria, out var haystack)
                .Where(candidate => candidate.PlainStart == start
                    && candidate.PlainLength == length
                    && (markRunIndex < 0 || candidate.FirstMarkRunIndex == markRunIndex))
                .Cast<FindReplaceBodyPlanner.ParagraphMatch?>()
                .FirstOrDefault();
            if (found is not { } located)
                return null;

            return PlanReplacement(
                document,
                new FindReplaceStoryMatch(
                    story.Address,
                    located.HayStart,
                    located.HayLength,
                    story.StoryNumber,
                    story.Slot,
                    haystack.Substring(located.HayStart, located.HayLength),
                    Excerpt(haystack, located.HayStart, located.HayLength))
                    { SourceOwner = OrderedStoryParagraphOwner.Capture(document, story.Address) },
                request,
                tracked);
        }

        if (length <= 0)
            return null;

        var match = new FindReplaceStoryMatch(
            story.Address,
            start,
            length,
            story.StoryNumber,
            story.Slot,
            text.Substring(start, length),
            Excerpt(text, start, length))
                { SourceOwner = OrderedStoryParagraphOwner.Capture(document, story.Address) };
        return IsCurrent(document, request.ToSearchRequest(), match)
            ? PlanReplacement(document, match, request, tracked)
            : null;
    }

    /// <summary>
    /// Replaces every match in every non-body story, running each edit through
    /// <paramref name="execute"/>. Each replacement resumes past the text it just wrote, so a
    /// replacement that re-creates the search term (Confidential -> Strictly Confidential) cannot
    /// re-find itself. Returns how many matches were replaced.
    /// </summary>
    public static int ReplaceAll(
        TextDocument document,
        FindReplaceReplaceRequest request,
        Action<IDocumentCommand> execute,
        FindReplaceRevisionContext? tracked = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(execute);

        var search = request.ToSearchRequest();
        var count = 0;
        FindReplaceStoryPosition? resume = null;
        for (var visited = 0; visited < MaxReplacements; visited++)
        {
            if (FindNext(document, search, resume) is not { } match)
                break;

            var replacement = PlanReplacement(document, match, request, tracked);
            if (replacement.Command is { } command)
            {
                execute(command);
                count++;
            }

            // Always at or past the match start: past the replacement text when text was written
            // (a deletion resumes AT the start, where the following text now sits), and past the
            // match itself when it was only reformatted or skipped.
            resume = replacement.Resume();
        }

        return count;
    }

    /// <summary>A localized description of where a story match is, e.g. "footer (section 2)".</summary>
    public static string DescribeLocation(FindReplaceStoryMatch match, FindReplaceDialogText? text = null)
    {
        ArgumentNullException.ThrowIfNull(match);
        text ??= FindReplaceDialogText.NeutralEnglish;
        var id = match.Kind switch
        {
            DocumentStoryKind.Footnote => FindReplaceTextId.StoryFootnoteFormat,
            DocumentStoryKind.Endnote => FindReplaceTextId.StoryEndnoteFormat,
            DocumentStoryKind.Comment => FindReplaceTextId.StoryCommentFormat,
            DocumentStoryKind.TextBox => FindReplaceTextId.StoryTextBoxFormat,
            _ => match.Slot switch
            {
                StoryHeaderFooterSlot.Footer => FindReplaceTextId.StoryFooterFormat,
                StoryHeaderFooterSlot.FirstHeader => FindReplaceTextId.StoryFirstHeaderFormat,
                StoryHeaderFooterSlot.FirstFooter => FindReplaceTextId.StoryFirstFooterFormat,
                StoryHeaderFooterSlot.EvenHeader => FindReplaceTextId.StoryEvenHeaderFormat,
                StoryHeaderFooterSlot.EvenFooter => FindReplaceTextId.StoryEvenFooterFormat,
                _ => FindReplaceTextId.StoryHeaderFormat,
            },
        };
        return text.Format(id, match.StoryNumber);
    }

    /// <summary>The status line for a match the host cannot select on screen.</summary>
    public static string DescribeMatch(FindReplaceStoryMatch match, FindReplaceDialogText? text = null)
    {
        text ??= FindReplaceDialogText.NeutralEnglish;
        return text.Format(FindReplaceTextId.FoundInStoryFormat, DescribeLocation(match, text), match.Context);
    }

    private static int Compare(StoryParagraphAddress left, StoryParagraphAddress right) =>
        left.Kind != right.Kind
            ? ((int)left.Kind).CompareTo((int)right.Kind)
            : left.Ordinal.CompareTo(right.Ordinal);

    internal static string Excerpt(string text, int start, int length)
    {
        // A projected haystack ends in the flow-end mark and holds one structural character per object;
        // neither is anything to show.
        if (text.Length > 0 && text[^1] == FindSpecialCodes.CellMark)
            text = text[..^1];

        var from = Math.Max(0, start - ContextRadius);
        var to = Math.Min(text.Length, start + length + ContextRadius);
        var shown = text[from..to];
        if (shown.Any(FindSpecialCodes.IsStructuralMark))
            shown = new string(shown.Where(c => !FindSpecialCodes.IsStructuralMark(c)).ToArray());
        return string.Concat(
            from > 0 ? "…" : string.Empty,
            shown.Replace('\n', ' ').Replace('\t', ' '),
            to < text.Length ? "…" : string.Empty);
    }
}
