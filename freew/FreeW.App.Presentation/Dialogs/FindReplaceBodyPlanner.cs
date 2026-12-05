using System.Collections;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

namespace FreeW.App.Presentation.Dialogs;

/// <summary>
/// Where a walk over the matches in nested tables resumes: the top-level table block, the ordinal of the
/// flow (cell) inside it, an offset in that flow's projected haystack, and the first stored
/// paragraph of the fragment separated by child tables (zero for an unsplit cell).
/// </summary>
public readonly record struct FindReplaceNestedPosition(int Block, int Flow, int Hay, int Segment = 0)
{
    // Generated backward endpoints retain their source; manually authored descriptors remain positional.
    internal Paragraph? SourceParagraph { get; init; }
    public bool Equals(FindReplaceNestedPosition other) => Block == other.Block && Flow == other.Flow && Hay == other.Hay && Segment == other.Segment;
    public override int GetHashCode() => HashCode.Combine(Block, Flow, Hay, Segment);
}

/// <summary>
/// One hop on the way to the cell a nested-table match lives in: the row and the (raw) cell index in that
/// row, and, except on the last hop, which of that cell's <c>NestedTables</c> the path descends into
/// (<c>-1</c> on the last hop). The first hop is a cell of the top-level table.
/// </summary>
public readonly record struct FindReplaceNestedStep(int Row, int Cell, int NestedIndex);

/// <summary>
/// How much of the Find Next walk <c>FindReplaceDialogPlanner.FindNextMatch</c> covers. A host that also walks the matches in nested tables (which sit between the body and the
/// header/footer) composes the walk from the stages; the others take <see cref="Full"/>.
/// </summary>
public enum FindReplaceWalkStage
{
    /// <summary>The body from the caret, the default header/footer, then the body again from its top.</summary>
    Full,

    /// <summary>Only the rest of the body from the caret (no wrap, no header/footer).</summary>
    Body,

    /// <summary>Only the default header/footer, from the resume position or from its start.</summary>
    HeaderFooter,

    /// <summary>Only the wrap: the body from its top up to the caret.</summary>
    WrappedBody,
}

/// <summary>
/// A match inside a table nested in a table cell (see <see cref="FindReplaceBodyPlanner.FindNextNested"/>).
/// <see cref="HayStart"/>/<see cref="HayLength"/> address it in its flow's projected haystack (what
/// <see cref="FindReplaceBodyPlanner.PlanReplaceNested"/> re-finds it by); the paragraph and offset members
/// say where it starts and ends in the cell's paragraphs. Source paragraph references are the
/// actual search witnesses; a native note host must still capture and validate its canonical note address.
/// </summary>
public sealed record FindReplaceNestedMatch(
    int Block,
    int Flow,
    int HayStart,
    int HayLength,
    int FirstParagraph,
    int Start,
    int LastParagraph,
    int EndOffset,
    string MatchedText,
    string Context,
    IReadOnlyList<FindReplaceNestedStep>? Path = null,
    Paragraph? SourceFirstParagraph = null, Paragraph? SourceLastParagraph = null, int Segment = 0)
{
    /// <summary>The exact leading zero-width source run, independent of later search criteria.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int FirstMarkRunIndex { get; init; } = -1;

    public bool Equals(FindReplaceNestedMatch? other) => ReferenceEquals(this, other) || other is not null
        && Block == other.Block && Flow == other.Flow && HayStart == other.HayStart && HayLength == other.HayLength
        && FirstParagraph == other.FirstParagraph && Start == other.Start && LastParagraph == other.LastParagraph
        && EndOffset == other.EndOffset && MatchedText == other.MatchedText && Context == other.Context
        && EqualityComparer<IReadOnlyList<FindReplaceNestedStep>?>.Default.Equals(Path, other.Path)
        && ReferenceEquals(SourceFirstParagraph, other.SourceFirstParagraph) && ReferenceEquals(SourceLastParagraph, other.SourceLastParagraph)
        && Segment == other.Segment;
    public override int GetHashCode()
    {
        var hash = new HashCode(); hash.Add(Block); hash.Add(Flow); hash.Add(HayStart); hash.Add(HayLength);
        hash.Add(FirstParagraph); hash.Add(Start); hash.Add(LastParagraph); hash.Add(EndOffset); hash.Add(MatchedText);
        hash.Add(Context); hash.Add(Path); hash.Add(SourceFirstParagraph); hash.Add(SourceLastParagraph); hash.Add(Segment);
        return hash.ToHashCode();
    }

    /// <summary>The position just past the match, where the walk resumes when it is not replaced.</summary>
    public FindReplaceNestedPosition End => new(Block, Flow, HayStart + HayLength, Segment);
    [System.Text.Json.Serialization.JsonIgnore]
    public FindReplaceNestedPosition Beginning => new(Block, Flow, HayStart, Segment) { SourceParagraph = SourceFirstParagraph };
}

/// <summary>
/// Body-story Find and Replace computed in ONE pass over the model: every flow (a run of consecutive
/// top-level paragraphs, or the paragraphs of one table cell, nested tables included) is projected
/// once, all its matches are found once, and Replace All applies them back to front so earlier
/// offsets stay valid. Nothing here re-projects or re-renders between replacements.
/// </summary>
/// <remarks>
/// Inside a flow the paragraph mark between two paragraphs is a matchable
/// <see cref="FindSpecialCodes.ParagraphMark"/>; the flow's last mark is a
/// <see cref="FindSpecialCodes.CellMark"/> nothing matches. Manual page and column breaks are
/// matchable zero-width characters. Text that mirrors an object, and tracked-deleted text, is
/// masked so it can be neither matched nor rewritten.
/// </remarks>
public static class FindReplaceBodyPlanner
{
    /// <summary>A body match retains both its source witnesses and the legacy host selection address.</summary>
    public sealed record OrderedMatch(FindReplaceMatch? Ordinary, FindReplaceNestedMatch? Nested,
        Paragraph First, Paragraph Last, int Start, int End, int FirstMarkRun, int LastMarkRun)
    {
        [System.Text.Json.Serialization.JsonIgnore]
        public int BeginningMarkRunIndex { get; init; } = int.MaxValue;
        public bool Equals(OrderedMatch? other) => ReferenceEquals(this, other) || other is not null
            && EqualityComparer<FindReplaceMatch?>.Default.Equals(Ordinary, other.Ordinary)
            && EqualityComparer<FindReplaceNestedMatch?>.Default.Equals(Nested, other.Nested) && ReferenceEquals(First, other.First)
            && ReferenceEquals(Last, other.Last) && Start == other.Start && End == other.End
            && FirstMarkRun == other.FirstMarkRun && LastMarkRun == other.LastMarkRun;
        public override int GetHashCode() => HashCode.Combine(Ordinary, Nested, First, Last, Start, End, FirstMarkRun, LastMarkRun);
    }

    /// <summary>
    /// Visits the body in authored order, including children between their parent paragraphs.
    /// The resume paragraph is a source identity, never an ordinal in a rendered projection.
    /// A wrapped walk returns only starts preceding the source endpoint.
    /// </summary>
    public static OrderedMatch? FindNextOrdered(TextDocument document, FindReplaceSearchRequest request,
        int fromBlock = 0, Paragraph? fromParagraph = null, int fromOffset = 0,
        int resumeAfterMarkRun = -1, bool wrapped = false, FindReplaceNestedPosition? resumeNested = null)
    {
        var criteria = request.ToCriteria();
        if (criteria.IsEmpty) return null;
        var atEndpoint = fromParagraph is null;
        foreach (var unit in Units(document.Blocks))
        {
            var ordinal = -1;
            foreach (var flow in unit.Flows())
            {
                ordinal = flow.Ordinal;
                var projection = FlowProjection.Build(document, flow.Paragraphs, criteria);
                var sourceIndex = fromParagraph is null ? -1 : flow.Paragraphs.IndexOf(fromParagraph);
                if (sourceIndex >= 0) atEndpoint = true;
                foreach (var (start, length) in projection.FindAll(criteria))
                {
                    var first = projection.ParagraphAt(start);
                    var last = projection.ParagraphAt(start + length);
                    var sourceStart = projection.Maps[first].ToPlain(start);
                    var sourceEnd = projection.Maps[last].ToPlain(start + length);
                    var firstMark = projection.Maps[first].FirstMarkRun(start, start + length);
                    var lastMark = projection.Maps[last].Pieces
                        .Where(piece => piece.RunIndex >= 0 && piece.Hay >= start && piece.Hay < start + length)
                        .Select(piece => piece.RunIndex).DefaultIfEmpty(-1).Last();
                    var markOnly = first == last && sourceStart == sourceEnd && firstMark >= 0;
                    var candidateBlock = unit.FirstBlockIndex + (unit.IsParagraphRun ? first : 0);
                    var follows = fromParagraph is null
                        ? candidateBlock > fromBlock || candidateBlock == fromBlock
                            && (!unit.IsParagraphRun || sourceStart > fromOffset
                                || sourceStart == fromOffset && (!markOnly || firstMark > resumeAfterMarkRun))
                        : sourceIndex >= 0
                            ? first > sourceIndex || first == sourceIndex && (sourceStart > fromOffset
                                || sourceStart == fromOffset && (!markOnly || firstMark > resumeAfterMarkRun))
                            : atEndpoint;
                    if (resumeNested is { } nestedResume && unit.FirstBlockIndex == nestedResume.Block
                        && flow.Ordinal == nestedResume.Flow && flow.FirstParagraphIndex == nestedResume.Segment)
                        follows = start >= nestedResume.Hay;
                    if (follows == wrapped) continue;
                    FindReplaceMatch? ordinary = null;
                    FindReplaceNestedMatch? nested = null;
                    if (flow.Nested || unit.Blocks[0] is Table root
                        && root.Rows.Any(row => row.Cells.Any(cell => cell.NestedTables.Count > 0)))
                        nested = new(unit.FirstBlockIndex, ordinal, start, length,
                            flow.FirstParagraphIndex + first, sourceStart, flow.FirstParagraphIndex + last, sourceEnd,
                            projection.Text.Substring(start, length), FindReplaceStoryPlanner.Excerpt(projection.Text, start, length),
                            flow.Path, flow.Paragraphs[first], flow.Paragraphs[last], flow.FirstParagraphIndex)
                        { FirstMarkRunIndex = BeginningMarkRun(projection.Maps[first], start) };
                    else if (unit.IsParagraphRun)
                        ordinary = new(unit.FirstBlockIndex + first, sourceStart,
                            first == last ? sourceEnd - sourceStart : length,
                            EndBlock: first == last ? null : unit.FirstBlockIndex + last,
                            EndOffset: first == last ? null : sourceEnd,
                            MarkRunIndex: markOnly ? firstMark : null, MarkEndRunIndex: markOnly ? lastMark : null);
                    else if (flow.Path is { Count: > 0 } path && unit.Blocks[0] is Table table)
                    {
                        var step = path[0];
                        var column = TableGridProjection.ProjectRow(table.Rows[step.Row])
                            .First(cell => ReferenceEquals(cell.Cell, table.Rows[step.Row].Cells[step.Cell])).StartColumn;
                        ordinary = new(unit.FirstBlockIndex, sourceStart, first == last ? sourceEnd - sourceStart : length,
                            step.Row, column, flow.FirstParagraphIndex + first,
                            EndParagraphIndex: first == last ? null : flow.FirstParagraphIndex + last,
                            EndOffset: first == last ? null : sourceEnd,
                            MarkRunIndex: markOnly ? firstMark : null, MarkEndRunIndex: markOnly ? lastMark : null);
                    }
                    if (ordinary is not null || nested is not null)
                        return new(ordinary, nested, flow.Paragraphs[first], flow.Paragraphs[last], sourceStart, sourceEnd,
                            markOnly ? firstMark : -1, markOnly ? lastMark : -1)
                        { BeginningMarkRunIndex = BeginningMarkRun(projection.Maps[first], start) is var leading && leading >= 0 ? leading : int.MaxValue };
                }
                // The following flow is after this endpoint even when its own matches are empty.
                if (sourceIndex >= 0) atEndpoint = true;
            }
        }
        return null;
    }

    /// <summary>Searches backward in authored body order; a match must end at or before the
    /// canonical selection start. A wrapped partition contains only later ends. Foreign source
    /// paragraphs refuse both partitions instead of falling back to their former numeric address.</summary>
    public static OrderedMatch? FindPreviousOrdered(TextDocument document, FindReplaceSearchRequest request,
        int fromBlock = int.MaxValue, Paragraph? fromParagraph = null, int fromOffset = int.MaxValue,
        int resumeBeforeMarkRun = int.MaxValue, bool wrapped = false, FindReplaceNestedPosition? resumeNested = null) =>
        FindPreviousOrderedCore(document, request, fromBlock, fromParagraph, fromOffset, resumeBeforeMarkRun, wrapped, resumeNested, ordinaryOnly: false);

    internal static FindReplaceMatch? FindPreviousOrdinary(TextDocument document, FindReplaceSearchRequest request,
        int fromBlock, Paragraph? fromParagraph, int fromOffset, int resumeBeforeMarkRun, bool wrapped) =>
        FindPreviousOrderedCore(document, request, fromBlock, fromParagraph, fromOffset, resumeBeforeMarkRun, wrapped, null, ordinaryOnly: true)?.Ordinary;

    private static OrderedMatch? FindPreviousOrderedCore(TextDocument document, FindReplaceSearchRequest request,
        int fromBlock, Paragraph? fromParagraph, int fromOffset, int resumeBeforeMarkRun, bool wrapped,
        FindReplaceNestedPosition? resumeNested, bool ordinaryOnly)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(request);
        var criteria = request.ToCriteria(); if (criteria.IsEmpty) return null;
        var flows = Units(document.Blocks).SelectMany(unit => unit.Flows().Select(flow => (Unit: unit, Flow: flow))).ToList();
        var endpoint = fromParagraph is null ? -1 : flows.FindIndex(item => item.Flow.Paragraphs.Any(paragraph => ReferenceEquals(paragraph, fromParagraph)));
        if (fromParagraph is not null && (endpoint < 0
            || flows.Sum(item => item.Flow.Paragraphs.Count(paragraph => ReferenceEquals(paragraph, fromParagraph))) != 1)) return null;
        if (resumeNested is { SourceParagraph: { } source } bound
            && !flows.Any(item => item.Unit.FirstBlockIndex == bound.Block && item.Flow.Ordinal == bound.Flow
                && item.Flow.FirstParagraphIndex == bound.Segment && item.Flow.Paragraphs.Any(paragraph => ReferenceEquals(paragraph, source)))) return null;
        for (var index = flows.Count - 1; index >= 0; index--)
        {
            var (unit, flow) = flows[index]; if (ordinaryOnly && flow.Nested) continue;
            var projection = FlowProjection.Build(document, flow.Paragraphs, criteria);
            var hayLimit = int.MaxValue;
            if (!wrapped)
            {
                if (fromParagraph is not null && index == endpoint)
                    hayLimit = projection.Maps[flow.Paragraphs.FindIndex(paragraph => ReferenceEquals(paragraph, fromParagraph))]
                        .BackwardLimit(fromOffset, resumeBeforeMarkRun);
                else if (fromParagraph is null && unit.IsParagraphRun && fromBlock >= unit.FirstBlockIndex
                    && fromBlock < unit.FirstBlockIndex + unit.Blocks.Count)
                    hayLimit = projection.Maps[fromBlock - unit.FirstBlockIndex].BackwardLimit(fromOffset, resumeBeforeMarkRun);
                if (resumeNested is { } limit && unit.FirstBlockIndex == limit.Block
                    && flow.Ordinal == limit.Flow && flow.FirstParagraphIndex == limit.Segment) hayLimit = limit.Hay;
            }
            foreach (var (start, length) in projection.FindAllBackward(criteria, hayLimit))
            {
                var hit = BuildOrderedMatch(unit, flow, projection, start, length, ordinaryOnly);
                if (hit is null) continue;
                var last = projection.ParagraphAt(start + length); var end = projection.Maps[last].ToPlain(start + length);
                var markOnly = ReferenceEquals(hit.First, hit.Last) && hit.Start == hit.End && hit.FirstMarkRun >= 0;
                var beforeOffset = end < fromOffset || end == fromOffset && (!markOnly || hit.LastMarkRun < resumeBeforeMarkRun);
                bool precedes;
                if (fromParagraph is not null)
                {
                    var sourceIndex = index == endpoint ? flow.Paragraphs.FindIndex(paragraph => ReferenceEquals(paragraph, fromParagraph)) : -1;
                    precedes = index < endpoint || index == endpoint && (last < sourceIndex || last == sourceIndex && beforeOffset);
                }
                else
                {
                    var block = unit.FirstBlockIndex + (unit.IsParagraphRun ? last : 0);
                    precedes = block < fromBlock || block == fromBlock && (!unit.IsParagraphRun || beforeOffset);
                }
                if (resumeNested is { } resume && unit.FirstBlockIndex == resume.Block
                    && flow.Ordinal == resume.Flow && flow.FirstParagraphIndex == resume.Segment)
                    precedes = start + length <= resume.Hay;
                if (precedes != wrapped) return hit;
            }
        }
        return null;
    }

    private static int BeginningMarkRun(ParagraphMap map, int hay) => map.Pieces
        .Where(piece => piece.Hay == hay && piece.ZeroWidth && piece.RunIndex >= 0)
        .Select(piece => piece.RunIndex).DefaultIfEmpty(-1).First();

    internal static ParagraphFormattingTarget? CaptureParagraphOwner(TextDocument document, Paragraph source)
    {
        var owners = Units(document.Blocks).SelectMany(unit => unit.Flows().Select(flow => (unit, flow)))
            .SelectMany(item => item.flow.Paragraphs.Select((paragraph, index) => (item.unit, item.flow, paragraph, index)))
            .Where(item => ReferenceEquals(item.paragraph, source)).ToList();
        if (owners.Count != 1) return null;
        var (unit, flow, _, paragraphIndex) = owners[0];
        if (unit.IsParagraphRun) return ParagraphFormattingTarget.ForBody(document, unit.FirstBlockIndex + paragraphIndex, source);
        var table = (Table)unit.Blocks[0]; var ancestors = new List<(int RowIndex, int CellStartColumn, int NestedTableIndex)>();
        foreach (var step in flow.Path ?? [])
        {
            var row = table.Rows[step.Row]; var cell = row.Cells[step.Cell];
            var column = TableGridProjection.ProjectRow(row).First(projected => ReferenceEquals(projected.Cell, cell)).StartColumn;
            if (step.NestedIndex < 0)
                return ParagraphFormattingTarget.ForCellPath(document, unit.FirstBlockIndex, ancestors, step.Row, column,
                    flow.FirstParagraphIndex + paragraphIndex, source);
            ancestors.Add((step.Row, column, step.NestedIndex)); table = cell.NestedTables[step.NestedIndex];
        }
        return null;
    }

    private static OrderedMatch? BuildOrderedMatch(Unit unit, Flow flow, FlowProjection projection, int start, int length, bool ordinaryOnly = false)
    {
        var first = projection.ParagraphAt(start); var last = projection.ParagraphAt(start + length);
        var sourceStart = projection.Maps[first].ToPlain(start); var sourceEnd = projection.Maps[last].ToPlain(start + length);
        var firstMark = projection.Maps[first].FirstMarkRun(start, start + length);
        var lastMark = projection.Maps[last].Pieces.Where(piece => piece.RunIndex >= 0 && piece.Hay >= start && piece.Hay < start + length)
            .Select(piece => piece.RunIndex).DefaultIfEmpty(-1).Last();
        var markOnly = first == last && sourceStart == sourceEnd && firstMark >= 0;
        FindReplaceMatch? ordinary = null; FindReplaceNestedMatch? nested = null;
        if (!ordinaryOnly && (flow.Nested || unit.Blocks[0] is Table root && root.Rows.Any(row => row.Cells.Any(cell => cell.NestedTables.Count > 0))))
            nested = new(unit.FirstBlockIndex, flow.Ordinal, start, length, flow.FirstParagraphIndex + first, sourceStart,
                flow.FirstParagraphIndex + last, sourceEnd, projection.Text.Substring(start, length),
                FindReplaceStoryPlanner.Excerpt(projection.Text, start, length), flow.Path,
                flow.Paragraphs[first], flow.Paragraphs[last], flow.FirstParagraphIndex)
            { FirstMarkRunIndex = BeginningMarkRun(projection.Maps[first], start) };
        else if (unit.IsParagraphRun)
            ordinary = new(unit.FirstBlockIndex + first, sourceStart, first == last ? sourceEnd - sourceStart : length,
                EndBlock: first == last ? null : unit.FirstBlockIndex + last, EndOffset: first == last ? null : sourceEnd,
                MarkRunIndex: markOnly ? firstMark : null, MarkEndRunIndex: markOnly ? lastMark : null);
        else if (flow.Path is { Count: > 0 } path && unit.Blocks[0] is Table table)
        {
            var step = path[0]; var column = TableGridProjection.ProjectRow(table.Rows[step.Row])
                .First(cell => ReferenceEquals(cell.Cell, table.Rows[step.Row].Cells[step.Cell])).StartColumn;
            ordinary = new(unit.FirstBlockIndex, sourceStart, first == last ? sourceEnd - sourceStart : length,
                step.Row, column, flow.FirstParagraphIndex + first, EndParagraphIndex: first == last ? null : flow.FirstParagraphIndex + last,
                EndOffset: first == last ? null : sourceEnd, MarkRunIndex: markOnly ? firstMark : null, MarkEndRunIndex: markOnly ? lastMark : null);
        }
        var beginningMark = projection.Maps[first].Pieces.Where(piece => piece.Hay == start && piece.ZeroWidth && piece.RunIndex >= 0)
            .Select(piece => piece.RunIndex).DefaultIfEmpty(-1).First();
        return ordinary is null && nested is null ? null : new(ordinary, nested, flow.Paragraphs[first], flow.Paragraphs[last],
            sourceStart, sourceEnd, markOnly ? firstMark : -1, markOnly ? lastMark : -1)
        { BeginningMarkRunIndex = beginningMark >= 0 ? beginningMark : int.MaxValue };
    }

    /// <summary>Last nested-table match ending before the bound endpoint, without wrapping.</summary>
    public static FindReplaceNestedMatch? FindPreviousNested(TextDocument document, FindReplaceSearchRequest request,
        FindReplaceNestedPosition? before = null)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(request);
        var criteria = request.ToCriteria(); if (criteria.IsEmpty) return null;
        var flows = Units(document.Blocks).SelectMany(unit => unit.Flows().Select(flow => (Unit: unit, Flow: flow))).ToList();
        var endpoint = before is { } position ? flows.FindIndex(item => item.Unit.FirstBlockIndex == position.Block
            && item.Flow.Ordinal == position.Flow && item.Flow.FirstParagraphIndex == position.Segment
            && (position.SourceParagraph is null || item.Flow.Paragraphs.Any(paragraph => ReferenceEquals(paragraph, position.SourceParagraph)))) : flows.Count - 1;
        if (endpoint < 0) return null;
        for (var index = endpoint; index >= 0; index--)
        {
            var (unit, flow) = flows[index]; if (!flow.Nested) continue;
            var projection = FlowProjection.Build(document, flow.Paragraphs, criteria);
            foreach (var (start, length) in projection.FindAllBackward(criteria, before is { } cut && index == endpoint ? cut.Hay : int.MaxValue))
                if (!(before is { } limit && index == endpoint && start + length > limit.Hay)
                    && BuildOrderedMatch(unit, flow, projection, start, length)?.Nested is { } match) return match;
        }
        return null;
    }

    /// <summary>Counts every body match Replace All would visit.</summary>
    public static int CountMatches(TextDocument document, FindReplaceSearchRequest request)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(request);

        var criteria = request.ToCriteria();
        if (criteria.IsEmpty)
            return 0;

        var count = 0;
        foreach (var unit in Units(document.Blocks))
        {
            foreach (var flow in unit.Flows())
                count += FlowProjection.Build(document, flow.Paragraphs, criteria).FindAll(criteria).Count;
        }

        return count;
    }

    /// <summary>
    /// Plans Replace All over the body without touching <paramref name="document"/>: edited blocks
    /// are deep clones, so the returned command swaps the block list and undo swaps it back.
    /// </summary>
    /// <param name="restrictTo">
    /// When set, only matches that start inside this body range are replaced (Replace All within a
    /// selection). A table lying wholly between the range's blocks is included.
    /// </param>
    public static FindReplaceBodyReplaceAllCommand PlanReplaceAll(
        TextDocument document,
        FindReplaceReplaceRequest request,
        FindReplaceRevisionContext? tracked = null,
        DocumentTextRange? restrictTo = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(request);

        var before = document.Blocks.ToList();
        var after = new List<Block>(before.Count);
        var criteria = request.ToCriteria();
        var replaced = 0;
        if (criteria.IsEmpty)
            return new FindReplaceBodyReplaceAllCommand(before, 0);

        var range = restrictTo?.Normalize();
        foreach (var unit in Units(before))
        {
            if (!unit.MayBeInside(range)
                || !unit.Flows().Any(flow =>
                    FlowProjection.Build(document, flow.Paragraphs, criteria)
                        .FindAll(criteria)
                        .Any()))
            {
                after.AddRange(unit.Blocks);
                continue;
            }

            // Work on a deep clone so the original blocks stay exactly as they were for undo.
            var clone = unit.Clone();
            foreach (var flow in clone.Flows().ToList())
            {
                var projection = FlowProjection.Build(document, flow.Paragraphs, criteria);
                var matches = projection.FindAll(criteria);
                var joined = new Dictionary<Paragraph, Paragraph>(ReferenceEqualityComparer.Instance);
                for (var i = matches.Count - 1; i >= 0; i--)
                {
                    var match = matches[i];
                    if (range is { } limit && !projection.StartsInside(match.Start, flow, clone, limit))
                        continue;
                    if (ApplyMatch(document, flow.Container, projection, match, request, tracked, joined, flow.OwnerCell))
                        replaced++;
                }
            }

            after.AddRange(clone.Blocks);
        }

        return new FindReplaceBodyReplaceAllCommand(replaced > 0 ? after : before, replaced);
    }

    /// <summary>
    /// Plans the replacement of ONE match, located as Find Next reports it (a body paragraph span, a span
    /// in a table cell, or one that runs across paragraph marks), with exactly the edit Replace All makes
    /// to it: the same projection, the same replacement expansion, and Replace-with formatting applied to
    /// the written text (or to the kept text when the Replace with box is empty). Nothing in
    /// <paramref name="document"/> is touched; the returned command swaps the block list like
    /// <see cref="PlanReplaceAll"/>'s, and replaces nothing when the location is no longer a match.
    /// </summary>
    public static FindReplaceBodyReplaceAllCommand PlanReplaceMatch(
        TextDocument document,
        FindReplaceReplaceRequest request,
        FindReplaceMatch location,
        FindReplaceRevisionContext? tracked = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(request);

        var before = document.Blocks.ToList();
        var none = new FindReplaceBodyReplaceAllCommand(before, 0, ReplaceLabel);
        var criteria = request.ToCriteria();
        if (criteria.IsEmpty || location.IsInHeaderFooter || location.Block < 0 || location.Block >= before.Count)
            return none;

        var unit = Units(before).First(candidate =>
            location.Block >= candidate.FirstBlockIndex && location.Block < candidate.FirstBlockIndex + candidate.Blocks.Count);
        var clone = unit.Clone();

        Flow? flow;
        int firstParagraph;
        int lastParagraph;
        if (unit.IsParagraphRun)
        {
            if (location.IsInTableCell)
                return none;

            flow = clone.Flows().FirstOrDefault();
            firstParagraph = location.Block - unit.FirstBlockIndex;
            lastParagraph = (location.EndBlock ?? location.Block) - unit.FirstBlockIndex;
        }
        else
        {
            if (clone.Blocks[0] is not Table table
                || location.TableRow is not { } row
                || row < 0
                || row >= table.Rows.Count
                || location.TableCol is not { } column
                || TableGridProjection.StartingAt(table.Rows[row], column)?.Cell is not { } cell
                || location.TableParagraphIndex is not { } paragraphIndex)
            {
                return none;
            }

            flow = clone.Flows().FirstOrDefault(candidate => ReferenceEquals(candidate.Container, cell.Paragraphs)
                && paragraphIndex >= candidate.FirstParagraphIndex
                && paragraphIndex < candidate.FirstParagraphIndex + candidate.Paragraphs.Count);
            firstParagraph = paragraphIndex - (flow?.FirstParagraphIndex ?? 0);
            lastParagraph = (location.EndParagraphIndex ?? paragraphIndex) - (flow?.FirstParagraphIndex ?? 0);
        }

        if (flow is null)
            return none;

        var projection = FlowProjection.Build(document, flow.Paragraphs, criteria);
        var endOffset = location.EndOffset ?? location.Start + location.Length;
        foreach (var match in projection.FindAll(criteria))
        {
            var first = projection.ParagraphAt(match.Start);
            var end = match.Start + match.Length;
            var last = projection.ParagraphAt(end);
            if (first != firstParagraph
                || last != lastParagraph
                || projection.Maps[first].ToPlain(match.Start) != location.Start
                || projection.Maps[last].ToPlain(end) != endOffset
                || (location.MarkRunIndex is { } markRun
                    && projection.Maps[first].FirstMarkRun(match.Start, end) != markRun))
            {
                continue;
            }

            if (!ApplyMatch(document, flow.Container, projection, match, request, tracked, new(ReferenceEqualityComparer.Instance), flow.OwnerCell))
                return none;

            var after = new List<Block>(before.Count);
            foreach (var other in Units(before))
            {
                if (ReferenceEquals(other.Blocks[0], unit.Blocks[0]))
                    after.AddRange(clone.Blocks);
                else
                    after.AddRange(other.Blocks);
            }

            return new FindReplaceBodyReplaceAllCommand(after, 1, ReplaceLabel);
        }

        return none;
    }

    /// <summary>
    /// The first match inside a table nested in a table cell (any depth) at or after
    /// <paramref name="from"/> in document order, or the very first when <paramref name="from"/> is null.
    /// A host whose surface cannot place a caret in a nested table (WPF hosts it in a read-only editor)
    /// walks these matches in the model, like the matches of the stories outside the body, and replaces
    /// them with <see cref="PlanReplaceNested"/>. Matches in the body paragraphs and the cells of
    /// top-level tables are not reported here.
    /// </summary>
    public static FindReplaceNestedMatch? FindNextNested(
        TextDocument document,
        FindReplaceSearchRequest request,
        FindReplaceNestedPosition? from = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(request);

        var criteria = request.ToCriteria();
        if (criteria.IsEmpty)
            return null;

        foreach (var unit in Units(document.Blocks))
        {
            if (unit.IsParagraphRun || (from is { } limit && unit.FirstBlockIndex < limit.Block))
                continue;

            var flows = unit.Flows().ToList();
            var resumeFlow = from is { } floor && unit.FirstBlockIndex == floor.Block
                ? flows.FindIndex(flow => flow.Ordinal == floor.Flow && flow.FirstParagraphIndex == floor.Segment) : 0;
            if (resumeFlow < 0) return null;
            foreach (var flow in flows.Skip(resumeFlow))
            {
                var ordinal = flow.Ordinal;
                if (!flow.Nested) continue;

                var projection = FlowProjection.Build(document, flow.Paragraphs, criteria);
                foreach (var (start, length) in projection.FindAll(criteria))
                {
                    if (from is { } resume
                        && unit.FirstBlockIndex == resume.Block
                        && ordinal == resume.Flow && flow.FirstParagraphIndex == resume.Segment
                        && start < resume.Hay)
                    {
                        continue;
                    }

                    var first = projection.ParagraphAt(start);
                    var end = start + length;
                    var last = projection.ParagraphAt(end);
                    return new FindReplaceNestedMatch(
                        unit.FirstBlockIndex,
                        ordinal,
                        start,
                        length,
                        flow.FirstParagraphIndex + first,
                        projection.Maps[first].ToPlain(start),
                        flow.FirstParagraphIndex + last,
                        projection.Maps[last].ToPlain(end),
                        projection.Text.Substring(start, length),
                        FindReplaceStoryPlanner.Excerpt(projection.Text, start, length),
                        flow.Path, flow.Paragraphs[first], flow.Paragraphs[last], flow.FirstParagraphIndex)
                    { FirstMarkRunIndex = BeginningMarkRun(projection.Maps[first], start) };
                }
            }
        }

        return null;
    }

    /// <summary>The status line for a nested-table match the host cannot select on screen.</summary>
    public static string DescribeNested(FindReplaceNestedMatch match, FindReplaceDialogText? text = null)
    {
        ArgumentNullException.ThrowIfNull(match);
        text ??= FindReplaceDialogText.NeutralEnglish;
        return text.Format(
            FindReplaceTextId.FoundInStoryFormat, text.Get(FindReplaceTextId.StoryNestedTable), match.Context);
    }

    /// <summary>
    /// Plans the replacement of one match <see cref="FindNextNested"/> reported, with exactly the edit
    /// Replace All makes to it (replacement codes, Replace-with formatting, Track Changes). The command
    /// replaces nothing when the match is no longer one or the planner cannot make the edit (an object
    /// under Track Changes).
    /// </summary>
    public static FindReplaceBodyReplaceAllCommand PlanReplaceNested(
        TextDocument document,
        FindReplaceReplaceRequest request,
        FindReplaceNestedMatch match,
        FindReplaceRevisionContext? tracked = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(match);

        var before = document.Blocks.ToList();
        var none = new FindReplaceBodyReplaceAllCommand(before, 0, ReplaceLabel);
        var criteria = request.ToCriteria();
        if (criteria.IsEmpty)
            return none;

        var unit = Units(before).FirstOrDefault(candidate =>
            !candidate.IsParagraphRun && candidate.FirstBlockIndex == match.Block);
        if (unit is null)
            return none;

        var clone = unit.Clone();
        if (clone.Flows().FirstOrDefault(flow => flow.Ordinal == match.Flow
                && flow.FirstParagraphIndex == match.Segment) is not { } flow)
            return none;

        var projection = FlowProjection.Build(document, flow.Paragraphs, criteria);
        var located = projection.FindAll(criteria).FirstOrDefault(candidate =>
            candidate.Start == match.HayStart && candidate.Length == match.HayLength);
        if (located.Length == 0
            || !ApplyMatch(document, flow.Container, projection, located, request, tracked, new(ReferenceEqualityComparer.Instance), flow.OwnerCell))
        {
            return none;
        }

        var after = new List<Block>(before.Count);
        foreach (var other in Units(before))
        {
            if (ReferenceEquals(other.Blocks[0], unit.Blocks[0]))
                after.AddRange(clone.Blocks);
            else
                after.AddRange(other.Blocks);
        }

        return new FindReplaceBodyReplaceAllCommand(after, 1, ReplaceLabel);
    }

    /// <summary>
    /// Names the object a textless match (see <see cref="FindReplaceMatch.IsMarkOnly"/>) covers, for a host
    /// that can place the match only by offset and so cannot tell two objects at one offset apart (the WPF
    /// surface selects nothing for a comment mark). <paramref name="ordinal"/> is the match's position among
    /// the textless matches of <paramref name="request"/> at that same offset, in document order; the
    /// returned location carries the run index of that match's first and last object, so
    /// <see cref="PlanReplaceMatch"/> consumes that one. A location that is not a textless body, table-cell
    /// or spanning-free match, or whose ordinal no match answers, comes back unchanged.
    /// </summary>
    public static FindReplaceMatch WithMarkRun(
        TextDocument document,
        FindReplaceSearchRequest request,
        FindReplaceMatch location,
        int ordinal)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(request);

        if (location.IsMarkOnly
            || location.Length != 0
            || location.IsSpanning
            || ordinal < 0
            || FindReplaceDialogPlanner.ResolveParagraph(document, location) is not { } paragraph)
        {
            return location;
        }

        var criteria = request.ToCriteria();
        if (criteria.IsEmpty)
            return location;

        var objects = MatchParagraph(document, paragraph, criteria, out _)
            .Where(match => match.PlainLength == 0 && match.FirstMarkRunIndex >= 0 && match.PlainStart == location.Start)
            .ToList();
        return ordinal < objects.Count
            ? location with
            {
                MarkRunIndex = objects[ordinal].FirstMarkRunIndex,
                MarkEndRunIndex = objects[ordinal].LastMarkRunIndex,
            }
            : location;
    }

    /// <summary>
    /// The matches that run across at least one paragraph mark, each located by where it starts and ends
    /// (see <see cref="FindReplaceMatch.IsSpanning"/>), in document order. Only text a caret can be
    /// placed in is covered: top-level paragraph runs and the cells of top-level tables (a match never
    /// crosses a cell edge); nested tables are left to the other body walkers.
    /// </summary>
    public static IReadOnlyList<FindReplaceMatch> FindParagraphSpanningMatches(
        TextDocument document,
        FindReplaceSearchRequest request)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(request);

        var criteria = request.ToCriteria();
        var result = new List<FindReplaceMatch>();
        if (criteria.IsEmpty)
            return result;

        foreach (var unit in Units(document.Blocks))
        {
            if (unit.IsParagraphRun)
            {
                if (unit.Blocks.Count > 1)
                {
                    var paragraphs = unit.Blocks.Cast<Paragraph>().ToList();
                    AddSpanning(
                        FlowProjection.Build(document, paragraphs, criteria),
                        criteria,
                        result,
                        (first, last, start, end) => new FindReplaceMatch(
                            unit.FirstBlockIndex + first,
                            start,
                            end.Length,
                            EndBlock: unit.FirstBlockIndex + last,
                            EndOffset: end.Offset));
                }
            }
            else if (unit.Blocks[0] is Table table)
            {
                foreach (var flow in unit.Flows().Where(flow => !flow.Nested && flow.Paragraphs.Count > 1))
                {
                    var step = flow.Path![0];
                    var column = TableGridProjection.ProjectRow(table.Rows[step.Row])
                        .First(cell => ReferenceEquals(cell.Cell, table.Rows[step.Row].Cells[step.Cell])).StartColumn;
                    AddSpanning(FlowProjection.Build(document, flow.Paragraphs, criteria), criteria, result,
                        (first, last, start, end) => new FindReplaceMatch(unit.FirstBlockIndex, start, end.Length,
                            step.Row, column, flow.FirstParagraphIndex + first,
                            EndParagraphIndex: flow.FirstParagraphIndex + last, EndOffset: end.Offset));
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Whether a paragraph holds a run the haystack represents by an object mark (a note or comment
    /// reference, an inline graphic, or - when the search uses <c>^d</c> - a field). Such a paragraph
    /// must be searched through <see cref="FindInParagraph"/>, not as bare <see cref="Paragraph.PlainText"/>.
    /// </summary>
    public static bool HasObjectMarks(Paragraph paragraph, FindCriteria criteria)
    {
        ArgumentNullException.ThrowIfNull(paragraph);
        var fieldMarks = FindSpecialCodes.RequiresFieldMarks(criteria.Term, criteria.Options);
        return paragraph.Runs.Any(run =>
            run.IsPageBreak || run.IsColumnBreak || FormattedTextSearch.StructuralMarkFor(run) is not null
            || (fieldMarks && FormattedTextSearch.IsField(run)));
    }

    /// <summary>
    /// The matches that lie inside one paragraph, as spans over <see cref="Paragraph.PlainText"/>,
    /// found in the same haystack Replace All uses (so an object mark is one matchable character and a
    /// note reference's number is not text). A match with no PlainText extent -- a graphic or a comment
    /// mark -- cannot be expressed as a selectable span and is left out.
    /// </summary>
    public static IReadOnlyList<(int Start, int Length)> FindInParagraph(
        TextDocument document,
        Paragraph paragraph,
        FindCriteria criteria) =>
        MatchParagraph(document, paragraph, criteria, out _)
            .Where(match => match.PlainLength > 0)
            .Select(match => (match.PlainStart, match.PlainLength))
            .ToList();

    /// <summary>
    /// One match inside one paragraph, in both coordinate systems: the projected haystack (where an object
    /// mark is one character) and <see cref="Paragraph.PlainText"/>. A match that covers nothing but marks
    /// with no text of their own (a graphic, a comment mark) has <see cref="PlainLength"/> zero and is
    /// addressed by <see cref="FirstMarkRunIndex"/>: the index in <see cref="Paragraph.Runs"/> of the first
    /// mark run it covers (<see cref="LastMarkRunIndex"/> the last), -1 when it covers none.
    /// </summary>
    public readonly record struct ParagraphMatch(
        int HayStart,
        int HayLength,
        int PlainStart,
        int PlainLength,
        int FirstMarkRunIndex = -1,
        int LastMarkRunIndex = -1);

    /// <summary>
    /// Every match in one paragraph's projected haystack (the same one Replace All searches, so an object
    /// mark is one matchable character and a note reference's number is not text), including matches that
    /// have no <see cref="Paragraph.PlainText"/> extent. <paramref name="haystack"/> is the projected text
    /// the <see cref="ParagraphMatch.HayStart"/> offsets index; it ends in the flow-end mark nothing matches.
    /// </summary>
    public static IReadOnlyList<ParagraphMatch> MatchParagraph(
        TextDocument document,
        Paragraph paragraph,
        FindCriteria criteria,
        out string haystack)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(paragraph);
        ArgumentNullException.ThrowIfNull(criteria);

        var projection = FlowProjection.Build(document, [paragraph], criteria);
        haystack = projection.Text;
        var map = projection.Maps[0];
        var matches = new List<ParagraphMatch>();
        foreach (var (start, length) in projection.FindAll(criteria))
        {
            var from = map.ToPlain(start);
            var to = map.ToPlain(start + length);
            var first = -1;
            var last = -1;
            foreach (var piece in map.Pieces)
            {
                if (piece.RunIndex < 0 || piece.Hay < start || piece.Hay >= start + length)
                    continue;
                if (first < 0)
                    first = piece.RunIndex;
                last = piece.RunIndex;
            }

            matches.Add(new ParagraphMatch(start, length, from, Math.Max(0, to - from), first, last));
        }

        return matches;
    }

    /// <summary>Bounded backward search in one projected paragraph; the optional raw endpoint
    /// is mapped using this request, rather than reusing a previous criteria's haystack offset.</summary>
    public static IReadOnlyList<ParagraphMatch> MatchParagraphBackward(TextDocument document, Paragraph paragraph,
        FindCriteria criteria, out string haystack, int endExclusive = int.MaxValue, int? rawEnd = null,
        int beforeMarkRun = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(paragraph); ArgumentNullException.ThrowIfNull(criteria);
        var projection = FlowProjection.Build(document, [paragraph], criteria); haystack = projection.Text;
        var map = projection.Maps[0]; var end = rawEnd is { } raw ? map.BackwardLimit(raw, beforeMarkRun) : endExclusive;
        return projection.FindAllBackward(criteria, end).Select(match =>
        {
            var from = map.ToPlain(match.Start); var to = map.ToPlain(match.Start + match.Length);
            var marks = map.Pieces.Where(piece => piece.RunIndex >= 0 && piece.Hay >= match.Start && piece.Hay < match.Start + match.Length)
                .Select(piece => piece.RunIndex).ToArray();
            return new ParagraphMatch(match.Start, match.Length, from, Math.Max(0, to - from),
                marks.Length == 0 ? -1 : marks[0], marks.Length == 0 ? -1 : marks[^1]);
        }).ToList();
    }

    /// <summary>
    /// The <see cref="Paragraph.PlainText"/> offset of a haystack offset (see <see cref="MatchParagraph"/>) of
    /// one paragraph, for a host that places its caret by text offset.
    /// </summary>
    public static int HaystackToPlain(TextDocument document, Paragraph paragraph, FindCriteria criteria, int hayOffset)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(paragraph);
        ArgumentNullException.ThrowIfNull(criteria);
        return FlowProjection.Build(document, [paragraph], criteria).Maps[0].ToPlain(Math.Max(0, hayOffset));
    }

    /// <summary>
    /// Replaces the match at haystack span [<paramref name="hayStart"/>, <paramref name="hayStart"/> +
    /// <paramref name="hayLength"/>) of one paragraph (see <see cref="MatchParagraph"/>) in place, with
    /// exactly the edit Replace All makes to it: the object marks it covers are consumed, the replacement
    /// text and formatting are written, and Track Changes strikes text through. For a paragraph of a story
    /// whose flow is that paragraph alone. Returns false, leaving the paragraph as it was, when the span is
    /// no longer a match or cannot be replaced (a match over a field's cached result, or over an object
    /// while tracking).
    /// </summary>
    public static bool ReplaceInParagraph(
        TextDocument document,
        Paragraph paragraph,
        FindReplaceReplaceRequest request,
        int hayStart,
        int hayLength,
        FindReplaceRevisionContext? tracked = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(paragraph);
        ArgumentNullException.ThrowIfNull(request);

        var criteria = request.ToCriteria();
        if (criteria.IsEmpty)
            return false;

        var projection = FlowProjection.Build(document, [paragraph], criteria);
        var match = projection.FindAll(criteria).FirstOrDefault(candidate =>
            candidate.Start == hayStart && candidate.Length == hayLength);
        return match.Length > 0
            && ApplyMatch(
                document,
                new List<Paragraph> { paragraph },
                projection,
                match,
                request,
                tracked,
                new Dictionary<Paragraph, Paragraph>(ReferenceEqualityComparer.Instance));
    }
    /// <summary>A detached edit plan. Its paragraphs become live only through an owned source command.</summary>
    public sealed record ParagraphEditPlan(IReadOnlyList<Paragraph> Paragraphs,
        int CaretParagraph, int CaretOffset, bool HasEffect);

    /// <summary>
    /// Plans one exact source-paragraph match with the same projection, formatting, special codes,
    /// atomic-run refusal and revisions as Replace All. The supplied source and its runs stay untouched.
    /// </summary>
    public static ParagraphEditPlan? PlanParagraphMatch(TextDocument document, Paragraph source,
        FindReplaceReplaceRequest request, int startOffset, int endOffset,
        FindReplaceRevisionContext? tracked = null)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(request);
        if (startOffset < 0 || endOffset < startOffset || endOffset > source.PlainText.Length) return null;
        var criteria = request.ToCriteria();
        if (criteria.IsEmpty) return null;
        var witnesses = MatchParagraph(document, source, criteria, out var haystack)
            .Where(match => match.PlainStart == startOffset && match.PlainStart + match.PlainLength == endOffset).ToArray();
        if (witnesses.Length != 1) return null; // A source offset does not disambiguate coincident objects.
        var witness = witnesses[0];
        var replacement = FindReplaceDialogPlanner.PlanReplacement(request,
            haystack.Substring(witness.HayStart, witness.HayLength));
        var effect = tracked is not null && replacement.ReplacesText
            || ParagraphReplacementHasEffect(source, startOffset, endOffset, replacement);
        var draft = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
        // Metadata belongs to the source owners. Detach mutable Runs without cloning unchanged
        // semantic controls/fields/drawings into an alternate ownership graph.
        draft.Runs.Clear();
        draft.Runs.AddRange(source.Runs.Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text)));
        var paragraphs = new List<Paragraph> { draft };
        var projection = FlowProjection.Build(document, [draft], criteria);
        if (!ApplyMatch(document, paragraphs, projection, (witness.HayStart, witness.HayLength),
                request, tracked, new(ReferenceEqualityComparer.Instance))) return null;
        var pieces = replacement.Text.Split(FindSpecialCodes.ParagraphMark);
        var caretParagraph = replacement.ReplacesText ? pieces.Length - 1 : 0;
        var insertedLength = pieces[^1].Count(character => character != FindSpecialCodes.ManualPageBreak
            && character != FindSpecialCodes.ColumnBreak);
        var caret = replacement.ReplacesText
            ? insertedLength + (pieces.Length == 1 ? startOffset + (tracked is null ? 0 : endOffset - startOffset) : 0)
            : endOffset;
        if (caretParagraph >= paragraphs.Count || caret > paragraphs[caretParagraph].PlainText.Length) return null;
        return new(Array.AsReadOnly(paragraphs.ToArray()), caretParagraph, caret,
            effect || paragraphs.Count != 1 || paragraphs[0].Formatting != source.Formatting || paragraphs[0].StyleId != source.StyleId);
    }

    /// <summary>Plans a contiguous, caller-owned paragraph range; the caller must retain its cell and child barriers.</summary>
    public static ParagraphEditPlan? PlanParagraphRangeMatch(TextDocument document, IReadOnlyList<Paragraph> sources,
        FindReplaceReplaceRequest request, int startOffset, int endOffset, FindReplaceRevisionContext? tracked = null)
    {
        ArgumentNullException.ThrowIfNull(document); ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(request);
        if (sources.Count == 0) return null;
        if (sources.Count == 1) return PlanParagraphMatch(document, sources[0], request, startOffset, endOffset, tracked);
        if (sources.Distinct(ReferenceEqualityComparer.Instance).Count() != sources.Count
            || startOffset < 0 || startOffset > sources[0].PlainText.Length
            || endOffset < 0 || endOffset > sources[^1].PlainText.Length) return null;
        var criteria = request.ToCriteria(); if (criteria.IsEmpty) return null;
        var drafts = sources.Select(source =>
        {
            var draft = DocumentModelCloner.CloneParagraph(source, RevisionClonePolicy.Preserve);
            draft.Runs.Clear(); draft.Runs.AddRange(source.Runs.Select(run => RevisionEditPlanner.CloneRunWithText(run, run.Text)));
            return draft;
        }).ToList();
        var projection = FlowProjection.Build(document, drafts, criteria);
        var witnesses = projection.FindAll(criteria).Where(match =>
            projection.ParagraphAt(match.Start) == 0 && projection.ParagraphAt(match.Start + match.Length) == sources.Count - 1
            && projection.Maps[0].ToPlain(match.Start) == startOffset
            && projection.Maps[^1].ToPlain(match.Start + match.Length) == endOffset).ToArray();
        if (witnesses.Length != 1) return null;
        var witness = witnesses[0];
        var replacement = FindReplaceDialogPlanner.PlanReplacement(request, projection.Text.Substring(witness.Start, witness.Length));
        var hadEffect = replacement.ReplacesText || sources.Select((source, index) =>
            ParagraphReplacementHasEffect(source, index == 0 ? startOffset : 0,
                index == sources.Count - 1 ? endOffset : source.PlainText.Length, replacement)).Any(effect => effect);
        if (!ApplyMatch(document, drafts, projection, witness, request, tracked, new(ReferenceEqualityComparer.Instance))) return null;
        var pieces = replacement.Text.Split(FindSpecialCodes.ParagraphMark);
        var caretParagraph = replacement.ReplacesText ? pieces.Length - 1 : sources.Count - 1;
        var insertedLength = pieces[^1].Count(character => character != FindSpecialCodes.ManualPageBreak
            && character != FindSpecialCodes.ColumnBreak);
        var caret = replacement.ReplacesText
            ? insertedLength + (pieces.Length == 1 ? startOffset + (tracked is null ? 0 : sources[0].PlainText.Length - startOffset) : 0)
            : endOffset;
        if (caretParagraph >= drafts.Count || caret > drafts[caretParagraph].PlainText.Length) return null;
        return new(Array.AsReadOnly(drafts.ToArray()), caretParagraph, caret, hadEffect);
    }

    private static bool ParagraphReplacementHasEffect(Paragraph source, int start, int end,
        FindReplaceReplacementPlan plan)
    {
        var formatChanged = plan.Format?.ParagraphStyleId is { } style && style != source.StyleId;
        var touched = new List<Run>(); var offset = 0;
        foreach (var run in source.Runs)
        {
            var next = offset + run.Text.Length;
            if (Math.Min(end, next) > Math.Max(start, offset))
            {
                touched.Add(run);
                if (plan.Format is { } format && format.ApplyTo(run.Formatting) != run.Formatting) formatChanged = true;
            }
            offset = next;
        }
        if (!plan.ReplacesText) return formatChanged;
        // Identical literal text within one run retains all its metadata and needs no undo entry.
        // Replacing differently formatted runs can still be an authored change even with equal text.
        return formatChanged || touched.Count != 1 || StoryParagraphRunEditPlanner.IsAtomic(touched[0])
            || plan.Text != source.PlainText[start..end];
    }

    private static void AddSpanning(
        FlowProjection projection,
        FindCriteria criteria,
        List<FindReplaceMatch> result,
        Func<int, int, int, (int Offset, int Length), FindReplaceMatch> locate)
    {
        foreach (var (start, length) in projection.FindAll(criteria))
        {
            var first = projection.ParagraphAt(start);
            var last = projection.ParagraphAt(start + length);
            if (last > first)
            {
                result.Add(locate(
                    first,
                    last,
                    projection.Maps[first].ToPlain(start),
                    (projection.Maps[last].ToPlain(start + length), length)));
            }
        }
    }

    private const string ReplaceLabel = "Replace";

    // ---- units and flows ---------------------------------------------------------------------

    /// <summary>
    /// A top-level stretch that is searched and cloned together: one run of consecutive
    /// paragraphs, one table, or one other block (which has no text flows).
    /// </summary>
    private sealed class Unit(List<Block> blocks, int firstBlockIndex)
    {
        public List<Block> Blocks { get; } = blocks;

        public int FirstBlockIndex { get; } = firstBlockIndex;

        public bool IsParagraphRun => Blocks[0] is Paragraph;

        public Unit Clone() =>
            new(
                Blocks.Select(block => DocumentModelCloner.CloneBlock(block, RevisionClonePolicy.Preserve)).ToList(),
                FirstBlockIndex);

        public bool MayBeInside(DocumentTextRange? range)
        {
            if (range is not { } limit)
                return true;

            var last = FirstBlockIndex + Blocks.Count - 1;
            return IsParagraphRun
                ? last >= limit.Anchor.BlockIndex && FirstBlockIndex <= limit.Active.BlockIndex
                : FirstBlockIndex > limit.Anchor.BlockIndex && FirstBlockIndex < limit.Active.BlockIndex;
        }

        public IEnumerable<Flow> Flows()
        {
            if (IsParagraphRun)
            {
                // The unit's own list is the container: paragraphs split or merged here are spliced
                // back into the document's block list when the unit is emitted.
                yield return new Flow(Blocks, Blocks.Cast<Paragraph>().ToList());
                yield break;
            }

            if (Blocks[0] is Table table)
            {
                // Cell ordinals retain the old parent-before-child identity. Fragments have an
                // explicit segment address, so introducing authored order never retargets a resume.
                var ordinals = new Dictionary<IList, int>(ReferenceEqualityComparer.Instance);
                IndexCells(table);
                foreach (var flow in TableFlows(table))
                    yield return flow with { Ordinal = ordinals[flow.Container] };
                void IndexCells(Table current)
                {
                    foreach (var row in current.Rows)
                        foreach (var cell in row.Cells)
                        {
                            if (cell.Paragraphs.Count > 0) ordinals.Add(cell.Paragraphs, ordinals.Count);
                            foreach (var child in cell.NestedTables) IndexCells(child);
                        }
                }
            }
        }

        private static IEnumerable<Flow> TableFlows(Table table, IReadOnlyList<FindReplaceNestedStep>? parent = null)
        {
            for (var rowIndex = 0; rowIndex < table.Rows.Count; rowIndex++)
            {
                var row = table.Rows[rowIndex];
                for (var cellIndex = 0; cellIndex < row.Cells.Count; cellIndex++)
                {
                    var cell = row.Cells[cellIndex];
                    var paragraphs = new List<Paragraph>();
                    var firstParagraph = 0; var paragraphIndex = 0;
                    var children = new Dictionary<Table, int>(ReferenceEqualityComparer.Instance);
                    for (var index = 0; index < cell.NestedTables.Count; index++) children.Add(cell.NestedTables[index], index);
                    foreach (var block in BodyTableCellOrder.Blocks(cell))
                    {
                        if (block is Paragraph paragraph)
                        {
                            if (paragraphs.Count == 0) firstParagraph = paragraphIndex;
                            paragraphIndex++;
                            paragraphs.Add(paragraph);
                            continue;
                        }

                        // A child is a real flow boundary. Parent paragraphs on opposite sides must
                        // neither search nor join across it, even though they share a storage list.
                        if (paragraphs.Count > 0)
                        {
                            yield return new Flow(cell.Paragraphs, paragraphs, parent is not null,
                                [.. parent ?? [], new FindReplaceNestedStep(rowIndex, cellIndex, -1)], firstParagraph, OwnerCell: cell);
                            paragraphs = [];
                        }
                        if (block is Table child)
                        {
                            var nestedIndex = children[child];
                            IReadOnlyList<FindReplaceNestedStep> hops =
                                [.. parent ?? [], new FindReplaceNestedStep(rowIndex, cellIndex, nestedIndex)];
                            foreach (var flow in TableFlows(child, hops)) yield return flow;
                        }
                    }
                    if (paragraphs.Count > 0)
                        yield return new Flow(cell.Paragraphs, paragraphs, parent is not null,
                            [.. parent ?? [], new FindReplaceNestedStep(rowIndex, cellIndex, -1)], firstParagraph, OwnerCell: cell);
                }
            }
        }
    }

    /// <summary>
    /// One flow: its paragraphs in order and the list they live in. <paramref name="Nested"/> is true for the
    /// cells of a table that sits inside a cell of another table (at any depth).
    /// </summary>
    private sealed record Flow(
        IList Container,
        List<Paragraph> Paragraphs,
        bool Nested = false,
        IReadOnlyList<FindReplaceNestedStep>? Path = null,
        int FirstParagraphIndex = 0, int Ordinal = 0, TableCell? OwnerCell = null);

    private static IEnumerable<Unit> Units(IReadOnlyList<Block> blocks)
    {
        var index = 0;
        while (index < blocks.Count)
        {
            var start = index;
            var unit = new List<Block> { blocks[index++] };
            if (unit[0] is Paragraph)
            {
                while (index < blocks.Count && blocks[index] is Paragraph)
                    unit.Add(blocks[index++]);
            }

            yield return new Unit(unit, start);
        }
    }

    // ---- projection --------------------------------------------------------------------------

    /// <summary>
    /// One stretch of a paragraph's haystack. A zero-width piece is a single structural character that
    /// stands for a run (a break, a note or comment mark, a graphic, the start of a field); its
    /// <paramref name="MarkOrdinal"/> is that run's position among the paragraph's removable mark runs.
    /// </summary>
    private readonly record struct Piece(
        int Hay, int HayLength, int Plain, bool ZeroWidth, int MarkOrdinal = -1, int RunIndex = -1);

    /// <summary>
    /// Whether a run is one the haystack represents by a structural character a Replace can consume:
    /// manual breaks, note / comment reference marks, inline graphics and (when the search projects
    /// field marks) fields. Tracked-deleted runs are masked instead, so are never removable.
    /// </summary>
    private static bool IsMarkRun(Run run, bool fieldMarks) =>
        run.IsPageBreak
        || run.IsColumnBreak
        || (run.Revision != RevisionKind.Deleted
            && (FormattedTextSearch.StructuralMarkFor(run) is not null
                || (fieldMarks && FormattedTextSearch.IsField(run))));

    private sealed class ParagraphMap(Paragraph paragraph, int hayStart)
    {
        public Paragraph Paragraph { get; } = paragraph;

        public int HayStart { get; } = hayStart;

        public List<Piece> Pieces { get; } = [];

        public int PlainLength { get; set; }

        /// <summary>The <see cref="Paragraph.PlainText"/> offset of a haystack offset in this paragraph.</summary>
        public int ToPlain(int hay)
        {
            foreach (var piece in Pieces)
            {
                if (hay < piece.Hay)
                    return piece.Plain;
                if (hay < piece.Hay + piece.HayLength)
                    return piece.ZeroWidth ? piece.Plain : piece.Plain + (hay - piece.Hay);
            }

            return PlainLength;
        }

        public int BackwardLimit(int rawOffset, int beforeMarkRun)
        {
            foreach (var piece in Pieces)
            {
                if (piece.Plain > rawOffset) return piece.Hay;
                if (piece.ZeroWidth)
                {
                    if (piece.Plain == rawOffset && piece.RunIndex >= beforeMarkRun) return piece.Hay;
                }
                else if (rawOffset < piece.Plain + piece.HayLength)
                    return piece.Hay + Math.Max(0, rawOffset - piece.Plain);
            }
            return Pieces.Count == 0 ? HayStart : Pieces[^1].Hay + Pieces[^1].HayLength;
        }

        /// <summary>The index in the paragraph's runs of the first mark run in haystack span [start, end), or -1.</summary>
        public int FirstMarkRun(int hayStart, int hayEnd)
        {
            foreach (var piece in Pieces)
            {
                if (piece.RunIndex >= 0 && piece.Hay >= hayStart && piece.Hay < hayEnd)
                    return piece.RunIndex;
            }

            return -1;
        }

        /// <summary>
        /// Removes the mark runs a match covers (breaks, note / comment marks, graphics, fields). They
        /// are addressed by ordinal among the paragraph's mark runs, highest first: matches are
        /// applied back to front, so the ordinals of earlier marks stay valid even after later edits
        /// have rebuilt the run objects. Returns what was removed, so a caller that then declines the
        /// match can put it back with <see cref="Restore"/>, and the PlainText width removed.
        /// </summary>
        public (List<(int Index, Run Run)> Removed, int PlainWidth) RemoveMarkRunsIn(
            Paragraph paragraph,
            int hayStart,
            int hayEnd,
            bool fieldMarks)
        {
            var removed = new List<(int Index, Run Run)>();
            var width = 0;
            foreach (var ordinal in Pieces
                         .Where(piece => piece.MarkOrdinal >= 0 && piece.Hay >= hayStart && piece.Hay < hayEnd)
                         .Select(piece => piece.MarkOrdinal)
                         .OrderByDescending(ordinal => ordinal))
            {
                var seen = -1;
                for (var index = 0; index < paragraph.Runs.Count; index++)
                {
                    var run = paragraph.Runs[index];
                    if (IsMarkRun(run, fieldMarks) && ++seen == ordinal)
                    {
                        removed.Add((index, run));
                        width += run.Text.Length;
                        paragraph.Runs.RemoveAt(index);
                        break;
                    }
                }
            }

            return (removed, width);
        }

        /// <summary>Puts back runs <see cref="RemoveMarkRunsIn"/> removed (lowest index first).</summary>
        public static void Restore(Paragraph paragraph, List<(int Index, Run Run)> removed)
        {
            foreach (var (index, run) in removed.OrderBy(entry => entry.Index))
                paragraph.Runs.Insert(Math.Min(index, paragraph.Runs.Count), run);
        }
    }

    private sealed class FlowProjection
    {
        private readonly List<FindTextSegment> _segments = [];
        private readonly List<ParagraphMap> _maps = [];
        private readonly System.Text.StringBuilder _text = new();
        private string? _cachedText;

        public string Text => _cachedText ??= _text.ToString();

        public IReadOnlyList<ParagraphMap> Maps => _maps;

        /// <summary>
        /// Whether this projection carries <see cref="FindSpecialCodes.FieldStart"/> /
        /// <see cref="FindSpecialCodes.FieldEnd"/> around each field (only when the search uses <c>^d</c>).
        /// </summary>
        public bool FieldMarks { get; private init; }

        public static FlowProjection Build(TextDocument document, List<Paragraph> paragraphs, FindCriteria criteria)
        {
            var resolveFormatting = criteria.HasFormat;
            var fieldMarks = FindSpecialCodes.RequiresFieldMarks(criteria.Term, criteria.Options);
            var projection = new FlowProjection { FieldMarks = fieldMarks };
            for (var index = 0; index < paragraphs.Count; index++)
            {
                var paragraph = paragraphs[index];
                var map = new ParagraphMap(paragraph, projection._text.Length);
                var plain = 0;
                var marks = 0;
                var runIndex = -1;
                foreach (var run in paragraph.Runs)
                {
                    runIndex++;
                    if (run.IsPageBreak || run.IsColumnBreak)
                    {
                        var mark = run.IsPageBreak ? FindSpecialCodes.ManualPageBreak : FindSpecialCodes.ColumnBreak;
                        map.Pieces.Add(new Piece(projection._text.Length, 1, plain, ZeroWidth: true, marks++, runIndex));
                        projection.Add(new FindTextSegment(mark.ToString(), RunFormatting.Default, paragraph.StyleId, true));
                        plain += run.Text.Length;
                        continue;
                    }

                    if (run.Revision != RevisionKind.Deleted && FormattedTextSearch.StructuralMarkFor(run) is { } objectMark)
                    {
                        // One haystack character stands for the whole run, whatever text it mirrors.
                        map.Pieces.Add(new Piece(projection._text.Length, 1, plain, ZeroWidth: true, marks++, runIndex));
                        projection.Add(new FindTextSegment(objectMark.ToString(), RunFormatting.Default, paragraph.StyleId, true));
                        plain += run.Text.Length;
                        continue;
                    }

                    var text = run.Text;
                    var isFieldRun = fieldMarks && run.Revision != RevisionKind.Deleted && FormattedTextSearch.IsField(run);
                    if (isFieldRun)
                    {
                        // The field's cached result sits between its start and end marks, so ^d spans
                        // the whole field while ordinary text still reads through it when no mark is projected.
                        map.Pieces.Add(new Piece(projection._text.Length, 1, plain, ZeroWidth: true, marks++, runIndex));
                        projection.Add(new FindTextSegment(
                            FindSpecialCodes.FieldStart.ToString(), RunFormatting.Default, paragraph.StyleId, true));
                        if (text.Length > 0)
                        {
                            map.Pieces.Add(new Piece(projection._text.Length, text.Length, plain, ZeroWidth: false));
                            projection.Add(new FindTextSegment(
                                text,
                                resolveFormatting
                                    ? FindFormat.EffectiveFormatting(document, paragraph, run)
                                    : run.Formatting,
                                paragraph.StyleId));
                            plain += text.Length;
                        }

                        map.Pieces.Add(new Piece(projection._text.Length, 1, plain, ZeroWidth: true));
                        projection.Add(new FindTextSegment(
                            FindSpecialCodes.FieldEnd.ToString(), RunFormatting.Default, paragraph.StyleId, true));
                        continue;
                    }

                    if (text.Length == 0)
                        continue;

                    map.Pieces.Add(new Piece(projection._text.Length, text.Length, plain, ZeroWidth: false));
                    projection.Add(
                        FormattedTextSearch.IsObjectMirror(run) || run.Revision == RevisionKind.Deleted
                            ? new FindTextSegment(
                                new string(FindSpecialCodes.ObjectPlaceholder, text.Length),
                                RunFormatting.Default,
                                paragraph.StyleId,
                                IsStructural: true)
                            : new FindTextSegment(
                                text,
                                resolveFormatting
                                    ? FindFormat.EffectiveFormatting(document, paragraph, run)
                                    : run.Formatting,
                                paragraph.StyleId));
                    plain += text.Length;
                }

                map.PlainLength = plain;
                projection._maps.Add(map);
                projection.Add(new FindTextSegment(
                    EndMark(paragraph, last: index == paragraphs.Count - 1).ToString(),
                    RunFormatting.Default,
                    paragraph.StyleId,
                    IsStructural: true));
            }

            return projection;
        }

        /// <summary>
        /// The character that ends a paragraph in the haystack: a section break for the paragraph that
        /// ends a section (the break terminates it, as in a Word document), otherwise a paragraph mark,
        /// or the cell mark nothing matches when it is the last paragraph of its flow.
        /// </summary>
        private static char EndMark(Paragraph paragraph, bool last) =>
            paragraph.SectionBreak is not null
                ? FindSpecialCodes.SectionBreakMark
                : last ? FindSpecialCodes.CellMark : FindSpecialCodes.ParagraphMark;

        /// <summary>True when a haystack span covers a character that stands for an object (not text).</summary>
        public bool CoversObjectMark(int start, int length) =>
            Text.AsSpan(start, length).IndexOfAny(
                [FindSpecialCodes.GraphicMark, FindSpecialCodes.FootnoteMark, FindSpecialCodes.EndnoteMark,
                 FindSpecialCodes.CommentMark, FindSpecialCodes.FieldStart]) >= 0;

        /// <summary>True when the haystack character at <paramref name="hay"/> is the section break that ends the flow.</summary>
        public bool IsFlowFinalSectionBreak(int hay) =>
            hay == Text.Length - 1 && Text[hay] == FindSpecialCodes.SectionBreakMark;

        public IReadOnlyList<(int Start, int Length)> FindAll(FindCriteria criteria) =>
            FormattedTextSearch.FindAll(_segments, criteria);

        public IReadOnlyList<(int Start, int Length)> FindAllBackward(FindCriteria criteria, int endExclusive = int.MaxValue) =>
            FormattedTextSearch.FindAllBackward(_segments, criteria, endExclusive);

        /// <summary>The paragraph a haystack offset falls in (its mark counts as its last character).</summary>
        public int ParagraphAt(int hay)
        {
            var lo = 0;
            var hi = _maps.Count - 1;
            while (lo < hi)
            {
                var mid = (lo + hi + 1) / 2;
                if (_maps[mid].HayStart <= hay)
                    lo = mid;
                else
                    hi = mid - 1;
            }

            return lo;
        }

        public bool StartsInside(int hay, Flow flow, Unit unit, DocumentTextRange limit)
        {
            // A table is only reached when it lies wholly inside the range (Unit.MayBeInside).
            if (!unit.IsParagraphRun)
                return true;

            var index = ParagraphAt(hay);
            var position = new DocumentTextPosition(unit.FirstBlockIndex + index, _maps[index].ToPlain(hay));
            return Compare(position, limit.Anchor) >= 0 && Compare(position, limit.Active) < 0;
        }

        private void Add(FindTextSegment segment)
        {
            _segments.Add(segment);
            _text.Append(segment.Text);
            _cachedText = null;
        }

        private static int Compare(DocumentTextPosition left, DocumentTextPosition right) =>
            left.BlockIndex != right.BlockIndex
                ? left.BlockIndex.CompareTo(right.BlockIndex)
                : left.Offset.CompareTo(right.Offset);
    }

    // ---- applying one match ------------------------------------------------------------------

    private static bool ApplyMatch(
        TextDocument document,
        IList container,
        FlowProjection projection,
        (int Start, int Length) match,
        FindReplaceReplaceRequest request,
        FindReplaceRevisionContext? tracked,
        Dictionary<Paragraph, Paragraph> joined, TableCell? ownerCell = null)
    {
        var end = match.Start + match.Length;
        var first = projection.ParagraphAt(match.Start);
        var last = projection.ParagraphAt(end);
        var maps = projection.Maps;
        var found = projection.Text.Substring(match.Start, match.Length);
        var plan = FindReplaceDialogPlanner.PlanReplacement(request, found);

        if (ownerCell is not null && plan.ReplacesText)
        {
            var at = container.IndexOf(Current(maps[first].Paragraph, joined));
            var count = tracked is null ? last - first + 1 : 0;
            var insertedParagraphCount = plan.Text.Count(character => character == FindSpecialCodes.ParagraphMark) + (tracked is null ? 1 : 0);
            if (at < 0 || !BodyTableCellOrder.TryMapParagraphSpliceHints(ownerCell,
                    tracked is null ? at : at + 1, count, insertedParagraphCount, out _)) return false;
        }

        // The PlainText range the match covers in each paragraph it touches.
        var ranges = new List<(Paragraph Paragraph, int From, int To)>();
        for (var index = first; index <= last; index++)
        {
            var map = maps[index];
            ranges.Add((
                Current(map.Paragraph, joined),
                index == first ? map.ToPlain(match.Start) : 0,
                index == last ? map.ToPlain(end) : map.PlainLength));
        }

        if (!plan.ReplacesText)
        {
            Reformat(document, ranges, plan.Format!, tracked);
            return true;
        }

        // A section break that ends its flow has no paragraph after it to join, so it cannot be
        // consumed. Under Track Changes an object cannot be struck through either (only text can).
        if (end == projection.Text.Length && projection.IsFlowFinalSectionBreak(end - 1))
            return false;
        if (tracked is not null && projection.CoversObjectMark(match.Start, match.Length))
            return false;

        // The mark runs the match covers (breaks, note / comment marks, graphics, fields) are consumed
        // with it. They are taken out first so the text check below sees only what is left; if the
        // match is then declined they go back exactly where they were.
        var removedMarks = new List<(Paragraph Paragraph, List<(int Index, Run Run)> Removed)>();
        int? markRunIndex = null;
        if (tracked is null)
        {
            for (var index = last; index >= first; index--)
            {
                var slot = index - first;
                var (removed, width) = maps[index].RemoveMarkRunsIn(
                    ranges[slot].Paragraph, match.Start, end, projection.FieldMarks);
                removedMarks.Add((ranges[slot].Paragraph, removed));
                ranges[slot] = (ranges[slot].Paragraph, ranges[slot].From, Math.Max(ranges[slot].From, ranges[slot].To - width));

                // A match that covered only objects in its first paragraph (no text of its own there): the
                // replacement takes the place of the first object it consumed among the runs, as in Word,
                // not the front of every object that shares its offset.
                if (index == first && removed.Count > 0 && ranges[slot].To <= ranges[slot].From)
                    markRunIndex = removed.Min(entry => entry.Index);
            }
        }

        // A field's text is a cached result and an object has none; leave such a match alone.
        if (ranges.Any(range =>
                range.To > range.From
                && !RevisionEditPlanner.CanReplacePlainTextRange(range.Paragraph, range.From, range.To - range.From)))
        {
            foreach (var (paragraph, removed) in removedMarks)
                ParagraphMap.Restore(paragraph, removed);
            return false;
        }

        var target = ranges[0].Paragraph;
        var offset = ranges[0].From;
        var pieces = plan.Text.Split(FindSpecialCodes.ParagraphMark);
        var inserted = new List<(Paragraph Paragraph, int From, int To)>();
        var firstPiece = 0;

        // A manual page / column break in the replacement is a run, not text: the text before the first
        // one is written in place, the rest (breaks included) is inserted after it.
        var firstBreak = pieces[0].AsSpan().IndexOfAny(FindSpecialCodes.ManualPageBreak, FindSpecialCodes.ColumnBreak);
        var firstRemainder = firstBreak < 0 ? string.Empty : pieces[0][firstBreak..];
        var firstText = firstBreak < 0 ? pieces[0] : pieces[0][..firstBreak];

        // New text takes the formatting of the first character it replaces, as in Word.
        var covered = ranges.FirstOrDefault(range => range.To > range.From);
        var inheritedRun = covered.Paragraph is not null
            ? RevisionEditPlanner.RunAtOffset(covered.Paragraph, covered.From + 1) : null;
        var inherited = covered.Paragraph is not null
            ? RevisionEditPlanner.FormattingAtOffset(covered.Paragraph, covered.From + 1)
            : RevisionEditPlanner.FormattingAtOffset(target, offset);

        if (tracked is null)
        {
            for (var i = ranges.Count - 1; i >= 0; i--)
            {
                var range = ranges[i];
                if (range.To <= range.From)
                    continue;

                // The first piece is written in place so it keeps the replaced run's hyperlink,
                // character style and formatting; everything else the match covered is removed.
                var text = i == 0 ? firstText : string.Empty;
                RevisionEditPlanner.TryReplacePlainTextRange(range.Paragraph, range.From, range.To - range.From, text);
                if (i == 0)
                {
                    firstPiece = 1;
                    offset = range.From + text.Length;
                    if (text.Length > 0)
                        inserted.Add((range.Paragraph, range.From, offset));
                    if (firstRemainder.Length > 0)
                        offset = InsertPiece(range.Paragraph, offset, firstRemainder, inherited, null, inserted, inheritedRun: inheritedRun);
                }
            }
        }
        else
        {
            // Tracked: the originals stay, struck through, and a consumed paragraph mark is marked
            // deleted instead of the paragraphs being merged.
            for (var i = ranges.Count - 1; i >= 0; i--)
            {
                var range = ranges[i];
                if (range.To > range.From)
                {
                    var deleted = RevisionEditPlanner.DeleteRangeAsRevision(
                        range.Paragraph, range.From, range.To, tracked.Author, tracked.DateXml);
                    if (i == 0)
                        offset = deleted.CaretOffset;
                }

                if (i < ranges.Count - 1)
                {
                    range.Paragraph.MarkRevision = RevisionKind.Deleted;
                    range.Paragraph.MarkRevisionAuthor = tracked.Author;
                    range.Paragraph.MarkRevisionDateXml = tracked.DateXml;
                }
            }
        }

        // Insert the rest of the replacement, turning each paragraph mark in it into a real
        // paragraph break.
        for (var i = firstPiece; i < pieces.Length; i++)
        {
            if (i > 0)
            {
                target = Split(container, target, offset, ownerCell);
                offset = 0;
                if (tracked is not null)
                {
                    target.MarkRevision = RevisionKind.Inserted;
                    target.MarkRevisionAuthor = tracked.Author;
                    target.MarkRevisionDateXml = tracked.DateXml;
                }
            }

            if (pieces[i].Length == 0)
                continue;

            offset = InsertPiece(
                target,
                offset,
                pieces[i],
                inherited,
                tracked,
                inserted,
                i == firstPiece && i == 0 ? markRunIndex : null, inheritedRun);
        }

        if (plan.Format is { } format)
        {
            if (inserted.Count == 0)
                inserted.Add((target, offset, offset));
            Reformat(document, inserted, format, tracked);
        }

        // The match consumed paragraph marks: what is left of its first paragraph (ending in the
        // last piece of the replacement) joins the paragraph the match ended in.
        if (tracked is null && ranges.Count > 1)
        {
            for (var i = 1; i < ranges.Count - 1; i++)
                RemoveParagraph(container, ranges[i].Paragraph, ownerCell);
            JoinInto(container, target, ranges[^1].Paragraph, joined, ownerCell);
        }

        return true;
    }

    /// <summary>
    /// Writes one paragraph's worth of replacement at <paramref name="offset"/>: its text, and a run for
    /// each manual page / column break in it (<see cref="FindSpecialCodes.ManualPageBreak"/> /
    /// <see cref="FindSpecialCodes.ColumnBreak"/>). Returns the PlainText offset after it, and records
    /// each stretch of written text in <paramref name="inserted"/> so Replace-with formatting reaches it.
    /// </summary>
    private static int InsertPiece(
        Paragraph target,
        int offset,
        string piece,
        RunFormatting inherited,
        FindReplaceRevisionContext? tracked,
        List<(Paragraph Paragraph, int From, int To)> inserted,
        int? atRunIndex = null, Run? inheritedRun = null)
    {
        if (atRunIndex is null
            && piece.AsSpan().IndexOfAny(FindSpecialCodes.ManualPageBreak, FindSpecialCodes.ColumnBreak) < 0)
        {
            var run = ReplacementRun(piece, inherited, tracked, inheritedRun);
            var edit = StoryParagraphRunEditPlanner.PlanReplace(target, offset, offset, [run]);
            if (edit is null) throw new InvalidOperationException("The replacement insertion has no exact source boundary.");
            edit.ApplyTo(target);
            inserted.Add((target, edit.CaretOffset - piece.Length, edit.CaretOffset));
            return edit.CaretOffset;
        }

        // The runs are built in order and inserted as one block: inserting them one at a time by offset
        // would put each text run before the zero-width break run written just ahead of it.
        var block = new List<Run>();
        var index = 0;
        while (index < piece.Length)
        {
            var next = piece.AsSpan(index).IndexOfAny(FindSpecialCodes.ManualPageBreak, FindSpecialCodes.ColumnBreak);
            var textLength = next < 0 ? piece.Length - index : next;
            Run run;
            if (textLength > 0)
            {
                run = ReplacementRun(piece.Substring(index, textLength), inherited, tracked, inheritedRun);
                index += textLength;
            }
            else
            {
                var page = piece[index] == FindSpecialCodes.ManualPageBreak;
                run = ReplacementRun(string.Empty, inherited, tracked, inheritedRun);
                run.IsPageBreak = page; run.IsColumnBreak = !page;
                index++;
            }

            if (tracked is not null)
            {
                run.Revision = RevisionKind.Inserted;
                run.RevisionAuthor = tracked.Author;
                run.RevisionDateXml = tracked.DateXml;
            }

            block.Add(run);
        }

        var cursor = atRunIndex is { } explicitRun
            ? target.Runs.Take(explicitRun).Sum(run => run.Text.Length) : offset;
        var planned = atRunIndex is { } runIndex
            ? StoryParagraphRunEditPlanner.PlanReplaceRuns(target, runIndex, 0, block, preserveRunBoundaries: true)
            : StoryParagraphRunEditPlanner.PlanReplace(target, offset, offset, block);
        if (planned is null) throw new InvalidOperationException("The replacement insertion lost its exact source run boundary.");
        planned.ApplyTo(target);

        foreach (var run in block)
        {
            if (run.Text.Length == 0)
                continue;
            inserted.Add((target, cursor, cursor + run.Text.Length));
            cursor += run.Text.Length;
        }

        return cursor;
    }

    private static Run ReplacementRun(string text, RunFormatting formatting,
        FindReplaceRevisionContext? tracked, Run? inherited) => new(text, formatting)
    {
        StyleId = inherited?.StyleId,
        HyperlinkUrl = inherited?.HyperlinkUrl,
        HyperlinkAnchor = inherited?.HyperlinkAnchor,
        HyperlinkTooltip = inherited?.HyperlinkTooltip,
        Revision = tracked is null ? RevisionKind.None : RevisionKind.Inserted,
        RevisionAuthor = tracked?.Author,
        RevisionDateXml = tracked?.DateXml,
    };

    /// <summary>The paragraph that now holds <paramref name="paragraph"/>'s text (see <see cref="JoinInto"/>).</summary>
    private static Paragraph Current(Paragraph paragraph, Dictionary<Paragraph, Paragraph> joined)
    {
        while (joined.TryGetValue(paragraph, out var survivor))
            paragraph = survivor;
        return paragraph;
    }

    private static void Reformat(
        TextDocument document,
        IEnumerable<(Paragraph Paragraph, int From, int To)> ranges,
        FindFormat format,
        FindReplaceRevisionContext? tracked)
    {
        foreach (var (paragraph, from, to) in ranges)
        {
            if (format.HasCharacterFormatting && to > from)
            {
                RevisionEditPlanner.ApplyFormattingRange(
                    paragraph,
                    from,
                    to,
                    format.ApplyTo,
                    tracked is null ? null : document,
                    tracked?.Author,
                    tracked?.DateXml);
            }

            if (format.ParagraphStyleId is { } styleId)
                paragraph.StyleId = styleId;
        }
    }

    /// <summary>
    /// Joins <paramref name="head"/> onto the front of <paramref name="survivor"/> and removes it.
    /// The joined paragraph takes the head's style and formatting (it is the paragraph the text
    /// started in) and keeps the survivor's mark, section break included.
    /// </summary>
    /// <remarks>
    /// The head is folded into the survivor rather than the other way round on purpose. Matches are
    /// applied back to front, so in a long chain of joins the survivor is the paragraph that keeps
    /// growing; appending it to each new head would copy the whole accumulated tail every time.
    /// Prepending keeps every offset in the head valid, so earlier matches that still point at the
    /// head are simply redirected through <paramref name="joined"/>.
    /// </remarks>
    private static void JoinInto(
        IList container,
        Paragraph head,
        Paragraph survivor,
        Dictionary<Paragraph, Paragraph> joined, TableCell? ownerCell)
    {
        var shift = head.Runs.Count;
        survivor.Runs.InsertRange(0, head.Runs);
        for (var i = 0; i < survivor.BookmarkBoundaries.Count; i++)
        {
            var boundary = survivor.BookmarkBoundaries[i];
            survivor.BookmarkBoundaries[i] = boundary with { RunIndex = boundary.RunIndex + shift };
        }

        survivor.BookmarkBoundaries.InsertRange(0, head.BookmarkBoundaries);
        var names = head.BookmarkNames.Concat(survivor.BookmarkNames).Distinct(StringComparer.Ordinal).ToList();
        survivor.BookmarkNames.Clear();
        survivor.BookmarkNames.AddRange(names);
        survivor.Formatting = head.Formatting;
        survivor.StyleId = head.StyleId;
        survivor.PreservedNumbering = head.PreservedNumbering;

        RemoveParagraph(container, head, ownerCell);
        joined[head] = survivor;
    }
    /// <summary>
    /// Splits <paramref name="paragraph"/> at a PlainText offset and returns the new second half,
    /// inserted after it. Both halves share the style and formatting; the section break stays with
    /// the half that keeps the original paragraph mark.
    /// </summary>
    private static Paragraph Split(IList container, Paragraph paragraph, int offset, TableCell? ownerCell)
    {
        var index = container.IndexOf(paragraph);
        if (index < 0) throw new InvalidOperationException("The replacement paragraph lost its original container.");
        var split = StoryParagraphRunEditPlanner.PlanSplit(paragraph, offset);
        if (split is null) throw new InvalidOperationException("The replacement split has no exact atomic source boundary.");
        var head = split[0]; var tail = split[1];
        // Keep the head's canonical identity (earlier reverse-applied matches still reference it),
        // while using the shared structural planner's full metadata and bookmark partition.
        paragraph.Runs.Clear(); paragraph.Runs.AddRange(head.Runs);
        paragraph.BookmarkNames.Clear(); paragraph.BookmarkNames.AddRange(head.BookmarkNames);
        paragraph.BookmarkBoundaries.Clear(); paragraph.BookmarkBoundaries.AddRange(head.BookmarkBoundaries);
        paragraph.SectionBreak = head.SectionBreak;
        if (ownerCell is null) container.Insert(index + 1, tail);
        else if (!BodyTableCellOrder.TrySpliceParagraphs(ownerCell, index + 1, 0, [tail]))
            throw new InvalidOperationException("The replacement split would change an intervening child table.");
        return tail;
    }

    private static void RemoveParagraph(IList container, Paragraph paragraph, TableCell? ownerCell)
    {
        var index = container.IndexOf(paragraph);
        if (index < 0) throw new InvalidOperationException("The replacement paragraph lost its original container.");
        if (ownerCell is null) container.RemoveAt(index);
        else if (!BodyTableCellOrder.TrySpliceParagraphs(ownerCell, index, 1, []))
            throw new InvalidOperationException("The replacement join would change an intervening child table.");
    }
}

/// <summary>
/// The single undoable edit Replace All makes to the body: it swaps the document's block list for
/// one in which every block that had a match is an edited deep clone, and undo swaps back the list
/// that was there.
/// </summary>
/// <remarks>
/// The list to restore is captured when the command is APPLIED, not when it is planned. The plan is
/// made against one document state, but undo has to return whatever the document held immediately
/// before this command ran -- on a redo the body may have been re-read from the editing surface
/// into new block objects since. The planned originals are never mutated (edits are made on
/// clones), so restoring the captured list restores the document exactly.
/// </remarks>
public sealed class FindReplaceBodyReplaceAllCommand(
    IReadOnlyList<Block> after,
    int replacedCount,
    string label = "Replace All") : IDocumentCommand
{
    private List<Block>? _previous;

    public string Label => label;

    /// <summary>How many body matches the command replaces.</summary>
    public int ReplacedCount => replacedCount;

    /// <summary>Returns detached canonical clones for host preflight, without exposing command-owned blocks.</summary>
    public IReadOnlyList<Block> SnapshotPlannedBlocks()
    {
        var planned = TextDocument.CreateEmpty();
        planned.Blocks.Clear();
        planned.Blocks.AddRange(after);
        return Array.AsReadOnly(DocumentModelCloner.CloneBlocks(planned, RevisionClonePolicy.Preserve).ToArray());
    }

    public bool HasEffect(IDocumentCommandContext context) => replacedCount > 0;

    public void Apply(IDocumentCommandContext context)
    {
        _previous = [.. context.Document.Blocks];
        Set(context.Document, after);
    }

    public void Revert(IDocumentCommandContext context)
    {
        if (_previous is null)
            return;

        Set(context.Document, _previous);
        _previous = null;
    }

    private static void Set(TextDocument document, IReadOnlyList<Block> blocks)
    {
        document.Blocks.Clear();
        document.Blocks.AddRange(blocks);
    }
}
