using System.Globalization;

namespace FreeW.Core.Model;

/// <summary>
/// A detached, same-paragraph literal composition. Neither a source-owner witness nor a command:
/// even Accepted means only a sealed candidate, which a caller must independently admit and commit.
/// No live paragraph, document, view, provider or history authority is retained.
/// Single synchronous caller; virtual versions are not cross-thread synchronization.
/// </summary>
public sealed class StoryParagraphCompositionLedger
{
    /// <summary>Non-directional UTF-16 offsets in the current virtual paragraph, with origin zero.</summary>
    public readonly record struct TextRange(int Start, int Length);

    /// <summary>Explicit raw typing policy, resolved by the caller at the current virtual edit site.</summary>
    public sealed record TypingStyle(RunFormatting Formatting, string? StyleId = null,
        string? HyperlinkUrl = null, string? HyperlinkAnchor = null, string? HyperlinkTooltip = null);

    /// <summary>
    /// Immutable styled text with provenance. OriginalRunIndex is an ordinal in the frozen input,
    /// never a live edit address. OriginOffset survives slicing; inserted pieces identify their version.
    /// </summary>
    public sealed record Piece(string Text, RunFormatting Formatting, string? StyleId,
        string? HyperlinkUrl, string? HyperlinkAnchor, string? HyperlinkTooltip,
        bool FieldLocked, bool FieldCodeVisible, int? OriginalRunIndex, int OriginOffset, long? InsertedVersion);

    public enum Phase { Active, Accepted, Canceled }
    /// <summary>Request ranges can be grapheme-bound or scalar-bound. Exact scalar replacement
    /// is independent of the selected range advertised after the edit.</summary>
    public enum RangeBoundaryPolicy { Grapheme, UnicodeScalar }
    /// <summary>The native opt-in validates scalar requests, then projects selected ranges to
    /// composed boundaries in the WHOLE resulting storage. It never expands replacement or mark.
    /// The default detached-ledger selection contract remains unchanged.</summary>
    public enum SelectionPolicy { Preserve, NativeComposedCharacters }
    /// <summary>Keep the original measured unmarked subset as the default. The native consumer
    /// explicitly opts into the separately measured active-mark/current-storage transitions.</summary>
    public enum ExplicitInsertPolicy { MeasuredUnmarked, MeasuredWithActiveMark }
    public enum OperationStatus { Updated, Accepted, Canceled, NoChange, Refused, Stale }
    public enum RefusalReason { InvalidRange, InvalidText, InvalidTypingStyle, UnsupportedTransition, Completed, VersionExhausted }

    /// <summary>Immutable value projection. ToParagraph always creates caller-owned mutable data.</summary>
    public sealed class Snapshot
    {
        internal Snapshot(long version, Phase phase, IEnumerable<Piece> pieces, TextRange selection,
            TextRange? mark, int? editEnd, ParagraphFormatting paragraphFormatting,
            string? paragraphStyleId, RunFormatting? markFormatting)
        {
            Version = version; State = phase; Pieces = Array.AsReadOnly(pieces.ToArray());
            Text = string.Concat(Pieces.Select(piece => piece.Text)); Selection = selection;
            Mark = mark; LastEditEnd = editEnd; ParagraphStyleId = paragraphStyleId;
            ParagraphFormatting = Freeze(paragraphFormatting); MarkFormatting = markFormatting;
        }

        public long Version { get; }
        public Phase State { get; }
        public string Text { get; }
        public IReadOnlyList<Piece> Pieces { get; }
        public TextRange Selection { get; }
        public TextRange? Mark { get; }
        public int? LastEditEnd { get; }
        public ParagraphFormatting ParagraphFormatting { get; }
        public string? ParagraphStyleId { get; }
        public RunFormatting? MarkFormatting { get; }

        public Paragraph ToParagraph()
        {
            var paragraph = new Paragraph
            {
                StyleId = ParagraphStyleId, MarkFormatting = MarkFormatting,
                Formatting = ParagraphFormatting with { TabStops = ParagraphFormatting.TabStops.ToArray() },
            };
            foreach (var piece in Pieces)
                paragraph.Runs.Add(new Run(piece.Text, piece.Formatting)
                {
                    StyleId = piece.StyleId, HyperlinkUrl = piece.HyperlinkUrl,
                    HyperlinkAnchor = piece.HyperlinkAnchor, HyperlinkTooltip = piece.HyperlinkTooltip,
                    FieldLocked = piece.FieldLocked, FieldCodeVisible = piece.FieldCodeVisible,
                });
            return paragraph;
        }
    }

    public sealed record Result(OperationStatus Status, Snapshot State, RefusalReason? Refusal = null);

    private readonly Snapshot _original;
    private Snapshot _current;
    private readonly RangeBoundaryPolicy _boundaryPolicy;
    private readonly ExplicitInsertPolicy _insertPolicy;
    private readonly SelectionPolicy _selectionPolicy;
    private StoryParagraphCompositionLedger(Snapshot original, RangeBoundaryPolicy boundaryPolicy,
        ExplicitInsertPolicy insertPolicy, SelectionPolicy selectionPolicy)
    { _original = _current = original; _boundaryPolicy = boundaryPolicy; _insertPolicy = insertPolicy; _selectionPolicy = selectionPolicy; }
    public Snapshot Current => _current;

    /// <summary>
    /// Captures only detached literal data. Fields, resources, annotations/bookmarks, revisions and
    /// structural/owned paragraph payloads need separate edit/cleanup policy and are not admitted here.
    /// A null result is unsupported input or an unsafe initial UTF-16/grapheme selection.
    /// </summary>
    public static StoryParagraphCompositionLedger? Create(Paragraph source, TextRange selection,
        RangeBoundaryPolicy boundaryPolicy = RangeBoundaryPolicy.Grapheme,
        ExplicitInsertPolicy insertPolicy = ExplicitInsertPolicy.MeasuredUnmarked,
        SelectionPolicy selectionPolicy = SelectionPolicy.Preserve)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!Enum.IsDefined(boundaryPolicy) || !Enum.IsDefined(insertPolicy) || !Enum.IsDefined(selectionPolicy) || !Supported(source) || !RangeFits(source.PlainText, selection, boundaryPolicy)) return null;
        var pieces = source.Runs.Select((run, index) => new Piece(run.Text, run.Formatting, run.StyleId,
            run.HyperlinkUrl, run.HyperlinkAnchor, run.HyperlinkTooltip, run.FieldLocked, run.FieldCodeVisible,
            index, 0, null)).ToArray();
        return new(new Snapshot(0, Phase.Active, pieces, selection, null, null,
            source.Formatting, source.StyleId, source.MarkFormatting), boundaryPolicy, insertPolicy, selectionPolicy);
    }

    public Result SetMarked(long expectedVersion, string text, TextRange selectedInNewMark,
        TypingStyle style, TextRange? replacement = null)
    {
        if (CheckActive(expectedVersion) is { } refused) return refused;
        if (!Literal(text)) return Refuse(RefusalReason.InvalidText);
        if (!RangeFits(text, selectedInNewMark)) return Refuse(RefusalReason.InvalidRange);
        if (style?.Formatting is null) return Refuse(RefusalReason.InvalidTypingStyle);
        var range = replacement ?? _current.Mark ?? _current.Selection;
        if (!RangeFits(_current.Text, range)) return Refuse(RefusalReason.InvalidRange);
        var pieces = Replace(range, text, style);
        if (pieces is null) return Refuse(RefusalReason.InvalidRange);
        var mark = new TextRange(range.Start, text.Length);
        var selection = new TextRange(range.Start + selectedInNewMark.Start, selectedInNewMark.Length);
        return Publish(Phase.Active, pieces, selection, mark, range.Start + text.Length, OperationStatus.Updated);
    }

    /// <summary>
    /// Seals a detached result. Explicit unmarked insert-selection transforms cover the measured
    /// disjoint-before/after, exact-selection and partial-left-overlap cases only. Touching endpoints,
    /// zero-length explicit ranges and other unmeasured overlaps are refused by that default policy.
    /// The optional active-mark policy adds its separately measured current-storage vectors.
    /// </summary>
    public Result InsertFinal(long expectedVersion, string text, TypingStyle style, TextRange? replacement = null)
    {
        if (CheckActive(expectedVersion) is { } refused) return refused;
        if (!Literal(text)) return Refuse(RefusalReason.InvalidText);
        if (style?.Formatting is null) return Refuse(RefusalReason.InvalidTypingStyle);
        var range = replacement ?? _current.Mark ?? _current.Selection;
        if (!RangeFits(_current.Text, range)) return Refuse(RefusalReason.InvalidRange);
        var pieces = Replace(range, text, style);
        if (pieces is null) return Refuse(RefusalReason.InvalidRange);
        var selection = new TextRange(range.Start + text.Length, 0);
        if (replacement is not null)
        {
            var supported = _current.Mark is { } mark
                ? _insertPolicy == ExplicitInsertPolicy.MeasuredWithActiveMark && TryRebaseMarkedSelection(mark, range, text.Length, out selection)
                : TryRebaseSelection(range, text.Length, out selection);
            if (!supported) return Refuse(RefusalReason.UnsupportedTransition);
        }
        return Publish(Phase.Accepted, pieces, selection, null, range.Start + text.Length, OperationStatus.Accepted);
    }

    /// <summary>Accepts the entire virtual state; repeated accept is a no-op, never a second commit.</summary>
    public Result Accept(long expectedVersion)
    {
        if (expectedVersion != _current.Version) return new(OperationStatus.Stale, _current);
        if (_current.State == Phase.Accepted) return new(OperationStatus.NoChange, _current);
        if (CheckActive(expectedVersion) is { } refused) return refused;
        if (_current.Mark is not { } mark) return new(OperationStatus.NoChange, _current);
        return Publish(Phase.Accepted, _current.Pieces, new(mark.Start + mark.Length, 0), null,
            _current.LastEditEnd, OperationStatus.Accepted);
    }

    /// <summary>Discards all virtual edits, including pieces left behind when the mark moved.</summary>
    public Result Cancel(long expectedVersion)
    {
        if (expectedVersion != _current.Version) return new(OperationStatus.Stale, _current);
        if (_current.State == Phase.Canceled) return new(OperationStatus.NoChange, _current);
        if (CheckActive(expectedVersion) is { } refused) return refused;
        return Publish(Phase.Canceled, _original.Pieces, _original.Selection, null, null, OperationStatus.Canceled);
    }

    private Result? CheckActive(long expectedVersion)
    {
        if (expectedVersion != _current.Version) return new(OperationStatus.Stale, _current);
        if (_current.State != Phase.Active) return Refuse(RefusalReason.Completed);
        return _current.Version == long.MaxValue ? Refuse(RefusalReason.VersionExhausted) : null;
    }

    private Result Refuse(RefusalReason reason) => new(OperationStatus.Refused, _current, reason);

    private Result Publish(Phase phase, IEnumerable<Piece> pieces, TextRange selection, TextRange? mark,
        int? editEnd, OperationStatus status)
    {
        var materialized = pieces as Piece[] ?? pieces.ToArray();
        if (_selectionPolicy == SelectionPolicy.NativeComposedCharacters && phase != Phase.Canceled)
            selection = NormalizeNativeSelection(string.Concat(materialized.Select(piece => piece.Text)), selection);
        var candidate = new Snapshot(_current.Version + 1, phase, materialized, selection, mark, editEnd,
            _original.ParagraphFormatting, _original.ParagraphStyleId, _original.MarkFormatting);
        if (!RangeFits(candidate.Text, selection) || mark is { } marked && !RangeFits(candidate.Text, marked))
            return Refuse(RefusalReason.InvalidRange);
        _current = candidate;
        return new(status, candidate);
    }

    private Piece[]? Replace(TextRange range, string text, TypingStyle style)
    {
        if ((long)_current.Text.Length - range.Length + text.Length > int.MaxValue) return null;
        var pieces = Slice(_current.Pieces, 0, range.Start);
        if (text.Length > 0) pieces.Add(Inserted(text, style));
        pieces.AddRange(Slice(_current.Pieces, range.Start + range.Length,
            _current.Text.Length - range.Start - range.Length));
        if (pieces.Count == 0) pieces.Add(Inserted(string.Empty, style));
        return pieces.ToArray();
    }

    private Piece Inserted(string text, TypingStyle style) => new(text, style.Formatting, style.StyleId,
        style.HyperlinkUrl, style.HyperlinkAnchor, style.HyperlinkTooltip, false, false, null, 0, _current.Version + 1);

    private static List<Piece> Slice(IReadOnlyList<Piece> pieces, int start, int length)
    {
        var result = new List<Piece>();
        var position = 0;
        foreach (var piece in pieces)
        {
            var from = Math.Max(start, position);
            var to = Math.Min(start + length, position + piece.Text.Length);
            if (from < to) result.Add(piece with
            { Text = piece.Text[(from - position)..(to - position)], OriginOffset = piece.OriginOffset + from - position });
            position += piece.Text.Length;
        }
        return result;
    }

    private bool TryRebaseMarkedSelection(TextRange mark, TextRange range, int insertedLength, out TextRange selection)
    {
        selection = _current.Selection;
        // Native NSTextView observations, source2fbf / raw c9e5643e...: explicit replacement is
        // CURRENT storage, not implicitly the old mark. Surviving draft becomes committed text.
        if (range == mark) selection = new(range.Start + insertedLength, 0);
        else if (range.Start + range.Length <= selection.Start)
            selection = selection with { Start = selection.Start + insertedLength - range.Length };
        else if (range.Start >= selection.Start + selection.Length
            && !(selection.Length == 0 && range.Start == selection.Start)) { }
        else selection = new(range.Start + insertedLength, 0);
        // raw bb2878e5/b3c35623: partial overlap/interior insertion collapses to inserted end;
        // start-touch rebases, end-touch preserves, and a collapsed caret at edit start advances.
        // Output selection is normalized separately AFTER the exact scalar replacement.
        return true;
    }

    private static TextRange NormalizeNativeSelection(string text, TextRange selection)
    {
        // NSTextView reference12+edge8: normalize against complete resulting storage, so a
        // leading combining scalar can select a prefix outside the mark. Surrogate-half requests
        // have already been rejected; this is a projection of valid requests, not an admission gate.
        var boundaries = StringInfo.ParseCombiningCharacters(text);
        int Floor(int offset)
        {
            if (offset == text.Length) return offset;
            var found = Array.BinarySearch(boundaries, offset);
            return found >= 0 ? offset : ~found > 0 ? boundaries[~found - 1] : 0;
        }
        int Ceiling(int offset)
        {
            if (offset == text.Length) return offset;
            var found = Array.BinarySearch(boundaries, offset);
            return found >= 0 ? offset : ~found < boundaries.Length ? boundaries[~found] : text.Length;
        }
        var start = Floor(selection.Start);
        return new(start, selection.Length == 0 ? 0 : Ceiling(selection.Start + selection.Length) - start);
    }

    private bool TryRebaseSelection(TextRange range, int insertedLength, out TextRange selection)
    {
        selection = _current.Selection;
        if (range.Length == 0) return false;
        var end = range.Start + range.Length;
        var selectedEnd = selection.Start + selection.Length;
        if (range == selection || range.Start < selection.Start && end > selection.Start && end < selectedEnd)
            selection = new(range.Start + insertedLength, 0);
        else if (end < selection.Start)
            selection = selection with { Start = selection.Start + (insertedLength - range.Length) };
        else if (range.Start <= selectedEnd) return false;
        return true;
    }

    private bool RangeFits(string text, TextRange range) => RangeFits(text, range, _boundaryPolicy);
    private static bool RangeFits(string text, TextRange range, RangeBoundaryPolicy policy) => range.Start >= 0 && range.Length >= 0
        && range.Start <= text.Length && range.Length <= text.Length - range.Start
        && Boundary(text, range.Start, policy) && Boundary(text, range.Start + range.Length, policy);

    private static bool Boundary(string text, int offset, RangeBoundaryPolicy policy) => offset == 0 || offset == text.Length
        || (policy == RangeBoundaryPolicy.UnicodeScalar
            ? !(char.IsHighSurrogate(text[offset - 1]) && char.IsLowSurrogate(text[offset]))
            : Array.BinarySearch(StringInfo.ParseCombiningCharacters(text), offset) >= 0);

    private static bool Literal(string text)
    {
        if (text is null) return false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (char.IsControl(character) && character != '\t') return false;
            if (char.IsHighSurrogate(character))
            { if (++index >= text.Length || !char.IsLowSurrogate(text[index])) return false; }
            else if (char.IsLowSurrogate(character)) return false;
        }
        return true;
    }

    private static ParagraphFormatting Freeze(ParagraphFormatting formatting) =>
        formatting with { TabStops = Array.AsReadOnly(formatting.TabStops.ToArray()) };

    private static bool Supported(Paragraph source) => source.BlockContentControl is null && source.BlockCustomXml is null
        && source.SpanningFieldStart is null && source.SpanningFieldOwner is null && !source.EndsSpanningField
        && source.SectionBreak is null && source.DropCap is null && source.Frame is null
        && source.FrameHorizontalAlignment is null && source.LegacyTextBoxFrame is null && source.PreservedNumbering is null
        && source.BookmarkBoundaries.Count == 0 && source.BookmarkNames.Count == 0
        && source.ParagraphFormatRevision is null && source.MarkRevision == RevisionKind.None
        && source.MarkRevisionAuthor is null && source.MarkRevisionDateXml is null
        && (source.Runs.Count <= 1 || source.Runs.All(run => run.Text.Length > 0))
        && source.Runs.All(run => !StoryParagraphRunEditPlanner.IsAtomic(run) && run.Control is null
            && run.CommentId is null && run.Revision == RevisionKind.None && run.FormatRevision is null
            && run.NestedRevision is null && run.RevisionAuthor is null && run.RevisionDateXml is null
            && run.MoveRevisionId is null && Literal(run.Text));
}
