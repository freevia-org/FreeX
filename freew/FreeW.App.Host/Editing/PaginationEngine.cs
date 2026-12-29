using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using FreeW.App.Presentation.Editing;
using FreeW.App.Presentation.DocumentView;
using FreeW.Core.Model;

namespace FreeW.App.Host.Editing;

/// <summary>
/// Computes authoritative page-break positions for the live editing surface by reusing the same
/// WPF paginator that drives Print Preview and printing. Pure computation — no side effects on the
/// editor or model. Callers (e.g. <see cref="PageBreakAdorner"/>) cache the result and invalidate on
/// content or page-settings change.
/// </summary>
internal static class PaginationEngine
{
    // The pagewise compositor can reflow a single-column body without changing the editable flow.
    internal static bool UsesPagewiseMirrorIndents(TextDocument document)
    {
        return document.Blocks.OfType<FreeW.Core.Model.Paragraph>()
            .Select(p => DocumentParagraphFormattingResolver.Resolve(document, p))
            .Any(f => f.MirrorIndents == true);
    }

    internal static bool UsesBodyOutdentProjection(TextDocument document) =>
        document.Blocks.OfType<FreeW.Core.Model.Paragraph>()
            .Select(p => DocumentParagraphFormattingResolver.Resolve(document, p))
            .Any(f => f.IndentLeftPt < 0 || f.IndentRightPt < 0);

    private static double MirrorExpansionDip(IEnumerable<ParagraphFormatting> formats) =>
        formats.Where(f => f.MirrorIndents == true)
            .Select(f => Math.Max(0, -Math.Min(f.IndentLeftPt, f.IndentRightPt)) * 96.0 / 72.0)
            .DefaultIfEmpty(0).Max();

    internal static bool HasOverlappingMirrorColumns(TextDocument document)
    {
        var expansion = MirrorExpansionDip(document.Blocks.OfType<FreeW.Core.Model.Paragraph>()
            .Select(p => DocumentParagraphFormattingResolver.Resolve(document, p)));
        // A single column can be projected from an expanded sheet. Multiple columns need
        // ownership of crossing drawings, which the public paginator does not expose.
        return document.Sections.Any(section =>
        {
            var (left, _, right, _) = PageLayout.MarginsDip(section.Page);
            return MirrorColumnSafetyPlanner.HasOverlap(section.Page.ColumnCount, left * 72 / 96,
                right * 72 / 96, section.Page.ColumnSpacingPt, expansion * 72 / 96);
        });
    }

    // A single native column has no ambiguous drawing ownership. Translate its expanded
    // layout onto the physical sheet without rasterizing its glyphs or clipping at margins.
    private sealed class ExpandedSheetPaginator(DocumentPaginator inner, Size physicalSize, double inset) : DocumentPaginator
    {
        public override bool IsPageCountValid => inner.IsPageCountValid;
        public override int PageCount => inner.PageCount;
        public override IDocumentPaginatorSource Source => inner.Source;
        public override Size PageSize
        {
            get => physicalSize;
            set
            {
                physicalSize = value;
                inner.PageSize = new Size(value.Width + 2 * inset, value.Height);
            }
        }

        public override void ComputePageCount() => inner.ComputePageCount();

        public override DocumentPage GetPage(int pageNumber)
        {
            var page = inner.GetPage(pageNumber);
            if (page == DocumentPage.Missing || page.Visual is null)
                return DocumentPage.Missing;

            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.PushClip(new RectangleGeometry(new Rect(new Point(), physicalSize)));
                dc.PushTransform(new TranslateTransform(-inset, 0));
                DrawVisual(dc, page.Visual);
                dc.Pop();
                dc.Pop();
            }
            var sheet = new Rect(new Point(), physicalSize);
            return new DocumentPage(visual, physicalSize, sheet, sheet);
        }

        private static void DrawVisual(DrawingContext dc, Visual visual)
        {
            var pushes = 0;
            var offset = VisualTreeHelper.GetOffset(visual);
            if (offset.X != 0 || offset.Y != 0)
            {
                dc.PushTransform(new TranslateTransform(offset.X, offset.Y));
                pushes++;
            }
            if (VisualTreeHelper.GetTransform(visual) is { } transform)
            {
                dc.PushTransform(transform);
                pushes++;
            }
            if (VisualTreeHelper.GetClip(visual) is { } clip)
            {
                dc.PushClip(clip);
                pushes++;
            }
            var opacity = VisualTreeHelper.GetOpacity(visual);
            if (opacity < 1)
            {
                dc.PushOpacity(opacity);
                pushes++;
            }
            if (VisualTreeHelper.GetOpacityMask(visual) is { } mask)
            {
                dc.PushOpacityMask(mask);
                pushes++;
            }
            if (VisualTreeHelper.GetDrawing(visual) is { } drawing)
                dc.DrawDrawing(drawing);
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
                if (VisualTreeHelper.GetChild(visual, i) is Visual child)
                    DrawVisual(dc, child);
            while (pushes-- > 0)
                dc.Pop();
        }
    }

    /// <summary>
    /// Test-only switch: when set (per thread), <see cref="ComputeBlockPageAssignment(DocumentView, out int, List{SegmentPagination}?)"/>
    /// runs its original, un-optimised path -- the whole-document footnote body reserve pass and the
    /// full (three-pass) provisional reserve measurement of a single-column footnoted section -- so tests
    /// can prove the optimised path produces the identical page assignment.
    /// </summary>
    [ThreadStatic]
    internal static bool UseReferencePagination;

    /// <summary>
    /// Returns the canonical FlowDocument offsets at which WPF starts each realized paginator page.
    /// Consumers that need page-specific body regions must carry these positions forward instead of
    /// rebuilding model-block fragments, which loses WPF's line-level continuation ownership.
    /// </summary>
    internal static IReadOnlyList<int> ComputeCanonicalPageStartOffsets(
        FlowDocument flow,
        DocumentPaginator paginator)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(paginator);

        paginator.ComputePageCount();
        if (paginator is not DynamicDocumentPaginator dynamicPaginator)
            return [0];

        var pageCount = Math.Max(1, paginator.PageCount);
        var starts = new List<int>(pageCount);
        for (var pageIndex = 0; pageIndex < pageCount; pageIndex++)
        {
            var position = dynamicPaginator.GetPagePosition(paginator.GetPage(pageIndex));
            if (position is not TextPointer pointer)
                return [0];

            starts.Add(Math.Max(0, flow.ContentStart.GetOffsetToPosition(pointer)));
        }

        var origin = starts[0];
        return starts.Select(offset => Math.Max(0, offset - origin)).ToList();
    }

    /// <summary>
    /// Resolves each rendered footnote marker to the physical page owned by the supplied paginator.
    /// This must use the exact FlowDocument that a compositor renders: a separately paginated editor
    /// surface may use different page padding and therefore assign the same marker to a different page.
    /// </summary>
    internal static IReadOnlyDictionary<int, IReadOnlyList<int>> ComputeFootnotePageOwnership(
        FlowDocument flow,
        DocumentPaginator paginator)
    {
        ArgumentNullException.ThrowIfNull(flow);
        ArgumentNullException.ThrowIfNull(paginator);

        paginator.ComputePageCount();
        if (paginator is not DynamicDocumentPaginator dynamicPaginator)
            return new Dictionary<int, IReadOnlyList<int>>();

        var pageCount = Math.Max(1, paginator.PageCount);
        try
        {
            return DocumentView.CollectFootnoteMarkers(flow.Blocks, includeAutomationIdMarks: true)
                .Select(marker => (marker.FootnoteId, PageIndex: dynamicPaginator.GetPageNumber(marker.Position)))
                .Where(marker => marker.PageIndex >= 0 && marker.PageIndex < pageCount)
                .GroupBy(marker => marker.PageIndex)
                .ToDictionary(
                    group => group.Key,
                    group => (IReadOnlyList<int>)group.Select(marker => marker.FootnoteId).Distinct().ToList());
        }
        catch (NotSupportedException)
        {
            return new Dictionary<int, IReadOnlyList<int>>();
        }
        catch (InvalidOperationException)
        {
            return new Dictionary<int, IReadOnlyList<int>>();
        }
    }

    /// <summary>
    /// Paginates <paramref name="editor"/>'s current content at the model's page geometry and returns
    /// the page count and inter-page Y offsets in the editor's DIP coordinate space.
    ///
    /// <para>
    /// Each break Y is the position — measured from the top of the first content line in the live
    /// editor, matching the <c>PageBreakAdorner.FirstContentTop</c> anchor — where the adorner
    /// should draw its dashed marker. For overflow-driven breaks the position equals a multiple of
    /// <c>contentHeight</c> (identical to the old uniform-step approximation). For explicit
    /// <c>PageBreakBefore</c> or NextPage section breaks, the position is derived from the live
    /// editor's actual block layout, so the marker lands between the two adjacent paragraphs rather
    /// than at a fixed multiple.
    /// </para>
    ///
    /// <para>
    /// Must be called on the UI/STA thread because it calls into WPF's
    /// <see cref="DocumentPaginator"/> (layout engine) and queries text-pointer geometry on the
    /// live <see cref="DocumentView"/>.
    /// </para>
    /// </summary>
    internal static DocumentPagination Compute(DocumentView editor)
    {
        // --- Step 1: paginate a scratch clone via the authoritative print path ------------------
        var flow = PrintLayout.BuildPaginatedDocument(editor);

        // Post-process: a NextPage/EvenPage/OddPage section break is stored on the last paragraph
        // of the *preceding* section (the FreeW/docx convention). The XAML round-trip in
        // BuildPaginatedDocument strips the model Tag that carries SectionBreak, so the paginator
        // sees no break for those paragraphs. Fix by scanning the model blocks in parallel and
        // setting BreakPageBefore=true on the scratch paragraph that *follows* a page-type section
        // break marker.
        ApplySectionBreakFlags(editor, flow);

        var page = editor.Model.Page;
        var (pageWidth, pageHeight) = PageLayout.PageSizeDip(page);
        var (_, contentHeight) = PageLayout.ContentAreaDip(page);
        if (contentHeight <= 0)
            return DocumentPagination.Empty;

        var innerPaginator = ((IDocumentPaginatorSource)flow).DocumentPaginator;
        innerPaginator.PageSize = new Size(pageWidth, pageHeight);
        innerPaginator.ComputePageCount();

        var pageCount = innerPaginator.PageCount;
        if (pageCount <= 1)
            return new DocumentPagination(Math.Max(1, pageCount), Array.Empty<double>());

        // --- Step 2: identify which blocks open new pages (explicit-break detection) -------------
        // Walk the scratch document's top-level blocks looking for BreakPageBefore. These map 1:1
        // to the live editor's FlowDocument blocks (same clone order). For each explicit-break
        // block, we can query its live Y directly; for overflow-driven pages we fall back to the
        // uniform contentHeight multiple.
        var scratchBlocks = flow.Blocks.ToArray();
        var liveDoc = editor.Document;
        if (liveDoc is null)
        {
            // No live layout — return uniform breaks.
            return new DocumentPagination(pageCount, UniformBreaks(pageCount, contentHeight));
        }

        var liveBlocks = liveDoc.Blocks.ToArray();

        // Ensure the live editor has a valid layout so GetCharacterRect calls below succeed.
        // When the editor is in a window this is a no-op (layout is already valid). When the
        // editor has never been arranged (e.g. in unit tests), this forces WPF to compute layout.
        try
        {
            editor.Measure(new System.Windows.Size(editor.ActualWidth > 0 ? editor.ActualWidth : pageWidth,
                double.PositiveInfinity));
            editor.Arrange(new Rect(new System.Windows.Size(
                editor.ActualWidth > 0 ? editor.ActualWidth : pageWidth, editor.DesiredSize.Height)));
        }
        catch (InvalidOperationException)
        {
            // If Measure/Arrange fails (unusual), fall through to the GetCharacterRect calls which
            // will also fail gracefully with the fallback path below.
        }

        // Get the adorner's Y origin (top of first content line).
        double topY;
        try
        {
            var firstRect = liveDoc.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            if (firstRect.IsEmpty)
                return new DocumentPagination(pageCount, UniformBreaks(pageCount, contentHeight));
            topY = firstRect.Top;
        }
        catch (InvalidOperationException)
        {
            return new DocumentPagination(pageCount, UniformBreaks(pageCount, contentHeight));
        }

        // Build per-page cumulative content heights from the paginator's actual DocumentPage
        // geometry. This gives overflow breaks an accurate Y rather than the uniform contentHeight
        // multiple (objective 3a).
        var cumulativePageY = new double[pageCount]; // cumulativePageY[pg] = Y where page pg ENDS
        double cumY = 0;
        for (int pg = 0; pg < pageCount; pg++)
        {
            double pageContentH;
            try
            {
                var dpg = innerPaginator.GetPage(pg);
                pageContentH = dpg.ContentBox.IsEmpty ? contentHeight : dpg.ContentBox.Height;
            }
            catch
            {
                pageContentH = contentHeight;
            }
            cumY += pageContentH;
            cumulativePageY[pg] = cumY;
        }

        // --- Step 3: build per-page break Ys ---------------------------------------------------
        // For each explicit-break paragraph (BreakPageBefore=true in the scratch clone), record
        // the page it opens and the Y of the corresponding block in the live editor. Overflow-
        // driven page breaks are represented by cumulative per-page content heights derived from
        // the paginator's actual DocumentPage geometry.
        //
        // We assign explicit breaks to successive pages in order of appearance. Any page not
        // covered by an explicit break is an overflow break using cumulativePageY.
        var explicitBreakAtPage = new Dictionary<int, double>(); // page index → break Y

        int currentPage = 0;
        for (int blockIdx = 0; blockIdx < scratchBlocks.Length && currentPage < pageCount - 1; blockIdx++)
        {
            var block = scratchBlocks[blockIdx];

            // A BreakPageBefore paragraph forces itself onto a new page.
            bool isExplicitBreak = block is System.Windows.Documents.Paragraph p && p.BreakPageBefore;

            if (isExplicitBreak && blockIdx > 0)
            {
                currentPage++;
                if (currentPage >= pageCount)
                    break;

                // Get the live Y of this block's first insertion point.
                double breakY = GetLiveBlockTopY(liveBlocks, blockIdx, topY, currentPage, contentHeight);
                explicitBreakAtPage[currentPage] = breakY;
            }
        }

        // Build the final break array: explicit breaks use live Ys; overflow breaks use per-page
        // cumulative heights from the paginator's actual DocumentPage geometry.
        var breaks = new double[pageCount - 1];
        for (var pg = 1; pg < pageCount; pg++)
        {
            breaks[pg - 1] = explicitBreakAtPage.TryGetValue(pg, out var explicitY)
                ? explicitY
                : cumulativePageY[pg - 1];
        }

        return new DocumentPagination(pageCount, breaks);
    }

    private static double GetLiveBlockTopY(
        System.Windows.Documents.Block[] liveBlocks,
        int blockIdx,
        double topY,
        int pageIndex,
        double contentHeight)
    {
        if (blockIdx >= liveBlocks.Length)
            return pageIndex * contentHeight;

        try
        {
            var liveBlock = liveBlocks[blockIdx];
            var ptr = liveBlock.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
            if (ptr is null)
                return pageIndex * contentHeight;
            var rect = ptr.GetCharacterRect(LogicalDirection.Forward);
            if (rect.IsEmpty)
                return pageIndex * contentHeight;
            // Y of the block relative to the adorner's origin.
            return rect.Top - topY;
        }
        catch (InvalidOperationException)
        {
            return pageIndex * contentHeight;
        }
    }

    private static double[] UniformBreaks(int pageCount, double contentHeight)
    {
        var breaks = new double[pageCount - 1];
        for (var i = 0; i < breaks.Length; i++)
            breaks[i] = (i + 1) * contentHeight;
        return breaks;
    }

    /// <summary>
    /// Post-processes the scratch <see cref="FlowDocument"/> produced by
    /// <see cref="PrintLayout.BuildPaginatedDocument"/> to honour FreeW section breaks.
    ///
    /// <para>
    /// In the FreeW/docx model a <c>NextPage</c>, <c>EvenPage</c>, or <c>OddPage</c> section break
    /// is stored on the <em>last</em> paragraph of the preceding section (as
    /// <see cref="FreeW.Core.Model.Paragraph.SectionBreak"/>). Because the XAML round-trip in
    /// <see cref="PrintLayout.BuildPaginatedDocument"/> strips the non-public Tag that carries
    /// this metadata, the scratch clone's WPF paragraphs have no <c>BreakPageBefore</c> for those
    /// positions. This method repairs that by scanning the model blocks and setting
    /// <c>BreakPageBefore = true</c> on the WPF paragraph that immediately <em>follows</em> a
    /// page-type section-break marker.
    /// </para>
    /// </summary>
    /// <summary>
    /// Computes which 0-based page index each top-level model block belongs on, using the same
    /// scratch-clone pagination that <see cref="Compute"/> uses.  The returned array has one entry
    /// per top-level block in <paramref name="editor"/>'s model; entry <c>i</c> is the 0-based page
    /// index for model block <c>i</c>.
    ///
    /// <para>
    /// <strong>Algorithm:</strong>
    /// <list type="number">
    ///   <item>Build a scratch <see cref="FlowDocument"/> clone and apply section-break flags
    ///   (identical to <see cref="Compute"/>).</item>
    ///   <item>Run the WPF paginator to determine the page count.</item>
    ///   <item>Walk the scratch clone's top-level blocks in order and query the WPF paginator for
    ///   each block's page. Blocks containing footnote references use the reference position itself
    ///   so a paragraph that straddles a boundary keeps its note with the page containing the mark.</item>
    /// </list>
    /// </para>
    ///
    /// <para>
    /// When the model is empty or pagination fails the method returns a zero-length array or an
    /// array of zeros (all blocks on page 0).  <see cref="PaginatedEditorPanel"/> treats this as a
    /// single-page document.
    /// </para>
    ///
    /// <para>Must be called on the UI/STA thread.</para>
    /// </summary>
    internal static int[] ComputeBlockPageAssignment(DocumentView editor) =>
        ComputeBlockPageAssignment(editor, out _, segmentPaginations: null);

    /// <summary>
    /// <see cref="ComputeBlockPageAssignment(DocumentView)"/>, additionally reporting the real number of
    /// physical body pages (<paramref name="totalPageCount"/>) -- which exceeds the highest assigned
    /// page index + 1 whenever the last block of a segment runs on past the page it starts on -- and,
    /// when <paramref name="segmentPaginations"/> is supplied, each segment's laid-out paginator so a
    /// caller can render the very pages this assignment describes, line for line.
    /// </summary>
    internal static int[] ComputeBlockPageAssignment(
        DocumentView editor,
        out int totalPageCount,
        List<SegmentPagination>? segmentPaginations,
        bool layoutOnly = false,
        bool mirrorPrintFallback = false,
        Action<string>? mirrorWarning = null,
        StyleReferencePageSpan[]? blockPageSpans = null)
    {
        totalPageCount = 1;
        var modelBlocks = editor.Model.Blocks;
        if (modelBlocks.Count == 0)
            return [];

        // Build scratch clone (same as Compute()) purely to obtain Tag-preserving WPF blocks that
        // line up 1:1 with modelBlocks. It is never paginated as one whole: TextDocument.Page (and
        // therefore this flow's PageWidth/PageHeight/PagePadding) is only the FINAL section's
        // geometry, so pagination must be split per SG-defined page segment (see BuildPageSegments)
        // and each segment measured against its OWN section's PageSettings. A single uniform
        // PageSize here would size an earlier, smaller-content-area section (e.g. a landscape
        // section followed by a taller portrait final section) against the wrong page box, packing
        // more content per page than actually fits and silently dropping the overflow on
        // print/preview.
        FlowDocument flow;
        System.Windows.Documents.Block[] scratchBlocks;
        try
        {
            // A caller that only needs each block's page (nothing to print) lays out a direct render of the
            // committed model with its editor tags removed -- what the XAML round trip leaves behind for
            // layout. The clone's other treatments (comment highlights, form-field shading, text-effect
            // brushes) only change colours.
            flow = UseReferencePagination
                ? PrintLayout.BuildPaginatedDocument(editor)
                : layoutOnly && segmentPaginations is null && BuildLayoutRenderFlow(editor) is { } layoutFlow
                    ? layoutFlow
                    : PrintLayout.BuildPaginatedBlockSource(editor);
            ApplySectionBreakFlags(editor, flow);
            scratchBlocks = flow.Blocks.ToArray();
            flow.Blocks.Clear(); // detach so segment slices can be re-parented into per-segment flows
        }
        catch
        {
            if (!mirrorPrintFallback && segmentPaginations is not null && UsesPagewiseMirrorIndents(editor.Model))
                return FallbackMirrorPrint(editor, segmentPaginations, out totalPageCount, mirrorWarning,
                    "The mirrored print layout could not be established safely.");
            // If pagination fails, assign all blocks to page 0.
            return new int[modelBlocks.Count];
        }

        var segments = BuildPageSegments(modelBlocks, editor.Model.Page);
        var assignment = new int[modelBlocks.Count];

        // The scratch flow is not always one block per model block: a table that pre-splits across
        // pages renders as several top-level blocks and a run of list paragraphs coalesces into one
        // WPF List. Segment by RENDERED block, or every section after such a block starts one block
        // early -- on the previous section's (empty) section-break paragraph, which then sits alone on
        // a blank page ahead of the BreakPageBefore that opens the real section.
        var renderedStart = MapModelBlocksToRenderedBlocks(editor.Model, scratchBlocks.Length);
        if (!mirrorPrintFallback && segmentPaginations is not null && UsesPagewiseMirrorIndents(editor.Model)
            && (renderedStart is null || !IsSafeMirrorListMapping(scratchBlocks, renderedStart, modelBlocks)))
            return FallbackMirrorPrint(editor, segmentPaginations, out totalPageCount, mirrorWarning,
                "The rendered list items cannot be matched reliably to their source paragraphs.");
        if (!mirrorPrintFallback && UsesPagewiseMirrorIndents(editor.Model) && renderedStart is not null)
        {
            try
            {
                (scratchBlocks, renderedStart) = ExpandPrintListItems(scratchBlocks, renderedStart);
            }
            catch when (segmentPaginations is not null)
            {
                return FallbackMirrorPrint(editor, segmentPaginations, out totalPageCount, mirrorWarning,
                    "The rendered list items could not be prepared safely for mirrored printing.");
            }
        }
        var renderedSpans = blockPageSpans is null ? null
            : Enumerable.Repeat(new StyleReferencePageSpan(-1, -1), scratchBlocks.Length).ToArray();
        IReadOnlyList<FreeW.Core.Model.Block> segmentBlocks = modelBlocks;
        var segmentAssignment = assignment;
        if (renderedStart is not null && !IsIdentityMap(renderedStart, scratchBlocks.Length))
        {
            int RenderedBoundary(int modelIndex) =>
                modelIndex < renderedStart.Length ? renderedStart[modelIndex] : scratchBlocks.Length;

            var renderedOwners = new FreeW.Core.Model.Block[scratchBlocks.Length];
            for (var modelIndex = 0; modelIndex < modelBlocks.Count; modelIndex++)
            {
                for (var rendered = renderedStart[modelIndex]; rendered < RenderedBoundary(modelIndex + 1); rendered++)
                    renderedOwners[rendered] = modelBlocks[modelIndex];
            }
            segmentBlocks = renderedOwners;
            segmentAssignment = new int[scratchBlocks.Length];
            segments = segments
                .Select(segment => segment with
                {
                    Start = RenderedBoundary(segment.Start),
                    End = RenderedBoundary(segment.End),
                })
                .ToList();
        }

        try
        {
            var pageOffset = 0;
            var physicalPageOffset = 0;
            foreach (var segment in segments)
            {
                // Body-page indices omit the synthetic blank inserted before an odd/even
                // section. Mirror geometry must instead use the physical sheet index.
                if (segment.Start > 0 && segmentBlocks[segment.Start - 1] is FreeW.Core.Model.Paragraph
                    { SectionBreak: { } precedingBreak })
                {
                    var candidate = physicalPageOffset + 1;
                    if ((precedingBreak.BreakKind == SectionBreakKind.EvenPage && candidate % 2 != 0)
                        || (precedingBreak.BreakKind == SectionBreakKind.OddPage && candidate % 2 == 0))
                        physicalPageOffset++;
                }
                var segmentPages = ComputeSegmentPageAssignment(
                    flow, scratchBlocks, segmentBlocks, editor.Model, segment, pageOffset, segmentAssignment,
                    segmentPaginations, physicalPageOffset, mirrorPrintFallback, renderedSpans);
                pageOffset += segmentPages;
                physicalPageOffset += segmentPages;
            }

            totalPageCount = Math.Max(1, pageOffset);
            if (!ReferenceEquals(segmentAssignment, assignment))
            {
                for (var modelIndex = 0; modelIndex < modelBlocks.Count; modelIndex++)
                {
                    assignment[modelIndex] = renderedStart![modelIndex] < segmentAssignment.Length
                        ? segmentAssignment[renderedStart[modelIndex]]
                        : Math.Max(0, totalPageCount - 1);
                }
            }

            if (blockPageSpans is not null && renderedSpans is not null && blockPageSpans.Length == modelBlocks.Count)
            {
                for (var i = 0; i < modelBlocks.Count; i++)
                {
                    var rendered = renderedStart is null ? i : renderedStart[i];
                    var unique = renderedStart is not null
                        && (i == 0 || renderedStart[i - 1] != rendered)
                        && (i + 1 == modelBlocks.Count || renderedStart[i + 1] != rendered);
                    blockPageSpans[i] = modelBlocks[i] is FreeW.Core.Model.Paragraph
                        && unique && rendered >= 0 && rendered < renderedSpans.Length
                        && renderedSpans[rendered].FirstPage >= 0
                        ? renderedSpans[rendered]
                        : new StyleReferencePageSpan(assignment[i], assignment[i]);
                }
            }

            // Word recalculates PAGEREF results (a TOC's page numbers) against the pagination it just laid
            // out; the printed pages should show the same numbers, not the last-saved cache.
            if (segmentPaginations is { Count: > 0 })
                ApplyPrintPageReferences(editor.Model, scratchBlocks, assignment, totalPageCount, segmentPaginations);

            // The scratch clone's effect runs carry the brushes TagTextEffectsForPrint gave them; hand the
            // plans to every segment so the section-aware print path can paint outline/shadow/glow/reflection.
            if (segmentPaginations is { Count: > 0 } && TextEffectsPrintPaginator.TryGetPlans(flow) is { } effectPlans)
            {
                for (var i = 0; i < segmentPaginations.Count; i++)
                    segmentPaginations[i] = segmentPaginations[i] with { TextEffectPlans = effectPlans };
            }
        }
        catch (UnsupportedMirrorPrintException ex) when (!mirrorPrintFallback && segmentPaginations is not null)
        {
            return FallbackMirrorPrint(editor, segmentPaginations, out totalPageCount, mirrorWarning, ex.Message);
        }
        catch
        {
            if (!mirrorPrintFallback && segmentPaginations is not null && UsesPagewiseMirrorIndents(editor.Model))
                return FallbackMirrorPrint(editor, segmentPaginations, out totalPageCount, mirrorWarning,
                    "The mirrored print layout could not be established safely.");
            // If pagination fails, assign all blocks to page 0.
            segmentPaginations?.Clear();
            totalPageCount = 1;
            return new int[modelBlocks.Count];
        }

        return assignment;
    }

    internal static bool IsSafeMirrorListMapping(
        IReadOnlyList<System.Windows.Documents.Block> blocks, IReadOnlyList<int> starts,
        IReadOnlyList<FreeW.Core.Model.Block> modelBlocks)
    {
        var shapes = blocks.Select(block => new MirrorRenderedBlock(
            block is System.Windows.Documents.List list ? list.ListItems.Count : null,
            block is System.Windows.Documents.Paragraph)).ToArray();
        return MirrorColumnSafetyPlanner.IsSafeListMapping(shapes, starts, modelBlocks);
    }

    private sealed class UnsupportedMirrorPrintException(string message) : Exception(message) { }

    private static int[] FallbackMirrorPrint(DocumentView editor, List<SegmentPagination>? segments,
        out int totalPageCount, Action<string>? warning, string reason)
    {
        // A reliable per-item boundary is unavailable. Re-render a fresh ordinary WPF flow
        // rather than reusing partially projected blocks or modifying the source document.
        warning?.Invoke(reason);
        segments?.Clear();
        var assignment = ComputeBlockPageAssignment(editor, out totalPageCount, segments,
            mirrorPrintFallback: true, mirrorWarning: warning);
        if (segments is { Count: > 0 })
            segments[0] = segments[0] with { MirrorWarning = reason };
        return assignment;
    }

    internal static string? GetMirrorPrintWarning(DocumentView editor)
    {
        if (!UsesPagewiseMirrorIndents(editor.Model))
            return null;
        var segments = new List<SegmentPagination>();
        string? warning = null;
        ComputeBlockPageAssignment(editor, out _, segments, mirrorWarning: reason => warning = reason);
        return warning;
    }

    // The renderer coalesces consecutive list paragraphs into one WPF List. The pagewise
    // compositor needs a separate model owner for each item when a list crosses a sheet.
    // This operates only on the detached print flow, never on the editor's visual tree.
    private static (System.Windows.Documents.Block[] Blocks, int[] Starts) ExpandPrintListItems(
        System.Windows.Documents.Block[] blocks, int[] starts)
    {
        var expanded = new List<System.Windows.Documents.Block>();
        var updated = new int[starts.Length];
        var owners = starts.Select((start, index) => (start, index))
            .GroupBy(entry => entry.start)
            .ToDictionary(group => group.Key, group => group.Select(entry => entry.index).ToArray());

        for (var index = 0; index < blocks.Length; index++)
        {
            owners.TryGetValue(index, out var modelOwners);
            if (blocks[index] is System.Windows.Documents.List list
                && modelOwners is { Length: > 1 }
                && list.ListItems.Count == modelOwners.Length)
            {
                var items = list.ListItems.Cast<System.Windows.Documents.ListItem>().ToArray();
                for (var itemIndex = 0; itemIndex < items.Length; itemIndex++)
                {
                    var itemList = new System.Windows.Documents.List();
                    var values = list.GetLocalValueEnumerator();
                    while (values.MoveNext())
                    {
                        var value = values.Current;
                        itemList.SetValue(value.Property, value.Value);
                    }
                    if (list.Tag is not null)
                        itemList.Tag = list.Tag;
                    itemList.StartIndex = list.StartIndex + itemIndex;
                    itemList.BreakPageBefore = itemIndex == 0 && list.BreakPageBefore;
                    list.ListItems.Remove(items[itemIndex]);
                    itemList.ListItems.Add(items[itemIndex]);
                    updated[modelOwners[itemIndex]] = expanded.Count;
                    expanded.Add(itemList);
                }
            }
            else
            {
                if (modelOwners is not null)
                    foreach (var owner in modelOwners)
                        updated[owner] = expanded.Count;
                expanded.Add(blocks[index]);
            }
        }
        return (expanded.ToArray(), updated);
    }

    /// <summary>
    /// Refreshes the displayed PAGEREF numbers of the laid-out print flows from the page assignment, and
    /// keeps the refresh only when it leaves every segment's page count as it was (a number's width must
    /// never move the pagination the numbers were derived from, nor loop).
    /// </summary>
    private static void ApplyPrintPageReferences(
        TextDocument model,
        System.Windows.Documents.Block[] scratchBlocks,
        int[] assignment,
        int totalPageCount,
        List<SegmentPagination> segmentPaginations)
    {
        List<(System.Windows.Documents.Run Run, string Previous)> changed;
        try
        {
            var resolve = FreeW.App.Presentation.DocumentView.PrintPageReferencePlanner.Build(model, assignment, totalPageCount);
            changed = DocumentView.RefreshPrintPageReferences(scratchBlocks, resolve);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return;
        }

        if (changed.Count == 0)
            return;

        var stable = true;
        foreach (var segment in segmentPaginations)
        {
            segment.Paginator.ComputePageCount();
            if (segment.Paginator.PageCount != segment.PageCount)
                stable = false;
        }

        if (stable)
            return;

        foreach (var (run, previous) in changed)
            run.Text = previous;
        foreach (var segment in segmentPaginations)
            segment.Paginator.ComputePageCount();
    }

    /// <summary>
    /// A flow holding a direct render of <paramref name="editor"/>'s committed model (see
    /// <see cref="DocumentView.CreateLayoutRenderTwin"/>) with every element's <c>Tag</c> cleared, as the
    /// XAML clone has them: the pagination reads footnote markers from tags and falls back to the model
    /// when there are none, so leaving them would change which notes a page carries. Null when no
    /// faithful twin can be rendered.
    /// </summary>
    private static FlowDocument? BuildLayoutRenderFlow(DocumentView editor)
    {
        var twin = editor.CreateLayoutRenderTwin();
        if (twin?.Document is not { } source)
            return null;

        var flow = new FlowDocument
        {
            FontFamily = source.FontFamily,
            FontSize = source.FontSize
        };
        var blocks = source.Blocks.ToList();
        source.Blocks.Clear();
        foreach (var block in blocks)
        {
            ClearTags(block);
            flow.Blocks.Add(block);
        }
        return flow;
    }

    internal static void ClearTags(DependencyObject node)
    {
        switch (node)
        {
            case FrameworkContentElement contentElement:
                contentElement.Tag = null;
                break;
            case FrameworkElement element:
                element.Tag = null;
                break;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(node))
        {
            if (child is DependencyObject dependencyChild)
                ClearTags(dependencyChild);
        }
    }

    /// <summary>
    /// One page segment's finished pagination: physical body pages <see cref="PageOffset"/> ..
    /// <see cref="PageOffset"/> + <see cref="PageCount"/> - 1 are <see cref="Paginator"/>'s pages
    /// 0 .. <see cref="PageCount"/> - 1, laid out at <see cref="Page"/>'s geometry with the body area
    /// reduced by the header/footer insets and the footnote reserve.
    /// </summary>
    internal sealed record SegmentPagination(
        int PageOffset,
        int PageCount,
        PageSettings Page,
        DocumentPaginator Paginator,
        double TopInsetDip,
        double BottomInsetDip,
        double FootnoteReserveDip,
        IReadOnlyList<int>? PageFootnoteIds = null)
    {
        /// <summary>Text-effect plans keyed by the effect brushes in this segment's runs (print path).</summary>
        public IReadOnlyDictionary<System.Windows.Media.Brush, FreeW.App.Presentation.DocumentView.RunTextEffectVisualPlan>? TextEffectPlans { get; init; }
        public string? MirrorWarning { get; init; }
    }

    /// <summary>
    /// The default running header and footer in effect for the section that owns
    /// <paramref name="page"/>, honouring "link to previous" (nearest earlier section defining the slot).
    /// </summary>
    internal static (HeaderFooter? Header, HeaderFooter? Footer) ResolveRunningHeaderFooter(
        TextDocument document,
        PageSettings page)
    {
        var sections = document.Sections;
        var index = -1;
        for (var i = 0; i < sections.Count; i++)
        {
            if (ReferenceEquals(sections[i].Page, page))
            {
                index = i;
                break;
            }
        }

        if (index < 0)
            return (document.Header, document.Footer);

        HeaderFooter? header = null;
        HeaderFooter? footer = null;
        for (var i = index; i >= 0 && (header is null || footer is null); i--)
        {
            header ??= sections[i].HeadersFooters.Header;
            footer ??= sections[i].HeadersFooters.Footer;
        }

        return (header, footer);
    }

    /// <summary>
    /// Paginates one <see cref="PageSegment"/> — a run of top-level model blocks that all share one
    /// section's <see cref="PageSettings"/> — at that section's own geometry, and writes each of the
    /// segment's blocks' 0-based page index (offset by <paramref name="pageOffset"/>) into
    /// <paramref name="assignment"/>. Returns the number of physical pages this segment occupies, so
    /// the caller can advance <paramref name="pageOffset"/> for the next segment.
    /// </summary>
    private static int ComputeSegmentPageAssignment(
        FlowDocument sourceFlow,
        System.Windows.Documents.Block[] scratchBlocks,
        IReadOnlyList<FreeW.Core.Model.Block> modelBlocks,
        TextDocument document,
        PageSegment segment,
        int pageOffset,
        int[] assignment,
        List<SegmentPagination>? segmentPaginations = null,
        int physicalPageOffset = 0,
        bool mirrorPrintFallback = false,
        StyleReferencePageSpan[]? renderedSpans = null)
    {
        var end = Math.Min(segment.End, Math.Min(scratchBlocks.Length, modelBlocks.Count));
        if (segment.Start >= end)
            return 0; // empty segment (e.g. a section break marker was the document's last block)

        var (pageWidth, pageHeight) = PageLayout.PageSizeDip(segment.Page);
        var (left, top, right, bottom) = PageLayout.MarginsDip(segment.Page);
        var (_, contentHeight) = PageLayout.ContentAreaDip(segment.Page);
        if (contentHeight <= 0)
        {
            for (var i = segment.Start; i < end; i++)
                assignment[i] = pageOffset;
            return 1;
        }

        // A running header taller than the top margin (or footer taller than the bottom margin)
        // pushes this section's body area in, as Word does -- see PrintLayout.BuildPaginatedDocument.
        var (runningHeader, runningFooter) = ResolveRunningHeaderFooter(document, segment.Page);
        var (topInsetDip, bottomInsetDip) = PrintLayout.ResolveHeaderFooterBodyInsetsDip(
            document, segment.Page, runningHeader, runningFooter);
        top += topInsetDip;
        bottom += bottomInsetDip;
        ApplyFirstPageHeaderInset(scratchBlocks[segment.Start], document, segment.Page, topInsetDip);

        // Mirror PrintLayout.BuildPaginatedDocument's footnote body-reserve: when the model has
        // footnotes, PrintLayout shrinks the body's usable height by the estimated rendered height
        // of the footnote region (plus a fixed frame clearance) so the note region never collides
        // with body text. Without doing the same here, this segment's PagePadding.Bottom is shorter
        // than what print/preview actually reserve, so the WPF paginator packs more content per page
        // than the real (footnote-bearing) page box has room for — over-filling pages and pushing
        // content under the footnote region.
        //
        // The reserve itself must be sized per page, not for the whole document: reserving the
        // combined height of every footnote the document owns on every single page (the round-140
        // bug) shrinks the usable body area roughly (footnote count) times too much for any document
        // whose footnotes are spread across more than one page. A reserve-free provisional pass over
        // this segment's own blocks discovers which footnotes actually land on each page, and only
        // the tallest single page's region is reserved.
        var footnoteReserveDip = 0.0;
        if (document.Footnotes.Count > 0)
        {
            // The notes wrap at the section's content WIDTH (ContentAreaDip returns width, height).
            var (contentWidthDip, _) = PageLayout.ContentAreaDip(segment.Page);
            var provisionalFlow = new FlowDocument
            {
                PageWidth = pageWidth,
                PageHeight = pageHeight,
                PagePadding = new Thickness(left, top, right, bottom),
                FontFamily = sourceFlow.FontFamily,
                FontSize = sourceFlow.FontSize
            };
            DocumentView.ApplyColumnLayout(provisionalFlow, segment.Page, useNativeColumnRule: false);
            for (var i = segment.Start; i < end; i++)
                provisionalFlow.Blocks.Add(scratchBlocks[i]);
            try
            {
                var segmentModelBlocks = modelBlocks.Skip(segment.Start).Take(end - segment.Start).ToList();

                // A single-column section only needs to know WHETHER any page needs a reserve: the
                // per-page path below sizes every page's own reserve itself, and the refinement below
                // only ever swaps one positive reserve for another. Deciding that stops at the first
                // footnoted page instead of laying out the whole section three times.
                var decidedSingleColumn = !UseReferencePagination && segment.Page.ColumnCount <= 1;
                footnoteReserveDip = decidedSingleColumn
                    ? (HasPositivePerPageFootnoteReserve(
                        provisionalFlow, segmentModelBlocks, document, segment.Page, contentWidthDip) ? 1.0 : 0.0)
                    : ComputeMaxPerPageFootnoteReserveDip(
                        provisionalFlow, segmentModelBlocks, document, segment.Page, contentWidthDip);

                // The reserve-free pass packs more body -- and so more notes -- onto a page than the
                // reserved layout will, which overstates the tallest page's notes. Re-measure under
                // the reserve itself and keep the smaller value only when it still covers every page
                // of the layout it produces (a uniform reserve must never be shorter than a page's notes).
                if (footnoteReserveDip > 0 && !decidedSingleColumn)
                {
                    double NeedUnder(double reserveDip)
                    {
                        provisionalFlow.PagePadding = new Thickness(left, top, right, bottom + reserveDip);
                        return ComputeMaxPerPageFootnoteReserveDip(
                            provisionalFlow, segmentModelBlocks, document, segment.Page, contentWidthDip);
                    }

                    var needUnderFirst = NeedUnder(footnoteReserveDip);
                    if (needUnderFirst > 0 && needUnderFirst < footnoteReserveDip
                        && NeedUnder(needUnderFirst) <= needUnderFirst)
                    {
                        footnoteReserveDip = needUnderFirst;
                    }
                }
            }
            finally
            {
                // Detach so the same scratch blocks can be re-parented into the real segment flow
                // below — a WPF element may belong to only one FlowDocument at a time.
                provisionalFlow.Blocks.Clear();
            }
        }

        // A single-column section with footnotes is paginated one page at a time, each page reserving
        // only its own notes -- see PaginateWithPerPageFootnoteReserve.
        if ((footnoteReserveDip > 0 && segment.Page.ColumnCount <= 1)
            || (!mirrorPrintFallback && (UsesPagewiseMirrorIndents(document) || UsesBodyOutdentProjection(document))))
        {
            return PaginateWithPerPageFootnoteReserve(
                sourceFlow, scratchBlocks, modelBlocks, document, segment, end,
                new Size(pageWidth, pageHeight), new Thickness(left, top, right, bottom),
                pageOffset, assignment, segmentPaginations, topInsetDip, bottomInsetDip, physicalPageOffset,
                mirrorPrintFallback, renderedSpans);
        }

        var segmentFlow = new FlowDocument
        {
            PageWidth = pageWidth,
            PageHeight = pageHeight,
            PagePadding = new Thickness(left, top, right, bottom + footnoteReserveDip),
            FontFamily = sourceFlow.FontFamily,
            FontSize = sourceFlow.FontSize
        };
        DocumentView.ApplyColumnLayout(segmentFlow, segment.Page, useNativeColumnRule: false);
        for (var i = segment.Start; i < end; i++)
            segmentFlow.Blocks.Add(scratchBlocks[i]);

        var innerPaginator = ((IDocumentPaginatorSource)segmentFlow).DocumentPaginator;
        innerPaginator.PageSize = new Size(pageWidth, pageHeight);
        innerPaginator.ComputePageCount();
        var segmentPageCount = Math.Max(1, innerPaginator.PageCount);

        // Ask the paginator for each block's actual page. The previous implementation only
        // advanced on explicit BreakPageBefore flags, leaving all ordinary overflow blocks on
        // page 0 and attaching later-page footnotes to the wrong body page.
        var dynamicPaginator = innerPaginator as DynamicDocumentPaginator;
        var currentLocalPage = 0;

        for (var i = segment.Start; i < end; i++)
        {
            var scratch = scratchBlocks[i];
            if (renderedSpans is not null && dynamicPaginator is not null
                && scratch is System.Windows.Documents.Paragraph)
                RecordParagraphSpan(renderedSpans, i, scratch, dynamicPaginator, pageOffset);
            try
            {
                if (dynamicPaginator is not null)
                {
                    var markerPositions = DocumentView.CollectFootnoteMarkerPositions([scratch]);
                    var pageNumber = markerPositions.Count > 0
                        ? markerPositions
                            .Select(dynamicPaginator.GetPageNumber)
                            .Where(page => page >= 0)
                            .DefaultIfEmpty(dynamicPaginator.GetPageNumber(scratch.ContentStart))
                            .Max()
                        : dynamicPaginator.GetPageNumber(scratch.ContentStart);
                    if (pageNumber >= 0)
                        currentLocalPage = Math.Clamp(pageNumber, 0, segmentPageCount - 1);
                }
            }
            catch (NotSupportedException) { }
            catch (InvalidOperationException) { }

            assignment[i] = pageOffset + currentLocalPage;
        }

        // Print: under "restart each page" every body mark shows its page's own footnote number (Word).
        if (segmentPaginations is not null && dynamicPaginator is not null)
            DocumentView.RenumberFootnoteMarksByPage(segmentFlow, dynamicPaginator, document);

        segmentPaginations?.Add(new SegmentPagination(
            pageOffset,
            segmentPageCount,
            segment.Page,
            innerPaginator,
            topInsetDip,
            bottomInsetDip,
            footnoteReserveDip));
        return segmentPageCount;
    }

    /// <summary>
    /// Paginates a footnoted, single-column segment page by page, giving every page the footnote
    /// reserve of the notes that page actually carries -- what Word does. One uniform reserve sized for
    /// the segment's most heavily annotated page (all a single WPF flow can express, since a
    /// <see cref="FlowDocument"/> has one page box) left every lighter page with a band of empty body
    /// and multiplied the page count.
    /// <para>
    /// Each pass lays out the remaining blocks, sizes the reserve for the notes of the blocks that
    /// start on the first page, re-lays it out under that reserve, and cuts the flow where the second
    /// page begins -- splitting the straddling paragraph with <see cref="TextPointer.InsertParagraphBreak"/>
    /// so its remaining lines continue on the next page. The cut-off page becomes its own
    /// <see cref="SegmentPagination"/>. A straddling block that cannot be split (a table, a list)
    /// stays whole and its chunk simply spans more than one page.
    /// </para>
    /// </summary>
    private static int PaginateWithPerPageFootnoteReserve(
        FlowDocument sourceFlow,
        System.Windows.Documents.Block[] scratchBlocks,
        IReadOnlyList<FreeW.Core.Model.Block> modelBlocks,
        TextDocument document,
        PageSegment segment,
        int end,
        Size pageSize,
        Thickness padding,
        int pageOffset,
        int[] assignment,
        List<SegmentPagination>? segmentPaginations,
        double topInsetDip,
        double bottomInsetDip,
        int physicalPageOffset,
        bool mirrorPrintFallback,
        StyleReferencePageSpan[]? renderedSpans)
    {
        // The note plan already includes Word's separator line box, which is the only clearance Word keeps
        // between the last body line and the notes.
        const double footnoteFrameClearanceDip = 0.0;
        var (contentWidthDip, _) = PageLayout.ContentAreaDip(segment.Page);
        // WPF block margins cannot be negative. Expand the page's content box into its margins
        // and compensate every top-level block, preserving its original physical text edges.
        var negativeEdgeDip = mirrorPrintFallback ? 0 : modelBlocks.Skip(segment.Start).Take(end - segment.Start)
            .OfType<FreeW.Core.Model.Paragraph>()
            .Select(p => DocumentParagraphFormattingResolver.Resolve(document, p))
            .Select(f => Math.Max(0, -Math.Min(f.IndentLeftPt, f.IndentRightPt)) * 96.0 / 72.0)
            .DefaultIfEmpty(0).Max();
        var columns = Math.Max(1, segment.Page.ColumnCount);
        var virtualSheet = columns == 1 && negativeEdgeDip > Math.Min(padding.Left, padding.Right);
        var gapDip = Math.Max(0, segment.Page.ColumnSpacingPt * 96.0 / 72.0);
        var availableExpansion = columns > 1
            ? Math.Min(negativeEdgeDip, Math.Min(Math.Max(0, padding.Left), gapDip / 2))
            : negativeEdgeDip;
        var leftExpansion = virtualSheet ? negativeEdgeDip : Math.Min(Math.Max(0, padding.Left), availableExpansion);
        var rightExpansion = virtualSheet ? negativeEdgeDip : Math.Min(Math.Max(0, padding.Right), availableExpansion);
        var layoutSize = virtualSheet ? new Size(pageSize.Width + 2 * negativeEdgeDip, pageSize.Height) : pageSize;
        var layoutLeft = virtualSheet ? padding.Left : padding.Left - leftExpansion;
        var layoutRight = virtualSheet ? padding.Right : padding.Right - rightExpansion;

        FlowDocument NewFlow(double reserveDip)
        {
            var flow = new FlowDocument
            {
                PageWidth = layoutSize.Width,
                PageHeight = pageSize.Height,
                PagePadding = new Thickness(layoutLeft, padding.Top,
                    layoutRight, padding.Bottom + reserveDip - LastLineLeadingAllowanceDip),
                FontFamily = sourceFlow.FontFamily,
                FontSize = sourceFlow.FontSize
            };
            DocumentView.ApplyColumnLayout(flow, segment.Page, useNativeColumnRule: false);
            if (segment.Page.ColumnCount > 1 && negativeEdgeDip > 0)
            {
                // Grow each column by twice the edge expansion and reduce the gaps by the
                // same amount. This preserves the original column origins and text widths.
                flow.ColumnWidth += leftExpansion + rightExpansion;
                flow.ColumnGap -= leftExpansion + rightExpansion;
                flow.IsColumnWidthFlexible = false;
            }
            return flow;
        }

        // Each pending entry is a top-level flow block and the model block it renders; a paragraph's
        // split-off remainder is a continuation of the same model block.
        var pending = new List<(System.Windows.Documents.Block Block, int ModelIndex, bool IsContinuation)>();
        var work = NewFlow(0);
        for (var i = segment.Start; i < end; i++)
        {
            // A paragraph with a manual page/column break renders as a Section of fragments, the later ones
            // breaking before themselves. Kept whole it straddles the page boundary and its chunk would
            // end at the break fragment's page, starting the content after it on yet another page; laid
            // out as separate blocks, the break simply starts the next page like any other block.
            if (scratchBlocks[i] is System.Windows.Documents.Section section
                && section.Blocks.Count > 0
                && section.Blocks.All(child => child is System.Windows.Documents.Paragraph))
            {
                var children = section.Blocks.ToList();
                section.Blocks.Clear();

                // A break that ends its paragraph keeps the empty paragraph mark on the page it ends
                // (Word does not start the next page with a blank line): the break moves to the next
                // block and the empty remainder takes no height.
                if (children.Count > 1
                    && children[^1] is System.Windows.Documents.Paragraph { BreakPageBefore: true } remainder
                    && !HasText(remainder.ContentStart, remainder.ContentEnd)
                    && !remainder.Inlines.OfType<InlineUIContainer>().Any()
                    && i + 1 < end
                    && scratchBlocks[i + 1] is not System.Windows.Documents.Section)
                {
                    remainder.BreakPageBefore = false;
                    remainder.Margin = new Thickness(remainder.Margin.Left, 0, remainder.Margin.Right, 0);
                    remainder.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
                    remainder.LineHeight = 0.01;
                    scratchBlocks[i + 1].BreakPageBefore = true;
                }

                for (var c = 0; c < children.Count; c++)
                {
                    pending.Add((children[c], i, c > 0));
                    work.Blocks.Add(children[c]);
                }
                continue;
            }

            pending.Add((scratchBlocks[i], i, false));
            work.Blocks.Add(scratchBlocks[i]);
        }

        if (leftExpansion > 0 || rightExpansion > 0)
        {
            foreach (var entry in pending)
            {
                var margin = entry.Block.Margin;
                var formatting = modelBlocks[entry.ModelIndex] is FreeW.Core.Model.Paragraph paragraph
                    ? DocumentParagraphFormattingResolver.Resolve(document, paragraph) : null;
                // BuildParagraph clamps WPF margins. Restore signed body edges before adding
                // the expansion so print measurement uses the authored wrapping width.
                var left = formatting is not null && entry.Block is System.Windows.Documents.Paragraph
                    ? formatting.IndentLeftPt * 96.0 / 72.0 : (double.IsFinite(margin.Left) ? margin.Left : 0);
                var right = formatting is not null && entry.Block is System.Windows.Documents.Paragraph
                    ? formatting.IndentRightPt * 96.0 / 72.0 : (double.IsFinite(margin.Right) ? margin.Right : 0);
                entry.Block.Margin = new Thickness(
                    Math.Max(0, left + leftExpansion), margin.Top,
                    Math.Max(0, right + rightExpansion), margin.Bottom);
            }
        }

        var workPaginator = ((IDocumentPaginatorSource)work).DocumentPaginator;
        workPaginator.PageSize = layoutSize;
        var dynamicWork = (DynamicDocumentPaginator)workPaginator;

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

        // A note that does not fit continues on the next pages (Word); the overflow is carried.
        var bodyHeightDip = Math.Max(0, pageSize.Height - padding.Top - padding.Bottom);
        // Separator line box plus one note line: the least of a note Word keeps with its reference.
        const double minimumSplitBandDip = 36.0;
        var carriedNoteDip = 0.0;

        // The notes a page carries are those whose reference mark lands on it (Word keeps a reference and
        // its note together), not every note of a paragraph that merely starts on the page.
        List<int> NoteIdsOnFirstPage(int blockCount) =>
            ResolveNoteIdsOnFirstPage(
                pending.Take(blockCount).Select(entry => (entry.Block, entry.ModelIndex, entry.IsContinuation)),
                pending.Select(entry => (entry.Block, entry.ModelIndex)).ToList(),
                modelIndex => modelBlocks[modelIndex],
                dynamicWork);

        double NoteDemandFor(int blockCount)
        {
            var ids = NoteIdsOnFirstPage(blockCount);
            if (ids.Count == 0)
                return carriedNoteDip;
            var own = DocumentNoteRegionPlanner.BuildFootnoteRegion(document, ids, pageNumber: 1, contentWidthDip, WpfNoteTextMeasure.Measure);
            // The carried height already includes a separator line; the page shows only one.
            return carriedNoteDip <= 0
                ? own.EstimatedHeightDip
                : own.EstimatedHeightDip + carriedNoteDip - own.SeparatorHeightDip;
        }

        // The pages of a run of overflowing notes, composed exactly as the print path draws them
        // (DocumentNoteRegionPlanner.BuildSequentialFootnoteBands) so the carried height matches the text
        // that really continues.
        var carryChain = new List<(IReadOnlyList<int> FootnoteIds, double BandHeightDip, int PageNumber)>();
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
                : ClampFootnoteReserveDip(
                    Math.Min(demand + FootnoteMarkLineExtraDip * NoteIdsOnFirstPage(blockCount).Count, bodyHeightDip)
                        + footnoteFrameClearanceDip,
                    segment.Page);
        }

        void SetReserve(double reserveDip) =>
            work.PagePadding = new Thickness(layoutLeft, padding.Top,
                layoutRight, padding.Bottom + reserveDip - LastLineLeadingAllowanceDip);

        // The last of the first blockCount entries that carries its own footnote reference, or -1. Evaluated
        // under the reserve currently set (callers use none): the entry's last reference mark that sits on
        // the first page is remembered so that "is the reference still kept?" is judged at the line of the
        // mark, not just at the start of its paragraph -- a long paragraph can stay on the page while the
        // line holding its mark (and so its note) is pushed to the next one.
        TextPointer? lastReferenceMark = null;
        int LastReferencingEntry(int blockCount)
        {
            lastReferenceMark = null;
            for (var index = Math.Min(blockCount, pending.Count) - 1; index >= 0; index--)
            {
                if (pending[index].IsContinuation
                    || !FootnoteIdsInModelBlock(modelBlocks[pending[index].ModelIndex]).Any())
                    continue;
                var markers = DocumentView.CollectFootnoteMarkers([pending[index].Block], includeAutomationIdMarks: true);
                foreach (var marker in markers)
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

        // The largest band (at most upperDip) under which entry lastReferencing still starts on the page,
        // or 0 when even the separator plus one note line would push it off.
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

        var mirrorIndents = !mirrorPrintFallback && UsesPagewiseMirrorIndents(document);
        var localPage = 0;
        while (pending.Count > 0)
        {
            if (mirrorIndents)
            {
                // Measure the remaining flow with this physical page's edges before locating its
                // overflow. The next pass remeasures the split remainder with the opposite edges.
                foreach (var entry in pending)
                {
                    if (modelBlocks[entry.ModelIndex] is not FreeW.Core.Model.Paragraph modelParagraph
                        || entry.Block is System.Windows.Documents.List { ListItems.Count: > 1 })
                        continue;
                    var formatting = DocumentParagraphFormattingResolver.Resolve(document, modelParagraph);
                    if (formatting.MirrorIndents != true)
                        continue;
                    var edges = ParagraphIndentPlanner.Resolve(formatting, physicalPageOffset + localPage + 1,
                        swapMirrorIndents: document.DoNotFlipMirrorIndents == true);
                    foreach (var paragraph in EnumerateRenderedBodyParagraphs([entry.Block]))
                    {
                        var margin = paragraph.Margin;
                        paragraph.Margin = new Thickness(
                            Math.Max(0, edges.LeftPt * 96.0 / 72.0 + leftExpansion), margin.Top,
                            Math.Max(0, edges.RightPt * 96.0 / 72.0 + rightExpansion), margin.Bottom);
                    }
                }
            }
            // Each pass starts a fresh page, so a page break before its first block is already honoured;
            // left set, WPF would emit an empty page ahead of it.
            if (pending[0].Block.BreakPageBefore)
                pending[0].Block.BreakPageBefore = false;

            // The notes of what fits without a reserve are an upper bound for this page; under that
            // reserve fewer blocks fit, so try the smaller reserve they need and keep it only if it
            // still covers the page it produces.
            SetReserve(0);
            var bandSplitsNote = false;
            var countWithoutReserve = CountBlocksStartingOnFirstPage();
            var lastReferencing = LastReferencingEntry(countWithoutReserve);
            var reserveDip = ReserveFor(countWithoutReserve);
            if (reserveDip > 0)
            {
                SetReserve(reserveDip);
                if (lastReferencing >= 0 && !ReferenceStaysOnFirstPage(lastReferencing))
                {
                    // Word keeps a note with its reference line: when the whole note band would push the
                    // referencing text off the page, the band shrinks to what still leaves that reference
                    // on the page and the rest of the note continues on the next page. Only when not even
                    // the separator and a first note line fit does the reference move on.
                    // Word moves the last reference lines (with their notes) to the next page before it splits a
                    // note, so first look for the most blocks whose own notes fit beside them.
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

            // Find where the second page begins, by page number rather than by hit-testing the page
            // (DynamicDocumentPaginator.GetPagePosition probes the page's top-left corner, which in
            // right-to-left text is the END of the first line, not its start).
            // A paragraph ending the page with its note reference needs its space after as well beside the band
            // (Word keeps the reference line off a page that cannot also hold the gap that follows it).
            var lastOnPage = CountBlocksStartingOnFirstPage() - 1;
            if (!bandSplitsNote && reserveDip > 0 && lastOnPage >= 0 && lastOnPage < pending.Count
                && !pending[lastOnPage].IsContinuation
                && pending[lastOnPage].Block is System.Windows.Documents.Paragraph closing
                && closing.Margin.Bottom > 0.5
                && FootnoteIdsInModelBlock(modelBlocks[pending[lastOnPage].ModelIndex]).Any()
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
                    take = index; // the next page starts exactly at this block
                    break;
                }

                if (dynamicWork.GetPageNumber(block.ContentEnd) <= 0)
                    continue;

                if (segmentPaginations is not null && block is System.Windows.Documents.List
                    && modelBlocks[pending[index].ModelIndex] is FreeW.Core.Model.Paragraph listParagraph
                    && DocumentParagraphFormattingResolver.Resolve(document, listParagraph).MirrorIndents == true)
                {
                    // A native marker belongs to the ListItem, not its text. For a single
                    // paragraph item we can move the text remainder into the flow without
                    // repeating that marker. Complex/computed-marker lists remain unsafe.
                    var remainder = SplitMirroredNativeListItem(dynamicWork, work,
                        (System.Windows.Documents.List)block);
                    if (remainder is null)
                        throw new UnsupportedMirrorPrintException(
                            "A mirrored list item spans physical pages. Its continuation cannot yet be " +
                            "remeasured safely without changing the list marker or indentation.");
                    pending.Insert(index + 1, (remainder, pending[index].ModelIndex, true));
                }

                take = index + 1; // straddles the boundary; stays whole unless it can be split
                if (block is System.Windows.Documents.Paragraph paragraph
                    && FindFirstPositionOnLaterPage(dynamicWork, paragraph) is { } splitAt
                    && HasText(paragraph.ContentStart, splitAt))
                {
                    if (!HasText(splitAt, paragraph.ContentEnd))
                        break; // only the paragraph mark spills over: nothing to carry forward
                    if (SplitParagraphAt(paragraph, splitAt) is { } remainder)
                        pending.Insert(index + 1, (remainder, pending[index].ModelIndex, true));
                }
                else if (block is System.Windows.Documents.Paragraph && index > 0)
                {
                    take = index; // no text of it fits on this page after all
                }
                else if (segmentPaginations is not null
                    && block is System.Windows.Documents.Table straddlingTable
                    && SplitTableAtFirstOverflowRow(dynamicWork, straddlingTable) is { } tableRemainder)
                {
                    // Printed/exported pages only (the assignment-only pass the paged editor's incremental session
                    // mirrors keeps the table whole): the rows that do not fit continue on the next page as a
                    // table of their own, like Word, so the content after the table follows them instead of
                    // starting yet another page.
                    work.Blocks.InsertAfter(straddlingTable, tableRemainder);
                    pending.Insert(index + 1, (tableRemainder, pending[index].ModelIndex, true));
                }

                break;
            }
            take = Math.Clamp(take, 1, pending.Count);
            // Whatever of this page's notes does not fit in its (capped) band continues on the next page.
            var chunkFootnoteIds = NoteIdsOnFirstPage(take);
            UpdateCarry(chunkFootnoteIds, Math.Max(0, reserveDip - footnoteFrameClearanceDip), take);
            var chunk = NewFlow(reserveDip);
            for (var i = 0; i < take; i++)
            {
                work.Blocks.Remove(pending[i].Block);
                chunk.Blocks.Add(pending[i].Block);
            }

            var chunkPaginator = ((IDocumentPaginatorSource)chunk).DocumentPaginator;
            chunkPaginator.PageSize = layoutSize;
            chunkPaginator.ComputePageCount();
            var chunkPages = Math.Max(1, chunkPaginator.PageCount);
            var dynamicChunk = chunkPaginator as DynamicDocumentPaginator;
            // Print: under "restart each page" every body mark is numbered among the marks on its own page
            // (Word; the paged editor numbers its pages' marks the same way).
            if (segmentPaginations is not null && dynamicChunk is not null)
                DocumentView.RenumberFootnoteMarksByPage(chunk, dynamicChunk, document);
            for (var i = 0; i < take; i++)
            {
                if (renderedSpans is not null && dynamicChunk is not null
                    && pending[i].Block is System.Windows.Documents.Paragraph)
                    RecordParagraphSpan(renderedSpans, pending[i].ModelIndex, pending[i].Block, dynamicChunk, pageOffset + localPage);
                if (pending[i].IsContinuation)
                    continue;
                var page = chunkPages > 1 && dynamicChunk is not null
                    ? Math.Clamp(dynamicChunk.GetPageNumber(pending[i].Block.ContentStart), 0, chunkPages - 1)
                    : 0;
                assignment[pending[i].ModelIndex] = pageOffset + localPage + page;
            }

            segmentPaginations?.Add(new SegmentPagination(
                pageOffset + localPage,
                chunkPages,
                segment.Page,
                virtualSheet ? new ExpandedSheetPaginator(chunkPaginator, pageSize, negativeEdgeDip) : chunkPaginator,
                topInsetDip,
                bottomInsetDip,
                reserveDip,
                chunkFootnoteIds));
            localPage += chunkPages;
            pending.RemoveRange(0, take);
        }

        // Note text still continuing after the last body line gets pages of its own, as in Word: an
        // empty body and a band holding the continuation, until every note character is placed.
        for (var guard = 0; carriedNoteDip > 0.5 && guard < 200; guard++)
        {
            var reserveDip = ClampFootnoteReserveDip(Math.Min(carriedNoteDip, bodyHeightDip), segment.Page);
            if (reserveDip <= 0)
                break;
            var continuationFlow = NewFlow(reserveDip);
            continuationFlow.Blocks.Add(new System.Windows.Documents.Paragraph
            {
                Margin = new Thickness(0),
                LineHeight = 0.01,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            });
            var continuationPaginator = ((IDocumentPaginatorSource)continuationFlow).DocumentPaginator;
            continuationPaginator.PageSize = layoutSize;
            continuationPaginator.ComputePageCount();
            UpdateCarry(Array.Empty<int>(), reserveDip, 0);
            segmentPaginations?.Add(new SegmentPagination(
                pageOffset + localPage,
                1,
                segment.Page,
                virtualSheet ? new ExpandedSheetPaginator(continuationPaginator, pageSize, negativeEdgeDip) : continuationPaginator,
                topInsetDip,
                bottomInsetDip,
                reserveDip,
                Array.Empty<int>()));
            localPage++;
        }

        return Math.Max(1, localPage);
    }

    private static void RecordParagraphSpan(StyleReferencePageSpan[] spans, int index,
        System.Windows.Documents.Block block, DynamicDocumentPaginator paginator, int offset)
    {
        try
        {
            var first = paginator.GetPageNumber(block.ContentStart);
            var last = first;
            var position = block.ContentEnd;
            while (position is not null && position.CompareTo(block.ContentStart) > 0)
            {
                if (position.GetPointerContext(LogicalDirection.Backward) == TextPointerContext.Text)
                {
                    if (position.GetPositionAtOffset(-1, LogicalDirection.Backward) is { } probe)
                        last = paginator.GetPageNumber(probe);
                    break;
                }
                position = position.GetNextContextPosition(LogicalDirection.Backward);
            }
            if (first < 0 || last < first)
                return;
            var previous = spans[index];
            spans[index] = new StyleReferencePageSpan(
                previous.FirstPage < 0 ? offset + first : Math.Min(previous.FirstPage, offset + first),
                Math.Max(previous.LastPage, offset + last));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // Leave this block at its start-page fallback if WPF cannot locate the text.
        }
    }

    /// <summary>
    /// The first position of <paramref name="paragraph"/> that the paginator places after its first
    /// page -- page numbers never decrease along the text, so a binary search over the paragraph's
    /// symbol offsets finds it. Null when the whole paragraph is on the first page.
    /// </summary>
    internal static TextPointer? FindFirstPositionOnLaterPage(
        DynamicDocumentPaginator paginator,
        System.Windows.Documents.Paragraph paragraph)
    {
        var low = 0;
        var high = paragraph.ContentStart.GetOffsetToPosition(paragraph.ContentEnd);
        if (high <= 0 || paginator.GetPageNumber(paragraph.ContentEnd) <= 0)
            return null;

        while (high - low > 1)
        {
            var middle = (low + high) / 2;
            var probe = paragraph.ContentStart.GetPositionAtOffset(middle, LogicalDirection.Forward);
            if (probe is not null && paginator.GetPageNumber(probe) > 0)
                high = middle;
            else
                low = middle;
        }

        return paragraph.ContentStart.GetPositionAtOffset(high, LogicalDirection.Forward);
    }

    /// <summary>
    /// Moves the rows of a table that straddles the first page's bottom edge and do not fit on it into a new
    /// table (same columns and chrome) returned as the continuation, leaving the rows that fit in
    /// <paramref name="table"/>. A row that starts on the page but runs past its edge moves whole. Null when no
    /// row boundary can split the table (the first row already overflows, or every row fits).
    /// </summary>
    internal static System.Windows.Documents.Table? SplitTableAtFirstOverflowRow(
        DynamicDocumentPaginator paginator,
        System.Windows.Documents.Table table)
    {
        var rows = table.RowGroups.SelectMany(group => group.Rows).ToList();
        var splitIndex = -1;
        for (var index = 0; index < rows.Count; index++)
        {
            var lastPage = 0;
            foreach (var cell in rows[index].Cells)
            {
                try
                {
                    lastPage = Math.Max(lastPage, paginator.GetPageNumber(cell.ContentStart));
                    lastPage = Math.Max(lastPage, paginator.GetPageNumber(cell.ContentEnd));
                }
                catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
                {
                }
            }

            if (lastPage > 0)
            {
                splitIndex = index;
                break;
            }
        }

        if (splitIndex <= 0)
            return null;

        var remainder = new System.Windows.Documents.Table
        {
            CellSpacing = table.CellSpacing,
            Margin = new Thickness(table.Margin.Left, 0, table.Margin.Right, table.Margin.Bottom),
            Padding = table.Padding,
            BorderBrush = table.BorderBrush,
            BorderThickness = table.BorderThickness,
            Background = table.Background,
            FlowDirection = table.FlowDirection,
            TextAlignment = table.TextAlignment,
            Tag = table.Tag,
        };
        foreach (var column in table.Columns)
            remainder.Columns.Add(new TableColumn { Width = column.Width, Background = column.Background });
        var group = new TableRowGroup();
        remainder.RowGroups.Add(group);
        foreach (var row in rows.Skip(splitIndex).ToList())
        {
            ((TableRowGroup)row.Parent).Rows.Remove(row);
            group.Rows.Add(row);
        }

        table.Margin = new Thickness(table.Margin.Left, table.Margin.Top, table.Margin.Right, 0);
        return remainder;
    }

    internal static bool HasText(TextPointer start, TextPointer end) =>
        new TextRange(start, end).Text.Any(character => !char.IsWhiteSpace(character));

    /// <summary>Split only a single native-marker item whose paragraph has text on both pages.
    /// The continuation is a top-level paragraph so it can be remeasured without a marker.</summary>
    internal static System.Windows.Documents.Paragraph? SplitMirroredNativeListItem(
        DynamicDocumentPaginator paginator, FlowDocument flow, System.Windows.Documents.List list)
    {
        if (list.MarkerStyle is not (TextMarkerStyle.Decimal or TextMarkerStyle.Disc)
            || list.ListItems.Count != 1 || list.ListItems.FirstListItem is not { } item
            || item.Blocks.Count != 1 || item.Blocks.FirstBlock is not System.Windows.Documents.Paragraph paragraph
            || paginator.GetPageNumber(paragraph.ContentStart) != 0
            || FindFirstPositionOnLaterPage(paginator, paragraph) is not { } split
            || !HasText(paragraph.ContentStart, split) || !HasText(split, paragraph.ContentEnd))
            return null;

        var remainder = SplitParagraphAt(paragraph, split);
        if (remainder is null)
            return null;
        // InsertParagraphBreak may split the ListItem as well as the paragraph.
        if (remainder.Parent is not ListItem remainderItem || remainderItem.Parent != list)
            return null;
        remainderItem.Blocks.Remove(remainder);
        if (!ReferenceEquals(remainderItem, item))
            list.ListItems.Remove(remainderItem);
        flow.Blocks.InsertAfter(list, remainder);
        return remainder;
    }
    /// <summary>
    /// Splits <paramref name="paragraph"/> at <paramref name="position"/> and returns the new paragraph
    /// holding the remainder, formatted as a continuation: no first-line indent and no space between
    /// the two halves. Null when the position cannot be split (it is not inside this paragraph's text).
    /// </summary>
    internal static System.Windows.Documents.Paragraph? SplitParagraphAt(
        System.Windows.Documents.Paragraph paragraph,
        TextPointer position)
    {
        if (!ReferenceEquals(position.Paragraph, paragraph))
            return null;

        System.Windows.Documents.Paragraph? remainder;
        try
        {
            remainder = position.InsertParagraphBreak().Paragraph;
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        if (remainder is null || ReferenceEquals(remainder, paragraph))
            return null;

        // A footnote-reserve pass can split a paragraph outside the native paginator.
        // Keep its line-break policy on both fragments for subsequent page passes.
        remainder.MinOrphanLines = paragraph.MinOrphanLines;
        remainder.MinWidowLines = paragraph.MinWidowLines;
        remainder.KeepTogether = paragraph.KeepTogether;
        remainder.KeepWithNext = paragraph.KeepWithNext;
        remainder.TextIndent = 0;
        remainder.BreakPageBefore = false;
        remainder.Margin = new Thickness(remainder.Margin.Left, 0, remainder.Margin.Right, remainder.Margin.Bottom);
        paragraph.Margin = new Thickness(paragraph.Margin.Left, paragraph.Margin.Top, paragraph.Margin.Right, 0);
        return remainder;
    }

    /// <summary>
    /// Given a fully laid-out provisional <see cref="FlowDocument"/> (its real blocks already added,
    /// page geometry and margins-only <see cref="FlowDocument.PagePadding"/> already set — no footnote
    /// reserve applied yet), returns the reserve height needed at the foot of the tallest single page,
    /// based on the footnotes that actually land on each of that flow's pages — the same per-page
    /// reserve Print/Print Preview/PDF/XPS need. This is deliberately NOT the combined height of every
    /// footnote the whole document owns: that would shrink every page's usable body area far more than
    /// Word does whenever a document's footnotes are spread across more than one page.
    /// <para>
    /// <paramref name="modelBlocks"/> must line up 1:1, by index, with <paramref name="provisionalFlow"/>'s
    /// top-level blocks (the invariant every clone built by <c>PrintLayout.BuildPaginatedDocument</c>
    /// preserves). Footnote ids are read directly from each model block's <c>Run.FootnoteId</c> rather
    /// than from the WPF clone's elements: <c>PrintLayout.CloneElement</c>'s XamlWriter/XamlReader round
    /// trip never carries the non-public <c>Tag</c> a live editor surface stamps its <c>Run</c>s with
    /// back onto the deserialized clone, so a Tag-based marker lookup (<see cref="DocumentView.CollectFootnoteMarkers"/>)
    /// silently finds nothing on any print/preview/PDF/XPS or page-break-gutter clone flow.
    /// </para>
    /// </summary>
    internal static double ComputeMaxPerPageFootnoteReserveDip(
        FlowDocument provisionalFlow,
        IReadOnlyList<FreeW.Core.Model.Block> modelBlocks,
        TextDocument document,
        PageSettings page,
        double contentWidthDip)
    {
        ArgumentNullException.ThrowIfNull(provisionalFlow);
        ArgumentNullException.ThrowIfNull(modelBlocks);
        ArgumentNullException.ThrowIfNull(document);

        if (document.Footnotes.Count == 0)
            return 0;

        // A run of blocks that references no footnote at all (a cover page, a contents section, ...)
        // needs no reserve. Without this, "no page of this flow carries a footnote" fell through to
        // the whole-document fallback below and reserved every footnote the document owns on each of
        // these pages -- leaving one line of body per page.
        if (!modelBlocks.Any(block => FootnoteIdsInModelBlock(block).Any()))
            return 0;

        const double footnoteFrameClearanceDip = 24.0;

        var provisionalPaginator = ((IDocumentPaginatorSource)provisionalFlow).DocumentPaginator;
        provisionalPaginator.PageSize = new Size(provisionalFlow.PageWidth, provisionalFlow.PageHeight);
        provisionalPaginator.ComputePageCount();

        var footnoteIdsByPage = ComputeFootnoteIdsByPageFromModel(provisionalFlow, provisionalPaginator, modelBlocks);
        var maxReserveDip = 0.0;
        foreach (var pageFootnoteIds in footnoteIdsByPage.Values)
        {
            if (pageFootnoteIds.Count == 0)
                continue;
            var pagePlan = DocumentNoteRegionPlanner.BuildFootnoteRegion(
                document, pageFootnoteIds, pageNumber: 1, contentWidthDip, WpfNoteTextMeasure.Measure);
            if (pagePlan.EstimatedHeightDip <= 0)
                continue;
            var pageReserveDip = ClampFootnoteReserveDip(
                pagePlan.EstimatedHeightDip + footnoteFrameClearanceDip, page);
            if (pageReserveDip > maxReserveDip)
                maxReserveDip = pageReserveDip;
        }

        // No page in this flow resolved to carrying any footnote reference (e.g. the flow's paginator
        // does not support the dynamic page-number query this needs): fall back to the whole-document
        // estimate as a safe upper bound rather than silently reserving nothing.
        if (footnoteIdsByPage.Count == 0)
        {
            var noteIds = document.Footnotes.Keys.OrderBy(id => id).ToList();
            var wholeDocumentPlan = DocumentNoteRegionPlanner.BuildFootnoteRegion(
                document, noteIds, pageNumber: 1, contentWidthDip, WpfNoteTextMeasure.Measure);
            if (wholeDocumentPlan.EstimatedHeightDip > 0)
            {
                maxReserveDip = ClampFootnoteReserveDip(
                    wholeDocumentPlan.EstimatedHeightDip + footnoteFrameClearanceDip, page);
            }
        }

        return maxReserveDip;
    }

    /// <summary>
    /// Whether <see cref="ComputeMaxPerPageFootnoteReserveDip"/> would return a positive reserve for the
    /// same inputs, decided page by page in document order: the first page whose notes need a reserve
    /// answers it, so only the pages up to that one are laid out instead of the whole flow.
    /// </summary>
    private static bool HasPositivePerPageFootnoteReserve(
        FlowDocument provisionalFlow,
        IReadOnlyList<FreeW.Core.Model.Block> modelBlocks,
        TextDocument document,
        PageSettings page,
        double contentWidthDip)
    {
        if (document.Footnotes.Count == 0 || !modelBlocks.Any(block => FootnoteIdsInModelBlock(block).Any()))
            return false;

        var paginator = ((IDocumentPaginatorSource)provisionalFlow).DocumentPaginator;
        paginator.PageSize = new Size(provisionalFlow.PageWidth, provisionalFlow.PageHeight);
        var flowBlocks = provisionalFlow.Blocks.ToArray();
        var pairedCount = Math.Min(flowBlocks.Length, modelBlocks.Count);
        if (paginator is not DynamicDocumentPaginator dynamicPaginator
            || !modelBlocks.Take(pairedCount).Any(block => FootnoteIdsInModelBlock(block).Any()))
        {
            // The full measurement's own fallbacks decide these cases.
            return ComputeMaxPerPageFootnoteReserveDip(provisionalFlow, modelBlocks, document, page, contentWidthDip) > 0;
        }

        const double footnoteFrameClearanceDip = 24.0;
        bool PageNeedsReserve(IReadOnlyList<int> pageFootnoteIds)
        {
            if (pageFootnoteIds.Count == 0)
                return false;
            var plan = DocumentNoteRegionPlanner.BuildFootnoteRegion(document, pageFootnoteIds, pageNumber: 1, contentWidthDip, WpfNoteTextMeasure.Measure);
            return plan.EstimatedHeightDip > 0
                && ClampFootnoteReserveDip(plan.EstimatedHeightDip + footnoteFrameClearanceDip, page) > 0;
        }

        // Same grouping as ComputeFootnoteIdsByPageFromModel. Block start pages never decrease along the
        // flow, so a page's id list is complete as soon as a block starts on a later page.
        var currentPage = 0;
        var pageIds = new List<int>();
        for (var i = 0; i < pairedCount; i++)
        {
            try
            {
                var pageNumber = dynamicPaginator.GetPageNumber(flowBlocks[i].ContentStart);
                if (pageNumber >= 0 && pageNumber != currentPage)
                {
                    if (PageNeedsReserve(pageIds))
                        return true;
                    pageIds.Clear();
                    currentPage = pageNumber;
                }
            }
            catch (NotSupportedException) { }
            catch (InvalidOperationException) { }

            foreach (var footnoteId in FootnoteIdsInModelBlock(modelBlocks[i]))
            {
                if (!pageIds.Contains(footnoteId))
                    pageIds.Add(footnoteId);
            }
        }

        return PageNeedsReserve(pageIds);
    }

    /// <summary>
    /// Maps each physical page of <paramref name="paginator"/> to the distinct footnote ids referenced
    /// by the model blocks that land on it, by pairing <paramref name="flow"/>'s top-level blocks 1:1
    /// by index with <paramref name="modelBlocks"/> and reading each block's own footnote reference ids
    /// (<c>Run.FootnoteId</c>) directly from the model — see <see cref="ComputeMaxPerPageFootnoteReserveDip"/>
    /// for why this must not rely on a WPF clone's <c>Run.Tag</c>.
    /// </summary>
    private static IReadOnlyDictionary<int, IReadOnlyList<int>> ComputeFootnoteIdsByPageFromModel(
        FlowDocument flow,
        DocumentPaginator paginator,
        IReadOnlyList<FreeW.Core.Model.Block> modelBlocks)
    {
        var result = new Dictionary<int, List<int>>();
        if (paginator is not DynamicDocumentPaginator dynamicPaginator)
            return result.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<int>)kv.Value);

        var flowBlocks = flow.Blocks.ToArray();
        var pageCount = Math.Max(1, paginator.PageCount);
        var currentPage = 0;

        for (var i = 0; i < flowBlocks.Length && i < modelBlocks.Count; i++)
        {
            try
            {
                var pageNumber = dynamicPaginator.GetPageNumber(flowBlocks[i].ContentStart);
                if (pageNumber >= 0)
                    currentPage = Math.Clamp(pageNumber, 0, pageCount - 1);
            }
            catch (NotSupportedException) { }
            catch (InvalidOperationException) { }

            foreach (var footnoteId in FootnoteIdsInModelBlock(modelBlocks[i]))
            {
                if (!result.TryGetValue(currentPage, out var list))
                    result[currentPage] = list = new List<int>();
                if (!list.Contains(footnoteId))
                    list.Add(footnoteId);
            }
        }

        return result.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<int>)kv.Value);
    }

    /// <summary>
    /// The notes a page carries: those whose reference mark lands on its first page (Word keeps a
    /// reference and its note together), not every note of a paragraph that merely starts there -- a
    /// paragraph split across the page cut places its reference on the page the tail lands on. Marks are
    /// found through <see cref="DocumentView.CollectFootnoteMarkers"/>; a block whose flow carries no mark
    /// (and whose split-off tail carries none either) falls back to its model block's notes.
    /// </summary>
    internal static List<int> ResolveNoteIdsOnFirstPage(
        IEnumerable<(System.Windows.Documents.Block Block, int ModelKey, bool IsContinuation)> entries,
        IReadOnlyList<(System.Windows.Documents.Block Block, int ModelKey)> allPending,
        Func<int, FreeW.Core.Model.Block> modelOf,
        DynamicDocumentPaginator work)
    {
        var ids = new List<int>();
        foreach (var entry in entries)
        {
            var markers = DocumentView.CollectFootnoteMarkers([entry.Block], includeAutomationIdMarks: true);
            if (markers.Count == 0)
            {
                // A paragraph whose tail (and so its reference) was split off carries none itself.
                var tailCarriesMarkers = allPending.Any(other =>
                    other.ModelKey == entry.ModelKey
                    && !ReferenceEquals(other.Block, entry.Block)
                    && DocumentView.CollectFootnoteMarkers([other.Block], includeAutomationIdMarks: true).Count > 0);
                if (!entry.IsContinuation && !tailCarriesMarkers)
                    ids.AddRange(FootnoteIdsInModelBlock(modelOf(entry.ModelKey)));
                continue;
            }

            foreach (var marker in markers)
            {
                int markerPage;
                try
                {
                    markerPage = work.GetPageNumber(marker.Position);
                }
                catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
                {
                    markerPage = 0;
                }
                if (markerPage <= 0)
                    ids.Add(marker.FootnoteId);
            }
        }
        return ids.Distinct().ToList();
    }

    internal static IEnumerable<int> FootnoteIdsInModelBlock(FreeW.Core.Model.Block block)
    {
        foreach (var anchor in DocumentNoteAnchorPlanner.ReferencesInBlock(block, 0, footnote: true))
            yield return anchor.Id;
    }

    /// <summary>
    /// Caps a footnote body reserve so the body it is subtracted from keeps a usable height.
    /// <para>
    /// The estimate grows with the footnote text, and nothing bounds it: footnotes long enough
    /// relative to the page reserve the whole content area, leaving the WPF paginator a zero or
    /// negative page box, which it rejects. <see cref="PageLayout.ContentAreaDip"/> clamps the
    /// margins case the same way, but the reserve is added afterwards and so escaped it. Capping
    /// means very long footnotes overflow their region instead of failing print and print preview.
    /// </para>
    /// </summary>
    /// <summary>
    /// Word sets a line that carries a footnote reference mark 0.5-0.9 pt (about 0.8 dip) taller than its
    /// neighbours; a page's note band is charged that much per note so pages fill as Word's do.
    /// </summary>
    internal const double FootnoteMarkLineExtraDip = 0.8;

    /// <summary>
    /// Word does not need the trailing line-spacing leading of the last line on a page to fit above the
    /// bottom limit (its descender may touch the limit), while WPF's line box does; the per-page flows give
    /// that sliver back so the last line lands where Word puts it.
    /// </summary>
    internal const double LastLineLeadingAllowanceDip = 0.7;

    internal static double ClampFootnoteReserveDip(double reserveDip, PageSettings page)
    {
        if (reserveDip <= 0)
            return 0;

        // Leave at least one line's worth of body; below that the page cannot flow anything anyway.
        const double minimumBodyHeightDip = 24.0;
        var (_, contentHeightDip) = PageLayout.ContentAreaDip(page);
        var available = contentHeightDip - minimumBodyHeightDip;
        return available <= 0 ? 0 : Math.Min(reserveDip, available);
    }

    /// <summary>
    /// Splits <paramref name="modelBlocks"/> into ordered ranges that each get measured against
    /// exactly one section's own <see cref="PageSettings"/>.
    ///
    /// <para>
    /// A new range starts at <em>every</em> section break — page-type
    /// (<see cref="SectionBreakKind.NextPage"/> / <see cref="SectionBreakKind.EvenPage"/> /
    /// <see cref="SectionBreakKind.OddPage"/>) or <see cref="SectionBreakKind.Continuous"/> alike —
    /// because a <c>Continuous</c> break can still change page width, margins, or column count, and
    /// content on either side of it must be measured against its own section's box, not a
    /// neighbouring section's. Folding a Continuous-broken section into whichever later segment
    /// happens to close the range (the previous behaviour) measured that earlier section's content
    /// with a foreign page box — wrong column widths at best, silently dropped/clipped overflow at
    /// worst when the foreign box was larger than the section's real one.
    /// </para>
    ///
    /// <para>
    /// Ranges separated only by a Continuous break are then merged back together when their two
    /// sections' layout geometry is identical (<see cref="SectionsShareLayoutGeometry"/>), so a
    /// document that uses Continuous breaks purely to vary headers/footers (no geometry change)
    /// keeps flowing as one uninterrupted run instead of gaining spurious page boundaries — mirroring
    /// <see cref="ApplySectionBreakFlags"/>, which only forces <c>BreakPageBefore</c> for page-type
    /// breaks. A page-type break always keeps its own segment, even when its geometry happens to
    /// match its neighbour's, because it must force a fresh physical page regardless.
    /// </para>
    /// </summary>
    internal static List<PageSegment> BuildPageSegments(
        IReadOnlyList<FreeW.Core.Model.Block> modelBlocks,
        PageSettings finalPage)
    {
        // Pass 1: one raw range per section, tagging each with whether the break that STARTS it
        // (i.e. the break ending the previous section) is page-type — the only kind that must force
        // a fresh physical page regardless of geometry.
        var raw = new List<(int Start, int End, PageSettings Page, bool StartsNewPage)>();
        var start = 0;
        var startsNewPage = false; // the first range has no preceding break to force a new page.
        for (var i = 0; i < modelBlocks.Count; i++)
        {
            if (modelBlocks[i] is FreeW.Core.Model.Paragraph { SectionBreak: { } sectionBreak })
            {
                raw.Add((start, i + 1, sectionBreak.Page, startsNewPage));
                start = i + 1;
                startsNewPage = IsPageTypeSectionBreak(sectionBreak);
            }
        }
        raw.Add((start, modelBlocks.Count, finalPage, startsNewPage));

        // Pass 2: merge a Continuous-started range into the one before it when the two sections
        // share identical page geometry, so same-geometry Continuous breaks don't fragment pagination.
        var segments = new List<PageSegment>(raw.Count);
        foreach (var range in raw)
        {
            if (!range.StartsNewPage
                && segments.Count > 0
                && SectionsShareLayoutGeometry(segments[^1].Page, range.Page))
            {
                segments[^1] = segments[^1] with { End = range.End };
            }
            else
            {
                segments.Add(new PageSegment(range.Start, range.End, range.Page));
            }
        }

        return segments;
    }

    /// <summary>
    /// Whether two sections' <see cref="PageSettings"/> would lay out content identically — same
    /// page box, margins/gutter, and column plan — so a Continuous break between them can be treated
    /// as a no-op for pagination purposes instead of forcing a separate measurement pass. Compares
    /// exactly the fields <see cref="PageLayout.PageSizeDip"/>, <see cref="PageLayout.MarginsDip"/>,
    /// and <see cref="DocumentView.ApplyColumnLayout"/> read.
    /// </summary>
    private static bool SectionsShareLayoutGeometry(PageSettings a, PageSettings b)
    {
        if (ReferenceEquals(a, b))
            return true;

        return a.WidthPt.Equals(b.WidthPt)
            && a.HeightPt.Equals(b.HeightPt)
            && a.MarginLeftPt.Equals(b.MarginLeftPt)
            && a.MarginRightPt.Equals(b.MarginRightPt)
            && a.MarginTopPt.Equals(b.MarginTopPt)
            && a.MarginBottomPt.Equals(b.MarginBottomPt)
            && a.GutterPt.Equals(b.GutterPt)
            && a.GutterAtTop == b.GutterAtTop
            && a.MirrorMargins == b.MirrorMargins
            && a.ColumnCount == b.ColumnCount
            && a.ColumnSpacingPt.Equals(b.ColumnSpacingPt)
            && a.ColumnsLineBetween == b.ColumnsLineBetween
            && ColumnWidthsEqual(a.ColumnWidthsPt, b.ColumnWidthsPt)
            && ColumnWidthsEqual(a.ColumnGapsPt, b.ColumnGapsPt);
    }

    private static bool ColumnWidthsEqual(IReadOnlyList<double>? a, IReadOnlyList<double>? b)
    {
        if (a is null || b is null)
            return a is null && b is null;
        if (a.Count != b.Count)
            return false;
        for (var i = 0; i < a.Count; i++)
            if (!a[i].Equals(b[i]))
                return false;
        return true;
    }

    internal readonly record struct PageSegment(int Start, int End, PageSettings Page);

    /// <summary>
    /// A section whose first page carries its own (taller) header -- w:titlePg with a first-page header of
    /// several lines, the usual chapter-opening page -- starts its body lower on that page than on the
    /// rest. A segment's flow has a single page box, so the extra first-page inset is added as leading
    /// space on the segment's first block, which lies at the top of that first page.
    /// </summary>
    internal static void ApplyFirstPageHeaderInset(
        System.Windows.Documents.Block firstBlock,
        TextDocument document,
        PageSettings page,
        double runningTopInsetDip)
    {
        var extraDip = ResolveFirstPageExtraTopInsetDip(document, page, runningTopInsetDip);
        var target = firstBlock;
        if (target is System.Windows.Documents.Section { Blocks.Count: > 0 } section)
            target = section.Blocks.FirstBlock;

        // WPF drops a first block's top margin at the head of a page, so the space is carried as padding
        // (inside the block). A table has no padding; a leading table keeps the running inset.
        if (target is not System.Windows.Documents.Paragraph paragraph)
            return;

        // The same scratch block can be laid out again (an incremental re-layout), so the extra space is
        // tracked per block and swapped rather than accumulated.
        var applied = AppliedFirstPageInsets.TryGetValue(paragraph, out var box) ? box.Value : 0.0;
        if (extraDip <= 0.5)
            extraDip = 0;
        if (Math.Abs(applied - extraDip) < 0.01)
            return;

        paragraph.Padding = new Thickness(
            paragraph.Padding.Left,
            Math.Max(0, paragraph.Padding.Top - applied + extraDip),
            paragraph.Padding.Right,
            paragraph.Padding.Bottom);
        AppliedFirstPageInsets.Remove(paragraph);
        if (extraDip > 0)
            AppliedFirstPageInsets.Add(paragraph, new System.Runtime.CompilerServices.StrongBox<double>(extraDip));
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
        System.Windows.Documents.Block, System.Runtime.CompilerServices.StrongBox<double>> AppliedFirstPageInsets = new();

    internal static double ResolveFirstPageExtraTopInsetDip(
        TextDocument document,
        PageSettings page,
        double runningTopInsetDip)
    {
        if (!page.DifferentFirstPage)
            return 0;

        var sections = document.Sections;
        var index = -1;
        for (var i = 0; i < sections.Count; i++)
        {
            if (ReferenceEquals(sections[i].Page, page))
            {
                index = i;
                break;
            }
        }

        // Only a section that begins on a fresh page opens with its first-page header; a continuous
        // section starts mid-page under the previous page's header.
        if (index < 0 || (index > 0 && !IsPageTypeSectionBreak(sections[index - 1])))
            return 0;

        HeaderFooter? firstHeader = null;
        for (var i = index; i >= 0 && firstHeader is null; i--)
            firstHeader = sections[i].HeadersFooters.FirstHeader;
        if (firstHeader is null || !HeaderFooterBandRenderer.HasLayoutContent(firstHeader))
            return 0;

        var (firstTopInsetDip, _) = HeaderFooterBandRenderer.ResolveBodyInsetsDip(
            document, page, firstHeader, null, includeEmptyParagraphs: true);
        var (_, contentHeightDip) = PageLayout.ContentAreaDip(page);
        firstTopInsetDip = Math.Min(firstTopInsetDip, Math.Max(0, contentHeightDip - 72));
        return Math.Max(0, firstTopInsetDip - runningTopInsetDip);
    }

    internal static void ApplySectionBreakFlags(DocumentView editor, FlowDocument flow)
    {
        var modelParagraphs = editor.Model.Blocks.OfType<FreeW.Core.Model.Paragraph>().ToList();
        var renderedParagraphs = EnumerateRenderedBodyParagraphs(flow.Blocks).ToList();

        // Lists coalesce several model paragraphs into one top-level WPF List, while hidden or
        // unsupported blocks can remove/introduce rendered paragraphs. Apply paragraph boundaries
        // only when the sequence is complete; an uncertain mapping must not move a section break.
        if (modelParagraphs.Count == renderedParagraphs.Count)
        {
            // The paragraph list skips tables, so "the next paragraph" is only the block after a marker when
            // the marker is directly followed by a paragraph. A marker followed by a table is handled by
            // ApplyTableSectionBreakFlags; flagging the next paragraph here too pushed whatever paragraph
            // came after the table (e.g. the 1pt section-end mark) onto a page of its own.
            var blocks = editor.Model.Blocks;
            var paragraphOrdinal = 0;
            for (var blockIndex = 0; blockIndex < blocks.Count; blockIndex++)
            {
                if (blocks[blockIndex] is not FreeW.Core.Model.Paragraph marker)
                    continue;
                var ordinal = paragraphOrdinal++;
                if (ordinal < modelParagraphs.Count - 1
                    && IsPageTypeSectionBreak(marker.SectionBreak)
                    && blockIndex + 1 < blocks.Count
                    && blocks[blockIndex + 1] is FreeW.Core.Model.Paragraph)
                {
                    renderedParagraphs[ordinal + 1].BreakPageBefore = true;
                }
            }
        }

        ApplyTableSectionBreakFlags(editor.Model, flow);
    }

    private static void ApplyTableSectionBreakFlags(TextDocument document, FlowDocument flow)
    {
        var renderedBlocks = flow.Blocks.ToList();
        // Outline-collapsed or unsupported blocks can change the rendered sequence. Refuse to apply
        // any table boundary unless the renderer-neutral count reproduces the cloned flow exactly.
        if (MapModelBlocksToRenderedBlocks(document, renderedBlocks.Count) is not { } renderedStart)
            return;

        for (var modelIndex = 1; modelIndex < document.Blocks.Count; modelIndex++)
        {
            if (document.Blocks[modelIndex] is not FreeW.Core.Model.Table
                || document.Blocks[modelIndex - 1] is not FreeW.Core.Model.Paragraph previous
                || !IsPageTypeSectionBreak(previous.SectionBreak))
            {
                continue;
            }

            ApplyBreakBefore(flow, renderedBlocks[renderedStart[modelIndex]]);
        }
    }

    /// <summary>
    /// The index of the first top-level rendered block of every model block, mirroring how the body
    /// renders: a run of same-kind list paragraphs coalesces into one WPF List (each paragraph maps to
    /// it) and a table that pre-splits across pages renders as one block per page piece. Null when the
    /// predicted sequence does not reproduce <paramref name="renderedCount"/> exactly (outline-collapsed
    /// or unsupported blocks), so callers fall back rather than act on an uncertain mapping.
    /// </summary>
    internal static int[]? MapModelBlocksToRenderedBlocks(TextDocument document, int renderedCount)
    {
        var blocks = document.Blocks;
        var renderedStart = new int[blocks.Count];
        var renderedIndex = 0;

        for (var modelIndex = 0; modelIndex < blocks.Count; modelIndex++)
        {
            if (blocks[modelIndex] is FreeW.Core.Model.Paragraph
                {
                    Formatting.ListKind: not ListKind.None
                } firstListParagraph)
            {
                var kind = firstListParagraph.Formatting.ListKind;
                renderedStart[modelIndex] = renderedIndex;
                // As the body renderer: a Number paragraph restarted by an override (other than the
                // run's first) starts a new WPF List, since one List has only one StartIndex.
                while (modelIndex + 1 < blocks.Count
                       && blocks[modelIndex + 1] is FreeW.Core.Model.Paragraph
                       {
                           Formatting.ListKind: var nextKind
                       } nextParagraph
                       && nextKind == kind
                       && (kind != ListKind.Number || !nextParagraph.Formatting.ListStartOverride.HasValue))
                {
                    modelIndex++;
                    renderedStart[modelIndex] = renderedIndex;
                }

                renderedIndex++;
                continue;
            }

            renderedStart[modelIndex] = renderedIndex;
            renderedIndex += blocks[modelIndex] is FreeW.Core.Model.Table table
                ? RenderedTopLevelBlockCount(document, table, modelIndex)
                : 1;
        }

        return renderedIndex == renderedCount ? renderedStart : null;
    }

    private static bool IsIdentityMap(int[] renderedStart, int renderedCount)
    {
        if (renderedStart.Length != renderedCount)
            return false;
        for (var index = 0; index < renderedStart.Length; index++)
        {
            if (renderedStart[index] != index)
                return false;
        }
        return true;
    }

    private static void ApplyBreakBefore(FlowDocument flow, System.Windows.Documents.Block target)
    {
        if (target is not System.Windows.Documents.Table table)
        {
            target.BreakPageBefore = true;
            return;
        }

        // WPF stores Table.BreakPageBefore but its paginator does not honor it. A display-only
        // Section is the nearest effective block owner and leaves the nested editable table intact.
        var previous = table.PreviousBlock;
        flow.Blocks.Remove(table);
        var wrapper = new System.Windows.Documents.Section(table)
        {
            BreakPageBefore = true,
            Margin = new Thickness(0),
            Padding = new Thickness(0)
        };
        if (previous is not null)
        {
            flow.Blocks.InsertAfter(previous, wrapper);
        }
        else if (flow.Blocks.FirstBlock is { } first)
        {
            flow.Blocks.InsertBefore(first, wrapper);
        }
        else
        {
            flow.Blocks.Add(wrapper);
        }
    }

    internal static int RenderedTopLevelBlockCount(
        TextDocument document,
        FreeW.Core.Model.Table table,
        int sourceBlockIndex)
    {
        var leadingContentHeightDip = DocumentViewLayoutPlanner.EstimateLeadingContentHeightDip(
            document,
            sourceBlockIndex);
        var plan = DocumentViewLayoutPlanner.BuildTableLayoutPlan(
            table,
            page: document.Page,
            firstPageLeadingContentHeightDip: leadingContentHeightDip);
        var hasVerticalMerges = table.Rows
            .SelectMany(row => row.Cells)
            .Any(cell => cell.VerticalMerge != VerticalMergeState.None);
        return plan.Pagination.Pages.Count > 1 && !hasVerticalMerges
            ? plan.Pagination.Pages.Count
            : 1;
    }

    internal static bool IsPageTypeSectionBreak(FreeW.Core.Model.Section? section) =>
        section?.BreakKind is SectionBreakKind.NextPage
                            or SectionBreakKind.EvenPage
                            or SectionBreakKind.OddPage;

    private static IEnumerable<System.Windows.Documents.Paragraph> EnumerateRenderedBodyParagraphs(
        IEnumerable<System.Windows.Documents.Block> blocks)
    {
        foreach (var block in blocks)
        {
            if (block is System.Windows.Documents.Paragraph paragraph)
            {
                yield return paragraph;
                continue;
            }

            if (block is not System.Windows.Documents.List list)
                continue;

            foreach (var item in list.ListItems)
                foreach (var nestedParagraph in EnumerateRenderedBodyParagraphs(item.Blocks))
                    yield return nestedParagraph;
        }
    }
}
