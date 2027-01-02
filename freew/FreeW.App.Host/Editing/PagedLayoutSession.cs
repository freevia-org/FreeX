using System.Text;
using System.Windows;
using System.Windows.Documents;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Editing;
using FreeW.Core.Model;

using ModelBlock = FreeW.Core.Model.Block;
using ModelParagraph = FreeW.Core.Model.Paragraph;
using ModelTable = FreeW.Core.Model.Table;
using WpfBlock = System.Windows.Documents.Block;
using WpfList = System.Windows.Documents.List;
using WpfParagraph = System.Windows.Documents.Paragraph;
using WpfSection = System.Windows.Documents.Section;

namespace FreeW.App.Host.Editing;

/// <summary>
/// Incremental, layout-only page assignment for the paged editor: the same result as
/// <see cref="PaginationEngine.ComputeBlockPageAssignment(DocumentView, out int, List{PaginationEngine.SegmentPagination}?, bool)"/>
/// with <c>layoutOnly</c>, computed from what changed since the previous call.
/// <list type="bullet">
///   <item><b>Range render cache.</b> The tag-free layout render is kept per render unit (one model
///   block, or one run of list paragraphs that renders as one WPF List), keyed by the unit's model block
///   instances plus a signature of the document context its render reads (list numbering, preserved
///   numbering markers, note numbers, a table's leading-content estimate). Missing units are rendered
///   in contiguous ranges through <see cref="DocumentView.RenderBodyUnitRange"/>; contextual spacing and
///   section-break flags are applied when a unit is placed, so a cached unit never carries its old
///   neighbours' effects.</item>
///   <item><b>Resumable pagination.</b> Every page (a pass of the per-page footnote path, or a page of a
///   plain flow) records the state it started from. After an edit pagination restarts at the last page
///   that starts on a whole block before the page holding the first changed block, and stops as soon as
///   a page starts on an unchanged block with the same state as in the previous run (stabilisation);
///   the rest of the previous result is reused, shifted.</item>
///   <item><b>Windowed layout.</b> Only the blocks a page needs are laid out (the page plus two more),
///   so neither restart nor first pages wait for the whole document.</item>
/// </list>
/// The cache is valid only while the model changes by whole-block replacement (the paged editor's own
/// commits, and undo/redo of them); <see cref="Invalidate"/> must be called on any other model change.
/// W12: inline page/column-break fragments (a fragment group is one rendered block; its cuts are located
/// in the model paragraph), page-type section breaks next to tables, Number lists restarted by an override,
/// page-anchored wrap reservations (part of each unit's signature) and multi-column footnoted sections
/// (one uniform reserve, as the full computation sizes it) are laid out here too. Only outline collapse
/// and non-paragraph/table blocks still fall back to the full computation.
/// </summary>
internal sealed class PagedLayoutSession
{
    /// <summary>What the last <see cref="ComputeAssignment"/> did.</summary>
    internal sealed record LayoutStatistics(
        bool Incremental,
        string? FallbackReason,
        int UnitsRendered,
        int UnitsReused,
        int PagesLaidOut,
        int PagesReused);

    private readonly DocumentView _source;
    private DocumentView? _twin;
    private TextDocument? _boundModel;
    private readonly Dictionary<ModelBlock, CachedUnit> _cache = new(ReferenceEqualityComparer.Instance);
    private RunResult? _last;

    // Per-run working state.
    private UnitPlan[] _plans = [];
    private PlacedUnit?[] _placed = [];
    private int[] _unitOfRendered = [];
    private int _unitsRendered;
    private int _unitsReused;
    private int _pagesLaidOut;
    private int _pagesReused;

    internal PagedLayoutSession(DocumentView source)
    {
        _source = source;
    }

    internal LayoutStatistics LastStatistics { get; private set; } = new(false, "not run", 0, 0, 0, 0);

    /// <summary>Units rendered together when pagination reaches one that is not cached.</summary>
    internal static int RenderAheadUnits { get; set; } = 8;

    /// <summary>Forgets every cached render and the previous pagination (cancels a run in progress).</summary>
    internal void Invalidate()
    {
        CancelActiveRun();
        ClearCaches();
    }

    private void ClearCaches()
    {
        _cache.Clear();
        _last = null;
        _twin = null;
        _boundModel = null;
    }

    private LayoutRun? _activeRun;

    /// <summary>The run in progress, if any.</summary>
    internal LayoutRun? ActiveRun => _activeRun;

    /// <summary>Cancels the run in progress (its partial result is discarded; the previous run stays the base).</summary>
    internal void CancelActiveRun()
    {
        var run = _activeRun;
        _activeRun = null;
        run?.Cancel();
    }

    /// <summary>
    /// Each top-level model block's 0-based page and the physical body page count, identical to the full
    /// layout-only page assignment.
    /// </summary>
    internal int[] ComputeAssignment(out int totalPageCount)
    {
        var run = ComputeRun();
        totalPageCount = run.TotalPageCount;
        return run.Assignment;
    }

    /// <summary>A complete pagination of the current model (its assignment, rendered pages and cuts).</summary>
    internal LayoutRun ComputeRun()
    {
        var run = BeginRun();
        run.RunToEnd();
        return run;
    }

    /// <summary>
    /// Starts a stepwise pagination of the current model (cancelling any run in progress). Each
    /// <see cref="LayoutRun.Step"/> lays out about one page, so a caller can paginate only as far as it
    /// needs now and continue the rest later; pages before <see cref="LayoutRun.FinalPageCount"/> are
    /// final while the run is in progress. The model must not change while the run is in progress.
    /// </summary>
    internal LayoutRun BeginRun()
    {
        CancelActiveRun();
        var run = new LayoutRun(this);
        _activeRun = run;
        run.Attach(RunSteps(run));
        return run;
    }

    private void OnRunEnded(LayoutRun run)
    {
        if (ReferenceEquals(_activeRun, run))
            _activeRun = null;
        _placed = [];
    }

    private void FallBack(LayoutRun run, Exception ex)
    {
        if (ReferenceEquals(_activeRun, run))
            _activeRun = null;
        Invalidate();
        var reason = ex is UnsupportedException unsupported ? unsupported.Message : ex.GetType().Name + ": " + ex.Message;
        LastStatistics = new LayoutStatistics(false, reason, 0, 0, 0, 0);
        run.Assignment = PaginationEngine.ComputeBlockPageAssignment(_source, out var total, null, layoutOnly: true);
        run.TotalPageCount = total;
        // The full computation reports pages per model block only: no rendered pages, no cuts.
        run.RenderedPages = [];
        run.Cuts = [];
    }

    /// <summary>
    /// One pagination of the model, advanced a page at a time. Pages before <see cref="FinalPageCount"/>
    /// and the model blocks before <see cref="FrontierModelBlock"/> have their final page; once
    /// <see cref="IsComplete"/>, <see cref="Assignment"/> is the whole result (identical to
    /// <see cref="ComputeAssignment"/>).
    /// </summary>
    internal sealed class LayoutRun
    {
        private readonly PagedLayoutSession _session;
        private IEnumerator<bool>? _steps;
        private int[] _completedGlobalPage = [];

        internal LayoutRun(PagedLayoutSession session) => _session = session;

        internal void Attach(IEnumerable<bool> steps) => _steps = steps.GetEnumerator();

        internal bool IsComplete { get; private set; }

        internal bool IsCancelled { get; private set; }

        internal int[] Assignment { get; set; } = [];

        internal int TotalPageCount { get; set; } = 1;

        // Progress, written by the run.
        internal int[] RenderedStartOfModel = [];
        internal int RenderedCount;
        internal int FrontierRendered;
        internal int FrontierPage;
        internal SegmentResult? CurrentSegment;
        internal int CurrentSegmentOffset;

        /// <summary>The longest single step so far (with <see cref="PagedEditDiagnostics.Enabled"/>).</summary>
        internal double LongestStepMs { get; private set; }

        /// <summary>Pages whose set of starting blocks is final.</summary>
        internal int FinalPageCount => IsComplete ? TotalPageCount : FrontierPage;

        /// <summary>The first model block whose page is not final yet (the model's block count once complete).</summary>
        internal int FrontierModelBlock
        {
            get
            {
                if (IsComplete)
                    return Assignment.Length;
                var m = 0;
                while (m < RenderedStartOfModel.Length && RenderedStartOfModel[m] < FrontierRendered)
                    m++;
                return m;
            }
        }

        /// <summary>The final page of every model block before <see cref="FrontierModelBlock"/> (-1 after it).</summary>
        internal int[] PartialAssignment()
        {
            if (IsComplete)
                return Assignment;
            var result = new int[RenderedStartOfModel.Length];
            var frontier = FrontierModelBlock;
            for (var m = 0; m < result.Length; m++)
            {
                if (m >= frontier)
                {
                    result[m] = -1;
                    continue;
                }
                var r = RenderedStartOfModel[m];
                var segment = CurrentSegment;
                result[m] = segment is not null && r >= segment.RenderedStart
                    ? CurrentSegmentOffset + segment.LocalPage[r - segment.RenderedStart]
                    : r < _completedGlobalPage.Length ? _completedGlobalPage[r] : 0;
            }
            return result;
        }

        internal void OnSegmentCompleted(SegmentResult segment, int offset)
        {
            if (_completedGlobalPage.Length != RenderedCount)
                Array.Resize(ref _completedGlobalPage, RenderedCount);
            for (var r = segment.RenderedStart; r < segment.RenderedEnd; r++)
                _completedGlobalPage[r] = offset + segment.LocalPage[r - segment.RenderedStart];
            _completedCuts.AddRange(ShiftCuts(segment.Cuts, 0, offset));
            CurrentSegment = null;
        }

        private readonly List<RenderedCut> _completedCuts = [];

        /// <summary>
        /// Once complete: the page each top-level rendered block starts on (empty when the run fell back
        /// to the full computation, which reports model blocks only).
        /// </summary>
        internal int[] RenderedPages { get; set; } = [];

        /// <summary>Once complete: every page that starts inside a rendered block (global pages, in order).</summary>
        internal List<RenderedCut> Cuts { get; set; } = [];

        /// <summary>The start page of every rendered block before <see cref="FrontierRendered"/> (-1 after it).</summary>
        internal int[] PartialRenderedPages()
        {
            if (IsComplete)
                return RenderedPages;
            var result = new int[RenderedCount];
            for (var r = 0; r < result.Length; r++)
            {
                if (r >= FrontierRendered)
                {
                    result[r] = -1;
                    continue;
                }
                var segment = CurrentSegment;
                result[r] = segment is not null && r >= segment.RenderedStart
                    ? CurrentSegmentOffset + segment.LocalPage[r - segment.RenderedStart]
                    : r < _completedGlobalPage.Length ? _completedGlobalPage[r] : 0;
            }
            return result;
        }

        /// <summary>The cuts of the final pages and of the page the frontier starts (global pages).</summary>
        internal List<RenderedCut> PartialCuts()
        {
            if (IsComplete)
                return Cuts;
            var result = new List<RenderedCut>(_completedCuts);
            if (CurrentSegment is { } segment)
                result.AddRange(ShiftCuts(segment.Cuts, 0, CurrentSegmentOffset));
            result.RemoveAll(cut => cut.Page > FinalPageCount);
            return result;
        }

        /// <summary>Lays out about one more page. Returns true once the run is complete.</summary>
        internal bool Step()
        {
            if (IsComplete || IsCancelled)
                return IsComplete;
            var clock = PagedEditDiagnostics.StartClock();
            try
            {
                if (!_steps!.MoveNext())
                    Finish();
                if (clock is not null)
                    LongestStepMs = Math.Max(LongestStepMs, clock.Elapsed.TotalMilliseconds);
            }
            catch (Exception ex)
            {
                DisposeSteps();
                _session.FallBack(this, ex);
                Finish();
            }
            return IsComplete;
        }

        internal void RunToEnd()
        {
            while (!Step() && !IsCancelled)
            {
            }
        }

        /// <summary>Steps until <paramref name="done"/> holds, the run completes, or <paramref name="budget"/> elapses.</summary>
        internal void RunUntil(Func<LayoutRun, bool> done, TimeSpan? budget = null)
        {
            var clock = budget is null ? null : System.Diagnostics.Stopwatch.StartNew();
            while (!IsComplete && !IsCancelled && !done(this))
            {
                Step();
                if (clock is not null && clock.Elapsed >= budget!.Value)
                    break;
            }
        }

        private void Finish()
        {
            DisposeSteps();
            IsComplete = true;
            FrontierPage = TotalPageCount;
            _session.OnRunEnded(this);
        }

        internal void Cancel()
        {
            if (IsComplete || IsCancelled)
                return;
            IsCancelled = true;
            DisposeSteps();
            _session.OnRunEnded(this);
        }

        private void DisposeSteps()
        {
            var steps = _steps;
            _steps = null;
            try
            {
                steps?.Dispose();
            }
            catch
            {
                // Releasing the layout flows of an abandoned run must never fail the caller.
            }
        }
    }

    internal sealed class UnsupportedException(string message) : Exception(message);

    // ── model scan ──────────────────────────────────────────────────────────────────────────────────

    /// <summary>One render unit of the current model and what its render depends on.</summary>
    internal sealed class UnitPlan
    {
        public int Start;
        public int End;
        public ModelBlock[] Blocks = [];
        public string? Signature;               // null: never cached (fields, comments, controls)
        public DocumentView.BodyRenderUnitKind Kind;
        public int PredictedRenderedCount;
        public int RenderedStart;
        public bool[] SectionFlags = [];        // per model paragraph of the unit: break page before
        public string? WrapSignature;           // page-anchored wrap reservations the unit's render reads
    }

    /// <summary>A cached render of one unit, exactly as the range render produced it.</summary>
    private sealed class CachedUnit
    {
        public ModelBlock[] Blocks = [];
        public string Signature = "";
        public List<WpfBlock> TopBlocks = [];
        public Thickness NaturalMargin;
        public List<(WpfBlock Block, bool BreakPageBefore)> NaturalBreaks = [];
        public List<WpfParagraph> RenderedParagraphs = [];
    }

    /// <summary>A unit prepared for this run's layout: its blocks with this run's context applied.</summary>
    private sealed class PlacedUnit
    {
        public List<WpfBlock> TopBlocks = [];
        public CachedUnit Source = null!;
    }

    private static string? UnitSignatureContext(
        TextDocument model,
        int start,
        int end,
        IReadOnlyList<DocumentListMarkerPlan>? listPlans,
        IReadOnlyDictionary<int, PreservedNumberingMarkerPlan> preserved,
        IReadOnlyDictionary<int, int> footnoteSequence,
        IReadOnlyDictionary<int, int> endnoteSequence,
        bool signTableIndex,
        double[] leadingHeights)
    {
        var builder = new StringBuilder();
        for (var index = start; index < end; index++)
        {
            var block = model.Blocks[index];
            switch (block)
            {
                case ModelParagraph paragraph:
                    if (!AppendParagraphContext(builder, paragraph, model, footnoteSequence, endnoteSequence))
                        return null;
                    break;
                case ModelTable table:
                    builder.Append("T:").Append(leadingHeights[index].ToString("R"));
                    if (signTableIndex)
                        builder.Append('@').Append(index);
                    foreach (var row in table.Rows)
                        foreach (var cell in row.Cells)
                            foreach (var cellParagraph in cell.Paragraphs)
                                if (!AppendParagraphContext(builder, cellParagraph, model, footnoteSequence, endnoteSequence))
                                    return null;
                    break;
                default:
                    return null;
            }

            if (preserved.TryGetValue(index, out var marker))
                builder.Append("|P:").Append(marker);
            builder.Append(';');
        }

        if (listPlans is not null)
        {
            foreach (var plan in listPlans)
                builder.Append("|L:").Append(plan);
        }

        return builder.ToString();
    }

    private static bool AppendParagraphContext(
        StringBuilder builder,
        ModelParagraph paragraph,
        TextDocument model,
        IReadOnlyDictionary<int, int> footnoteSequence,
        IReadOnlyDictionary<int, int> endnoteSequence)
    {
        if (paragraph.SpanningFieldStart is not null || paragraph.SpanningFieldOwner is not null)
            return false;

        foreach (var run in paragraph.Runs)
        {
            // Field results, comment marks and content controls resolve against the whole document (or
            // carry block positions); such units are rendered afresh every time.
            if (run.FieldKind != RunFieldKind.None
                || run.ComplexField is not null
                || run.CrossReference is not null
                || run.TableFormula is not null
                || run.Citation is not null
                || run.CommentId is not null
                || run.IsCommentReference
                || run.Control is not null)
            {
                return false;
            }

            if (run.FootnoteId is { } footnoteId)
            {
                builder.Append("F").Append(footnoteSequence.TryGetValue(footnoteId, out var sequence) ? sequence : -1)
                    .Append('/').Append(model.FootnoteNumbering.GetHashCode());
            }
            if (run.EndnoteId is { } endnoteId)
            {
                builder.Append("E").Append(endnoteSequence.TryGetValue(endnoteId, out var sequence) ? sequence : -1)
                    .Append('/').Append(model.EndnoteNumbering.GetHashCode());
            }
        }

        return true;
    }

    internal static UnitPlan[] BuildUnitPlans(
        TextDocument model,
        bool signTableIndex = false,
        IReadOnlyDictionary<int, string>? wrapSignatures = null)
    {
        var blocks = model.Blocks;
        // A later table's placement depends on earlier floating tables, not just its own
        // render signature. Until page checkpoints carry that state, use full pagination.
        if (DocumentView.HasFloatingTableCollisionDependencies(model))
            throw new UnsupportedException("floating-table collision placement requires full pagination");
        var plans = new List<UnitPlan>();
        // One pass for every table's leading-content estimate (it was one pass over the prefix per table).
        var leadingHeights = DocumentViewLayoutPlanner.EstimateLeadingContentHeightsDip(model);
        var inlineFragments = DocumentView.HasRendererInlineFlowBreakFragments(model);
        var sequence = new DocumentListMarkerSequencePlanner(
            model.MultiLevelList.NumberFormats, model.MultiLevelList.LevelTexts);
        var preserved = PreservedNumberingMarkerPlanner.Build(model);
        var footnoteSequence = model.Footnotes.Count > 0
            ? DocumentNoteRegionPlanner.ComputeSequenceById(model, isFootnote: true)
            : new Dictionary<int, int>();
        var endnoteSequence = model.Endnotes.Count > 0
            ? DocumentNoteRegionPlanner.ComputeSequenceById(model, isFootnote: false)
            : new Dictionary<int, int>();

        // Section-break flags: the paragraph (in paragraph order, tables skipped) after a page-type
        // section break starts a new page -- PaginationEngine.ApplySectionBreakFlags.
        var flagNextParagraph = false;
        var renderedIndex = 0;
        var i = 0;
        while (i < blocks.Count)
        {
            var plan = new UnitPlan { Start = i, RenderedStart = renderedIndex };
            List<DocumentListMarkerPlan>? listPlans = null;
            if (blocks[i] is ModelParagraph { Formatting.ListKind: not ListKind.None } first)
            {
                var kind = first.Formatting.ListKind;
                listPlans = [];
                while (i < blocks.Count
                    && blocks[i] is ModelParagraph { Formatting.ListKind: var k } listParagraph
                    && k == kind
                    && (listPlans.Count == 0
                        || kind != ListKind.Number
                        || !listParagraph.Formatting.ListStartOverride.HasValue))
                {
                    listPlans.Add(sequence.Advance(listParagraph));
                    i++;
                }

                plan.Kind = kind == ListKind.MultiLevel
                    && listPlans.Count == 1
                    && string.Equals(first.StyleId, "Heading1", StringComparison.OrdinalIgnoreCase)
                        ? DocumentView.BodyRenderUnitKind.Transparent
                        : DocumentView.BodyRenderUnitKind.Reset;
                plan.PredictedRenderedCount = 1;
            }
            else if (blocks[i] is ModelTable table)
            {
                TableCellListMarkerPlanner.AdvanceThroughTable(table, sequence);
                plan.Kind = DocumentView.BodyRenderUnitKind.Reset;
                plan.PredictedRenderedCount = PaginationEngine.RenderedTopLevelBlockCount(model, table, i);
                // A page-type break directly before a table is the table's own page start (see
                // PaginationEngine.ApplyTableSectionBreakFlags); it does not carry on to the next paragraph.
                flagNextParagraph = false;
                i++;
            }
            else if (blocks[i] is ModelParagraph bodyParagraph)
            {
                // A paragraph the pagination render splits at inline page/column breaks renders as one
                // group of fragments, outside contextual spacing (DocumentView.RenderBodyUnits).
                plan.Kind = inlineFragments && bodyParagraph.Runs.Any(run => run.IsPageBreak || run.IsColumnBreak)
                    ? DocumentView.BodyRenderUnitKind.Reset
                    : DocumentView.BodyRenderUnitKind.BodyParagraph;
                plan.PredictedRenderedCount = 1;
                i++;
            }
            else
            {
                throw new UnsupportedException("non-paragraph, non-table block");
            }

            plan.End = i;
            plan.Blocks = new ModelBlock[plan.End - plan.Start];
            for (var b = plan.Start; b < plan.End; b++)
                plan.Blocks[b - plan.Start] = blocks[b];

            var paragraphCount = plan.Blocks.Count(block => block is ModelParagraph);
            plan.SectionFlags = new bool[paragraphCount];
            var p = 0;
            foreach (var block in plan.Blocks)
            {
                if (block is not ModelParagraph paragraph)
                    continue;
                plan.SectionFlags[p++] = flagNextParagraph;
                flagNextParagraph = PaginationEngine.IsPageTypeSectionBreak(paragraph.SectionBreak);
            }

            plan.Signature = UnitSignatureContext(
                model, plan.Start, plan.End, listPlans, preserved, footnoteSequence, endnoteSequence, signTableIndex, leadingHeights);
            if (wrapSignatures is not null)
            {
                var wraps = new StringBuilder();
                for (var b = plan.Start; b < plan.End; b++)
                {
                    if (wrapSignatures.TryGetValue(b, out var wrap))
                        wraps.Append(b - plan.Start).Append('=').Append(wrap).Append(';');
                }
                if (wraps.Length > 0)
                {
                    plan.WrapSignature = wraps.ToString();
                    if (plan.Signature is not null)
                        plan.Signature += "|W:" + plan.WrapSignature;
                }
            }
            renderedIndex += plan.PredictedRenderedCount;
            plans.Add(plan);
        }

        return plans.ToArray();
    }

    // ── unit materialisation ────────────────────────────────────────────────────────────────────────

    private bool IsCached(UnitPlan plan) =>
        plan.Signature is not null
        && _cache.TryGetValue(plan.Blocks[0], out var cached)
        && cached.Signature == plan.Signature
        && cached.Blocks.AsSpan().SequenceEqual(plan.Blocks);

    /// <summary>Renders (or takes from the cache) units <paramref name="from"/>..<paramref name="to"/> (exclusive).</summary>
    private void EnsurePlaced(int from, int to)
    {
        to = Math.Min(to, _plans.Length);
        var u = from;
        while (u < to)
        {
            if (_placed[u] is not null)
            {
                u++;
                continue;
            }

            if (IsCached(_plans[u]))
            {
                _placed[u] = Place(u, _cache[_plans[u].Blocks[0]]);
                _unitsReused++;
                u++;
                continue;
            }

            // A contiguous range of units that need rendering, rendered in one pass.
            var rangeEnd = u + 1;
            while (rangeEnd < to && _placed[rangeEnd] is null && !IsCached(_plans[rangeEnd]))
                rangeEnd++;
            RenderUnits(u, rangeEnd);
            for (var k = u; k < rangeEnd; k++)
                _placed[k] = Place(k, _cache[_plans[k].Blocks[0]]);
            u = rangeEnd;
        }
    }

    private void RenderUnits(int fromUnit, int toUnit)
    {
        var units = _twin!.RenderBodyUnitRange(_plans[fromUnit].Start, _plans[toUnit - 1].End);
        if (units.Count != toUnit - fromUnit)
            throw new UnsupportedException("range render produced a different unit split");

        for (var k = 0; k < units.Count; k++)
        {
            var plan = _plans[fromUnit + k];
            var unit = units[k];
            if (unit.Start != plan.Start || unit.End != plan.End || unit.Kind != plan.Kind)
                throw new UnsupportedException("range render produced a different unit split");
            if (unit.Blocks.Count != plan.PredictedRenderedCount)
                throw new UnsupportedException("rendered block count differs from the prediction");

            var cached = new CachedUnit
            {
                Blocks = plan.Blocks,
                Signature = plan.Signature ?? "",
                TopBlocks = unit.Blocks.ToList(),
                NaturalMargin = unit.Blocks[0].Margin
            };
            foreach (var block in cached.TopBlocks)
            {
                PaginationEngine.ClearTags(block);
                cached.NaturalBreaks.Add((block, block.BreakPageBefore));
                foreach (var paragraph in NestedParagraphs(block))
                    cached.NaturalBreaks.Add((paragraph, paragraph.BreakPageBefore));
            }
            foreach (var block in cached.TopBlocks)
            {
                // One rendered paragraph per model paragraph: the fragments after the first of a paragraph
                // split at inline breaks continue it.
                if (block is WpfParagraph paragraph)
                    cached.RenderedParagraphs.Add(paragraph);
                else
                    cached.RenderedParagraphs.AddRange(NestedParagraphs(block)
                        .Where(nested => !DocumentView.IsInlineBreakContinuationFragment(nested)));
            }
            if (cached.RenderedParagraphs.Count != plan.SectionFlags.Length)
                throw new UnsupportedException("rendered paragraphs do not pair with model paragraphs");

            // Uncacheable units still go through the cache for this run; a later run renders them again
            // because their (null) signature never matches.
            _cache[plan.Blocks[0]] = cached;
            _unitsRendered++;
        }
    }

    /// <summary>The paragraphs inside a top-level list or section (an inline-break fragment group); never a table's.</summary>
    private static IEnumerable<WpfParagraph> NestedParagraphs(WpfBlock block)
    {
        switch (block)
        {
            case WpfList list:
                foreach (var paragraph in EnumerateListParagraphs(list))
                    yield return paragraph;
                break;
            case WpfSection section:
                foreach (var child in section.Blocks)
                {
                    if (child is WpfParagraph paragraph)
                        yield return paragraph;
                    else
                        foreach (var nested in NestedParagraphs(child))
                            yield return nested;
                }
                break;
        }
    }

    private static IEnumerable<WpfParagraph> EnumerateListParagraphs(WpfList list)
    {
        foreach (var item in list.ListItems)
        {
            foreach (var block in item.Blocks)
            {
                if (block is WpfParagraph paragraph)
                    yield return paragraph;
                else if (block is WpfList nested)
                    foreach (var nestedParagraph in EnumerateListParagraphs(nested))
                        yield return nestedParagraph;
            }
        }
    }

    /// <summary>
    /// Readies a cached unit for this run: detached from wherever an earlier layout left it, its own
    /// page-break flags restored, then this run's contextual spacing and section-break flags applied.
    /// </summary>
    private PlacedUnit Place(int unitIndex, CachedUnit cached)
    {
        foreach (var block in cached.TopBlocks)
            Detach(block);
        foreach (var (block, breakBefore) in cached.NaturalBreaks)
            block.BreakPageBefore = breakBefore;

        var plan = _plans[unitIndex];
        if (plan.Kind == DocumentView.BodyRenderUnitKind.BodyParagraph)
        {
            var paragraph = (WpfParagraph)cached.TopBlocks[0];
            var margin = cached.NaturalMargin;
            var model = (ModelParagraph)plan.Blocks[0];
            var top = margin.Top;
            var bottom = margin.Bottom;
            if (PreviousBodyParagraph(unitIndex) is { } previous
                && DocumentView.SuppressesContextualSpacingForLayout(previous, model, _boundModel!))
                top = 0;
            if (NextBodyParagraph(unitIndex) is { } next
                && DocumentView.SuppressesContextualSpacingForLayout(model, next, _boundModel!))
                bottom = 0;
            paragraph.Margin = new Thickness(margin.Left, top, margin.Right, bottom);
        }

        for (var p = 0; p < plan.SectionFlags.Length; p++)
        {
            if (plan.SectionFlags[p])
                cached.RenderedParagraphs[p].BreakPageBefore = true;
        }

        return new PlacedUnit { TopBlocks = cached.TopBlocks, Source = cached };
    }

    private ModelParagraph? PreviousBodyParagraph(int unitIndex)
    {
        for (var u = unitIndex - 1; u >= 0; u--)
        {
            switch (_plans[u].Kind)
            {
                case DocumentView.BodyRenderUnitKind.Transparent:
                    continue;
                case DocumentView.BodyRenderUnitKind.BodyParagraph:
                    return (ModelParagraph)_plans[u].Blocks[0];
                default:
                    return null;
            }
        }
        return null;
    }

    private ModelParagraph? NextBodyParagraph(int unitIndex)
    {
        for (var u = unitIndex + 1; u < _plans.Length; u++)
        {
            switch (_plans[u].Kind)
            {
                case DocumentView.BodyRenderUnitKind.Transparent:
                    continue;
                case DocumentView.BodyRenderUnitKind.BodyParagraph:
                    return (ModelParagraph)_plans[u].Blocks[0];
                default:
                    return null;
            }
        }
        return null;
    }

    private static void Detach(WpfBlock block)
    {
        switch (block.Parent)
        {
            case FlowDocument flow:
                flow.Blocks.Remove(block);
                break;
            case WpfSection section:
                section.Blocks.Remove(block);
                break;
            case ListItem item:
                item.Blocks.Remove(block);
                break;
            case System.Windows.Documents.TableCell cell:
                cell.Blocks.Remove(block);
                break;
        }
    }

    /// <summary>The top-level rendered block <paramref name="renderedIndex"/>, rendering its unit on demand.</summary>
    private WpfBlock RenderedBlock(int renderedIndex)
    {
        var unit = _unitOfRendered[renderedIndex];
        if (_placed[unit] is null)
        {
            // Render ahead: neighbouring missing units in one range keeps the render passes few, and a
            // short range keeps one pagination step (the unit of background work) short.
            EnsurePlaced(unit, Math.Min(_plans.Length, unit + RenderAheadUnits));
        }
        var placed = _placed[unit]!;
        return placed.TopBlocks[renderedIndex - _plans[unit].RenderedStart];
    }

    /// <summary>The model block whose footnotes a rendered block carries (PaginationEngine's renderedOwners).</summary>
    private ModelBlock OwnerOf(int renderedIndex)
    {
        var plan = _plans[_unitOfRendered[renderedIndex]];
        // A list run maps every paragraph to the one List; only its last paragraph owns the rendered
        // block in the full computation's owner table.
        return plan.Blocks[^1];
    }

    /// <summary>Evicts the unit of a rendered paragraph the pagination split (its content moved).</summary>
    private void EvictRendered(int renderedIndex)
    {
        var plan = _plans[_unitOfRendered[renderedIndex]];
        _cache.Remove(plan.Blocks[0]);
    }

    // ── run state ───────────────────────────────────────────────────────────────────────────────────

    internal sealed record CarryLink(int[] FootnoteIds, double BandHeightDip, int PageNumber);

    /// <summary>The state a pass (footnote path) or page (plain path) starts from.</summary>
    internal sealed record PassRecord(
        int StartRendered,          // first rendered block of the pass (fresh start) or of its remainder
        bool StartsWithRemainder,   // the pass begins with the rest of a paragraph split on the page before
        double CarriedNoteDip,
        CarryLink[] CarryChain,
        int LocalPageStart)
    {
        /// <summary>
        /// Plain path only: when the page starts with the rest of block <c>StartRendered - 1</c> and that rest is
        /// exactly an inline page-break fragment (a forced page start), the index of that fragment in the
        /// block's fragment group; otherwise 0. A forced page start depends on nothing before it, so layout can
        /// restart (and stop, once it matches the previous run) there although the page starts mid-block.
        /// </summary>
        public int HardFragment { get; init; }
    }

    internal enum SegmentMode
    {
        Empty,
        ZeroHeight,
        Plain,
        Footnote
    }

    internal sealed class SegmentResult
    {
        public int RenderedStart;
        public int RenderedEnd;
        public PageSettings Page = null!;
        public SegmentMode Mode;
        public int PageCount;
        public int[] LocalPage = [];          // per rendered block of the segment
        public List<PassRecord> Passes = [];
        public bool UsesFootnotePath;
        public int DecisionFrontier;         // rendered index (exclusive) the footnote-path decision read
        public double UniformReserveDip;     // a multi-column footnoted section's uniform note reserve
        public List<RenderedCut> Cuts = [];   // pages (segment-local) that start inside a rendered block
    }

    private sealed class RunResult
    {
        public TextDocument Model = null!;
        public UnitPlan[] Plans = [];
        public int RenderedCount;
        public List<SegmentResult> Segments = [];
    }

    // ── the run ─────────────────────────────────────────────────────────────────────────────────────

    private IEnumerable<bool> RunSteps(LayoutRun runState)
    {
        runState.TotalPageCount = 1;
        _unitsRendered = _unitsReused = _pagesLaidOut = _pagesReused = 0;
        var model = _source.Model;
        if (model.Blocks.Count == 0)
        {
            LastStatistics = new LayoutStatistics(true, null, 0, 0, 0, 0);
            runState.Assignment = [];
            yield break;
        }

        if (PaginationEngine.UseReferencePagination)
            throw new UnsupportedException("reference pagination requested");
        if (_source.HasHiddenOutlineBlocks)
            throw new UnsupportedException("outline levels collapsed");
        if (!ReferenceEquals(_boundModel, model) || _twin is null)
        {
            ClearCaches();
            _twin = _source.CreateLayoutRenderTwin(renderBody: false)
                ?? throw new UnsupportedException("no layout twin");
            _boundModel = model;
        }

        // Page-anchored wrap reservations are placed by estimated page position, so a block's render can
        // change with edits far before it: the reservations each unit reads are part of its signature.
        _plans = BuildUnitPlans(model, wrapSignatures: _twin.BuildLeadingWrapSignatures());
        _placed = new PlacedUnit?[_plans.Length];
        var renderedCount = _plans.Length == 0 ? 0 : _plans[^1].RenderedStart + _plans[^1].PredictedRenderedCount;
        _unitOfRendered = new int[renderedCount];
        var renderedStartOfModel = new int[model.Blocks.Count];
        for (var u = 0; u < _plans.Length; u++)
        {
            for (var r = 0; r < _plans[u].PredictedRenderedCount; r++)
                _unitOfRendered[_plans[u].RenderedStart + r] = u;
            for (var m = _plans[u].Start; m < _plans[u].End; m++)
                renderedStartOfModel[m] = _plans[u].RenderedStart;
        }

        // Units whose render reads document state the scan cannot sign (field results, comment marks,
        // content controls) are rendered every run and signed by the text they resolved to.
        for (var u = 0; u < _plans.Length; u++)
        {
            if (_plans[u].Signature is not null)
                continue;
            EnsurePlaced(u, u + 1);
            var text = new StringBuilder("V:");
            foreach (var block in _placed[u]!.TopBlocks)
                text.Append(new TextRange(block.ContentStart, block.ContentEnd).Text).Append('\u0001');
            if (_plans[u].WrapSignature is { } wrapSignature)
                text.Append("|W:").Append(wrapSignature);
            _plans[u].Signature = text.ToString();
            _cache[_plans[u].Blocks[0]].Signature = _plans[u].Signature!;
        }

        // The full computation pairs model and rendered blocks through its own prediction and, when that
        // misses (a Number list restarted by an override renders as a second List), pairs them by index.
        // Only the predicted case is reproduced here.
        if (PaginationEngine.MapModelBlocksToRenderedBlocks(model, renderedCount) is not { } predictedMap
            || !predictedMap.AsSpan().SequenceEqual(renderedStartOfModel))
        {
            throw new UnsupportedException("model-to-rendered block map not predictable");
        }

        int RenderedBoundary(int modelIndex) =>
            modelIndex < renderedStartOfModel.Length ? renderedStartOfModel[modelIndex] : renderedCount;

        var segments = PaginationEngine.BuildPageSegments(model.Blocks, model.Page)
            .Select(segment => segment with { Start = RenderedBoundary(segment.Start), End = RenderedBoundary(segment.End) })
            .ToList();

        // What changed since the previous run, in units: common prefix and suffix of identical units.
        var last = _last is { } previous && ReferenceEquals(previous.Model, model) ? previous : null;
        var prefixUnits = 0;
        var suffixUnits = 0;
        if (last is not null)
        {
            bool SameUnit(UnitPlan a, UnitPlan b) =>
                a.Signature is not null
                && a.Signature == b.Signature
                && a.PredictedRenderedCount == b.PredictedRenderedCount
                && a.Blocks.AsSpan().SequenceEqual(b.Blocks)
                && a.SectionFlags.AsSpan().SequenceEqual(b.SectionFlags);

            var maxCommon = Math.Min(last.Plans.Length, _plans.Length);
            while (prefixUnits < maxCommon && SameUnit(last.Plans[prefixUnits], _plans[prefixUnits]))
                prefixUnits++;
            while (suffixUnits < maxCommon - prefixUnits
                && SameUnit(last.Plans[^(suffixUnits + 1)], _plans[^(suffixUnits + 1)]))
                suffixUnits++;
        }

        var changedStartRendered = prefixUnits < _plans.Length ? _plans[prefixUnits].RenderedStart : renderedCount;
        var changedEndRendered = suffixUnits > 0 ? _plans[^suffixUnits].RenderedStart : renderedCount;
        var renderedDelta = last is null ? 0 : renderedCount - last.RenderedCount;
        var nothingChanged = last is not null
            && prefixUnits == _plans.Length
            && last.Plans.Length == _plans.Length;

        var run = new RunResult { Model = model, Plans = _plans, RenderedCount = renderedCount };
        var assignment = new int[model.Blocks.Count];
        var pageOffset = 0;
        var reusableSegments = last is not null && last.Segments.Count == segments.Count;
        runState.RenderedStartOfModel = renderedStartOfModel;
        runState.RenderedCount = renderedCount;
        for (var s = 0; s < segments.Count; s++)
        {
            var segment = segments[s];
            runState.FrontierRendered = Math.Min(segment.Start, renderedCount);
            runState.FrontierPage = pageOffset;
            var previousSegment = reusableSegments ? last!.Segments[s] : null;
            if (previousSegment is not null && !ReferenceEquals(previousSegment.Page, segment.Page))
                previousSegment = null;

            SegmentResult result;
            if (previousSegment is not null && nothingChanged)
            {
                result = previousSegment;
                _pagesReused += result.PageCount;
            }
            else if (previousSegment is not null
                && segment.End <= changedStartRendered
                && previousSegment.RenderedStart == segment.Start
                && previousSegment.RenderedEnd == segment.End)
            {
                result = previousSegment; // wholly before the change
                _pagesReused += result.PageCount;
            }
            else if (previousSegment is not null
                && segment.Start >= changedEndRendered
                && previousSegment.RenderedStart + renderedDelta == segment.Start
                && previousSegment.RenderedEnd + renderedDelta == segment.End)
            {
                result = Shift(previousSegment, renderedDelta, 0); // wholly after the change
                _pagesReused += result.PageCount;
            }
            else
            {
                var restartFrom = previousSegment is not null && previousSegment.RenderedStart == segment.Start
                    ? previousSegment
                    : null;
                result = new SegmentResult();
                runState.CurrentSegment = result;
                runState.CurrentSegmentOffset = pageOffset;
                foreach (var step in PaginateSegment(
                    model, segment, restartFrom, changedStartRendered, changedEndRendered, renderedDelta, result, runState, pageOffset))
                {
                    yield return step;
                }
            }

            run.Segments.Add(result);
            runState.OnSegmentCompleted(result, pageOffset);
            pageOffset += result.PageCount;
        }

        var totalPageCount = Math.Max(1, pageOffset);

        // Map rendered pages back to model blocks (PaginationEngine: assignment[m] = page of renderedStart[m]).
        var segmentAssignment = new int[renderedCount];
        var offset = 0;
        foreach (var result in run.Segments)
        {
            for (var r = result.RenderedStart; r < result.RenderedEnd; r++)
                segmentAssignment[r] = offset + result.LocalPage[r - result.RenderedStart];
            offset += result.PageCount;
        }
        for (var m = 0; m < model.Blocks.Count; m++)
        {
            assignment[m] = renderedStartOfModel[m] < segmentAssignment.Length
                ? segmentAssignment[renderedStartOfModel[m]]
                : Math.Max(0, totalPageCount - 1);
        }

        var cuts = new List<RenderedCut>();
        offset = 0;
        foreach (var result in run.Segments)
        {
            cuts.AddRange(ShiftCuts(result.Cuts, 0, offset));
            offset += result.PageCount;
        }

        _last = run;
        LastStatistics = new LayoutStatistics(
            last is not null, null, _unitsRendered, _unitsReused, _pagesLaidOut, _pagesReused);
        runState.Assignment = assignment;
        runState.TotalPageCount = totalPageCount;
        runState.RenderedPages = segmentAssignment;
        runState.Cuts = cuts;
    }

    private static SegmentResult Shift(SegmentResult source, int renderedDelta, int pageDelta) => new()
    {
        RenderedStart = source.RenderedStart + renderedDelta,
        RenderedEnd = source.RenderedEnd + renderedDelta,
        Page = source.Page,
        Mode = source.Mode,
        PageCount = source.PageCount + pageDelta,
        LocalPage = source.LocalPage.Select(page => page + pageDelta).ToArray(),
        Passes = source.Passes.Select(pass => pass with
        {
            StartRendered = pass.StartRendered + renderedDelta,
            LocalPageStart = pass.LocalPageStart + pageDelta
        }).ToList(),
        UsesFootnotePath = source.UsesFootnotePath,
        DecisionFrontier = source.DecisionFrontier + renderedDelta,
        UniformReserveDip = source.UniformReserveDip,
        Cuts = ShiftCuts(source.Cuts, renderedDelta, pageDelta).ToList()
    };

    private static IEnumerable<RenderedCut> ShiftCuts(IEnumerable<RenderedCut> cuts, int renderedDelta, int pageDelta) =>
        cuts.Select(cut => cut with { Page = cut.Page + pageDelta, Rendered = cut.Rendered + renderedDelta });

    /// <summary>
    /// The cut of a page that starts inside <paramref name="block"/>: the first position the paginator
    /// places on <paramref name="page"/>, as a render-independent locator. Null when the block cannot be
    /// split there (the page then shows nothing of it, as before).
    /// </summary>
    private static RenderedCut? CutFor(
        DynamicDocumentPaginator paginator,
        WpfBlock block,
        int rendered,
        int page,
        int recordedPage,
        int contentBase = 0)
    {
        if (!SplitBlocksAcrossPages)
            return null;
        // A row taller than the space left continues on the page cell by cell, as print splits it.
        if (PageSplitter.LocateInsideRow(paginator, block, page) is { } insideRow)
            return new RenderedCut(recordedPage, rendered, insideRow);
        var position = PageSplitter.FirstPositionOnPage(paginator, block, page);
        if (position is null)
            return null;
        if (PageSplitter.Locate(block, position, contentBase) is { } locator)
            return new RenderedCut(recordedPage, rendered, locator);

        // A table whose first row the paginator moved whole to this page (only the table's own edge stays
        // on the page before): all of it is on this page, AtRow(0). A first row merely continuing here
        // (taller than the space left, split mid-row) is not.
        if (PageSplitter.SingleTable(block) is { } table
            && PageSplitter.TableRows(table) is { Count: > 0 } rows
            && position.CompareTo(rows[0].ContentEnd) <= 0)
        {
            try
            {
                if (paginator.GetPageNumber(rows[0].ContentStart) >= page)
                    return new RenderedCut(recordedPage, rendered, CutLocator.AtRow(0));
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
            {
            }
        }
        return null;
    }

    /// <summary>
    /// A table the paginator starts on <paramref name="page"/> (its own top edge) whose rows it moved whole
    /// to a later page: a cut <c>AtRow(0)</c> on that page, so the editor shows the table where its text is.
    /// </summary>
    private static RenderedCut? TableMoveCut(
        DynamicDocumentPaginator paginator,
        WpfBlock block,
        int rendered,
        int page,
        int pageBase)
    {
        if (!SplitBlocksAcrossPages
            || PageSplitter.SingleTable(block) is not { } table
            || PageSplitter.TableRows(table) is not { Count: > 0 } rows
            || FirstContent(rows[0]) is not { } first)
        {
            return null;
        }
        try
        {
            var textPage = paginator.GetPageNumber(first);
            return textPage > page ? new RenderedCut(pageBase + textPage, rendered, CutLocator.AtRow(0)) : null;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            return null;
        }

        // The first text (or embedded object) of the row.
        static TextPointer? FirstContent(System.Windows.Documents.TableRow row)
        {
            for (var pointer = row.ContentStart; pointer is not null && pointer.CompareTo(row.ContentEnd) < 0;
                 pointer = pointer.GetNextContextPosition(LogicalDirection.Forward))
            {
                if (pointer.GetPointerContext(LogicalDirection.Forward) is TextPointerContext.Text or TextPointerContext.EmbeddedElement)
                    return pointer;
            }
            return null;
        }
    }

    /// <summary>
    /// Records where pages start inside a block (the paged editor then splits paragraphs, lists and tables
    /// across pages as print does). Test switch; on by default.
    /// </summary>
    internal static bool SplitBlocksAcrossPages { get; set; } = true;

    // ── one segment ─────────────────────────────────────────────────────────────────────────────────

    private IEnumerable<bool> PaginateSegment(
        TextDocument document,
        PaginationEngine.PageSegment segment,
        SegmentResult? previous,
        int changedStart,
        int changedEnd,
        int renderedDelta,
        SegmentResult result,
        LayoutRun run,
        int pageOffset)
    {
        result.RenderedStart = segment.Start;
        result.RenderedEnd = Math.Max(segment.Start, segment.End);
        result.Page = segment.Page;
        var end = Math.Min(segment.End, _unitOfRendered.Length);
        if (segment.Start >= end)
        {
            result.Mode = SegmentMode.Empty;
            result.RenderedEnd = segment.Start;
            result.PageCount = 0;
            yield break;
        }

        result.RenderedEnd = end;
        result.LocalPage = new int[end - segment.Start];
        var (pageWidth, pageHeight) = PageLayout.PageSizeDip(segment.Page);
        var (left, top, right, bottom) = PageLayout.MarginsDip(segment.Page);
        var (_, contentHeight) = PageLayout.ContentAreaDip(segment.Page);
        if (contentHeight <= 0)
        {
            result.Mode = SegmentMode.ZeroHeight;
            result.PageCount = 1;
            yield break;
        }

        var (runningHeader, runningFooter) = PaginationEngine.ResolveRunningHeaderFooter(document, segment.Page);
        var (topInsetDip, bottomInsetDip) = PrintLayout.ResolveHeaderFooterBodyInsetsDip(
            document, segment.Page, runningHeader, runningFooter);
        top += topInsetDip;
        bottom += bottomInsetDip;
        PaginationEngine.ApplyFirstPageHeaderInset(RenderedBlock(segment.Start), document, segment.Page, topInsetDip);
        var pageSize = new Size(pageWidth, pageHeight);
        var padding = new Thickness(left, top, right, bottom);
        var fontFamily = new System.Windows.Media.FontFamily(document.DefaultRun.FontFamily ?? "Calibri");
        var fontSize = (document.DefaultRun.FontSizePt ?? 11) * PageLayout.PointsToDip(1);

        FlowDocument NewFlow(double reserveDip)
        {
            var flow = new FlowDocument
            {
                PageWidth = pageSize.Width,
                PageHeight = pageSize.Height,
                PagePadding = new Thickness(padding.Left, padding.Top, padding.Right, padding.Bottom + reserveDip),
                FontFamily = fontFamily,
                FontSize = fontSize
            };
            DocumentView.ApplyColumnLayout(flow, segment.Page, useNativeColumnRule: false);
            return flow;
        }

        // Which path: the per-page footnote path when any page of this single-column segment needs a
        // footnote reserve (PaginationEngine.HasPositivePerPageFootnoteReserve), else one plain flow.
        var usesFootnotePath = false;
        var decisionFrontier = end;
        var uniformReserveDip = 0.0;
        if (document.Footnotes.Count > 0)
        {
            var anyReference = false;
            for (var r = segment.Start; r < end && !anyReference; r++)
                anyReference = PaginationEngine.FootnoteIdsInModelBlock(OwnerOf(r)).Any();

            if (segment.Page.ColumnCount > 1)
            {
                // A multi-column section reserves one uniform footnote band, sized from a layout of the
                // whole section (PaginationEngine.ComputeSegmentPageAssignment); the section is then laid
                // out plainly under it.
                if (anyReference)
                {
                    var (contentWidthDip, _) = PageLayout.ContentAreaDip(segment.Page);
                    uniformReserveDip = UniformFootnoteReserve(document, segment, end, NewFlow(0), contentWidthDip);
                    decisionFrontier = end;
                }
            }
            else if (anyReference)
            {
                if (previous is not null && previous.DecisionFrontier <= changedStart)
                {
                    usesFootnotePath = previous.UsesFootnotePath;
                    decisionFrontier = previous.DecisionFrontier;
                }
                else
                {
                    var (contentWidthDip, _) = PageLayout.ContentAreaDip(segment.Page);
                    usesFootnotePath = DecideFootnotePath(
                        document, segment, end, NewFlow(0), contentWidthDip, out decisionFrontier);
                }
            }
        }

        result.UsesFootnotePath = usesFootnotePath;
        result.DecisionFrontier = decisionFrontier;
        result.UniformReserveDip = uniformReserveDip;
        if (previous is not null
            && (previous.UsesFootnotePath != usesFootnotePath || !previous.UniformReserveDip.Equals(uniformReserveDip)))
            previous = null;

        var steps = usesFootnotePath
            ? PaginateFootnotePath(document, segment, end, result, previous, changedStart, changedEnd, renderedDelta, NewFlow, run, pageOffset)
            : PaginatePlain(segment, end, result, previous, changedStart, changedEnd, renderedDelta, () => NewFlow(uniformReserveDip), run, pageOffset);
        result.Mode = usesFootnotePath ? SegmentMode.Footnote : SegmentMode.Plain;
        foreach (var step in steps)
            yield return step;
    }

    /// <summary>
    /// The uniform footnote reserve of a multi-column segment, exactly as
    /// PaginationEngine.ComputeSegmentPageAssignment sizes it: the tallest page's notes in a reserve-free
    /// layout of the whole segment, then refined under that reserve.
    /// </summary>
    private double UniformFootnoteReserve(
        TextDocument document,
        PaginationEngine.PageSegment segment,
        int end,
        FlowDocument flow,
        double contentWidthDip)
    {
        var owners = new List<ModelBlock>(end - segment.Start);
        for (var r = segment.Start; r < end; r++)
        {
            flow.Blocks.Add(RenderedBlock(r));
            owners.Add(OwnerOf(r));
        }

        try
        {
            var bottom = flow.PagePadding.Bottom;
            var reserveDip = PaginationEngine.ComputeMaxPerPageFootnoteReserveDip(flow, owners, document, segment.Page, contentWidthDip);
            if (reserveDip > 0)
            {
                double NeedUnder(double candidateDip)
                {
                    var padding = flow.PagePadding;
                    flow.PagePadding = new Thickness(padding.Left, padding.Top, padding.Right, bottom + candidateDip);
                    return PaginationEngine.ComputeMaxPerPageFootnoteReserveDip(flow, owners, document, segment.Page, contentWidthDip);
                }

                var needUnderFirst = NeedUnder(reserveDip);
                if (needUnderFirst > 0 && needUnderFirst < reserveDip && NeedUnder(needUnderFirst) <= needUnderFirst)
                    reserveDip = needUnderFirst;
            }
            return reserveDip;
        }
        finally
        {
            flow.Blocks.Clear();
        }
    }

    /// <summary>
    /// PaginationEngine.HasPositivePerPageFootnoteReserve over this segment, laying out only as far as
    /// the first page whose notes need a reserve. <paramref name="frontier"/> is the first rendered block
    /// the decision did not depend on.
    /// </summary>
    private bool DecideFootnotePath(
        TextDocument document,
        PaginationEngine.PageSegment segment,
        int end,
        FlowDocument flow,
        double contentWidthDip,
        out int frontier)
    {
        frontier = end;
        const double footnoteFrameClearanceDip = 24.0;
        bool PageNeedsReserve(IReadOnlyList<int> ids)
        {
            if (ids.Count == 0)
                return false;
            var plan = DocumentNoteRegionPlanner.BuildFootnoteRegion(document, ids, pageNumber: 1, contentWidthDip, WpfNoteTextMeasure.Measure);
            return plan.EstimatedHeightDip > 0
                && PaginationEngine.ClampFootnoteReserveDip(plan.EstimatedHeightDip + footnoteFrameClearanceDip, segment.Page) > 0;
        }

        var window = new WindowedFlow(flow, segment.Start, end, RenderedBlock);
        try
        {
            var currentPage = 0;
            var pageIds = new List<int>();
            for (var r = segment.Start; r < end; r++)
            {
                var pageNumber = window.PageOfStart(r);
                if (pageNumber >= 0 && pageNumber != currentPage)
                {
                    if (PageNeedsReserve(pageIds))
                    {
                        // Everything the answer read lies before the window's end.
                        frontier = window.End;
                        return true;
                    }
                    pageIds.Clear();
                    currentPage = pageNumber;
                }

                foreach (var id in PaginationEngine.FootnoteIdsInModelBlock(OwnerOf(r)))
                {
                    if (!pageIds.Contains(id))
                        pageIds.Add(id);
                }
            }

            frontier = end;
            return PageNeedsReserve(pageIds);
        }
        finally
        {
            window.Release();
        }
    }

    /// <summary>
    /// A flow holding rendered blocks <c>start</c>..<c>End</c> of a longer sequence, grown on demand so a
    /// block's page is only read once the flow holds at least one whole page past it: page breaks never
    /// depend on content more than a page ahead.
    /// </summary>
    private sealed class WindowedFlow
    {
        private readonly FlowDocument _flow;
        private readonly int _limit;
        private readonly Func<int, WpfBlock> _blockAt;
        private readonly DynamicDocumentPaginator _paginator;
        private readonly List<WpfBlock> _blocks = [];
        private readonly int _start;

        public WindowedFlow(FlowDocument flow, int start, int limit, Func<int, WpfBlock> blockAt)
        {
            _flow = flow;
            _start = start;
            _limit = limit;
            _blockAt = blockAt;
            var paginator = ((IDocumentPaginatorSource)flow).DocumentPaginator;
            paginator.PageSize = new Size(flow.PageWidth, flow.PageHeight);
            _paginator = (DynamicDocumentPaginator)paginator;
            End = start;
        }

        public int End { get; private set; }

        public FlowDocument Flow => _flow;

        public DynamicDocumentPaginator Paginator => _paginator;

        public WpfBlock this[int renderedIndex] => _blocks[renderedIndex - _start];

        private void Grow(int minimumEnd)
        {
            var target = Math.Min(_limit, Math.Max(minimumEnd, End + Math.Max(24, End - _start)));
            while (End < target)
            {
                var block = _blockAt(End);
                _blocks.Add(block);
                _flow.Blocks.Add(block);
                End++;
            }
        }

        public int PageOf(TextPointer position) => _paginator.GetPageNumber(position);

        /// <summary>The page block <paramref name="renderedIndex"/> starts on, final for the whole sequence.</summary>
        public int PageOfStart(int renderedIndex)
        {
            if (End <= renderedIndex)
                Grow(renderedIndex + 1);
            while (true)
            {
                var page = _paginator.GetPageNumber(this[renderedIndex].ContentStart);
                if (End >= _limit)
                    return page;
                var lastPage = _paginator.GetPageNumber(_blocks[^1].ContentStart);
                if (lastPage >= page + 2)
                    return page;
                Grow(End + 1);
            }
        }

        /// <summary>Makes sure every page up to <paramref name="page"/> is final.</summary>
        public void EnsurePagesFinal(int page)
        {
            while (End < _limit && _paginator.GetPageNumber(_blocks[^1].ContentStart) < page + 2)
                Grow(End + 1);
        }

        public void Release() => _flow.Blocks.Clear();
    }

    // ── plain path ──────────────────────────────────────────────────────────────────────────────────

    private IEnumerable<bool> PaginatePlain(
        PaginationEngine.PageSegment segment,
        int end,
        SegmentResult result,
        SegmentResult? previous,
        int changedStart,
        int changedEnd,
        int renderedDelta,
        Func<FlowDocument> newFlow,
        LayoutRun run,
        int pageOffset)
    {
        // Restart point: the last page of the previous run that started cleanly on a whole block (or exactly
        // on a forced inline-break fragment of one), at least one page before the page holding the first
        // changed block.
        var restart = previous is null ? null : FindPlainRestart(previous, changedStart);
        // A forced-start restart begins inside the block the page continues: that block is laid out again
        // from its top, which is harmless because everything from the forced fragment on depends on nothing
        // before it; only the page numbering is shifted to match.
        var fragmentRestart = restart is { StartsWithRemainder: true, HardFragment: > 0 };
        var startRendered = restart is null ? segment.Start : fragmentRestart ? restart!.StartRendered - 1 : restart!.StartRendered;
        var restartPage = restart?.LocalPageStart ?? 0;
        var pageBase = restartPage;
        if (restart is not null)
        {
            // Blocks before the restart (and, for a forced-start restart, the block that holds it: it starts
            // on an earlier page) keep their previous pages.
            for (var r = segment.Start; r < (fragmentRestart ? startRendered + 1 : startRendered); r++)
                result.LocalPage[r - segment.Start] = previous!.LocalPage[r - segment.Start];
            result.Passes.AddRange(previous!.Passes.TakeWhile(pass => pass.StartRendered < restart.StartRendered));
            result.Cuts.AddRange(previous.Cuts.Where(cut => cut.Page < restartPage
                || (fragmentRestart && cut.Page == restartPage && cut.Rendered == startRendered)));
            _pagesReused += restartPage;
        }

        // A fresh flow already starts a page: an explicit break on its first block would add a blank one.
        var restoreBreaks = new List<WpfBlock>();
        if (restart is not null && RenderedBlock(startRendered) is { } firstBlock)
        {
            if (firstBlock.BreakPageBefore)
            {
                firstBlock.BreakPageBefore = false;
                restoreBreaks.Add(firstBlock);
            }
            if (fragmentRestart && firstBlock is WpfSection { Blocks.FirstBlock: { BreakPageBefore: true } firstChild })
            {
                firstChild.BreakPageBefore = false;
                restoreBreaks.Add(firstChild);
            }
        }

        var flow = newFlow();
        var window = new WindowedFlow(flow, startRendered, end, RenderedBlock);
        var oldCleanStarts = previous?.Passes
            .Where(pass => !pass.StartsWithRemainder)
            .ToDictionary(pass => pass.StartRendered, pass => pass);
        var oldHardStarts = new Dictionary<int, PassRecord>();
        if (previous is not null)
        {
            foreach (var pass in previous.Passes)
            {
                if (pass.HardFragment > 0)
                    oldHardStarts.TryAdd(pass.StartRendered, pass);
            }
        }
        try
        {
            var currentLocal = -1;
            var restartPassPending = false;
            if (fragmentRestart)
            {
                // The forced fragment's page in this flow (the block sits at the top of it) maps to the page
                // it had in the previous run; the block after it starts on the same page, as before.
                var nextPage = window.PageOfStart(startRendered + 1);
                var fragmentPage = RenderedBlock(startRendered) is WpfSection section
                    && restart!.HardFragment < section.Blocks.Count
                        ? window.Paginator.GetPageNumber(section.Blocks.ElementAt(restart.HardFragment).ContentStart)
                        : -1;
                if (fragmentPage < 1 || fragmentPage != nextPage)
                    throw new UnsupportedException("forced-start restart did not reproduce the previous page start");
                pageBase = restartPage - fragmentPage;
                currentLocal = fragmentPage;
                restartPassPending = true;
            }

            for (var r = startRendered; r < end; r++)
            {
                if (fragmentRestart && r == startRendered)
                    continue; // its page was kept from the previous run

                var page = window.PageOfStart(r);
                if (page < 0)
                    page = Math.Max(0, currentLocal);
                if (restartPassPending)
                {
                    restartPassPending = false;
                    if (page == currentLocal)
                    {
                        // The page the restart began on is where block r starts too: the pass the previous run
                        // recorded for it.
                        result.Passes.Add(new PassRecord(r, true, 0, [], pageBase + page) { HardFragment = restart!.HardFragment });
                        _pagesLaidOut++;
                        run.FrontierRendered = r;
                        run.FrontierPage = pageOffset + pageBase + page;
                        yield return false;
                    }
                }
                if (page != currentLocal)
                {
                    // A new page starts at r. Clean when the block before it ended on an earlier page.
                    var clean = r == startRendered
                        || PageSplitter.EndPage(window.Paginator, window[r - 1]) < page;

                    // Every page from the one after the previous block's start up to this one that the
                    // previous block reaches starts inside it.
                    if (r > startRendered)
                    {
                        for (var q = Math.Max(0, currentLocal) + 1; q <= page; q++)
                        {
                            if (q == page && clean)
                                break;
                            if (CutFor(window.Paginator, window[r - 1], r - 1, q, pageBase + q) is { } cut)
                                result.Cuts.Add(cut);
                        }
                    }
                    var hard = clean || r == startRendered ? 0 : HardFragmentStart(window.Paginator, window[r - 1], page);
                    var record = new PassRecord(r, !clean, 0, [], pageBase + page) { HardFragment = hard };
                    PassRecord? old = null;
                    if (previous is not null && r > startRendered)
                    {
                        if (clean && r >= changedEnd && oldCleanStarts!.TryGetValue(r - renderedDelta, out var cleanOld))
                            old = cleanOld;
                        else if (hard > 0 && r - 1 >= changedEnd
                            && oldHardStarts.TryGetValue(r - renderedDelta, out var hardOld) && hardOld.HardFragment == hard)
                            old = hardOld;
                    }
                    if (old is not null)
                    {
                        // Stabilised: from here on the previous run's pages repeat, shifted.
                        var pageDelta = record.LocalPageStart - old.LocalPageStart;
                        for (var k = r; k < end; k++)
                            result.LocalPage[k - segment.Start] = previous!.LocalPage[k - renderedDelta - previous.RenderedStart] + pageDelta;
                        result.Passes.AddRange(previous!.Passes
                            .Skip(previous.Passes.IndexOf(old))
                            .Select(pass => pass with
                            {
                                StartRendered = pass.StartRendered + renderedDelta,
                                LocalPageStart = pass.LocalPageStart + pageDelta
                            }));
                        // The cut of the page a forced fragment starts was just made above.
                        var madeCutOf = hard > 0 ? r - 1 - renderedDelta : -1;
                        result.Cuts.AddRange(ShiftCuts(
                            previous.Cuts.Where(cut => cut.Page >= old.LocalPageStart
                                && !(cut.Page == old.LocalPageStart && cut.Rendered == madeCutOf)), renderedDelta, pageDelta));
                        result.PageCount = previous.PageCount + pageDelta;
                        _pagesReused += previous.PageCount - old.LocalPageStart;
                        yield break;
                    }
                    result.Passes.Add(record);
                    currentLocal = page;
                    _pagesLaidOut++;

                    // Every block before r has its final page, and no later block starts before this page.
                    run.FrontierRendered = r;
                    run.FrontierPage = pageOffset + pageBase + page;
                    yield return false;
                }
                result.LocalPage[r - segment.Start] = pageBase + page;
                if (TableMoveCut(window.Paginator, window[r], r, page, pageBase) is { } moved)
                    result.Cuts.Add(moved);
            }

            // The last block may run on past the page it starts on.
            window.EnsurePagesFinal(int.MaxValue / 4);
            window.Paginator.ComputePageCount();
            var localPageCount = Math.Max(1, window.Paginator.PageCount);
            if (end > startRendered)
            {
                for (var q = Math.Max(0, currentLocal) + 1; q < localPageCount; q++)
                {
                    if (CutFor(window.Paginator, window[end - 1], end - 1, q, pageBase + q) is { } cut)
                        result.Cuts.Add(cut);
                }
            }
            result.PageCount = pageBase + localPageCount;
        }
        finally
        {
            window.Release();
            foreach (var block in restoreBreaks)
                block.BreakPageBefore = true;
        }
    }

    /// <summary>
    /// When the page <paramref name="page"/> starts exactly at an inline page-break fragment of
    /// <paramref name="block"/> (a fragment group whose later paragraphs carry the break), that fragment's
    /// index; otherwise 0.
    /// </summary>
    private static int HardFragmentStart(DynamicDocumentPaginator paginator, WpfBlock block, int page)
    {
        if (block is not WpfSection { Blocks.Count: > 1 } section)
            return 0;
        var children = new List<WpfParagraph>(section.Blocks.Count);
        foreach (var child in section.Blocks)
        {
            if (child is not WpfParagraph paragraph)
                return 0;
            children.Add(paragraph);
        }
        if (PageSplitter.FirstPositionOnPage(paginator, block, page) is not { } position)
            return 0;
        for (var i = 1; i < children.Count; i++)
        {
            var child = children[i];
            if (!child.BreakPageBefore || !DocumentView.IsInlineBreakContinuationFragment(child))
                continue;
            var inGap = position.CompareTo(children[i - 1].ContentEnd) >= 0 && position.CompareTo(child.ContentStart) <= 0;
            var atStart = position.CompareTo(child.ContentStart) >= 0
                && position.CompareTo(child.ContentEnd) <= 0
                && PageSplitter.ContentOffset(child.ContentStart, position) == 0;
            if (inGap || atStart)
                return i;
        }
        return 0;
    }

    private static PassRecord? FindPlainRestart(SegmentResult previous, int changedStart)
    {
        // The page holding the first changed block, then one page back (a keep-with-next chain may pull
        // that page's first lines back), then back to a page that starts on a whole block or exactly on a
        // forced inline-break fragment.
        var holding = -1;
        for (var k = 0; k < previous.Passes.Count; k++)
        {
            if (previous.Passes[k].StartRendered <= changedStart)
                holding = k;
            else
                break;
        }
        for (var k = holding - 1; k >= 1; k--)
        {
            if (!previous.Passes[k].StartsWithRemainder || previous.Passes[k].HardFragment > 0)
                return previous.Passes[k];
        }
        return null;
    }

    // ── per-page footnote path ──────────────────────────────────────────────────────────────────────

    private IEnumerable<bool> PaginateFootnotePath(
        TextDocument document,
        PaginationEngine.PageSegment segment,
        int end,
        SegmentResult result,
        SegmentResult? previous,
        int changedStart,
        int changedEnd,
        int renderedDelta,
        Func<double, FlowDocument> newFlow,
        LayoutRun run,
        int pageOffset)
    {
        const double footnoteFrameClearanceDip = 0.0;
        const double minimumSplitBandDip = 36.0;
        var (contentWidthDip, _) = PageLayout.ContentAreaDip(segment.Page);
        FlowDocument NewPageFlow(double reserveDip)
        {
            var flow = newFlow(reserveDip);
            flow.PagePadding = new Thickness(
                flow.PagePadding.Left, flow.PagePadding.Top, flow.PagePadding.Right,
                flow.PagePadding.Bottom - PaginationEngine.LastLineLeadingAllowanceDip);
            return flow;
        }

        var work = NewPageFlow(0);
        var padding = work.PagePadding;
        var pageSize = new Size(work.PageWidth, work.PageHeight);
        var bodyHeightDip = Math.Max(0, pageSize.Height - padding.Top - padding.Bottom + PaginationEngine.LastLineLeadingAllowanceDip);
        var workPaginator = ((IDocumentPaginatorSource)work).DocumentPaginator;
        workPaginator.PageSize = pageSize;
        var dynamicWork = (DynamicDocumentPaginator)workPaginator;

        var pending = new List<(WpfBlock Block, int Rendered, bool IsContinuation, int ContentBase)>();
        var nextRendered = segment.Start;
        var carriedNoteDip = 0.0;
        var carryChain = new List<(IReadOnlyList<int> FootnoteIds, double BandHeightDip, int PageNumber)>();
        var localPage = 0;
        var skipFragmentsOfUnit = -1;
        var skipFragments = 0;
        var fragmentIndex = new Dictionary<WpfBlock, int>();

        // Restart from the previous run where it is safe: the pass holding the first changed block, one
        // pass back, then back to a pass that starts on a whole block.
        if (previous is not null)
        {
            var holding = -1;
            for (var k = 0; k < previous.Passes.Count; k++)
            {
                if (previous.Passes[k].StartRendered <= changedStart)
                    holding = k;
                else
                    break;
            }
            PassRecord? restart = null;
            var restartIndex = -1;
            for (var k = holding - 1; k >= 1; k--)
            {
                // A pass that starts on a forced inline-break fragment depends on nothing before it either
                // (its carry is in the record), so it is as good a restart as a whole-block start.
                if (!previous.Passes[k].StartsWithRemainder || previous.Passes[k].HardFragment > 0)
                {
                    restart = previous.Passes[k];
                    restartIndex = k;
                    break;
                }
            }

            if (restart is not null)
            {
                var keepHeadBlock = restart.HardFragment > 0 ? 1 : 0;
                for (var r = segment.Start; r < restart.StartRendered + keepHeadBlock; r++)
                    result.LocalPage[r - segment.Start] = previous.LocalPage[r - segment.Start];
                skipFragmentsOfUnit = restart.HardFragment > 0 ? restart.StartRendered : -1;
                skipFragments = restart.HardFragment;
                result.Passes.AddRange(previous.Passes.Take(restartIndex));
                result.Cuts.AddRange(previous.Cuts.Where(cut => cut.Page < restart.LocalPageStart));
                nextRendered = restart.StartRendered;
                carriedNoteDip = restart.CarriedNoteDip;
                carryChain.AddRange(restart.CarryChain.Select(link =>
                    ((IReadOnlyList<int>)link.FootnoteIds, link.BandHeightDip, link.PageNumber)));
                localPage = restart.LocalPageStart;
                _pagesReused += localPage;
            }
        }

        var oldFreshStarts = previous?.Passes
            .Where(pass => !pass.StartsWithRemainder)
            .ToDictionary(pass => pass.StartRendered, pass => pass);

        var oldHardStarts = new Dictionary<(int Rendered, int Fragment), PassRecord>();
        if (previous is not null)
        {
            foreach (var pass in previous.Passes)
            {
                if (pass.StartsWithRemainder && pass.HardFragment > 0)
                    oldHardStarts.TryAdd((pass.StartRendered, pass.HardFragment), pass);
            }
        }

        void TopUp(int count)
        {
            while (pending.Count < count && nextRendered < end)
            {
                var block = RenderedBlock(nextRendered);
                if (block is WpfSection section
                    && section.Blocks.Count > 0
                    && section.Blocks.All(child => child is WpfParagraph))
                {
                    // As PaginationEngine.PaginateWithPerPageFootnoteReserve: a paragraph split at inline
                    // breaks is laid out as its fragments (the later ones continue it), and a break that
                    // ends the paragraph moves to the next block, its empty remainder taking no height.
                    // The unit's render is taken apart here, so it is rendered afresh next time.
                    var children = section.Blocks.Cast<WpfParagraph>().ToList();
                    var bases = new int[children.Count];
                    for (var c = 1; c < children.Count; c++)
                        bases[c] = bases[c - 1] + PageSplitter.ContentOffset(children[c - 1].ContentStart, children[c - 1].ContentEnd);
                    section.Blocks.Clear();
                    EvictRendered(nextRendered);

                    if (children.Count > 1
                        && children[^1] is { BreakPageBefore: true } remainder
                        && !PaginationEngine.HasText(remainder.ContentStart, remainder.ContentEnd)
                        && !remainder.Inlines.OfType<InlineUIContainer>().Any()
                        && nextRendered + 1 < end
                        && RenderedBlock(nextRendered + 1) is not WpfSection)
                    {
                        remainder.BreakPageBefore = false;
                        remainder.Margin = new Thickness(remainder.Margin.Left, 0, remainder.Margin.Right, 0);
                        remainder.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                        remainder.LineHeight = 0.01;
                        RenderedBlock(nextRendered + 1).BreakPageBefore = true;
                    }

                    for (var c = nextRendered == skipFragmentsOfUnit ? skipFragments : 0; c < children.Count; c++)
                    {
                        fragmentIndex[children[c]] = c;
                        pending.Add((children[c], nextRendered, c > 0, bases[c]));
                        work.Blocks.Add(children[c]);
                    }
                    nextRendered++;
                    continue;
                }

                pending.Add((block, nextRendered, false, 0));
                work.Blocks.Add(block);
                nextRendered++;
            }
        }

        // Pages are final for page 0 once the work flow holds a block that starts two pages on.
        void EnsureSafe()
        {
            while (nextRendered < end
                && (pending.Count == 0 || dynamicWork.GetPageNumber(pending[^1].Block.ContentStart) < 2))
            {
                TopUp(pending.Count + Math.Max(16, pending.Count));
            }
        }

        int CountBlocksStartingOnFirstPage()
        {
            var count = 0;
            foreach (var entry in pending)
            {
                if (dynamicWork.GetPageNumber(entry.Block.ContentStart) > 0)
                    break;
                count++;
            }
            return count;
        }

        List<int> NoteIdsOnFirstPage(int blockCount) =>
            PaginationEngine.ResolveNoteIdsOnFirstPage(
                pending.Take(blockCount).Select(entry => (entry.Block, entry.Rendered, entry.IsContinuation)),
                pending.Select(entry => (entry.Block, entry.Rendered)).ToList(),
                rendered => OwnerOf(rendered),
                dynamicWork);

        double NoteDemandFor(int blockCount)
        {
            var ids = NoteIdsOnFirstPage(blockCount);
            if (ids.Count == 0)
                return carriedNoteDip;
            var own = DocumentNoteRegionPlanner.BuildFootnoteRegion(document, ids, pageNumber: 1, contentWidthDip, WpfNoteTextMeasure.Measure);
            return carriedNoteDip <= 0
                ? own.EstimatedHeightDip
                : own.EstimatedHeightDip + carriedNoteDip - own.SeparatorHeightDip;
        }

        void UpdateCarry(IReadOnlyList<int> pageIds, double reserveDip, int take)
        {
            if (carriedNoteDip <= 0 && NoteDemandFor(take) <= reserveDip + 0.5)
            {
                carriedNoteDip = 0;
                carryChain.Clear();
                return;
            }

            carryChain.Add((pageIds, reserveDip, carryChain.Count + 1));
            var probe = carryChain.Append((Array.Empty<int>(), 1_000_000.0, carryChain.Count + 1)).ToList();
            var bands = DocumentNoteRegionPlanner.BuildSequentialFootnoteBands(document, probe, contentWidthDip, WpfNoteTextMeasure.Measure);
            carriedNoteDip = bands.Count > 0 && bands[^1].HasContent ? bands[^1].EstimatedHeightDip : 0;
            if (carriedNoteDip <= 0)
                carryChain.Clear();
        }

        double ReserveFor(int blockCount)
        {
            var demand = NoteDemandFor(blockCount);
            return demand <= 0
                ? 0
                : PaginationEngine.ClampFootnoteReserveDip(
                    Math.Min(demand + PaginationEngine.FootnoteMarkLineExtraDip * NoteIdsOnFirstPage(blockCount).Count, bodyHeightDip)
                        + footnoteFrameClearanceDip,
                    segment.Page);
        }

        void SetReserve(double reserveDip) =>
            work.PagePadding = new Thickness(padding.Left, padding.Top, padding.Right, padding.Bottom + reserveDip);

        // As PaginationEngine.PaginateWithPerPageFootnoteReserve: the reference is judged at the line of its
        // mark, so a long paragraph whose mark line is pushed to the next page shrinks the band instead of
        // moving the reference (and its note) away.
        TextPointer? lastReferenceMark = null;
        int LastReferencingEntry(int blockCount)
        {
            lastReferenceMark = null;
            for (var index = Math.Min(blockCount, pending.Count) - 1; index >= 0; index--)
            {
                if (pending[index].IsContinuation
                    || !PaginationEngine.FootnoteIdsInModelBlock(OwnerOf(pending[index].Rendered)).Any())
                    continue;
                foreach (var marker in DocumentView.CollectFootnoteMarkers([pending[index].Block], includeAutomationIdMarks: true))
                {
                    int markerPage;
                    try { markerPage = dynamicWork.GetPageNumber(marker.Position); }
                    catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException) { markerPage = 0; }
                    if (markerPage <= 0)
                        lastReferenceMark = marker.Position;
                }
                return index;
            }
            return -1;
        }

        bool ReferenceStaysOnFirstPage(int lastReferencing)
        {
            if (CountBlocksStartingOnFirstPage() <= lastReferencing)
                return false;
            if (lastReferenceMark is null)
                return true;
            try { return dynamicWork.GetPageNumber(lastReferenceMark) <= 0; }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException) { return true; }
        }

        double LargestReserveKeeping(int lastReferencing, double upperDip)
        {
            var minimumDip = Math.Min(upperDip, minimumSplitBandDip);
            SetReserve(minimumDip);
            if (!ReferenceStaysOnFirstPage(lastReferencing))
                return 0;

            var low = minimumDip;
            var high = upperDip;
            for (var step = 0; step < 10 && high - low > 1; step++)
            {
                var middle = (low + high) / 2;
                SetReserve(middle);
                if (ReferenceStaysOnFirstPage(lastReferencing))
                    low = middle;
                else
                    high = middle;
            }
            return Math.Floor(low);
        }

        var lastTake = 8;
        var passesThisRun = 0;
        try
        {
            TopUp(32);
            while (pending.Count > 0)
            {
                // Record (and maybe stop at) the state this pass starts from.
                var head = pending[0];
                var state = new PassRecord(
                    head.Rendered,
                    head.IsContinuation,
                    carriedNoteDip,
                    carryChain.Select(link => new CarryLink(link.FootnoteIds.ToArray(), link.BandHeightDip, link.PageNumber)).ToArray(),
                    localPage)
                {
                    HardFragment = head.IsContinuation
                        && head.Block is WpfParagraph { BreakPageBefore: true } headParagraph
                        && DocumentView.IsInlineBreakContinuationFragment(headParagraph)
                        && fragmentIndex.TryGetValue(headParagraph, out var headFragment)
                            ? headFragment
                            : 0
                };
                PassRecord? old = null;
                if (previous is not null && head.Rendered >= changedEnd && passesThisRun > 0)
                {
                    if (!head.IsContinuation)
                        oldFreshStarts!.TryGetValue(head.Rendered - renderedDelta, out old);
                    else if (state.HardFragment > 0
                        && oldHardStarts.TryGetValue((head.Rendered - renderedDelta, state.HardFragment), out var hardOld))
                        old = hardOld;
                }
                if (old is not null && SameCarry(old, state))
                {
                    var pageDelta = localPage - old.LocalPageStart;
                    var previousRun = previous!;
                    // A block whose forced fragment starts this page began on an earlier page of this run.
                    for (var k = head.IsContinuation ? head.Rendered + 1 : head.Rendered; k < end; k++)
                        result.LocalPage[k - segment.Start] = previousRun.LocalPage[k - renderedDelta - previousRun.RenderedStart] + pageDelta;
                    result.Passes.AddRange(previousRun.Passes
                        .Skip(previousRun.Passes.IndexOf(old))
                        .Select(pass => pass with
                        {
                            StartRendered = pass.StartRendered + renderedDelta,
                            LocalPageStart = pass.LocalPageStart + pageDelta
                        }));
                    result.Cuts.AddRange(ShiftCuts(
                        previousRun.Cuts.Where(cut => cut.Page >= old.LocalPageStart), renderedDelta, pageDelta));
                    result.PageCount = previousRun.PageCount + pageDelta;
                    _pagesReused += previousRun.PageCount - old.LocalPageStart;
                    yield break;
                }
                result.Passes.Add(state);
                passesThisRun++;
                // A pass that starts with the rest of a paragraph split on the page before starts its page there
                // (at the paragraph's start when only empty inline-break fragments of it came before: all of
                // its text is on this page).
                if (head.IsContinuation && SplitBlocksAcrossPages)
                    result.Cuts.Add(new RenderedCut(localPage, head.Rendered, CutLocator.AtParagraph(0, head.ContentBase)));

                // Blocks before the head (and a split head, whose start page is already known) are final.
                run.FrontierRendered = head.IsContinuation ? head.Rendered + 1 : head.Rendered;
                run.FrontierPage = pageOffset + localPage;
                yield return false;

                if (pending[0].Block.BreakPageBefore)
                    pending[0] = SetBreakBefore(pending[0], false);

                TopUp(Math.Max(32, lastTake * 4));
                SetReserve(0);
                EnsureSafe();
                // Mid-pass yield (no progress to report): keeps one step of background work short.
                yield return false;
                var bandSplitsNote = false;
                var countWithoutReserve = CountBlocksStartingOnFirstPage();
                var lastReferencing = LastReferencingEntry(countWithoutReserve);
                var reserveDip = ReserveFor(countWithoutReserve);
                if (reserveDip > 0)
                {
                    SetReserve(reserveDip);
                    if (lastReferencing >= 0 && !ReferenceStaysOnFirstPage(lastReferencing))
                    {
                        // Word moves the last reference lines (with their notes) to the next page before it splits
                        // a note, so first look for the most blocks whose own notes fit beside them.
                        var movedReserve = 0.0;
                        for (var k = countWithoutReserve; k >= 1 && movedReserve <= 0; k--)
                        {
                            var candidate = ReserveFor(k);
                            if (candidate <= 0)
                                break;
                            SetReserve(candidate);
                            var blocksNow = CountBlocksStartingOnFirstPage();
                            var lastKept = LastReferencingEntry(blocksNow);
                            if (lastKept >= 0 && ReferenceStaysOnFirstPage(lastKept) && ReserveFor(blocksNow) <= candidate + 0.01)
                                movedReserve = candidate;
                        }
                        SetReserve(reserveDip);
                        var keptReserve = movedReserve > 0 ? movedReserve : LargestReserveKeeping(lastReferencing, reserveDip);
                        bandSplitsNote = movedReserve <= 0;
                        if (keptReserve > 0)
                        {
                            reserveDip = keptReserve;
                        }
                        else
                        {
                            var smaller = ReserveFor(CountBlocksStartingOnFirstPage());
                            if (smaller < reserveDip)
                            {
                                SetReserve(smaller);
                                if (ReserveFor(CountBlocksStartingOnFirstPage()) <= smaller)
                                    reserveDip = smaller;
                            }
                        }
                        SetReserve(reserveDip);
                    }
                }

                // A paragraph ending the page with its note reference needs its space after as well beside the
                // band (Word keeps the reference line off a page that cannot also hold the gap that follows it).
                var lastOnPage = CountBlocksStartingOnFirstPage() - 1;
                if (!bandSplitsNote && reserveDip > 0 && lastOnPage >= 0 && lastOnPage < pending.Count
                    && !pending[lastOnPage].IsContinuation
                    && pending[lastOnPage].Block is WpfParagraph closing
                    && closing.Margin.Bottom > 0.5
                    && PaginationEngine.FootnoteIdsInModelBlock(OwnerOf(pending[lastOnPage].Rendered)).Any()
                    && dynamicWork.GetPageNumber(closing.ContentEnd) <= 0)
                {
                    SetReserve(reserveDip + closing.Margin.Bottom);
                    if (dynamicWork.GetPageNumber(closing.ContentEnd) > 0)
                        reserveDip += closing.Margin.Bottom;
                    else
                        SetReserve(reserveDip);
                }

                var take = pending.Count;
                for (var index = 0; index < pending.Count; index++)
                {
                    var block = pending[index].Block;
                    if (dynamicWork.GetPageNumber(block.ContentStart) > 0)
                    {
                        take = index;
                        break;
                    }

                    if (dynamicWork.GetPageNumber(block.ContentEnd) <= 0)
                        continue;

                    take = index + 1;
                    if (block is WpfParagraph paragraph
                        && PaginationEngine.FindFirstPositionOnLaterPage(dynamicWork, paragraph) is { } splitAt
                        && PaginationEngine.HasText(paragraph.ContentStart, splitAt))
                    {
                        if (!PaginationEngine.HasText(splitAt, paragraph.ContentEnd))
                            break;
                        EvictRendered(pending[index].Rendered);
                        var remainderBase = pending[index].ContentBase + PageSplitter.ContentOffset(paragraph.ContentStart, splitAt);
                        if (PaginationEngine.SplitParagraphAt(paragraph, splitAt) is { } remainder)
                            pending.Insert(index + 1, (remainder, pending[index].Rendered, true, remainderBase));
                    }
                    else if (block is WpfParagraph && index > 0)
                    {
                        take = index;
                    }

                    break;
                }
                take = Math.Clamp(take, 1, pending.Count);
                lastTake = take;
                yield return false;
                var chunkFootnoteIds = NoteIdsOnFirstPage(take);
                UpdateCarry(chunkFootnoteIds, Math.Max(0, reserveDip - footnoteFrameClearanceDip), take);
                var chunk = NewPageFlow(reserveDip);
                for (var i = 0; i < take; i++)
                {
                    work.Blocks.Remove(pending[i].Block);
                    chunk.Blocks.Add(pending[i].Block);
                }

                var chunkPaginator = ((IDocumentPaginatorSource)chunk).DocumentPaginator;
                chunkPaginator.PageSize = pageSize;
                chunkPaginator.ComputePageCount();
                var chunkPages = Math.Max(1, chunkPaginator.PageCount);
                var dynamicChunk = chunkPaginator as DynamicDocumentPaginator;
                for (var i = 0; i < take; i++)
                {
                    if (pending[i].IsContinuation)
                        continue;
                    var page = chunkPages > 1 && dynamicChunk is not null
                        ? Math.Clamp(dynamicChunk.GetPageNumber(pending[i].Block.ContentStart), 0, chunkPages - 1)
                        : 0;
                    result.LocalPage[pending[i].Rendered - segment.Start] = localPage + page;
                    if (chunkPages > 1 && dynamicChunk is not null
                        && TableMoveCut(dynamicChunk, pending[i].Block, pending[i].Rendered, page, localPage) is { } moved)
                        result.Cuts.Add(moved);
                }

                // A block the chunk runs over onto further pages (a table, a list) starts each of them.
                if (chunkPages > 1 && dynamicChunk is not null)
                {
                    for (var q = 1; q < chunkPages; q++)
                    {
                        var startsClean = false;
                        var straddler = -1;
                        for (var i = 0; i < take; i++)
                        {
                            var startPage = pending[i].IsContinuation ? 0 : dynamicChunk.GetPageNumber(pending[i].Block.ContentStart);
                            if (startPage == q)
                            {
                                startsClean = true;
                                break;
                            }
                            if (startPage < q && PageSplitter.EndPage(dynamicChunk, pending[i].Block) >= q)
                                straddler = i;
                        }
                        // A split table row running on onto a page another block starts on still starts it.
                        if (startsClean && straddler >= 0 && PageSplitter.SingleTable(pending[straddler].Block) is null)
                            straddler = -1;
                        if (straddler >= 0
                            && CutFor(dynamicChunk, pending[straddler].Block, pending[straddler].Rendered, q, localPage + q,
                                pending[straddler].ContentBase) is { } cut)
                        {
                            result.Cuts.Add(cut);
                        }
                    }
                }

                chunk.Blocks.Clear();
                localPage += chunkPages;
                _pagesLaidOut += chunkPages;
                pending.RemoveRange(0, take);
                if (pending.Count == 0)
                    TopUp(Math.Max(32, lastTake * 4));
            }

            for (var guard = 0; carriedNoteDip > 0.5 && guard < 200; guard++)
            {
                var reserveDip = PaginationEngine.ClampFootnoteReserveDip(Math.Min(carriedNoteDip, bodyHeightDip), segment.Page);
                if (reserveDip <= 0)
                    break;
                UpdateCarry(Array.Empty<int>(), reserveDip, 0);
                localPage++;
            }

            result.PageCount = Math.Max(1, localPage);
        }
        finally
        {
            work.Blocks.Clear();
        }
    }

    private static (WpfBlock Block, int Rendered, bool IsContinuation, int ContentBase) SetBreakBefore(
        (WpfBlock Block, int Rendered, bool IsContinuation, int ContentBase) entry,
        bool value)
    {
        entry.Block.BreakPageBefore = value;
        return entry;
    }

    private static bool SameCarry(PassRecord old, PassRecord current)
    {
        if (!old.CarriedNoteDip.Equals(current.CarriedNoteDip) || old.CarryChain.Length != current.CarryChain.Length)
            return false;
        for (var i = 0; i < old.CarryChain.Length; i++)
        {
            var a = old.CarryChain[i];
            var b = current.CarryChain[i];
            if (!a.BandHeightDip.Equals(b.BandHeightDip)
                || a.PageNumber != b.PageNumber
                || !a.FootnoteIds.AsSpan().SequenceEqual(b.FootnoteIds))
                return false;
        }
        return true;
    }
}
