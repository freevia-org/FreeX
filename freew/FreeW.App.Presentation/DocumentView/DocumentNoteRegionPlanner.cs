using FreeW.Core.Model;
using System.Globalization;
using System.Text;

namespace FreeW.App.Presentation.DocumentView;

public enum DocumentNoteRegionKind
{
    Footnotes,
    Endnotes
}

public sealed record DocumentNoteRegionRow(
    int NoteId,
    int SequenceIndex,
    string Label,
    string Text,
    double EstimatedHeightDip)
{
    /// <summary>
    /// The note paragraph's own text layout. Notes of one page need not share a style (a document can mix
    /// "footnote text" and a custom note style, each with its own size, line pitch and indent), so each row
    /// carries its own; a zero/NaN value means "the region's".
    /// </summary>
    public NoteRowLayout Layout { get; init; } = NoteRowLayout.Unspecified;
    public IReadOnlyList<(int Start, int End)> AtomicRubyRanges { get; init; } = [];
}

/// <summary>One note paragraph's resolved text layout (sizes in points, distances in device-independent pixels).</summary>
public readonly record struct NoteRowLayout(
    double FontSizePt,
    string? FontFamily,
    double LineHeightDip,
    double CharWidthDip,
    double GapAfterDip,
    double ExactLineHeightDip,
    double IndentDip,
    double HangingDip,
    bool Justified)
{
    public double RightIndentDip { get; init; }
    public static NoteRowLayout Unspecified { get; } = new(0, null, 0, 0, double.NaN, 0, 0, 0, false);

    public bool IsSpecified => FontSizePt > 0;
}

public sealed record DocumentNoteRegionPlan(
    DocumentNoteRegionKind Kind,
    int PageNumber,
    bool IsSyntheticPage,
    string? Heading,
    double SeparatorXOffsetDip,
    double SeparatorWidthDip,
    double TextFontSizePt,
    double LabelFontSizePt,
    double EstimatedHeightDip,
    IReadOnlyList<DocumentNoteRegionRow> Rows)
{
    public bool HasContent => Rows.Count > 0;

    /// <summary>The note text font when the document's footnote style names one; null for the host default.</summary>
    public string? TextFontFamily { get; init; }

    /// <summary>
    /// Height of the separator line box above the notes (Word's separator is a paragraph in the document's
    /// Normal font). Renderers draw the rule inside this band.
    /// </summary>
    public double SeparatorHeightDip { get; init; } = DocumentNoteRegionPlanner.DefaultSeparatorHeightDip;

    /// <summary>Vertical gap after each note row (the footnote paragraph's space after).</summary>
    public double RowGapDip { get; init; } = DocumentNoteRegionPlanner.DefaultRowGapDip;

    /// <summary>
    /// The note paragraph's exact line pitch when its style fixes one (Word's "Exactly" spacing); zero when
    /// the lines take the font's natural pitch. Renderers must draw the lines at this pitch so the drawn
    /// band matches the height the pagination reserved for it.
    /// </summary>
    public double ExactLineHeightDip { get; init; }

    /// <summary>Left indent of the note paragraph's text column (where wrapped lines start).</summary>
    public double TextIndentDip { get; init; }
    public double RightIndentDip { get; init; }

    /// <summary>
    /// How far the first line's reference mark hangs left of <see cref="TextIndentDip"/>; the note text starts
    /// at the indent (Word's number + tab hanging layout). Zero for a flush paragraph.
    /// </summary>
    public double HangingDip { get; init; }

    /// <summary>The note paragraph is justified.</summary>
    public bool Justified { get; init; }
}

/// <summary>Whether a footnote fragment begins a region, continues an earlier page, or needs no rule.</summary>
public enum DocumentFootnoteSeparatorKind
{
    None,
    Initial,
    Continuation
}

/// <summary>A page-bounded part of one logical footnote. Only its first fragment repeats the marker label.</summary>
public sealed record DocumentFootnoteContinuationFragment(
    int NoteId,
    int SequenceIndex,
    string? Label,
    string Text,
    bool StartsNote,
    bool EndsNote,
    double EstimatedHeightDip)
{
    /// <summary>Offset in the note's visible text, with paragraph breaks normalized to LF.</summary>
    public int SourceOffset { get; init; }

    /// <summary>The single source separator consumed at a page boundary, if any.</summary>
    public string BoundarySeparator { get; init; } = string.Empty;

    public NoteTableRowSlice? TableSlice { get; init; }

    /// <summary>The layout of the note this fragment belongs to (unspecified: the region's).</summary>
    public NoteRowLayout Layout { get; init; } = NoteRowLayout.Unspecified;
}

/// <summary>Footnote fragments assigned to one physical page before the following body content is laid out.</summary>
public sealed record DocumentFootnoteContinuationPagePlan(
    int PageNumber,
    DocumentFootnoteSeparatorKind SeparatorKind,
    double AvailableHeightDip,
    double EstimatedHeightDip,
    IReadOnlyList<DocumentFootnoteContinuationFragment> Fragments)
{
    public bool HasContent => Fragments.Count > 0;
}

/// <summary>
/// A fragment-aware footnote continuation plan. Hosts use this to insert continuation pages ahead of later
/// body content rather than clipping a tall note or reserving its entire height on every page.
/// </summary>
public sealed record DocumentFootnoteContinuationPlan(
    IReadOnlyList<DocumentFootnoteContinuationPagePlan> Pages)
{
    public bool HasContinuation => Pages.Count > 1;
}

/// <summary>
/// One physical page after long-footnote continuation pages are inserted into the body-page sequence.
/// A body page can carry the initial footnote fragment; continuation-only pages have no body-page index.
/// </summary>
public sealed record DocumentFootnotePhysicalPage(
    int PhysicalPageIndex,
    int? LogicalBodyPageIndex,
    DocumentFootnoteContinuationPagePlan? FootnotePage)
{
    public bool IsContinuationOnly => LogicalBodyPageIndex is null;
}

/// <summary>Maps logical body pages to the physical sequence displayed and exported by a host.</summary>
public sealed record DocumentFootnotePhysicalPagePlan(
    int BodyPageCount,
    IReadOnlyList<DocumentFootnotePhysicalPage> Pages)
{
    public static DocumentFootnotePhysicalPagePlan Empty { get; } = new(0, []);

    public int PhysicalPageCount => Pages.Count;

    public int PhysicalPageForBodyPage(int logicalBodyPageIndex)
    {
        var page = Pages.FirstOrDefault(candidate => candidate.LogicalBodyPageIndex == logicalBodyPageIndex);
        return page?.PhysicalPageIndex ?? Math.Clamp(logicalBodyPageIndex, 0, Math.Max(0, PhysicalPageCount - 1));
    }
}

public static class DocumentNoteRegionPlanner
{
    public const double NoteTextFontSizePt = 9.0;
    public const double LabelScale = 0.75;
    // Word's default footnote separator is two inches at the 96-DPI document surface.
    public const double FootnoteSeparatorWidthDip = 192.0;
    public const double RowHorizontalGapDip = 6.0;

    private const double PxPerPoint = 96.0 / 72.0;
    private const double NoteAverageCharacterWidthDip = 6.0;

    public static DocumentNoteRegionPlan BuildFootnoteRegion(
        TextDocument document,
        IReadOnlyList<int> footnoteIds,
        int pageNumber,
        double contentWidthDip,
        Func<NoteRowLayout, string, double>? measureText = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(footnoteIds);

        var metrics = ResolveFootnoteTextMetrics(document, footnoteIds);
        var rows = BuildRows(document, footnoteIds, isFootnote: true, contentWidthDip, metrics, measureText: measureText);
        var height = EstimateRegionHeight(
            rows,
            hasHeading: false,
            hasSeparator: rows.Count > 0,
            metrics);
        return new DocumentNoteRegionPlan(
            DocumentNoteRegionKind.Footnotes,
            Math.Max(1, pageNumber),
            IsSyntheticPage: false,
            Heading: null,
            SeparatorXOffsetDip: 0,
            SeparatorWidthDip: Math.Min(FootnoteSeparatorWidthDip, Math.Max(0, contentWidthDip)),
            TextFontSizePt: metrics.FontSizePt,
            LabelFontSizePt: metrics.FontSizePt * LabelScale,
            EstimatedHeightDip: height,
            Rows: rows)
        {
            TextFontFamily = metrics.FontFamily,
            SeparatorHeightDip = metrics.SeparatorHeightDip,
            RowGapDip = metrics.RowGapDip,
            ExactLineHeightDip = metrics.ExactLineDip,
            TextIndentDip = metrics.IndentLeftDip,
            RightIndentDip = metrics.IndentRightDip,
            HangingDip = metrics.HangingDip,
            Justified = metrics.Justified,
        };
    }

    /// <summary>
    /// Lays out the footnote bands of consecutive body pages. Each page has the band height its
    /// pagination reserved and the notes referenced on it; what does not fit in a band continues at the
    /// top of the next page's band (after a continuation separator), word by word, ahead of that page's
    /// own notes. Returns one fragment page per input page, using the same metrics as
    /// <see cref="BuildFootnoteRegion"/>.
    /// </summary>
    public static IReadOnlyList<DocumentFootnoteContinuationPagePlan> BuildSequentialFootnoteBands(
        TextDocument document,
        IReadOnlyList<(IReadOnlyList<int> FootnoteIds, double BandHeightDip, int PageNumber)> pages,
        double contentWidthDip,
        Func<NoteRowLayout, string, double>? measureText = null)
    {
        ArgumentNullException.ThrowIfNull(pages);
        return BuildSequentialFootnoteBands(document, pages.Select(page =>
            (page.FootnoteIds, page.BandHeightDip, page.PageNumber, ContentWidthDip: contentWidthDip)).ToArray(), measureText);
    }

    /// <summary>Composes bands using each physical page's content width, including across section changes.</summary>
    public static IReadOnlyList<DocumentFootnoteContinuationPagePlan> BuildSequentialFootnoteBands(
        TextDocument document,
        IReadOnlyList<(IReadOnlyList<int> FootnoteIds, double BandHeightDip, int PageNumber, double ContentWidthDip)> pages,
        Func<NoteRowLayout, string, double>? measureText = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(pages);

        var result = new List<DocumentFootnoteContinuationPagePlan>(pages.Count);
        var carried = new List<FootnoteFragmentState>();
        foreach (var (ids, bandHeightDip, pageNumber, contentWidthDip) in pages)
        {
            var metrics = ResolveFootnoteTextMetrics(document, ids.Count > 0 ? ids : carried.Select(s => s.Row.NoteId).ToList());
            var queue = carried
                .Concat(BuildRows(document, ids, isFootnote: true, contentWidthDip, metrics, measureText: measureText)
                    .Select(row => new FootnoteFragmentState(row)))
                .ToList();
            if (queue.Count == 0)
            {
                result.Add(new DocumentFootnoteContinuationPagePlan(pageNumber, DocumentFootnoteSeparatorKind.None, 0, 0, []));
                continue;
            }

            var separator = carried.Count > 0
                ? DocumentFootnoteSeparatorKind.Continuation
                : DocumentFootnoteSeparatorKind.Initial;
            // A page with nothing reserved still shows the first line of each note it references.
            var available = Math.Max(
                bandHeightDip,
                metrics.SeparatorHeightDip + MetricsOf(queue[0].Row.Layout, metrics).LineHeightDip);
            var remaining = available - metrics.SeparatorHeightDip;
            var fragments = new List<DocumentFootnoteContinuationFragment>();
            var index = 0;
            while (index < queue.Count
                && remaining >= MetricsOf(queue[index].Row.Layout, metrics).LineHeightDip - 0.5)
            {
                var state = queue[index];
                // Each note wraps and stacks by its own paragraph's metrics (notes of one page can differ).
                var noteMetrics = MetricsOf(state.Row.Layout, metrics);
                var maxLines = Math.Max(1, (int)Math.Floor((remaining + 0.5) / noteMetrics.LineHeightDip));
                var (text, offset, lines, endsNote, separatorAfter) = state.Take(
                    maxLines, contentWidthDip - noteMetrics.IndentLeftDip - noteMetrics.IndentRightDip, noteMetrics, measureText);
                var height = lines * noteMetrics.LineHeightDip;
                fragments.Add(new DocumentFootnoteContinuationFragment(
                    state.Row.NoteId,
                    state.Row.SequenceIndex,
                    state.StartsNote ? state.Row.Label : null,
                    text,
                    state.StartsNote,
                    endsNote,
                    height)
                {
                    Layout = state.Row.Layout,
                    SourceOffset = offset,
                    BoundarySeparator = separatorAfter,
                });
                state.StartsNote = false;
                remaining -= height + (endsNote ? noteMetrics.RowGapDip : 0);
                if (!endsNote)
                    break;
                index++;
            }

            carried = queue.Skip(index).Where(state => !state.Finished || state.StartsNote).ToList();
            result.Add(new DocumentFootnoteContinuationPagePlan(
                pageNumber,
                separator,
                available,
                Math.Ceiling(available - remaining),
                fragments));
        }

        return result;
    }

    public const double DefaultSeparatorHeightDip = 8.0;
    public const double DefaultRowGapDip = 2.0;
    private const double DefaultLineHeightRatio = 1.25;

    /// <summary>
    /// The text metrics a page's footnote band is laid out with. Word sets footnotes in the "footnote text"
    /// paragraph style (10pt single-spaced in its template) below a separator paragraph in the Normal font.
    /// When the notes resolve an explicit font size through their style chain, the band uses that size, its
    /// font's natural single line and the paragraph's own space after; otherwise the historical 9pt
    /// estimate stays in force.
    /// </summary>
    private readonly record struct NoteTextMetrics(
        double FontSizePt,
        string? FontFamily,
        double LineHeightDip,
        double CharWidthDip,
        double RowGapDip,
        double SeparatorHeightDip,
        double ExactLineDip = 0,
        double IndentLeftDip = 0,
        double HangingDip = 0,
        bool Justified = false,
        double IndentRightDip = 0)
    {
        public static NoteTextMetrics Default { get; } = new(
            NoteTextFontSizePt,
            null,
            NoteTextFontSizePt * PxPerPoint * DefaultLineHeightRatio,
            NoteAverageCharacterWidthDip,
            DefaultRowGapDip,
            DefaultSeparatorHeightDip);
    }

    private static NoteRowLayout LayoutOf(NoteTextMetrics metrics) => new(
        metrics.FontSizePt,
        metrics.FontFamily,
        metrics.LineHeightDip,
        metrics.CharWidthDip,
        metrics.RowGapDip,
        metrics.ExactLineDip,
        metrics.IndentLeftDip,
        metrics.HangingDip,
        metrics.Justified) { RightIndentDip = metrics.IndentRightDip };

    /// <summary>The metrics a row was laid out with: its own when it carries them, else the region's.</summary>
    private static NoteTextMetrics MetricsOf(NoteRowLayout layout, NoteTextMetrics fallback) =>
        !layout.IsSpecified
            ? fallback
            : new NoteTextMetrics(
                layout.FontSizePt,
                layout.FontFamily,
                layout.LineHeightDip,
                layout.CharWidthDip,
                double.IsNaN(layout.GapAfterDip) ? fallback.RowGapDip : layout.GapAfterDip,
                fallback.SeparatorHeightDip,
                layout.ExactLineHeightDip,
                layout.IndentDip,
                layout.HangingDip,
                layout.Justified,
                layout.RightIndentDip);

    private static NoteTextMetrics ResolveFootnoteTextMetrics(TextDocument document, IReadOnlyList<int> footnoteIds)
    {
        foreach (var id in footnoteIds)
        {
            var metrics = ResolveSingleNoteMetrics(document, id, isFootnote: true);
            if (metrics is { } resolved)
                return resolved;
        }

        return NoteTextMetrics.Default;
    }

    /// <summary>The metrics of one footnote (its first paragraph with text); null when it has none to read.</summary>
    private static NoteTextMetrics ResolveEndnoteTextMetrics(TextDocument document, IReadOnlyList<int> endnoteIds)
    {
        foreach (var id in endnoteIds)
        {
            if (ResolveSingleNoteMetrics(document, id, isFootnote: false) is { } metrics)
                return metrics;
        }
        return NoteTextMetrics.Default;
    }

    /// <summary>The metrics of one note's first text paragraph, or null when it has none.</summary>
    private static NoteTextMetrics? ResolveSingleNoteMetrics(TextDocument document, int id, bool isFootnote)
    {
        {
            IReadOnlyList<Paragraph> content;
            if (isFootnote)
            {
                if (!document.Footnotes.TryGetValue(id, out var footnote))
                    return null;
                content = footnote.Content;
            }
            else
            {
                if (!document.Endnotes.TryGetValue(id, out var endnote))
                    return null;
                content = endnote.Content;
            }
            foreach (var paragraph in content)
            {
                var textRun = paragraph.Runs
                    .Where(run => run.FootnoteId is null && run.EndnoteId is null && !string.IsNullOrWhiteSpace(run.Text))
                    .OrderByDescending(run => run.Text.Length)
                    .FirstOrDefault();
                if (textRun is null)
                    continue;

                // Only an authored note size (direct or through the note's style chain) replaces the
                // estimate; the document-wide default body size is not the footnote size.
                var run = DocumentRunFormattingResolver.Resolve(document, paragraph, textRun);
                var authoredSize = run.FontSizePt is > 0
                    && DocumentRunFormattingResolver.HasAuthoredFontSize(document, paragraph, textRun);
                var sizePt = authoredSize ? run.FontSizePt!.Value : NoteTextFontSizePt;
                var fontFamily = authoredSize ? run.FontFamily : null;

                var paragraphFormatting = DocumentParagraphFormattingResolver.Resolve(document, paragraph);
                var multiple = paragraphFormatting.LineRule == LineSpacingRule.Multiple
                    && paragraphFormatting.LineSpacingIsSet
                    && paragraphFormatting.LineSpacing > 0
                        ? paragraphFormatting.LineSpacing
                        : 1.0;
                var exactLine = paragraphFormatting.LineRule == LineSpacingRule.Exact
                    && paragraphFormatting.LineHeightPt > 0;
                var indentLeftDip = Math.Max(0, paragraphFormatting.IndentLeftPt) * PxPerPoint;
                var hangingDip = paragraphFormatting.FirstLineIndentPt < 0
                    ? Math.Min(indentLeftDip, -paragraphFormatting.FirstLineIndentPt * PxPerPoint)
                    : 0;
                var lineHeightDip = exactLine
                    ? paragraphFormatting.LineHeightPt * PxPerPoint
                    : sizePt * PxPerPoint * NaturalLineRatio(fontFamily) * multiple;
                var rowGapDip = paragraphFormatting.SpaceAfterIsSet
                    ? Math.Max(0, paragraphFormatting.SpaceAfterPt) * PxPerPoint
                    : DefaultRowGapDip;

                // Word's separator is its own paragraph in the Normal style's font.
                var normal = DocumentRunFormattingResolver.Resolve(document, new Paragraph(), RunFormatting.Default);
                var separatorSizePt = normal.FontSizePt is > 0 and var normalSize ? normalSize : sizePt;
                var separatorHeightDip = authoredSize
                    ? separatorSizePt * PxPerPoint * NaturalLineRatio(normal.FontFamily)
                    : DefaultSeparatorHeightDip;

                return new NoteTextMetrics(
                    sizePt,
                    fontFamily,
                    lineHeightDip,
                    authoredSize ? sizePt * PxPerPoint * AverageCharacterEm(fontFamily) : NoteAverageCharacterWidthDip,
                    rowGapDip,
                    separatorHeightDip,
                    exactLine ? lineHeightDip : 0,
                    indentLeftDip,
                    hangingDip,
                    paragraphFormatting.Alignment == TextAlignment.Justify,
                    paragraphFormatting.IndentRightPt * PxPerPoint);
            }
        }

        return null;
    }

    /// <summary>
    /// A font's single line (ascent + descent + gap) as a multiple of its size, for the common Office
    /// faces; other faces use the historical 1.25 estimate.
    /// </summary>
    private static double NaturalLineRatio(string? fontFamily) => fontFamily?.Trim().ToUpperInvariant() switch
    {
        "TIMES NEW ROMAN" or "ARIAL" or "COURIER NEW" or "TAHOMA" or "VERDANA" or "GEORGIA" => 1.15,
        "CALIBRI" or "CALIBRI LIGHT" => 1.22,
        "CAMBRIA" => 1.17,
        "SEGOE UI" => 1.33,
        _ => DefaultLineHeightRatio,
    };

    /// <summary>
    /// Splits the supplied footnotes into physical-page fragments using the same width and line-height estimate
    /// as the ordinary note region. The first page has its own available note band; following pages use the
    /// continuation band. Prefer whitespace boundaries; oversized unbroken text is split without
    /// splitting surrogate pairs. Fragment offsets refer to the original LF-normalized note text.
    /// </summary>
    public static DocumentFootnoteContinuationPlan BuildFootnoteContinuation(
        TextDocument document,
        IReadOnlyList<int> footnoteIds,
        int firstPageNumber,
        double contentWidthDip,
        double firstAvailableHeightDip,
        double continuationAvailableHeightDip,
        bool atomicEquations = false,
        Func<NoteRowLayout, string, double>? measureText = null,
        Func<DocumentFootnoteContinuationFragment, double>? measureFragment = null,
        Func<Run, bool>? includeRun = null,
        Func<Run, string>? displayText = null,
        double interNoteSpacingDip = 0,
        bool preserveTables = false,
        bool isFootnote = true,
        Func<int, double>? spacingAfterNote = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(footnoteIds);

        var metrics = isFootnote ? ResolveFootnoteTextMetrics(document, footnoteIds) : ResolveEndnoteTextMetrics(document, footnoteIds);
        var rows = BuildRows(document, footnoteIds, isFootnote, contentWidthDip, metrics, atomicEquations, measureText, includeRun, displayText);
        if (rows.Count == 0)
            return new DocumentFootnoteContinuationPlan([]);

        IReadOnlyDictionary<int, NoteTableRowSlice> SlicesFor(int id)
        {
            if (!preserveTables || !atomicEquations) return new Dictionary<int, NoteTableRowSlice>();
            if (isFootnote && document.Footnotes.TryGetValue(id, out var footnote))
                return TableSlices(document, footnote.Content, footnote.StoryBlocks, includeRun, displayText);
            if (!isFootnote && document.Endnotes.TryGetValue(id, out var endnote))
                return TableSlices(document, endnote.Content, endnote.StoryBlocks, includeRun, displayText);
            return new Dictionary<int, NoteTableRowSlice>();
        }
        var states = rows.Select(row => new FootnoteFragmentState(row, SlicesFor(row.NoteId))).ToList();
        var pages = new List<DocumentFootnoteContinuationPagePlan>();
        var stateIndex = 0;
        var pageNumber = Math.Max(1, firstPageNumber);
        var continuesPriorPage = false;

        while (stateIndex < states.Count)
        {
            var lineHeight = MetricsOf(states[stateIndex].Row.Layout, metrics).LineHeightDip;
            var available = Math.Max(lineHeight, pages.Count == 0
                ? firstAvailableHeightDip
                : continuationAvailableHeightDip);
            var separator = pages.Count == 0
                ? DocumentFootnoteSeparatorKind.Initial
                : continuesPriorPage
                    ? DocumentFootnoteSeparatorKind.Continuation
                    : DocumentFootnoteSeparatorKind.None;
            var remainingHeight = Math.Max(lineHeight, available - (separator == DocumentFootnoteSeparatorKind.None ? 0 : 8));
            var fragments = new List<DocumentFootnoteContinuationFragment>();

            while (stateIndex < states.Count && remainingHeight >= lineHeight)
            {
                var state = states[stateIndex];
                var noteMetrics = MetricsOf(state.Row.Layout, metrics);
                lineHeight = noteMetrics.LineHeightDip;
                var gap = fragments.Count == 0 ? 0 : Math.Max(0,
                    spacingAfterNote?.Invoke(fragments[^1].NoteId) ?? interNoteSpacingDip);
                var fragmentSpace = remainingHeight - gap;
                if (fragmentSpace < lineHeight)
                    break;
                var maxLines = Math.Max(1, (int)Math.Floor(fragmentSpace / lineHeight));
                var start = state.Offset;
                DocumentFootnoteContinuationFragment TakeFragment(int lines, bool allowTable = true)
                {
                    state.Restore(start);
                    var (text, offset, count, endsNote, separatorAfter) = state.Take(
                        lines, contentWidthDip - noteMetrics.IndentLeftDip - noteMetrics.IndentRightDip, noteMetrics, measureText, allowTable);
                    var fragment = new DocumentFootnoteContinuationFragment(
                        state.Row.NoteId, state.Row.SequenceIndex, state.StartsNote ? state.Row.Label : null,
                        text, state.StartsNote, endsNote, Math.Ceiling(count * lineHeight))
                    { Layout = state.Row.Layout, SourceOffset = offset, BoundarySeparator = separatorAfter, TableSlice = state.TableSlice };
                    return measureFragment is null ? fragment : fragment with
                    {
                        EstimatedHeightDip = Math.Ceiling(Math.Max(1, measureFragment(fragment)))
                    };
                }

                var fragment = TakeFragment(maxLines);
                if (measureFragment is not null && fragment.TableSlice is { ParagraphRanges: not null } nestedSlice
                    && (state.NestedProgress is not null || fragment.EstimatedHeightDip > fragmentSpace && fragments.Count == 0))
                {
                    state.Restore(start);
                    NestedNoteTableContinuation.Part NestedPart(int budget) => NestedNoteTableContinuation.Take(
                        nestedSlice, state.NestedProgress, budget,
                        (range, position, amount) => state.PartRanges([range], [position], amount)[0]);
                    DocumentFootnoteContinuationFragment Project(NestedNoteTableContinuation.Part part) => fragment with
                    {
                        Text = string.Empty, BoundarySeparator = string.Empty, EndsNote = false,
                        TableSlice = nestedSlice with
                        {
                            IsPartial = true, ParagraphRanges = part.Paragraphs,
                            CellRanges = nestedSlice.CellRanges!.Select(_ => new NoteTableCellRange(0, int.MaxValue)).ToArray()
                        }
                    };
                    var low = 1;
                    var high = Math.Max(1, nestedSlice.SourceEnd - start + nestedSlice.ParagraphRanges!.Count + 1);
                    var fitting = 0;
                    while (low <= high)
                    {
                        var middle = low + (high - low) / 2;
                        if (measureFragment(Project(NestedPart(middle))) <= fragmentSpace)
                        {
                            fitting = middle;
                            low = middle + 1;
                        }
                        else high = middle - 1;
                    }
                    if (fitting == 0 && state.NestedProgress is null)
                        fragment = TakeFragment(1, allowTable: false);
                    else
                    {
                        var part = NestedPart(Math.Max(1, fitting));
                        fragment = Project(part);
                        if (part.Complete)
                        {
                            var (_, _, _, ends, boundary) = state.Take(1, contentWidthDip, noteMetrics, measureText, true);
                            fragment = fragment with { EndsNote = ends, BoundarySeparator = boundary };
                            state.NestedProgress = null;
                        }
                        else state.NestedProgress = part.Positions;
                        fragment = fragment with { EstimatedHeightDip = Math.Ceiling(Math.Max(1, measureFragment(fragment))) };
                    }
                }
                else if (measureFragment is not null && fragment.TableSlice is { CellRanges: not null } splitSlice
                    && (state.TableProgress is not null || fragment.EstimatedHeightDip > fragmentSpace && fragments.Count == 0))
                {
                    state.Restore(start);
                    var positions = state.TableProgress ?? splitSlice.CellRanges!.Select(range => range.Start).ToArray();
                    var ranges = splitSlice.CellRanges!;
                    var maxBudget = ranges.Select((range, i) => range.End - positions[i]).Max();
                    DocumentFootnoteContinuationFragment Part(int budget)
                    {
                        var parts = state.PartRanges(ranges, positions, budget);
                        return fragment with { Text = string.Empty, BoundarySeparator = string.Empty, EndsNote = false,
                            TableSlice = splitSlice with { IsPartial = true, CellRanges = parts } };
                    }
                    var low = 1;
                    var high = Math.Max(1, maxBudget);
                    var fitting = 0;
                    while (low <= high)
                    {
                        var middle = low + (high - low) / 2;
                        if (measureFragment(Part(middle)) <= fragmentSpace)
                        {
                            fitting = middle;
                            low = middle + 1;
                        }
                        else high = middle - 1;
                    }
                    if (fitting == 0 && state.TableProgress is null)
                        fragment = TakeFragment(1, allowTable: false);
                    else
                    {
                        fragment = Part(Math.Max(1, fitting));
                        var partRanges = fragment.TableSlice!.CellRanges!;
                        var complete = partRanges.Select((range, i) => range.End >= ranges[i].End).All(done => done);
                        if (complete)
                        {
                            var (_, _, _, ends, boundary) = state.Take(1, contentWidthDip, noteMetrics, measureText, true);
                            fragment = fragment with { EndsNote = ends, BoundarySeparator = boundary };
                            state.TableProgress = null;
                        }
                        else state.TableProgress = partRanges.Select(range => range.End).ToArray();
                        fragment = fragment with { EstimatedHeightDip = Math.Ceiling(Math.Max(1, measureFragment(fragment))) };
                    }
                }
                else if (measureFragment is not null && fragment.EstimatedHeightDip > fragmentSpace)
                {
                    if (fragment.TableSlice is not null)
                    {
                        if (fragments.Count > 0)
                        {
                            state.Restore(start);
                            break;
                        }
                        fragment = TakeFragment(1, allowTable: false);
                    }
                    else
                    {
                        var low = 1;
                        var high = maxLines - 1;
                        var fitting = 0;
                        while (low <= high)
                        {
                            var middle = low + (high - low) / 2;
                            if (TakeFragment(middle).EstimatedHeightDip <= fragmentSpace)
                            {
                                fitting = middle;
                                low = middle + 1;
                            }
                            else high = middle - 1;
                        }
                        if (fitting == 0 && fragments.Count > 0)
                        {
                            state.Restore(start);
                            break;
                        }
                        fragment = TakeFragment(Math.Max(1, fitting));
                    }
                }
                fragments.Add(fragment);
                state.StartsNote = false;
                remainingHeight -= gap + fragment.EstimatedHeightDip;

                if (fragment.EndsNote)
                    stateIndex++;
                else
                    break;
            }

            // The minimum one-line band above guarantees forward progress even for a single long word.
            if (fragments.Count == 0)
                break;

            continuesPriorPage = !fragments[^1].EndsNote;
            pages.Add(new DocumentFootnoteContinuationPagePlan(
                pageNumber++,
                separator,
                available,
                Math.Ceiling(available - remainingHeight),
                fragments));
        }

        return new DocumentFootnoteContinuationPlan(pages);
    }

    /// <summary>
    /// Converts one physical continuation fragment into the ordinary renderer-neutral note-region
    /// shape. Hosts must render this plan instead of rebuilding the full source footnote, otherwise
    /// every continuation page repeats text that belongs to another physical page.
    /// </summary>
    public static DocumentNoteRegionPlan BuildFootnoteContinuationRegion(
        DocumentFootnoteContinuationPagePlan page,
        double contentWidthDip)
    {
        ArgumentNullException.ThrowIfNull(page);

        var rows = page.Fragments
            .Select(fragment => new DocumentNoteRegionRow(
                fragment.NoteId,
                fragment.SequenceIndex,
                fragment.Label ?? string.Empty,
                fragment.Text,
                fragment.EstimatedHeightDip) { Layout = fragment.Layout })
            .ToList();
        var hasSeparator = page.SeparatorKind is not DocumentFootnoteSeparatorKind.None;
        var layout = rows.FirstOrDefault()?.Layout ?? NoteRowLayout.Unspecified;
        return new DocumentNoteRegionPlan(
            DocumentNoteRegionKind.Footnotes,
            Math.Max(1, page.PageNumber),
            IsSyntheticPage: false,
            Heading: null,
            SeparatorXOffsetDip: 0,
            SeparatorWidthDip: Math.Min(FootnoteSeparatorWidthDip, Math.Max(0, contentWidthDip)),
            TextFontSizePt: layout.IsSpecified ? layout.FontSizePt : NoteTextFontSizePt,
            LabelFontSizePt: (layout.IsSpecified ? layout.FontSizePt : NoteTextFontSizePt) * LabelScale,
            EstimatedHeightDip: hasSeparator
                ? Math.Max(page.EstimatedHeightDip, EstimateRegionHeight(rows, hasHeading: false, hasSeparator: true))
                : Math.Max(page.EstimatedHeightDip, EstimateRegionHeight(rows, hasHeading: false, hasSeparator: false)),
            Rows: rows)
        {
            TextFontFamily = layout.FontFamily,
            ExactLineHeightDip = layout.ExactLineHeightDip,
            TextIndentDip = layout.IndentDip,
            RightIndentDip = layout.RightIndentDip,
            HangingDip = layout.HangingDip,
            Justified = layout.Justified,
        };
    }

    /// <summary>
    /// Inserts only intermediate continuation pages after the body page that owns each long footnote.
    /// When a following body page has no competing overflowing footnote, the final fragment shares that
    /// page's footnote band, matching Word's resume-body-before-final-footnote ownership. Invalid or
    /// one-page plans are ignored so normal body pagination remains an identity map.
    /// </summary>
    public static DocumentFootnotePhysicalPagePlan BuildFootnotePhysicalPagePlan(
        int bodyPageCount,
        IReadOnlyDictionary<int, DocumentFootnoteContinuationPlan> continuationByBodyPage,
        Func<int, int, bool>? canShareContinuationWithBodyPage = null)
    {
        ArgumentNullException.ThrowIfNull(continuationByBodyPage);

        var safeBodyPageCount = Math.Max(0, bodyPageCount);
        var pages = new List<DocumentFootnotePhysicalPage>();
        var finalFragmentByBodyPage = new Dictionary<int, DocumentFootnoteContinuationPagePlan>();
        for (var bodyPageIndex = 0; bodyPageIndex < safeBodyPageCount; bodyPageIndex++)
        {
            continuationByBodyPage.TryGetValue(bodyPageIndex, out var continuation);
            finalFragmentByBodyPage.TryGetValue(bodyPageIndex, out var resumedFootnotePage);
            var firstFootnotePage = resumedFootnotePage ?? continuation?.Pages.FirstOrDefault();
            pages.Add(new DocumentFootnotePhysicalPage(
                pages.Count,
                bodyPageIndex,
                firstFootnotePage));

            if (continuation is not { HasContinuation: true })
                continue;

            var continuationPages = continuation.Pages.Skip(1).ToList();
            var nextBodyPageIndex = bodyPageIndex + 1;
            var canResumeOnNextBodyPage = nextBodyPageIndex < safeBodyPageCount
                && !continuationByBodyPage.ContainsKey(nextBodyPageIndex)
                && (canShareContinuationWithBodyPage?.Invoke(bodyPageIndex, nextBodyPageIndex) ?? true);
            var continuationOnlyCount = canResumeOnNextBodyPage
                ? Math.Max(0, continuationPages.Count - 1)
                : continuationPages.Count;
            foreach (var continuationPage in continuationPages.Take(continuationOnlyCount))
            {
                pages.Add(new DocumentFootnotePhysicalPage(
                    pages.Count,
                    LogicalBodyPageIndex: null,
                    continuationPage));
            }

            if (canResumeOnNextBodyPage)
                finalFragmentByBodyPage[nextBodyPageIndex] = continuationPages[^1];
        }

        return new DocumentFootnotePhysicalPagePlan(safeBodyPageCount, pages);
    }

    public static DocumentNoteRegionPlan BuildEndnoteRegion(
        TextDocument document,
        IReadOnlyList<int> endnoteIds,
        int pageNumber,
        double contentWidthDip,
        bool isSyntheticPage,
        Func<NoteRowLayout, string, double>? measureText = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(endnoteIds);

        var metrics = ResolveEndnoteTextMetrics(document, endnoteIds);
        var rows = BuildRows(document, endnoteIds, isFootnote: false, contentWidthDip, metrics, measureText: measureText);
        var height = EstimateRegionHeight(
            rows,
            hasHeading: isSyntheticPage,
            hasSeparator: rows.Count > 0,
            metrics);
        return new DocumentNoteRegionPlan(
            DocumentNoteRegionKind.Endnotes,
            Math.Max(1, pageNumber),
            isSyntheticPage,
            isSyntheticPage ? "Endnotes" : null,
            SeparatorXOffsetDip: 0,
            // Word uses the same short two-inch separator for endnotes as footnotes, whether
            // they continue on the final body page or begin a dedicated endnote page.
            SeparatorWidthDip: Math.Min(FootnoteSeparatorWidthDip, Math.Max(0, contentWidthDip)),
            TextFontSizePt: metrics.FontSizePt,
            LabelFontSizePt: metrics.FontSizePt * LabelScale,
            EstimatedHeightDip: height,
            Rows: rows)
        {
            TextFontFamily = metrics.FontFamily,
            SeparatorHeightDip = metrics.SeparatorHeightDip,
            RowGapDip = metrics.RowGapDip,
            ExactLineHeightDip = metrics.ExactLineDip,
            TextIndentDip = metrics.IndentLeftDip,
            RightIndentDip = metrics.IndentRightDip,
            HangingDip = metrics.HangingDip,
            Justified = metrics.Justified,
        };
    }

    public static IReadOnlyList<int> FootnoteIdsForEvidencePage(TextDocument document, int pageNumber)
    {
        ArgumentNullException.ThrowIfNull(document);

        var ids = document.Footnotes.Keys.OrderBy(k => k).ToList();
        if (ids.Count == 0)
            return [];

        var index = Math.Clamp(Math.Max(1, pageNumber) - 1, 0, ids.Count - 1);
        return [ids[index]];
    }

    public static IReadOnlyList<int> EndnoteIdsForSyntheticPage(TextDocument document) =>
        document.Endnotes.Keys.OrderBy(k => k).ToList();

    public static string ComputeDisplayNumber(int sequenceIndex, NoteNumberingOptions options)
        => sequenceIndex == 0 ? string.Empty : NoteNumberFormatter.Format(sequenceIndex, options);

    public static IReadOnlyDictionary<int, IReadOnlyList<int>> EndnotesBySection(TextDocument document)
    {
        var locations = ResolveReferenceLocationsById(document, false, document.Endnotes.Keys.ToArray());
        var sections = document.Sections;
        int DisplaySection(int section)
        {
            // A suppressed section defers its notes to the next visible section; the final
            // section is the terminal destination even when it also suppresses endnotes.
            section = Math.Clamp(section, 0, sections.Count - 1);
            while (section < sections.Count - 1 && sections[section].Page.SuppressEndnotes)
                section++;
            return section;
        }
        return locations.OrderBy(pair => pair.Value.Order)
            .GroupBy(pair => DisplaySection(pair.Value.SectionIndex))
            .ToDictionary(group => group.Key, group => (IReadOnlyList<int>)group.Select(pair => pair.Key).ToArray());
    }

    public static IReadOnlyList<int> OrderNoteIdsByReference(TextDocument document, bool isFootnote, IReadOnlyList<int> ids)
    {
        var locations = ResolveReferenceLocationsById(document, isFootnote, ids);
        return ids.OrderBy(id => locations.TryGetValue(id, out var location) ? location.Order : int.MaxValue)
            .ThenBy(id => id).ToArray();
    }

    /// <summary>
    /// Computes each footnote's (or endnote's) Word-compatible display sequence number, honoring
    /// <see cref="NoteNumberingOptions.NumberRestart"/> instead of always numbering the whole
    /// document as one continuous series. This is the single authoritative sequence calculator —
    /// every renderer (the WPF note-region/body-mark builders, the Avalonia PrintLayout note bands
    /// and body-mark glyphs, and the accessibility tree) must call this rather than recomputing its
    /// own "StartAt + index" series, or a restart setting fixed here would silently stay broken in
    /// whichever call site still rolls its own continuous-only math.
    /// <para>
    /// <see cref="NoteNumberRestart.Continuous"/> (the default) numbers every note the document owns
    /// in one series, in reading order (the order each note's reference run is encountered while
    /// walking the document — NOT the internal id, which is allocated by insertion order via
    /// NextFootnoteId()/NextEndnoteId() and drifts from reading order as soon as a note is inserted
    /// earlier in the text after a later one), from <see cref="NoteNumberingOptions.StartAt"/>.
    /// </para>
    /// <para>
    /// <see cref="NoteNumberRestart.EachSection"/> restarts at StartAt for every document section,
    /// grouping each note by the section that contains the reference run
    /// (<see cref="Run.FootnoteId"/> / <see cref="Run.EndnoteId"/>) — a body/table paragraph, a text
    /// box embedded in either, or a header/footer of that section. This needs no layout information,
    /// so it applies exactly everywhere, including the in-body reference mark.
    /// </para>
    /// <para>
    /// <see cref="NoteNumberRestart.EachPage"/> (footnotes only — Word does not offer it for
    /// endnotes, and <paramref name="pageGroupIds"/> should stay null for endnote callers) restarts
    /// at StartAt for the ids in <paramref name="pageGroupIds"/> when supplied — callers that build
    /// one note region per physical page (the ordinary renderers) already have exactly that page's
    /// ids in hand and pass them straight through. Callers with no resolved page (height/measurement
    /// estimates, the accessibility tree, and the in-body mark before layout can place it) omit
    /// <paramref name="pageGroupIds"/> and fall back to continuous numbering across the whole
    /// document, which is an accepted approximation for those non-final-display uses.
    /// </para>
    /// </summary>
    public static IReadOnlyDictionary<int, int> ComputeSequenceById(
        TextDocument document,
        bool isFootnote,
        IReadOnlyList<int>? pageGroupIds = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        var options = isFootnote ? document.FootnoteNumbering : document.EndnoteNumbering;
        var startAt = Math.Max(1, options.StartAt);
        IEnumerable<int> documentIds = isFootnote ? document.Footnotes.Keys : document.Endnotes.Keys;
        var locationById = ResolveReferenceLocationsById(document, isFootnote, documentIds.ToList());
        var sections = document.Sections;
        if (sections.Any(section => (isFootnote ? section.Page.FootnoteNumbering : section.Page.EndnoteNumbering) is not null))
        {
            var groupIds = pageGroupIds?.ToHashSet();
            var ids = documentIds.OrderBy(id => locationById.TryGetValue(id, out var loc) ? loc.Order : int.MaxValue)
                .ThenBy(id => id).ToList();
            var result = new Dictionary<int, int>();
            var next = startAt;
            var previousSection = -1;
            var enteredPageGroup = false;
            foreach (var id in ids)
            {
                var located = locationById.TryGetValue(id, out var location);
                var sectionIndex = located ? location.SectionIndex : sections.Count - 1;
                var page = sections[Math.Clamp(sectionIndex, 0, sections.Count - 1)].Page;
                var effective = (isFootnote ? page.FootnoteNumbering : page.EndnoteNumbering)?.Resolve(options) ?? options;
                if (located && location.CustomMarkFollows)
                {
                    result[id] = 0;
                    continue;
                }
                var inPage = groupIds?.Contains(id) == true;
                if (previousSection < 0 || (previousSection != sectionIndex && effective.NumberRestart == NoteNumberRestart.EachSection)
                    || (inPage && effective.NumberRestart == NoteNumberRestart.EachPage
                        && (!enteredPageGroup || previousSection != sectionIndex)))
                    next = Math.Max(1, effective.StartAt);
                result[id] = next++;
                enteredPageGroup |= inPage;
                previousSection = sectionIndex;
            }
            return result;
        }
        // Order by where each note's reference mark actually sits in reading order, not by the
        // internal id (ids are allocated by insertion order via NextFootnoteId()/NextEndnoteId(), which
        // drifts from reading order as soon as a note is inserted earlier in the text after a later one).
        // An id with no locatable reference run (should not normally happen) sorts after every located
        // id, falling back to id order among itself so the result stays deterministic.
        var orderedIds = documentIds
            .OrderBy(id => locationById.TryGetValue(id, out var location) ? location.Order : int.MaxValue)
            .ThenBy(id => id)
            .ToList();

        if (options.NumberRestart == NoteNumberRestart.EachPage && pageGroupIds is not null)
        {
            var pageIdSet = new HashSet<int>(pageGroupIds);
            var scoped = orderedIds.Where(pageIdSet.Contains).ToList();
            return AssignSequences(scoped, _ => 0);
        }

        return AssignSequences(orderedIds, id => options.NumberRestart == NoteNumberRestart.EachSection
            && locationById.TryGetValue(id, out var location) ? location.SectionIndex : 0);

        IReadOnlyDictionary<int, int> AssignSequences(IEnumerable<int> ids, Func<int, int> group)
        {
            var result = new Dictionary<int, int>();
            var nextInSection = new Dictionary<int, int>();
            foreach (var id in ids)
            {
                var section = group(id);
                var sequence = nextInSection.TryGetValue(section, out var next) ? next : startAt;
                if (locationById.TryGetValue(id, out var location) && location.CustomMarkFollows)
                {
                    // Custom marks do not consume an automatic number.
                    result[id] = 0;
                    continue;
                }
                result[id] = sequence;
                nextInSection[section] = sequence + 1;
            }
            return result;
        }
    }

    public static NoteNumberingOptions ResolveNoteNumbering(TextDocument document, bool isFootnote, int id)
    {
        var defaults = isFootnote ? document.FootnoteNumbering : document.EndnoteNumbering;
        var sections = document.Sections;
        if (!sections.Any(section => (isFootnote ? section.Page.FootnoteNumbering : section.Page.EndnoteNumbering) is not null))
            return defaults;
        var locations = ResolveReferenceLocationsById(document, isFootnote, [id]);
        var index = locations.TryGetValue(id, out var location) ? location.SectionIndex : sections.Count - 1;
        var page = sections[Math.Clamp(index, 0, sections.Count - 1)].Page;
        return (isFootnote ? page.FootnoteNumbering : page.EndnoteNumbering)?.Resolve(defaults) ?? defaults;
    }

    /// <summary>Where one note's reference run was found: which section it lives in, plus its
    /// reading-order rank among the other ids <see cref="ResolveReferenceLocationsById"/> was asked
    /// to locate (0 = first-encountered).</summary>
    private readonly record struct NoteReferenceLocation(int SectionIndex, int Order, bool CustomMarkFollows);

    /// <summary>
    /// Locates each requested note id's reference run in reading order: <see cref="TextDocument.Blocks"/>
    /// (recursing through table cells, nested tables, and any text box a run's <see cref="Run.Shape"/>
    /// carries — recursively, for a shape nested inside another shape's text box), then, for any id not
    /// found there, every header/footer slot of every document section in section order (Word allows a
    /// footnote/endnote reference there too). Each located id gets the 0-based index of the document
    /// section whose content carries its reference run (the section counter increments after every
    /// paragraph that ends a section, i.e. has <see cref="Paragraph.SectionBreak"/> set; a header/footer
    /// reference is attributed to the section that owns that header/footer) and its reading-order rank
    /// among the ids being located. An id with no locatable reference run (should not normally happen)
    /// is simply absent from the result.
    /// </summary>
    private static IReadOnlyDictionary<int, NoteReferenceLocation> ResolveReferenceLocationsById(
        TextDocument document,
        bool isFootnote,
        IReadOnlyCollection<int> ids)
    {
        var result = new Dictionary<int, NoteReferenceLocation>();
        var remaining = new HashSet<int>(ids);
        var sectionIndex = 0;
        var order = 0;

        void ScanRuns(IEnumerable<Run> runs, int forSectionIndex)
        {
            if (remaining.Count == 0)
                return;

            foreach (var run in runs)
            {
                var id = isFootnote ? run.FootnoteId : run.EndnoteId;
                if (id is { } noteId && remaining.Remove(noteId))
                    result[noteId] = new NoteReferenceLocation(forSectionIndex, order++, run.CustomNoteMarkFollows);

                if (run.Shape is { } shape)
                    ScanParagraphs(shape.TextParagraphs, forSectionIndex);
            }
        }

        void ScanParagraphs(IEnumerable<Paragraph> paragraphs, int forSectionIndex)
        {
            if (remaining.Count == 0)
                return;

            foreach (var paragraph in paragraphs)
                ScanRuns(paragraph.Runs, forSectionIndex);
        }

        void Scan(IEnumerable<Block> blocks)
        {
            foreach (var block in blocks)
            {
                if (block is Paragraph paragraph)
                {
                    ScanRuns(paragraph.Runs, sectionIndex);

                    if (paragraph.SectionBreak is not null)
                        sectionIndex++;
                    continue;
                }

                if (block is not Table table)
                    continue;

                foreach (var row in table.Rows)
                {
                    foreach (var cell in row.Cells)
                    {
                        Scan(TextDocumentStoryTraversal.EnumerateCellBlocks(cell));
                    }
                }
            }
        }

        Scan(document.Blocks);

        if (remaining.Count > 0)
        {
            var sections = document.Sections;
            for (var i = 0; i < sections.Count && remaining.Count > 0; i++)
            {
                var headersFooters = sections[i].HeadersFooters;
                foreach (var headerFooter in new[]
                         {
                             headersFooters.Header,
                             headersFooters.Footer,
                             headersFooters.EvenHeader,
                             headersFooters.EvenFooter,
                             headersFooters.FirstHeader,
                             headersFooters.FirstFooter,
                         })
                {
                    if (headerFooter is null)
                        continue;

                    ScanParagraphs(headerFooter.Paragraphs, i);
                    if (remaining.Count == 0)
                        break;
                }
            }
        }

        return result;
    }

    private static IReadOnlyList<DocumentNoteRegionRow> BuildRows(
        TextDocument document,
        IReadOnlyList<int> ids,
        bool isFootnote,
        double contentWidthDip,
        NoteTextMetrics? metrics = null,
        bool atomicEquations = false,
        Func<NoteRowLayout, string, double>? measureText = null,
        Func<Run, bool>? includeRun = null,
        Func<Run, string>? displayText = null)
    {
        var textMetrics = metrics ?? NoteTextMetrics.Default;
        var rows = new List<DocumentNoteRegionRow>();
        var options = isFootnote ? document.FootnoteNumbering : document.EndnoteNumbering;
        var sequenceById = ComputeSequenceById(document, isFootnote, ids);
        // A section restart can repeat numbers on the same physical page.
        var orderedIds = OrderNoteIdsByReference(document, isFootnote, ids);

        foreach (var id in orderedIds)
        {
            // An empty (or whitespace-only) note still owns a reference mark in the body and Word
            // still prints its separator plus a blank numbered line for it, so it must still produce
            // a row here -- only an id with no note at all is skipped. Numbering for every surviving
            // id is unaffected either way: sequenceById above is keyed by the full note set, not by
            // which ids end up with visible text.
            var exists = isFootnote
                ? document.Footnotes.ContainsKey(id)
                : document.Endnotes.ContainsKey(id);
            if (!exists)
            {
                continue;
            }

            IReadOnlyList<Paragraph> content = isFootnote ? document.Footnotes[id].Content : document.Endnotes[id].Content;
            var text = atomicEquations
                ? string.Join(Environment.NewLine, content.Select(paragraph => string.Concat(paragraph.Runs
                    .Where(run => !IsRunHidden(document, paragraph, run) && (includeRun?.Invoke(run) ?? true))
                    .Select(run => run.Equation is not null ? "\uFFFC" : (displayText ?? ResolveRunDisplayText)(run)))))
                : ResolvePlainText(document, id, isFootnote, includeRun, displayText);
            var sequence = sequenceById.TryGetValue(id, out var resolvedSequence)
                ? resolvedSequence
                : Math.Max(1, options.StartAt);
            var label = HasAutomaticReferenceMark(document, id, isFootnote)
                ? ComputeDisplayNumber(sequence, ResolveNoteNumbering(document, isFootnote, id))
                : string.Empty;
            // Each note uses its own paragraph style when region metrics were requested.
            var perNote = metrics is not null;
            var rowMetrics = perNote
                ? ResolveSingleNoteMetrics(document, id, isFootnote) ?? NoteTextMetrics.Default
                : textMetrics;
            rows.Add(new DocumentNoteRegionRow(
                id,
                sequence,
                label,
                text,
                EstimateRowHeight(text, contentWidthDip, rowMetrics, measureText))
            {
                Layout = perNote ? LayoutOf(rowMetrics) : NoteRowLayout.Unspecified,
                AtomicRubyRanges = atomicEquations ? RubyRanges(document, content, includeRun, displayText) : [],
            });
        }

        return rows;
    }

    private static IReadOnlyList<(int Start, int End)> RubyRanges(TextDocument document,
        IReadOnlyList<Paragraph> paragraphs, Func<Run, bool>? includeRun, Func<Run, string>? displayText)
    {
        var ranges = new List<(int, int)>();
        var offset = 0;
        for (var index = 0; index < paragraphs.Count; index++)
        {
            if (index > 0) offset++;
            var paragraph = paragraphs[index];
            foreach (var run in paragraph.Runs)
            {
                if (IsRunHidden(document, paragraph, run) || !(includeRun?.Invoke(run) ?? true)) continue;
                var text = (run.Equation is not null ? "\uFFFC" : (displayText ?? ResolveRunDisplayText)(run))
                    .ReplaceLineEndings("\n");
                if (run.Ruby is not null && text.Length > 0)
                    ranges.Add((offset, offset + text.Length));
                offset += text.Length;
            }
        }
        return ranges;
    }

    private static bool HasAutomaticReferenceMark(TextDocument document, int id, bool isFootnote) =>
        isFootnote
            ? document.Footnotes.TryGetValue(id, out var footnote) && footnote.HasAutomaticReferenceMark
            : document.Endnotes.TryGetValue(id, out var endnote) && endnote.HasAutomaticReferenceMark;

    private static string ResolvePlainText(TextDocument document, int id, bool isFootnote, Func<Run, bool>? includeRun,
        Func<Run, string>? displayText)
    {
        if (isFootnote)
            return document.Footnotes.TryGetValue(id, out var footnote)
                ? ResolveVisiblePlainText(document, footnote.Content, includeRun, displayText)
                : string.Empty;

        return document.Endnotes.TryGetValue(id, out var endnote)
            ? ResolveVisiblePlainText(document, endnote.Content, includeRun, displayText)
            : string.Empty;
    }

    public static string ResolveVisiblePlainText(TextDocument document, IReadOnlyList<Paragraph> content,
        Func<Run, bool>? includeRun = null, Func<Run, string>? displayText = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(content);

        return string.Join(
            Environment.NewLine,
            content.Select(paragraph => string.Concat(paragraph.Runs
                .Where(run => !IsRunHidden(document, paragraph, run) && (includeRun?.Invoke(run) ?? true))
                .Select(displayText ?? ResolveRunDisplayText))));
    }

    /// <summary>
    /// Resolves one note-content run's displayed text: the field code (e.g. <c>{ PAGE }</c>) when
    /// <see cref="Run.FieldCodeVisible"/> is set (Shift+F9/Alt+F9), matching how the body run-display
    /// path (<c>ResolveSimpleFieldDisplayText</c> in both hosts) and <see cref="HeaderFooterVisualPlanner"/>
    /// resolve a <see cref="RunFieldKind"/> simple field, otherwise the run's ordinary cached text.
    /// r168: footnote/endnote content previously read <see cref="Run.Text"/> raw and never consulted
    /// <see cref="Run.FieldCodeVisible"/> at all, so a PAGE/DATE/etc field placed inside a note never
    /// toggled its code even though the same gesture worked in the body, table cells, and header/footer.
    /// </summary>
    public static string ResolveRunDisplayText(Run run) =>
        run.FieldCodeVisible
            ? run.TableFormula is { } formula
                ? DocumentFieldDisplayPlanner.ResolveFormulaCode(formula)
                : run.CrossReference is { } reference
                    ? DocumentFieldDisplayPlanner.ResolveCrossReferenceCode(reference)
                    : DocumentFieldDisplayPlanner.ResolveCode(run.FieldKind)
            : run.Text;

    public static bool IsRunHidden(TextDocument document, Paragraph paragraph, Run run)
        => DocumentRunFormattingResolver.Resolve(document, paragraph, run).Hidden;

    private static double EstimateRegionHeight(
        IReadOnlyList<DocumentNoteRegionRow> rows,
        bool hasHeading,
        bool hasSeparator,
        NoteTextMetrics? metrics = null)
    {
        if (rows.Count == 0)
            return 0;

        var textMetrics = metrics ?? NoteTextMetrics.Default;
        var height = 0.0;
        if (hasHeading)
            height += (NoteTextFontSizePt + 2) * PxPerPoint + 10;
        if (hasSeparator)
            height += textMetrics.SeparatorHeightDip;
        height += rows.Sum(r => r.EstimatedHeightDip + MetricsOf(r.Layout, textMetrics).RowGapDip);
        return height;
    }

    private static double EstimateRowHeight(string text, double contentWidthDip, NoteTextMetrics metrics,
        Func<NoteRowLayout, string, double>? measureText)
    {
        var state = new FootnoteFragmentState(new DocumentNoteRegionRow(0, 0, "", text, 0));
        var (_, _, lines, _, _) = state.Take(int.MaxValue, contentWidthDip - metrics.IndentLeftDip - metrics.IndentRightDip, metrics, measureText);
        return metrics.FontFamily is null
            ? Math.Ceiling(lines * metrics.LineHeightDip)
            : lines * metrics.LineHeightDip;
    }

    /// <summary>Average advance of running text, as a fraction of the font size.</summary>
    private static double AverageCharacterEm(string? fontFamily) => fontFamily?.Trim().ToUpperInvariant() switch
    {
        "TIMES NEW ROMAN" or "GEORGIA" or "CAMBRIA" => 0.43,
        "CALIBRI" or "CALIBRI LIGHT" => 0.47,
        _ => 0.5,
    };

    private static IReadOnlyDictionary<int, NoteTableRowSlice> TableSlices(TextDocument document,
        IReadOnlyList<Paragraph> content, IReadOnlyList<Block> blocks, Func<Run, bool>? includeRun, Func<Run, string>? displayText)
    {
        var offsets = new Dictionary<Paragraph, NoteTableCellRange>(ReferenceEqualityComparer.Instance);
        var offset = 0;
        foreach (var paragraph in content)
        {
            var text = string.Concat(paragraph.Runs
                .Where(run => !IsRunHidden(document, paragraph, run) && (includeRun?.Invoke(run) ?? true))
                .Select(run => run.Equation is not null ? "\uFFFC" : (displayText ?? ResolveRunDisplayText)(run)))
                .ReplaceLineEndings("\n");
            offsets.Add(paragraph, new(offset, offset + text.Length) { Text = text });
            offset += text.Length + 1;
        }

        var slices = new Dictionary<int, NoteTableRowSlice>();
        foreach (var table in NoteStory.GetBlocks(content, blocks).OfType<Table>())
        {
            for (var first = 0; first < table.Rows.Count;)
            {
                var end = first + 1;
                // Keep rows participating in a vertical merge in the same page group.
                while (end < table.Rows.Count && table.Rows[end].Cells.Any(c => c.VerticalMerge == VerticalMergeState.Continue))
                    end++;
                var slice = new NoteTableRowSlice(table, first, end - first);
                var paragraphs = TextDocumentStoryTraversal.EnumerateBlockParagraphs(
                    [slice.CreateTable()], TextDocumentStoryTraversalOptions.IncludeNestedTables).ToArray();
                if (paragraphs.Length > 0)
                {
                    var startOffset = offsets[paragraphs[0]].Start;
                    var group = table.Rows.Skip(first).Take(end - first).ToArray();
                    var cells = group.SelectMany(row => row.Cells).ToArray();
                    static bool CanSplitCell(TableCell cell) =>
                        TextDocumentStoryTraversal.EnumerateCellBlocks(cell).Any()
                        && cell.NestedTables.All(nested => nested.Rows.All(row => row.AllowBreakAcrossPages
                            && row.Cells.All(CanSplitCell)));
                    var cellParagraphs = cells.Select(cell => TextDocumentStoryTraversal.EnumerateBlockParagraphs(
                        TextDocumentStoryTraversal.EnumerateCellBlocks(cell), TextDocumentStoryTraversalOptions.IncludeNestedTables).ToArray()).ToArray();
                    var canSplit = cells.Length > 0 && group.All(row => row.AllowBreakAcrossPages)
                        && cells.All(CanSplitCell) && cellParagraphs.All(paragraphs => paragraphs.Length > 0);
                    slices.Add(startOffset, slice with
                    {
                        SourceEnd = offsets[paragraphs[^1]].End,
                        CellRanges = canSplit ? cellParagraphs.Select(members => new NoteTableCellRange(
                            offsets[members[0]].Start, offsets[members[^1]].End)).ToArray() : null,
                        ParagraphRanges = canSplit && cells.Any(cell => cell.NestedTables.Count > 0) ? offsets : null
                    });
                }
                first = end;
            }
        }
        return slices;
    }

    private sealed class FootnoteFragmentState(DocumentNoteRegionRow row, IReadOnlyDictionary<int, NoteTableRowSlice> slices)
    {
        public FootnoteFragmentState(DocumentNoteRegionRow row) : this(row, new Dictionary<int, NoteTableRowSlice>()) { }

        public DocumentNoteRegionRow Row { get; } = row;
        public bool StartsNote { get; set; } = true;
        public bool Finished { get; private set; }
        private readonly string _text = row.Text.ReplaceLineEndings("\n");
        private int _offset;
        private bool _pendingTrailingLine;
        public int Offset => _offset;
        public NoteTableRowSlice? TableSlice { get; private set; }
        public int[]? TableProgress { get; set; }
        public IReadOnlyDictionary<Paragraph, int>? NestedProgress { get; set; }

        public IReadOnlyList<NoteTableCellRange> PartRanges(IReadOnlyList<NoteTableCellRange> ranges, int[] positions, int budget)
        {
            var result = new NoteTableCellRange[ranges.Count];
            for (var i = 0; i < ranges.Count; i++)
            {
                var start = positions[i];
                var end = start;
                while (end < ranges[i].End && end - start < budget)
                    end += StringInfo.GetNextTextElementLength(_text, end);
                foreach (var ruby in Row.AtomicRubyRanges)
                    if (end > ruby.Start && end < ruby.End)
                        end = ruby.Start > start ? ruby.Start : Math.Min(ranges[i].End, ruby.End);
                end = Math.Min(end, ranges[i].End);
                result[i] = new(start, end) { Text = _text[start..end] };
            }
            return result;
        }

        public void Restore(int offset)
        {
            _offset = offset;
            _pendingTrailingLine = offset == _text.Length && _text.EndsWith('\n');
            Finished = false;
            TableSlice = null;
        }

        public (string Text, int Offset, int Lines, bool EndsNote, string SeparatorAfter) Take(
            int maxLines, double width, NoteTextMetrics metrics, Func<NoteRowLayout, string, double>? measureText, bool allowTable = false)
        {
            var start = _offset;
            if (allowTable && slices.TryGetValue(start, out var slice))
            {
                TableSlice = slice;
                var endOffset = slice.SourceEnd;
                var tableSeparator = endOffset < _text.Length && _text[endOffset] == '\n' ? "\n" : string.Empty;
                _offset = endOffset + tableSeparator.Length;
                _pendingTrailingLine = _offset == _text.Length && tableSeparator.Length > 0 && !slices.ContainsKey(_offset);
                Finished = _offset >= _text.Length && !_pendingTrailingLine && (tableSeparator.Length == 0 || !slices.ContainsKey(_offset));
                return (_text[start..endOffset], start, 1, Finished, tableSeparator);
            }
            if (_pendingTrailingLine)
            {
                _pendingTrailingLine = false;
                Finished = true;
                return (string.Empty, start, 1, true, string.Empty);
            }
            var end = start;
            var next = start;
            var lines = 0;
            var layout = Row.Layout.IsSpecified ? Row.Layout : LayoutOf(metrics);
            var available = Math.Max(1, measureText is null ? width - 20 : width);
            var measured = new Dictionary<string, double>(StringComparer.Ordinal);
            double Measure(string text)
            {
                if (measureText is null)
                    return text.Length * metrics.CharWidthDip;
                if (!measured.TryGetValue(text, out var value))
                    measured[text] = value = measureText(layout, text);
                return value;
            }

            while (next < _text.Length && lines < maxLines)
            {
                if (lines > 0 && slices.ContainsKey(next)) break;
                var lineStart = next;
                (end, next) = FindLineEnd(next, available, Measure);
                foreach (var range in Row.AtomicRubyRanges)
                {
                    if (next <= range.Start || next >= range.End) continue;
                    end = next = range.Start > lineStart ? range.Start : range.End;
                    break;
                }
                lines++;
            }

            if (next == _text.Length && end < next && _text[end] == '\n' && !slices.ContainsKey(next))
            {
                // A terminal break owns an empty line, even when it falls on the page boundary.
                if (lines < maxLines)
                {
                    end = next;
                    lines++;
                }
                else
                    _pendingTrailingLine = true;
            }

            var separator = next > end ? _text[end..next] : string.Empty;
            _offset = next;
            Finished = _offset >= _text.Length && !_pendingTrailingLine && !slices.ContainsKey(_offset);
            return (_text[start..end], start, Math.Max(1, lines), Finished, separator);
        }

        private (int End, int Next) FindLineEnd(int start, double width, Func<string, double> measure)
        {
            var cursor = start;
            var breakEnd = -1;
            var breakNext = -1;
            var lineWidth = 0.0;
            while (cursor < _text.Length)
            {
                if (_text[cursor] == '\n')
                    return (cursor, cursor + 1);

                var whitespace = IsBreakableSpace(_text[cursor]);
                var end = cursor + StringInfo.GetNextTextElementLength(_text, cursor);
                var lastElementStart = cursor;
                while (end < _text.Length && _text[end] != '\n'
                    && IsBreakableSpace(_text[end]) == whitespace
                    && !CanBreakBetween(_text, end))
                {
                    lastElementStart = end;
                    end += StringInfo.GetNextTextElementLength(_text, end);
                }

                var tokenWidth = measure(_text[cursor..end]);
                if (lineWidth + tokenWidth <= width)
                {
                    lineWidth += tokenWidth;
                    if (whitespace)
                    {
                        // Only discard a plain space; a combining sequence must stay intact.
                        breakEnd = end - lastElementStart == 1 ? lastElementStart : end;
                        breakNext = end;
                    }
                    else if (end < _text.Length && CanBreakBetween(_text, end))
                    {
                        breakEnd = breakNext = end;
                    }
                    cursor = end;
                    continue;
                }

                if (breakEnd > start)
                    return (breakEnd, breakNext);
                if (cursor > start)
                    return (cursor, cursor);

                // A single word can exceed the band. Split only at text-element boundaries.
                var word = _text[cursor..end];
                var elements = StringInfo.ParseCombiningCharacters(word);
                var fitted = cursor;
                for (var i = 0; i < elements.Length; i++)
                {
                    var boundary = cursor + (i + 1 < elements.Length ? elements[i + 1] : word.Length);
                    if (i > 0 && measure(_text[start..boundary]) > width)
                        break;
                    fitted = boundary;
                }
                return (fitted, fitted);
            }
            return (cursor, cursor);
        }

        private static bool IsBreakableSpace(char value) =>
            char.IsWhiteSpace(value) && value is not ('\u00A0' or '\u2007' or '\u202F');

        private static bool CanBreakBetween(string text, int offset)
        {
            // Callers advance by text elements; look back through combining marks for the base rune.
            var start = offset;
            Rune left;
            do
            {
                if (Rune.DecodeLastFromUtf16(text.AsSpan(0, start), out left, out var consumed)
                    != System.Buffers.OperationStatus.Done)
                    return false;
                start -= consumed;
            } while (start > 0 && Rune.GetUnicodeCategory(left) is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark);
            if (!Rune.TryGetRuneAt(text, offset, out var right))
                return false;

            // Do not strand opening punctuation or start a line with closing punctuation.
            if (left.Value is 0x3008 or 0x300A or 0x300C or 0x300E or 0x3010 or 0xFF08
                || right.Value is 0x3001 or 0x3002 or 0x3009 or 0x300B or 0x300D or 0x300F
                    or 0x3011 or 0xFF01 or 0xFF09 or 0xFF0C or 0xFF0E or 0xFF1A or 0xFF1B or 0xFF1F)
                return false;

            return IsCjk(left.Value) || IsCjk(right.Value);
        }

        private static bool IsCjk(int value) => value is >= 0x3040 and <= 0x30FF
            or >= 0x3400 and <= 0x9FFF or >= 0xAC00 and <= 0xD7AF or >= 0x20000 and <= 0x3134F;
    }

}
