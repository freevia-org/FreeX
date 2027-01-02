using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FreeW.App.Host.Editing;
using FreeW.App.Presentation.Backstage;
using FreeW.App.Presentation.DocumentView;
using FreeW.App.Presentation.Shell;
using FreeW.Core.Model;

namespace FreeW.App.Host;

/// <summary>
/// A modeless, read-only print-preview window. It paginates the editor's current content into
/// discrete pages at the model's <see cref="PageSettings"/> size and margins, so the user sees the
/// real page boundaries that printing will produce.
///
/// Pagination is delegated to WPF's <see cref="FlowDocumentPageViewer"/>: by setting the previewed
/// <see cref="FlowDocument"/>'s <see cref="FlowDocument.PageWidth"/>/<see cref="FlowDocument.PageHeight"/>
/// (and a single-column layout) to the page geometry computed by <see cref="PageLayout"/>, the
/// viewer's internal <see cref="DocumentPaginator"/> breaks the flow into page-sized pieces. The
/// document header/footer (with a live page number) are drawn into each page's top/bottom margin by
/// a paginator decorator, so they appear on every previewed and printed page.
/// This window never edits the model; it works on a display-only copy of the editor's FlowDocument so
/// the concurrent model/FlowDocument mapping in <see cref="DocumentView"/> is untouched.
/// </summary>
public sealed class PrintPreviewWindow : Window
{
    public PrintPreviewWindow(DocumentView editor, string? displayName = null)
    {
        var source = PrintLayout.BuildPaginatedSource(editor);
        source.DocumentPaginator.ComputePageCount();
        var preview = new FreeWPrintPreviewSession(
            displayName,
            editor.Model.Page,
            BackstageDirectPrintCapability.NativeDialogAvailable(),
            canCreatePdf: false,
            canDirectPrint: true);
        var state = preview.SetPageCount(source.DocumentPaginator.PageCount);

        Title = state.Title;
        Width = 900;
        Height = 760;
        Background = new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0x60));
        Owner = Window.GetWindow(editor);

        var viewer = new DocumentViewer
        {
            Document = source,
            ToolTip = state.PageCountText,
        };

        Content = viewer;
    }
}

/// <summary>
/// Shared layout/printing helper. Builds a page-settings-aware paginated source from the editor's
/// current content (used by both the print-preview window and <see cref="MainWindow.Print"/>),
/// converting the model's point-based <see cref="PageSettings"/> into DIP via <see cref="PageLayout"/>
/// and overlaying the document header/footer (with a live page number) on each page.
/// </summary>
internal static class PrintLayout
{
    private const double FootnoteContinuationTrailingReserveDip = 15.0;

    /// <summary>
    /// Produces a fresh <see cref="FlowDocument"/> whose page size and margins match the model's
    /// <see cref="PageSettings"/>, carrying a display-only clone of the editor's content. The clone is
    /// taken via XAML round-tripping over the editor's FlowDocument so this path never reaches into
    /// the model&lt;-&gt;FlowDocument mapping owned by <see cref="DocumentView"/>.
    /// </summary>
    public static FlowDocument BuildPaginatedDocument(DocumentView editor) =>
        BuildPaginatedDocument(editor, applyFragmentedFootnoteFlow: false, out _);

    /// <summary>
    /// <see cref="BuildPaginatedDocument(DocumentView)"/> for callers that only take the cloned blocks and
    /// lay them out in flows of their own (the section-aware page assignment): the whole-document
    /// footnote body reserve is skipped, because it only sets this flow's
    /// <see cref="FlowDocument.PagePadding"/> -- which such callers never read -- and costs a full
    /// provisional pagination of the document.
    /// </summary>
    internal static FlowDocument BuildPaginatedBlockSource(DocumentView editor) =>
        BuildPaginatedDocument(editor, applyFragmentedFootnoteFlow: false, out _, balloonSources: null, applyFootnoteBodyReserve: false);

    /// <summary>
    /// Width, in DIP, reserved on the right of the printed/exported page for the Review &gt; Show Markup
    /// &gt; Balloons strip when <see cref="DocumentView.ShowMarkupBalloons"/> is on and the document has
    /// at least one comment or shown tracked-change revision. Word's own behaviour: the printed page
    /// widens to include the same markup area shown on screen, rather than dropping it.
    /// </summary>
    internal const double BalloonStripWidthDip = 200.0;

    /// <summary>
    /// The balloon sources (comments + shown tracked-change revisions, in document order) that
    /// Print/Print Preview/PDF/XPS export should draw in a right-margin strip, or empty when balloons
    /// mode is off or the document has nothing to show. Mirrors what <c>BalloonOverlay</c> (WPF) /
    /// <c>ReviewBalloonsPane</c> (Avalonia) already render on screen for Review &gt; Show Markup &gt;
    /// Balloons — this is the family fix for that same on-screen content never reaching Print/PDF/XPS.
    /// </summary>
    internal static IReadOnlyList<ReviewBalloonSource> ResolvePrintBalloonSources(DocumentView editor) =>
        editor.ShowMarkupBalloons
            ? ReviewBalloonLayoutPlanner.BuildSources(editor.Model, editor.CurrentReviewDisplayPolicy)
            : Array.Empty<ReviewBalloonSource>();

    private static readonly IReadOnlyDictionary<int, List<(double Top, double Bottom)>> EmptyChangeBarBands =
        new Dictionary<int, List<(double Top, double Bottom)>>();

    /// <summary>
    /// Per-page Y-offset bands (relative to that page's <see cref="DocumentPage.ContentBox"/> top, in DIP)
    /// where a Simple Markup change bar should be drawn in the left margin -- the print/PDF/XPS equivalent
    /// of <c>ChangeBarAdorner</c> (FreeW.App.Host/Editing/DocumentView.cs), which paints the same bar only
    /// for the live, on-screen editor. Empty unless Review &gt; Display for Review is Simple Markup, the one
    /// display mode where the change bar is the sole visual cue that a paragraph carries a tracked change.
    /// <para>
    /// Exact per-line geometry (what <c>ChangeBarAdorner</c> gets from <c>TextPointer.GetCharacterRect</c>)
    /// is not available here: that call returns <see cref="Rect.Empty"/> for a <see cref="FlowDocument"/>
    /// that is only ever paginated and never hosted in a live control -- exactly the document this pipeline
    /// builds (see <see cref="BuildPaginatedDocument"/>). Each paragraph's height is instead estimated with
    /// <see cref="FormattedText"/> at the page's real content width and the document's base font/size, the
    /// same single-font approximation <c>HeaderFooterPaginator.BuildLineNumbers</c> already uses for margin
    /// line numbers, and paragraphs are walked in document order, resetting the running offset whenever
    /// <see cref="DynamicDocumentPaginator.GetPageNumber"/> reports the paragraph landed on a new page --
    /// the same real-page-assignment technique the footnote-by-page resolver above already relies on. A
    /// table block's own height is estimated cell-by-cell (each cell's paragraphs measured at that cell's
    /// allocated column width) rather than by row count alone, so a table with wrapped multi-line cell
    /// content does not throw off every block that follows it on the same page.
    /// </para>
    /// </summary>
    internal static IReadOnlyDictionary<int, List<(double Top, double Bottom)>> ResolveChangeBarBands(
        DocumentView editor, DocumentPaginator paginator, double contentWidthDip, double lineHeightDip)
    {
        var reviewPolicy = editor.CurrentReviewDisplayPolicy;
        if (!reviewPolicy.ShouldShowSimpleMarkupChangeBar && !reviewPolicy.ShouldMarkAllMarkupChangedLines)
            return EmptyChangeBarBands;
        if (paginator.Source is not FlowDocument flow || paginator is not DynamicDocumentPaginator dynamicPaginator)
            return EmptyChangeBarBands;

        var model = editor.Model;
        var flowBlocks = flow.Blocks.ToArray();
        var pageCount = Math.Max(1, paginator.PageCount);
        var typeface = new Typeface(editor.Document.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var fontSize = editor.Document.FontSize;

        Dictionary<int, List<(double Top, double Bottom)>>? bands = null;
        var currentPage = 0;
        var currentY = 0.0;
        for (var blockIndex = 0; blockIndex < model.Blocks.Count && blockIndex < flowBlocks.Length; blockIndex++)
        {
            var block = model.Blocks[blockIndex];
            try
            {
                var pageForBlock = dynamicPaginator.GetPageNumber(flowBlocks[blockIndex].ContentStart);
                if (pageForBlock >= 0 && pageForBlock != currentPage)
                {
                    currentPage = Math.Clamp(pageForBlock, 0, pageCount - 1);
                    currentY = 0;
                }
            }
            catch (NotSupportedException) { }
            catch (InvalidOperationException) { }

            var heightDip = EstimateChangeBarBlockHeightDip(block, contentWidthDip, typeface, fontSize, lineHeightDip);
            if (ChangeBarBlockHasRevision(block, reviewPolicy))
            {
                bands ??= [];
                if (!bands.TryGetValue(currentPage, out var list))
                    bands[currentPage] = list = [];
                list.Add((currentY, currentY + heightDip));
            }
            currentY += heightDip;
        }

        if (bands is not null && reviewPolicy.ShouldMarkAllMarkupChangedLines)
            bands = RefineChangedLineBandsFromRenderedPages(
                paginator, dynamicPaginator, flowBlocks, model, reviewPolicy, bands);

        return (IReadOnlyDictionary<int, List<(double Top, double Bottom)>>?)bands ?? EmptyChangeBarBands;
    }

    /// <summary>
    /// Replaces the estimated bands with each changed block's real position on its rendered page. The
    /// All Markup changed-line rule sits right beside the inline markup, so a single-font, spacing-free
    /// estimate that drifts by a paragraph reads as marking the wrong text. A page's top-level block
    /// visuals appear in document order; when their count matches the blocks the paginator placed on
    /// that page they are paired one to one, otherwise that page keeps its estimate.
    /// </summary>
    private static Dictionary<int, List<(double Top, double Bottom)>> RefineChangedLineBandsFromRenderedPages(
        DocumentPaginator paginator,
        DynamicDocumentPaginator dynamicPaginator,
        System.Windows.Documents.Block[] flowBlocks,
        TextDocument model,
        ReviewDisplayPolicy reviewPolicy,
        Dictionary<int, List<(double Top, double Bottom)>> estimated)
    {
        var count = Math.Min(flowBlocks.Length, model.Blocks.Count);
        var startPage = new int[count];
        var endPage = new int[count];
        try
        {
            dynamicPaginator.ComputePageCount();
            for (var i = 0; i < count; i++)
            {
                startPage[i] = dynamicPaginator.GetPageNumber(flowBlocks[i].ContentStart);
                endPage[i] = Math.Max(startPage[i], dynamicPaginator.GetPageNumber(flowBlocks[i].ContentEnd));
            }
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
        {
            return estimated;
        }

        var refined = new Dictionary<int, List<(double Top, double Bottom)>>();
        for (var pageIndex = 0; pageIndex < paginator.PageCount; pageIndex++)
        {
            var onPage = Enumerable.Range(0, count)
                .Where(i => startPage[i] <= pageIndex && pageIndex <= endPage[i])
                .ToList();
            if (!onPage.Any(i => ChangeBarBlockHasRevision(model.Blocks[i], reviewPolicy)))
                continue;

            var rendered = TryMeasureRenderedBlocks(paginator, pageIndex, onPage.Count);
            if (rendered is null)
            {
                if (estimated.TryGetValue(pageIndex, out var fallback))
                    refined[pageIndex] = fallback;
                continue;
            }

            var list = new List<(double Top, double Bottom)>();
            for (var k = 0; k < onPage.Count; k++)
            {
                if (ChangeBarBlockHasRevision(model.Blocks[onPage[k]], reviewPolicy) && rendered[k] is { } band)
                    list.Add(band);
            }
            if (list.Count > 0)
                refined[pageIndex] = list;
        }

        return refined;
    }

    /// <summary>
    /// The vertical extent (relative to the page's content-box top) of each of the
    /// <paramref name="blockCount"/> top-level blocks drawn on a page, or null when the page's visual
    /// tree does not expose exactly that many block visuals (e.g. a multi-column page).
    /// </summary>
    private static (double Top, double Bottom)?[]? TryMeasureRenderedBlocks(
        DocumentPaginator paginator,
        int pageIndex,
        int blockCount)
    {
        var page = paginator.GetPage(pageIndex);
        if (page == DocumentPage.Missing || page.Visual is not { } root || blockCount <= 0)
            return null;

        var contentTop = page.ContentBox.IsEmpty ? 0 : page.ContentBox.Top;
        (double Top, double Bottom)? Measure(Visual visual)
        {
            var bounds = VisualTreeHelper.GetDescendantBounds(visual);
            if (bounds.IsEmpty)
                return null;
            var onPage = ReferenceEquals(visual, root)
                ? bounds
                : visual.TransformToAncestor(root).TransformBounds(bounds);
            return (onPage.Top - contentTop, onPage.Bottom - contentTop);
        }

        if (blockCount == 1)
            return [Measure(root)];

        // The block container sits a few wrapper levels below the page visual (page > content >
        // section), always down the first child; it is above every paragraph's own line visuals.
        var visual = (Visual)root;
        for (var depth = 0; depth < 5; depth++)
        {
            var childCount = VisualTreeHelper.GetChildrenCount(visual);
            if (childCount == blockCount)
            {
                var bands = new (double Top, double Bottom)?[blockCount];
                for (var i = 0; i < blockCount; i++)
                    bands[i] = VisualTreeHelper.GetChild(visual, i) is Visual child ? Measure(child) : null;
                return bands;
            }

            // Only single-child wrapper levels lead to the block container; anything wider that does
            // not match is some other structure, so stop rather than pair blocks with the wrong visuals.
            // Anything that does not match is a wrapper level (or some other structure): keep
            // descending a little, then give up rather than pair blocks with the wrong visuals.
            if (childCount == 0 || VisualTreeHelper.GetChild(visual, 0) is not Visual first)
                return null;
            visual = first;
        }
        return null;
    }

    private static readonly IReadOnlyDictionary<int, IReadOnlyList<DocumentFloatingObjectSnapshot>> EmptyFloatingObjectsByPage =
        new Dictionary<int, IReadOnlyList<DocumentFloatingObjectSnapshot>>();

    /// <summary>
    /// One model block's real printed page and its estimated top offset within that page (in DIP,
    /// relative to the page's content-box top), from the same page-reset walk <see cref="ResolveChangeBarBands"/>
    /// uses.
    /// </summary>
    private readonly record struct BlockPagePosition(int PageIndex, double TopDip);

    /// <summary>
    /// Walks <paramref name="model"/>'s blocks in document order, resetting an estimated running Y
    /// offset to zero every time <see cref="DynamicDocumentPaginator.GetPageNumber"/> reports the block
    /// landed on a new real printed page -- the exact technique <see cref="ResolveChangeBarBands"/>
    /// already relies on, factored out here so a floating drawing's anchor block can be placed on the
    /// SAME real page a change bar for that block would land on, rather than guessing independently.
    /// Returns one entry per block in <paramref name="model"/>.Blocks, or empty when the paginator isn't
    /// the kind this walk needs (mirrors <see cref="ResolveChangeBarBands"/>'s own guard).
    /// </summary>
    private static IReadOnlyList<BlockPagePosition> ResolveBlockPagePositions(
        DocumentView editor, DocumentPaginator paginator, double contentWidthDip, double lineHeightDip)
    {
        if (paginator.Source is not FlowDocument flow || paginator is not DynamicDocumentPaginator dynamicPaginator)
            return [];

        // A DynamicDocumentPaginator's own PageCount stays at its lazy default (1) until pagination has
        // actually run to completion; reading it before that -- as this walk otherwise would, being the
        // first consumer to touch the freshly built paginator -- makes every GetPageNumber() result below
        // get clamped straight back down to page 0 (Math.Clamp(pageForBlock, 0, pageCount - 1) with
        // pageCount==1), silently losing every anchor past the first page. ComputePageCount() forces the
        // real, full page count synchronously (and is a cheap no-op on a paginator that already has one).
        dynamicPaginator.ComputePageCount();

        var model = editor.Model;
        var flowBlocks = flow.Blocks.ToArray();
        var pageCount = Math.Max(1, paginator.PageCount);
        var typeface = new Typeface(editor.Document.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var fontSize = editor.Document.FontSize;

        var positions = new List<BlockPagePosition>(model.Blocks.Count);
        var currentPage = 0;
        var currentY = 0.0;
        for (var blockIndex = 0; blockIndex < model.Blocks.Count && blockIndex < flowBlocks.Length; blockIndex++)
        {
            var block = model.Blocks[blockIndex];
            try
            {
                var pageForBlock = dynamicPaginator.GetPageNumber(flowBlocks[blockIndex].ContentStart);
                if (pageForBlock >= 0 && pageForBlock != currentPage)
                {
                    currentPage = Math.Clamp(pageForBlock, 0, pageCount - 1);
                    currentY = 0;
                }
            }
            catch (NotSupportedException) { }
            catch (InvalidOperationException) { }

            positions.Add(new BlockPagePosition(currentPage, currentY));
            currentY += EstimateChangeBarBlockHeightDip(block, contentWidthDip, typeface, fontSize, lineHeightDip);
        }

        return positions;
    }

    /// <summary>
    /// Every floating drawing object (shape/text box, image, chart, WordArt, SmartArt, or drawing group)
    /// anchored to a paragraph in <paramref name="editor"/>'s model, grouped by the REAL printed page its
    /// anchor paragraph lands on and ordered back-to-front (behind-text objects first) the same way the
    /// live editor's overlay canvas orders them (<see cref="DocumentViewLayoutPlanner.BuildFloatingObjectDrawOrder"/>).
    /// <para>
    /// The on-screen overlay (<c>DocumentView.SyncFloatingObjectsCanvas</c>) positions these objects in a
    /// continuous, estimated document-flow coordinate space that has no counterpart in the real,
    /// per-page <see cref="DocumentPage"/> visuals this pipeline produces -- which is why floating objects
    /// used to be entirely absent from Print, Print Preview, PDF export, and XPS export (freew-textbox-flow
    /// F1). This recomputes each object's placement from the model instead, feeding
    /// <see cref="DocumentViewLayoutPlanner.BuildFloatingObjectSnapshots"/> the block's real per-page top
    /// offset (<see cref="ResolveBlockPagePositions"/>) against a single real page's own geometry
    /// (<see cref="DocumentViewLayoutPlanner.BuildFloatingOverlaySurfacePlan"/> with <c>printLayout: true</c>),
    /// so a Page/Margin/Paragraph-anchored object lands in that same page's own coordinate frame rather
    /// than the live view's stacked multi-page one.
    /// </para>
    /// </summary>
    internal static IReadOnlyDictionary<int, IReadOnlyList<DocumentFloatingObjectSnapshot>> ResolveFloatingObjectsByPage(
        DocumentView editor, DocumentPaginator paginator, double contentWidthDip, double lineHeightDip)
    {
        var positions = ResolveBlockPagePositions(editor, paginator, contentWidthDip, lineHeightDip);
        if (positions.Count == 0)
            return EmptyFloatingObjectsByPage;

        var model = editor.Model;
        var surface = DocumentViewLayoutPlanner.BuildFloatingOverlaySurfacePlan(model.Page, printLayout: true, plainInsetDip: 0);

        Dictionary<int, List<DocumentFloatingObjectSnapshot>>? byPage = null;
        for (var blockIndex = 0; blockIndex < model.Blocks.Count && blockIndex < positions.Count; blockIndex++)
        {
            if (model.Blocks[blockIndex] is not FreeW.Core.Model.Paragraph paragraph)
                continue;

            var position = positions[blockIndex];
            var snapshots = DocumentViewLayoutPlanner.BuildFloatingObjectSnapshots(
                paragraph, blockIndex, position.TopDip, surface, columnCount: 1);
            if (snapshots.Count == 0)
                continue;

            byPage ??= [];
            if (!byPage.TryGetValue(position.PageIndex, out var list))
                byPage[position.PageIndex] = list = [];
            list.AddRange(snapshots);
        }

        if (byPage is null)
            return EmptyFloatingObjectsByPage;

        var ordered = new Dictionary<int, IReadOnlyList<DocumentFloatingObjectSnapshot>>();
        foreach (var (pageIndex, snapshots) in byPage)
        {
            ordered[pageIndex] = DocumentViewLayoutPlanner.BuildFloatingObjectDrawOrder(snapshots, behindText: true)
                .Concat(DocumentViewLayoutPlanner.BuildFloatingObjectDrawOrder(snapshots, behindText: false))
                .ToList();
        }

        return ordered;
    }

    private static double EstimateChangeBarBlockHeightDip(
        FreeW.Core.Model.Block block, double contentWidthDip, Typeface typeface, double fontSize, double lineHeightDip)
    {
        if (lineHeightDip <= 0)
            return 0;
        if (contentWidthDip <= 0)
            return lineHeightDip;

        switch (block)
        {
            case FreeW.Core.Model.Paragraph paragraph:
                return EstimateChangeBarParagraphHeightDip(paragraph, contentWidthDip, typeface, fontSize, lineHeightDip);

            case FreeW.Core.Model.Table table:
                return EstimateChangeBarTableHeightDip(table, contentWidthDip, typeface, fontSize, lineHeightDip);

            default:
                return lineHeightDip;
        }
    }

    private static double EstimateChangeBarParagraphHeightDip(
        FreeW.Core.Model.Paragraph paragraph, double widthDip, Typeface typeface, double fontSize, double lineHeightDip)
    {
        var text = string.Concat(paragraph.Runs.Select(run => run.Text));
        if (string.IsNullOrEmpty(text))
            return lineHeightDip;
        var formatted = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            Brushes.Black,
            1.0)
        {
            MaxTextWidth = Math.Max(1, widthDip)
        };
        return Math.Max(lineHeightDip, formatted.Height);
    }

    /// <summary>
    /// Estimates a table block's total height by summing each row's height, where a row's height is the
    /// tallest of its cells' own wrapped-paragraph content -- unlike the flat "row count" guess this
    /// replaced, this actually accounts for a cell whose text needs more than one line, which is the case
    /// that made <see cref="ResolveChangeBarBands"/> misplace every change-bar band that follows a table
    /// with substantial cell content (freew-print-layout F1). Column widths are allocated with the same
    /// <see cref="TableColumnLayoutPlanner"/> the live editor's own table layout uses, so a cell's assumed
    /// wrap width matches what actually renders.
    /// <para>
    /// r171: this measures each row's own CONTENT height with a real <see cref="Typeface"/> (the
    /// planner's pagination pass instead uses a fast line-count heuristic, because it runs far more
    /// often and per-row-per-page), but whether an authored row height
    /// (<see cref="FreeW.Core.Model.TableRow.HeightPt"/>/<see cref="FreeW.Core.Model.TableRow.HeightRule"/>)
    /// overrides or merely floors that content height is decided in exactly one place,
    /// <see cref="DocumentViewLayoutPlanner.ResolveAuthoredTableRowHeightDip"/> -- this method must never
    /// re-derive that decision itself. Doing so previously left an authored
    /// <see cref="FreeW.Core.Model.TableRowHeightRule.Exact"/> row height (taller than its content) with
    /// no effect at all on the change-bar estimate, under-estimating that row and every change bar after
    /// it (freew-print-layout meta F2).
    /// </para>
    /// </summary>
    private static double EstimateChangeBarTableHeightDip(
        FreeW.Core.Model.Table table, double availableWidthDip, Typeface typeface, double fontSize, double lineHeightDip)
    {
        if (table.Rows.Count == 0)
            return lineHeightDip;

        var columnCount = Math.Max(1, TableGridProjection.TableWidth(table));
        var tableWidthDip = TableColumnLayoutPlanner.ResolveTableWidthDip(table);
        if (tableWidthDip <= 0)
            tableWidthDip = availableWidthDip;
        var columnWidthsDip = TableColumnLayoutPlanner.AllocateColumnWidths(
            table, columnCount, Math.Min(availableWidthDip, tableWidthDip));

        var total = 0.0;
        foreach (var row in table.Rows)
        {
            var rowHeightDip = lineHeightDip;
            foreach (var projected in TableGridProjection.ProjectRow(row))
            {
                var span = TableGridProjection.SpanWithinWidth(projected, columnWidthsDip.Length);
                var cellWidthDip = Enumerable.Range(projected.StartColumn, Math.Max(0, span))
                    .Where(column => column >= 0 && column < columnWidthsDip.Length)
                    .Sum(column => columnWidthsDip[column]);
                if (cellWidthDip <= 0)
                    cellWidthDip = availableWidthDip;

                // r170: wrap at the cell's CONTENT width and add its vertical padding, reading both
                // rules from DocumentViewLayoutPlanner rather than re-deriving them here. Ignoring
                // the cell margins cost roughly 1.3-1.6 DIP per row against the layout the page
                // actually renders, which compounds to about a third of a page over a hundred-row
                // table and pushed every following change bar off its paragraph.
                var contentWidthDip = DocumentViewLayoutPlanner.ResolveTableCellContentWidthDip(
                    table, projected.Cell, cellWidthDip);
                var cellTextHeightDip = projected.Cell.Paragraphs.Sum(cellParagraph =>
                    EstimateChangeBarParagraphHeightDip(cellParagraph, contentWidthDip, typeface, fontSize, lineHeightDip));
                var cellHeightDip = DocumentViewLayoutPlanner.AddTableCellVerticalPaddingDip(
                    table, projected.Cell, cellTextHeightDip);
                cellHeightDip += projected.Cell.NestedTables.Sum(nested =>
                    EstimateChangeBarTableHeightDip(nested, Math.Max(12, contentWidthDip), typeface, fontSize, lineHeightDip));
                if (cellHeightDip > rowHeightDip)
                    rowHeightDip = cellHeightDip;
            }

            var flooredContentHeightDip = DocumentViewLayoutPlanner.ApplyTableRowHeightFloorDip(rowHeightDip);
            total += DocumentViewLayoutPlanner.ResolveAuthoredTableRowHeightDip(row, flooredContentHeightDip);
        }

        return Math.Max(lineHeightDip, total);
    }

    /// <summary>
    /// Mirrors <c>ChangeBarAdorner.ParagraphHasRevision</c> (FreeW.App.Host/Editing/DocumentView.cs) at the
    /// model level: true when any run in <paramref name="block"/> carries a tracked insertion/deletion or a
    /// tracked formatting change. Recurses into table cells the same way <see cref="FootnoteIds"/> does.
    /// </summary>
    private static bool ChangeBarBlockHasRevision(FreeW.Core.Model.Block block, ReviewDisplayPolicy policy) => block switch
    {
        FreeW.Core.Model.Paragraph paragraph => paragraph.Runs.Any(run => ChangeBarRunHasRevision(run, policy)),
        FreeW.Core.Model.Table table => table.Rows.Any(row =>
            row.Cells.Any(cell => cell.Paragraphs.Any(p => p.Runs.Any(run => ChangeBarRunHasRevision(run, policy))))),
        _ => false
    };

    /// <summary>
    /// Simple Markup flags any tracked change. All Markup's changed-line rule follows what is actually
    /// marked up inline: insertions/deletions, plus formatting changes only while those are shown.
    /// </summary>
    private static bool ChangeBarRunHasRevision(FreeW.Core.Model.Run run, ReviewDisplayPolicy policy) =>
        run.Revision != RevisionKind.None
        || (run.FormatRevision is not null
            && (policy.ShouldShowSimpleMarkupChangeBar || policy.ShouldHighlightFormattingChanges));

    private static FlowDocument BuildPaginatedDocument(
        DocumentView editor,
        bool applyFragmentedFootnoteFlow,
        out FootnoteContinuationFlowComposition? footnoteComposition,
        IReadOnlyList<ReviewBalloonSource>? balloonSources = null,
        bool applyFootnoteBodyReserve = true)
    {
        var page = editor.Model.Page;
        var (pageWidth, pageHeight) = PageLayout.PageSizeDip(page);
        var (left, top, right, bottom) = PageLayout.MarginsDip(page);
        // A header taller than the top margin (or a footer taller than the bottom margin) pushes the
        // body text area in, exactly as Word does, instead of overprinting the first/last body lines.
        var (headerInsetDip, footerInsetDip) = ResolveHeaderFooterBodyInsetsDip(editor.Model, page);
        top += headerInsetDip;
        bottom += footerInsetDip;
        // Widen the page (not the body content width) to add the balloon strip purely as extra space
        // on the right, matching Word's own "the page gets wider" behaviour instead of squeezing body
        // text to make room.
        if (balloonSources is { Count: > 0 })
            pageWidth += BalloonStripWidthDip;

        var flow = new FlowDocument
        {
            PageWidth = pageWidth,
            PageHeight = pageHeight,
            PagePadding = new Thickness(left, top, right, bottom),
            FontFamily = editor.Document.FontFamily,
            FontSize = editor.Document.FontSize
        };

        // Mirror the editor's multi-column layout so preview/print match the on-screen rendering.
        DocumentView.ApplyColumnLayout(flow, page, useNativeColumnRule: false);

        var cloneSource = editor.Document;
        DocumentView? inlineBreakRenderSource = null;
        if (DocumentView.HasRendererInlineFlowBreakFragments(editor.Model))
        {
            inlineBreakRenderSource = new DocumentView
            {
                RenderPageBreakMarkers = false,
                RenderInlineFlowBreakFragmentsForPagination = true,
                DisplayForReview = editor.DisplayForReview,
                ShowMarkupInsertionsAndDeletions = editor.ShowMarkupInsertionsAndDeletions,
                ShowMarkupComments = editor.ShowMarkupComments,
                ShowMarkupFormatting = editor.ShowMarkupFormatting
            };
            inlineBreakRenderSource.LoadModel(editor.Model);
            cloneSource = inlineBreakRenderSource.Document;
        }

        // Word prints a comment's range only together with its margin balloon; without the balloon
        // strip the printed page shows no comment highlight at all.
        using (balloonSources is { Count: > 0 } ? null : DocumentView.SuspendCommentRangeHighlights(cloneSource))
        // Form-field shading is screen-only in Word: it never reaches the printed page.
        using (DocumentView.SuspendLegacyFormFieldShading(cloneSource))
        {
            foreach (var block in CloneBlocks(cloneSource))
                flow.Blocks.Add(block);
        }

        // Outline / shadow / glow / reflection: tag the cloned effect runs so each page can draw them.
        TextEffectsPrintPaginator.Remember(
            flow,
            DocumentView.TagTextEffectsForPrint(cloneSource, flow.Blocks, editor.Model.Theme.ColorScheme));

        // XAML cloning strips the private paragraph tags that carry model section breaks. Restore
        // page-type break ownership here so every consumer of this print/preview document sees the
        // same section boundaries, including homogeneous sections that do not need the section-aware
        // geometry/header-footer paginator.
        PaginationEngine.ApplySectionBreakFlags(editor, flow);

        // Word paginates long notes as page-local fragments in the same physical body flow. Keep
        // ordinary notes on the established reserve path and use fragment owners only for the
        // narrow plain-flow overflow signature proven by the fidelity compositor.
        var (contentWidthDip, contentHeightDip) = PageLayout.ContentAreaDip(page);
        contentHeightDip = Math.Max(0, contentHeightDip - headerInsetDip - footerInsetDip);
        if (!applyFragmentedFootnoteFlow
            || !FootnoteContinuationFlowComposer.TryApply(
                flow,
                editor.Model,
                contentWidthDip,
                contentHeightDip,
                FootnoteContinuationTrailingReserveDip,
                out var composition))
        {
            footnoteComposition = null;
            if (applyFootnoteBodyReserve)
                ApplyFootnoteBodyReserve(flow, editor.Model);
        }
        else
        {
            footnoteComposition = composition;
        }

        return flow;
    }

    /// <summary>
    /// The extra top/bottom body inset, in DIP, that the document header/footer needs beyond the page
    /// margins (see <see cref="HeaderFooterBandRenderer.ResolveBodyInsetsDip"/>), capped so the body
    /// always keeps a usable height. Zero for the overwhelmingly common header that fits its margin.
    /// </summary>
    internal static (double TopDip, double BottomDip) ResolveHeaderFooterBodyInsetsDip(
        TextDocument document,
        PageSettings page)
    {
        return ResolveHeaderFooterBodyInsetsDip(document, page, document.Header, document.Footer);
    }

    internal static (double TopDip, double BottomDip) ResolveHeaderFooterBodyInsetsDip(
        TextDocument document,
        PageSettings page,
        HeaderFooter? header,
        HeaderFooter? footer)
    {
        if (header is not { IsEmpty: false } && footer is not { IsEmpty: false })
            return (0, 0);

        var (topDip, bottomDip) = HeaderFooterBandRenderer.ResolveBodyInsetsDip(
            document, page, header, footer);
        var (_, contentHeightDip) = PageLayout.ContentAreaDip(page);
        var available = Math.Max(0, contentHeightDip - 72);
        if (topDip + bottomDip > available)
        {
            var scale = topDip + bottomDip <= 0 ? 0 : available / (topDip + bottomDip);
            topDip *= scale;
            bottomDip *= scale;
        }

        return (topDip, bottomDip);
    }

    private static void ApplyFootnoteBodyReserve(FlowDocument flow, TextDocument document)
    {
        if (document.Footnotes.Count == 0)
            return;

        var (_, contentWidthDip) = PageLayout.ContentAreaDip(document.Page);

        // Measure per-page footnote ownership (which footnotes actually land on which page) with a
        // reserve-free provisional pass over the same blocks, then reserve only the tallest single
        // page's footnote region — not the combined height of every footnote in the whole document,
        // which shrinks every page's usable body area far more than Word does whenever a document's
        // footnotes are spread across more than one page. A separate FlowDocument carries the blocks
        // for the provisional pass and hands them straight back afterward, because a WPF element may
        // belong to only one FlowDocument's visual tree at a time.
        var blocks = flow.Blocks.ToList();
        double reserveDip;
        if (blocks.Count == 0)
        {
            reserveDip = 0;
        }
        else
        {
            var provisionalFlow = new FlowDocument
            {
                PageWidth = flow.PageWidth,
                PageHeight = flow.PageHeight,
                PagePadding = flow.PagePadding,
                FontFamily = flow.FontFamily,
                FontSize = flow.FontSize
            };
            flow.Blocks.Clear();
            foreach (var block in blocks)
                provisionalFlow.Blocks.Add(block);

            try
            {
                // Cap the reserve against the page's content height: the estimate grows with the
                // footnote text, so long enough footnotes would reserve the whole body and leave the
                // WPF paginator a non-positive page box, which it rejects — failing print and print
                // preview outright. ComputeMaxPerPageFootnoteReserveDip applies the same clamp.
                reserveDip = PaginationEngine.ComputeMaxPerPageFootnoteReserveDip(
                    provisionalFlow, document.Blocks, document, document.Page, contentWidthDip);
            }
            finally
            {
                provisionalFlow.Blocks.Clear();
                foreach (var block in blocks)
                    flow.Blocks.Add(block);
            }
        }

        if (reserveDip <= 0)
            return;

        flow.PagePadding = new Thickness(
            flow.PagePadding.Left,
            flow.PagePadding.Top,
            flow.PagePadding.Right,
            flow.PagePadding.Bottom + reserveDip);
    }

    /// <summary>
    /// Builds a paginator for the editor content at the model's page geometry, wrapped so the document
    /// header and footer (with a live page number) are drawn into each page's margin areas. Used by
    /// both the preview window and the print path so the two stay in sync.
    /// </summary>
    public static DocumentPaginator BuildPaginator(DocumentView editor)
    {
        if (editor.Model.Page.VerticalAlignment is PageVerticalAlignment.Center or PageVerticalAlignment.Bottom or PageVerticalAlignment.Justified
            || editor.Model.Sections.Any(section =>
                section.Page.VerticalAlignment is PageVerticalAlignment.Center or PageVerticalAlignment.Bottom or PageVerticalAlignment.Justified))
            return SectionAwareDocumentPaginator.Build(editor);
        if (PaginationEngine.UsesPagewiseMirrorIndents(editor.Model)
            || PaginationEngine.UsesBodyOutdentProjection(editor.Model))
            return SectionAwareDocumentPaginator.Build(editor);
        if (editor.Model.Sections.Count > 1
            && (NeedsSectionAwareRendering(editor.Model) || HasParitySectionStarts(editor.Model)))
            return SectionAwareDocumentPaginator.Build(editor);

        var page = editor.Model.Page;
        var (pageWidth, pageHeight) = PageLayout.PageSizeDip(page);
        var balloonSources = ResolvePrintBalloonSources(editor);
        if (UsesPerPageFootnoteReserve(editor, balloonSources))
            return SectionAwareDocumentPaginator.Build(editor);
        if (balloonSources.Count > 0)
            pageWidth += BalloonStripWidthDip;

        var flow = BuildPaginatedDocument(editor, applyFragmentedFootnoteFlow: true, out var footnoteComposition, balloonSources);
        var paginator = ((IDocumentPaginatorSource)flow).DocumentPaginator;
        paginator.PageSize = new Size(pageWidth, pageHeight);

        // Under "restart each page" every body mark shows its page's own footnote number, as Word does
        // (and as the note band at the foot of the page numbers its notes).
        if (editor.Model.FootnoteNumbering.NumberRestart == FreeW.Core.Model.NoteNumberRestart.EachPage
            && paginator is DynamicDocumentPaginator dynamicPaginator)
        {
            paginator.ComputePageCount();
            DocumentView.RenumberFootnoteMarksByPage(flow, dynamicPaginator, editor.Model);
        }

        if (paginator is DynamicDocumentPaginator pageRefPaginator)
            ApplySingleFlowPageReferences(editor.Model, flow, pageRefPaginator);

        IReadOnlyDictionary<int, DocumentFootnoteContinuationPagePlan>? fragmentedFootnotePages = null;
        if (footnoteComposition is not null)
        {
            var ownership = FootnoteContinuationFlowComposer.BuildPageOwnership(paginator, footnoteComposition);
            fragmentedFootnotePages = FootnoteContinuationFlowComposer.BuildPageMap(
                ownership,
                footnoteComposition.ContinuationById);
        }

        // The line height used to estimate text lines for margin line numbering. The editor's
        // FlowDocument FontSize is already in DIP; WPF lays a line out at ~1.33x the font size
        // (LineHeight defaults to FontSize * 4/3).
        var lineHeightDip = editor.Document.FontSize * (4.0 / 3.0);
        var (contentWidthForChangeBarsDip, _) = PageLayout.ContentAreaDip(page);
        var changeBarBands = ResolveChangeBarBands(editor, paginator, contentWidthForChangeBarsDip, lineHeightDip);
        var floatingObjectsByPage = ResolveFloatingObjectsByPage(editor, paginator, contentWidthForChangeBarsDip, lineHeightDip);
        return TextEffectsPrintPaginator.Wrap(new HeaderFooterPaginator(
            paginator,
            editor.Model,
            page,
            lineHeightDip,
            fragmentedFootnotePages: fragmentedFootnotePages,
            balloonSources: balloonSources,
            changeBarBands: changeBarBands,
            floatingObjectsByPage: floatingObjectsByPage,
            changedLineRules: !editor.CurrentReviewDisplayPolicy.ShouldShowSimpleMarkupChangeBar), flow);
    }

    /// <summary>
    /// The single-flow print path's PAGEREF refresh (see <see cref="PaginationEngine"/>'s section-aware
    /// equivalent): numbers shown on the printed pages follow the pagination just laid out, and are put
    /// back when showing them would change the page count.
    /// </summary>
    private static void ApplySingleFlowPageReferences(
        TextDocument model,
        FlowDocument flow,
        DynamicDocumentPaginator paginator)
    {
        try
        {
            paginator.ComputePageCount();
            var pageCount = Math.Max(1, paginator.PageCount);
            var flowBlocks = flow.Blocks.ToArray();
            var renderedStart = PaginationEngine.MapModelBlocksToRenderedBlocks(model, flowBlocks.Length);
            var assignment = new int[model.Blocks.Count];
            for (var i = 0; i < assignment.Length; i++)
            {
                var rendered = renderedStart is null ? i : renderedStart[i];
                assignment[i] = rendered >= 0 && rendered < flowBlocks.Length
                    ? Math.Clamp(paginator.GetPageNumber(flowBlocks[rendered].ContentStart), 0, pageCount - 1)
                    : -1;
            }

            var resolve = FreeW.App.Presentation.DocumentView.PrintPageReferencePlanner.Build(model, assignment, pageCount);
            var changed = DocumentView.RefreshPrintPageReferences(flowBlocks, resolve);
            if (changed.Count == 0)
                return;

            paginator.ComputePageCount();
            if (paginator.PageCount == pageCount)
                return;

            foreach (var (run, previous) in changed)
                run.Text = previous;
            paginator.ComputePageCount();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
        {
        }
    }

    /// <summary>
    /// Word shrinks each page's body by the notes that page itself carries. One WPF flow has a single page
    /// box, so the single-flow path could only reserve one height for every page (or none, drawing the
    /// notes into the bottom margin while the body ran on underneath them). A single-column document whose
    /// body references footnotes therefore paginates through the section-aware engine, which lays each page
    /// out under its own footnote reserve and paints the notes inside it. Documents that need the overlays
    /// only the single-flow path draws (review balloons/change bars, floating drawings) keep that path.
    /// </summary>
    internal static bool UsesPerPageFootnoteReserve(
        DocumentView editor,
        IReadOnlyList<ReviewBalloonSource> balloonSources)
    {
        var model = editor.Model;
        if (model.Footnotes.Count == 0 || model.Page.ColumnCount > 1 || balloonSources.Count > 0)
            return false;
        var reviewPolicy = editor.CurrentReviewDisplayPolicy;
        if ((reviewPolicy.ShouldShowSimpleMarkupChangeBar || reviewPolicy.ShouldMarkAllMarkupChangedLines)
            && model.Blocks.Any(block => ChangeBarBlockHasRevision(block, reviewPolicy)))
            return false;

        var paragraphs = model.Blocks.SelectMany(BodyParagraphs).ToList();
        if (!paragraphs.Any(paragraph => paragraph.Runs.Any(run => run.FootnoteId is not null))
            || paragraphs.Any(paragraph => paragraph.Runs.Any(IsFloatingDrawing)))
            return false;

        // A note taller than a whole page stays with the continuation compositor proven against Word for
        // that case (FootnoteContinuationFlowComposer).
        var (contentWidthDip, contentHeightDip) = PageLayout.ContentAreaDip(model.Page);
        return !model.Footnotes.Keys.Any(id =>
            DocumentNoteRegionPlanner.BuildFootnoteRegion(model, [id], pageNumber: 1, contentWidthDip, WpfNoteTextMeasure.Measure).EstimatedHeightDip
            + FootnoteContinuationTrailingReserveDip > contentHeightDip);
    }

    private static IEnumerable<FreeW.Core.Model.Paragraph> BodyParagraphs(FreeW.Core.Model.Block block) => block switch
    {
        FreeW.Core.Model.Paragraph paragraph => [paragraph],
        FreeW.Core.Model.Table table => table.Rows
            .SelectMany(row => row.Cells)
            .SelectMany(cell => cell.Paragraphs.Concat(cell.NestedTables.SelectMany(BodyParagraphs))),
        _ => [],
    };

    private static bool IsFloatingDrawing(FreeW.Core.Model.Run run) =>
        run.Image is { IsFloating: true }
        || run.Shape is { IsFloating: true }
        || run.Chart is { IsFloating: true }
        || run.WordArt is { IsFloating: true }
        || run.SmartArt is { IsFloating: true }
        || run.DrawingGroup is not null;

    private static bool NeedsSectionAwareRendering(TextDocument document) =>
        document.Sections.Any(section =>
            !section.HeadersFooters.IsEmpty
            || PageGeometryDiffers(section.Page, document.Page)
            || LineNumberingDiffers(section.Page, document.Page));

    private static bool HasParitySectionStarts(TextDocument document) =>
        document.Blocks.OfType<FreeW.Core.Model.Paragraph>().Any(paragraph =>
            paragraph.SectionBreak?.BreakKind is SectionBreakKind.EvenPage or SectionBreakKind.OddPage);

    private static bool LineNumberingDiffers(PageSettings left, PageSettings right) =>
        left.LineNumberMode != right.LineNumberMode
        || left.LineNumberStartAt != right.LineNumberStartAt
        || left.LineNumberCountBy != right.LineNumberCountBy
        || left.LineNumberDistanceTwips != right.LineNumberDistanceTwips;

    private static bool PageGeometryDiffers(PageSettings left, PageSettings right) =>
        left.WidthPt != right.WidthPt
        || left.HeightPt != right.HeightPt
        || left.MarginLeftPt != right.MarginLeftPt
        || left.MarginRightPt != right.MarginRightPt
        || left.MarginTopPt != right.MarginTopPt
        || left.MarginBottomPt != right.MarginBottomPt
        || left.Landscape != right.Landscape
        || left.GutterPt != right.GutterPt
        || left.HeaderDistanceOverridePt != right.HeaderDistanceOverridePt
        || left.FooterDistanceOverridePt != right.FooterDistanceOverridePt
        || left.ColumnCount != right.ColumnCount
        || left.ColumnSpacingPt != right.ColumnSpacingPt
        || left.ColumnsLineBetween != right.ColumnsLineBetween
        || !SequenceEqual(left.ColumnWidthsPt, right.ColumnWidthsPt);

    private static bool SequenceEqual(IReadOnlyList<double>? left, IReadOnlyList<double>? right)
    {
        if (ReferenceEquals(left, right))
            return true;
        if (left is null || right is null || left.Count != right.Count)
            return false;
        return left.SequenceEqual(right);
    }

    /// <summary>
    /// A <see cref="DocumentViewer"/>-friendly paginator source wrapping <see cref="BuildPaginator"/>,
    /// for the print-preview window (which binds an <see cref="IDocumentPaginatorSource"/>).
    /// </summary>
    public static IDocumentPaginatorSource BuildPaginatedSource(DocumentView editor) =>
        new PaginatorSource(BuildPaginator(editor));

    /// <summary>
    /// Deep-clones the editor FlowDocument's blocks via XAML serialization. We clone (rather than
    /// re-host the live FlowDocument) because a FlowDocument may belong to only one container at a
    /// time, and the editor keeps its own; cloning leaves the editable surface untouched.
    /// </summary>
    private static IEnumerable<System.Windows.Documents.Block> CloneBlocks(FlowDocument source)
    {
        var clone = (FlowDocument)CloneElement(source);
        // Detach blocks from the clone so they can be re-parented into the target FlowDocument.
        var blocks = clone.Blocks.ToList();
        clone.Blocks.Clear();
        return blocks;
    }

    private static object CloneElement(object element)
    {
        // The editor stamps non-public Tag payloads (ParagraphTag, RunMarkers, Footnote/EndnoteMarker,
        // HyperlinkInfo, TableCellTag, shape/image/SmartArt models) on its FlowDocument elements so they
        // survive an edit/commit cycle. XamlWriter.Save cannot serialize a non-public type and throws —
        // which crashed Print and Print Preview on essentially any real document (every styled paragraph
        // carries a ParagraphTag). The Tags are metadata only, irrelevant to the printed rendering, so
        // clear them on the source for the duration of the serialization and restore them immediately
        // after. This runs synchronously on the UI thread, so the live editor is left exactly as it was.
        //
        // Decoded bitmaps need the same treatment for the same reason. A picture decoded by
        // DocumentView.DecodeRaster is a BitmapFrameDecode — non-public, so XamlWriter.Save throws —
        // and the fallback placeholder from BuildImagePlaceholder is a RenderTargetBitmap, which has no
        // parameterless constructor, so XamlReader.Load throws. Either one crashed Print, Print Preview,
        // Export to PDF and Export to XPS on any document containing a picture. Detach the sources for
        // the serialization round trip, then hand the originals to the clone: an ImageSource is
        // shareable between elements on one thread, so the printed pages keep the real image content.
        var saved = new List<(DependencyObject Node, object Tag)>();
        var images = new List<Image>();
        var savedSources = new List<ImageSource?>();
        if (element is DependencyObject root)
        {
            StripTags(root, saved);
            CollectImages(root, images);
            foreach (var image in images)
            {
                savedSources.Add(image.Source);
                image.Source = null;
            }
        }

        try
        {
            var xaml = XamlWriter.Save(element);
            using var reader = new StringReader(xaml);
            using var xmlReader = System.Xml.XmlReader.Create(reader);
            var clone = XamlReader.Load(xmlReader);
            if (clone is DependencyObject cloneRoot)
                RestoreImageSources(cloneRoot, savedSources);
            return clone;
        }
        finally
        {
            for (var i = 0; i < images.Count; i++)
                images[i].Source = savedSources[i];
            foreach (var (node, tag) in saved)
                SetTag(node, tag);
        }
    }

    /// <summary>
    /// Collects every <see cref="Image"/> in the logical tree, in the same deterministic document order
    /// that <see cref="XamlWriter"/> emits them, so source and clone can be correlated by index.
    /// </summary>
    private static void CollectImages(DependencyObject node, List<Image> images)
    {
        if (node is Image image)
            images.Add(image);

        foreach (var child in LogicalTreeHelper.GetChildren(node))
            if (child is DependencyObject d)
                CollectImages(d, images);
    }

    /// <summary>
    /// Re-attaches the original <see cref="ImageSource"/>s onto the cloned document's images.
    /// An <see cref="ImageSource"/> is shareable across elements on the same thread, so the clone
    /// reuses the very bitmaps the editor decoded — no pixel copy, no fidelity loss.
    /// </summary>
    private static void RestoreImageSources(DependencyObject cloneRoot, List<ImageSource?> sources)
    {
        if (sources.Count == 0)
            return;

        var cloned = new List<Image>();
        CollectImages(cloneRoot, cloned);
        // Defensive: if the traversals ever disagree, restore the prefix they do agree on rather than
        // pairing the wrong bitmap with the wrong placeholder.
        for (var i = 0; i < cloned.Count && i < sources.Count; i++)
            cloned[i].Source = sources[i];
    }

    /// <summary>
    /// Recursively clears every non-null <c>Tag</c> in the logical tree, recording each so
    /// <see cref="CloneElement"/> can restore them after serialization.
    /// </summary>
    private static void StripTags(DependencyObject node, List<(DependencyObject Node, object Tag)> saved)
    {
        if (GetTag(node) is { } tag)
        {
            saved.Add((node, tag));
            SetTag(node, null);
        }

        foreach (var child in LogicalTreeHelper.GetChildren(node))
            if (child is DependencyObject d)
                StripTags(d, saved);
    }

    // Tag lives on both FrameworkElement and FrameworkContentElement as distinct properties; handle both.
    private static object? GetTag(DependencyObject node) => node switch
    {
        FrameworkElement fe => fe.Tag,
        FrameworkContentElement fce => fce.Tag,
        _ => null
    };

    private static void SetTag(DependencyObject node, object? tag)
    {
        if (node is FrameworkElement fe) fe.Tag = tag;
        else if (node is FrameworkContentElement fce) fce.Tag = tag;
    }

    /// <summary>Minimal <see cref="IDocumentPaginatorSource"/> exposing a ready-made paginator.</summary>
    private sealed class PaginatorSource(DocumentPaginator paginator) : IDocumentPaginatorSource
    {
        public DocumentPaginator DocumentPaginator { get; } = paginator;
    }
}

/// <summary>
/// Wraps an inner <see cref="DocumentPaginator"/> and composites the document header into the top
/// margin and footer into the bottom margin of every produced page. A page-number field in the
/// header/footer is rendered with the live 1-based page number for that page.
/// </summary>
internal sealed class HeaderFooterPaginator(
    DocumentPaginator inner,
    TextDocument model,
    PageSettings page,
    double lineHeightDip = 0,
    IReadOnlyList<IReadOnlyList<int>>? footnoteIdsByPage = null,
    IReadOnlyDictionary<int, DocumentFootnoteContinuationPagePlan>? fragmentedFootnotePages = null,
    IReadOnlyList<ReviewBalloonSource>? balloonSources = null,
    IReadOnlyDictionary<int, List<(double Top, double Bottom)>>? changeBarBands = null,
    IReadOnlyDictionary<int, IReadOnlyList<DocumentFloatingObjectSnapshot>>? floatingObjectsByPage = null,
    bool changedLineRules = false) : DocumentPaginator
{
    private bool? _requiresDedicatedEndnotePage;
    private IReadOnlyList<int>? _styleReferencePages;
    private IReadOnlyList<StyleReferencePageSpan>? _styleReferenceSpans;
    private bool _styleReferencePagesComputed;

    public override bool IsPageCountValid => inner.IsPageCountValid;
    public override int PageCount => inner.PageCount + (RequiresDedicatedEndnotePage ? 1 : 0);
    public override Size PageSize
    {
        get => inner.PageSize;
        set
        {
            inner.PageSize = value;
            _requiresDedicatedEndnotePage = null;
            _styleReferencePagesComputed = false;
            _styleReferencePages = null;
            _styleReferenceSpans = null;
        }
    }
    public override IDocumentPaginatorSource Source => inner.Source;

    public override DocumentPage GetPage(int pageNumber)
    {
        if (RequiresDedicatedEndnotePage && pageNumber == inner.PageCount)
            return BuildDedicatedEndnotePage(pageNumber);

        var basePage = inner.GetPage(pageNumber);
        var hasWatermark = !string.IsNullOrEmpty(page.Watermark);
        var pageBorder = page.PageBorder;
        var hasBorder = pageBorder is not null
            && PageBorderVisibilityPlanner.ShouldRender(pageBorder.Display, pageNumber);
        var hasLineNumbers = page.LineNumberMode != LineNumberMode.None && lineHeightDip > 0;
        var hasColumnRule = page.ColumnsLineBetween && page.ColumnCount > 1;
        // Footnote bodies follow the page containing their reference. Markerless single-page models
        // retain the historical fallback that displays all stored notes on that page.
        var resolvedFootnoteIdsByPage = footnoteIdsByPage ?? BuildFootnoteIdsByPage(model, inner);
        var pageFootnoteIds = pageNumber < resolvedFootnoteIdsByPage.Count
            ? resolvedFootnoteIdsByPage[pageNumber]
            : null;
        var fragmentedFootnotePage = fragmentedFootnotePages?.GetValueOrDefault(pageNumber);
        var hasMappedNotesAtFoot = pageFootnoteIds is { Count: > 0 };
        var hasAnyMappedFootnotes = resolvedFootnoteIdsByPage.Any(ids => ids.Count > 0);
        var hasFallbackNotesAtFoot = !hasAnyMappedFootnotes
            && inner.PageCount == 1
            && (model.Footnotes.Count > 0 || model.Endnotes.Count > 0);
        // Endnotes are collected at the document end. They belong on the final printed page even
        // when the document has multiple body pages and no footnote marker assignment on that page.
        var hasEndnotesAtFoot = model.Endnotes.Count > 0
            && !RequiresDedicatedEndnotePage
            && pageNumber == inner.PageCount - 1;
        var hasNotesAtFoot = fragmentedFootnotePage is not null
            || hasMappedNotesAtFoot
            || hasFallbackNotesAtFoot
            || hasEndnotesAtFoot;
        // Review > Show Markup > Balloons: assign each balloon to a page by its source paragraph's
        // proportional position in the document. There is no block-to-page map available here (the
        // same approximation BalloonOverlay already uses for the live, continuously-scrolled strip),
        // but it keeps a single-page document's balloons on that page and spreads a long document's
        // balloons roughly with the content they annotate.
        var pageBalloons = ResolvePageBalloons(pageNumber);
        var hasBalloons = pageBalloons.Count > 0;
        var pageChangeBarBands = changeBarBands?.GetValueOrDefault(pageNumber);
        var hasChangeBars = pageChangeBarBands is { Count: > 0 };
        // freew-textbox-flow F1: floating drawing objects (text boxes, images, charts, WordArt, SmartArt,
        // drawing groups) were never composited onto the printed page at all -- see
        // PrintLayout.ResolveFloatingObjectsByPage for how each one's real target page is resolved.
        var pageFloatingObjects = floatingObjectsByPage?.GetValueOrDefault(pageNumber);
        var hasFloatingObjects = pageFloatingObjects is { Count: > 0 };
        if (model.FinalSectionHeadersFooters.IsEmpty
            && !hasWatermark && !hasBorder && !hasLineNumbers && !hasColumnRule && !hasNotesAtFoot
            && !hasBalloons && !hasChangeBars && !hasFloatingObjects)
            return basePage;

        var size = basePage.Size;
        var visual = new ContainerVisual();
        // The watermark sits behind page content. Page-border z-order decides which side of body text owns it.
        if (hasWatermark)
            visual.Children.Add(BuildWatermark(page.Watermark!, size));
        if (hasBorder
            && PageBorderVisibilityPlanner.LayerFor(pageBorder!.ZOrder) == PageBorderRenderLayer.BehindText)
            visual.Children.Add(BuildPageBorder(pageBorder, size, page, model));
        // PdfExport queries the same paginator twice per page (once to recover XPS text overlays, once
        // to rasterize), and the inner FlowDocumentPaginator can hand back the identical cached
        // DocumentPage/Visual for a repeat GetPage(pageNumber) call. Once this method has already wrapped
        // that Visual into a page's ContainerVisual, re-adding it to a second wrapper without detaching
        // first throws "Specified Visual is already a child of another Visual" -- this went unnoticed
        // because only header/footer/watermark/border/notes ever reached this wrap branch before; a
        // document whose only reason to wrap is the Review > Show Markup > Balloons strip (R139) hits it
        // on the very first such print/PDF/XPS export. Detach from whatever wrapper produced it before.
        if (basePage.Visual is not null
            && VisualTreeHelper.GetParent(basePage.Visual) is ContainerVisual previousWrapper)
            previousWrapper.Children.Remove(basePage.Visual);
        if (hasFloatingObjects)
        {
            var behindTextObjects = pageFloatingObjects!.Where(snapshot => snapshot.BehindText).ToList();
            if (behindTextObjects.Count > 0)
                visual.Children.Add(BuildFloatingObjectsVisual(behindTextObjects));
        }
        visual.Children.Add(basePage.Visual);
        if (hasFloatingObjects)
        {
            var inFrontOfTextObjects = pageFloatingObjects!.Where(snapshot => !snapshot.BehindText).ToList();
            if (inFrontOfTextObjects.Count > 0)
                visual.Children.Add(BuildFloatingObjectsVisual(inFrontOfTextObjects));
        }
        if (hasBorder
            && PageBorderVisibilityPlanner.LayerFor(pageBorder!.ZOrder) == PageBorderRenderLayer.InFrontOfText)
            visual.Children.Add(BuildPageBorder(pageBorder, size, page, model));
        if (hasColumnRule)
            visual.Children.Add(DocumentView.BuildColumnRuleVisual(
                page,
                PageLayout.PointsToDip(page.MarginLeftPt),
                PageLayout.PointsToDip(page.MarginTopPt),
                size.Width - PageLayout.PointsToDip(page.MarginLeftPt) - PageLayout.PointsToDip(page.MarginRightPt),
                size.Height - PageLayout.PointsToDip(page.MarginBottomPt)));
        if (hasLineNumbers)
            visual.Children.Add(BuildLineNumbers(basePage, pageNumber));
        if (hasChangeBars)
            visual.Children.Add(changedLineRules
                ? BuildChangedLineRules(pageChangeBarBands!, basePage.ContentBox, PageLayout.PointsToDip(page.MarginLeftPt))
                : BuildChangeBars(pageChangeBarBands!, basePage.ContentBox));

        var marginLeft = PageLayout.PointsToDip(page.MarginLeftPt);
        var contentWidth = Math.Max(0, size.Width - marginLeft - PageLayout.PointsToDip(page.MarginRightPt));

        AddHeaderFooterBands(visual, pageNumber, size, marginLeft, contentWidth);

        if (hasNotesAtFoot)
        {
            visual.Children.Add(fragmentedFootnotePage is not null
                ? BuildContinuationNotesAtFoot(size, marginLeft, contentWidth, fragmentedFootnotePage)
                : BuildNotesAtFoot(
                    size,
                    marginLeft,
                    contentWidth,
                    pageFootnoteIds,
                    includeAllNotes: hasFallbackNotesAtFoot,
                    includeEndnotes: !RequiresDedicatedEndnotePage && pageNumber == inner.PageCount - 1));
        }

        if (hasBalloons)
            visual.Children.Add(BuildBalloonStrip(pageBalloons, size));

        return new DocumentPage(visual, size, basePage.BleedBox, basePage.ContentBox);
    }

    /// <summary>
    /// The balloon sources (comments/tracked-change revisions) assigned to <paramref name="pageNumber"/>,
    /// by proportionally mapping each source's paragraph index over the document's total paragraph
    /// count onto <see cref="PageCount"/>. Empty when balloons mode is off or nothing was assigned.
    /// </summary>
    private IReadOnlyList<ReviewBalloonSource> ResolvePageBalloons(int pageNumber)
    {
        if (balloonSources is not { Count: > 0 })
            return [];

        var totalPages = Math.Max(1, PageCount);
        var totalBlocks = Math.Max(1, model.Blocks.Count);
        List<ReviewBalloonSource>? matches = null;
        foreach (var source in balloonSources)
        {
            var targetPage = Math.Clamp(
                (int)((double)source.BlockIndex / totalBlocks * totalPages),
                0,
                totalPages - 1);
            if (targetPage != pageNumber)
                continue;

            matches ??= [];
            matches.Add(source);
        }

        return matches is null ? [] : matches;
    }

    /// <summary>
    /// Draws the right-margin balloon strip for one page: a shaded strip, a dashed leader line per
    /// balloon back toward the body content, and a rounded card carrying author/kind, resolved/reply
    /// metadata, and a truncated body preview — the same information <c>BalloonOverlay</c> shows on
    /// screen for Review &gt; Show Markup &gt; Balloons, laid out via the shared
    /// <see cref="ReviewBalloonLayoutPlanner"/> so print/PDF/XPS matches the interactive strip's rules.
    /// </summary>
    private static DrawingVisual BuildBalloonStrip(IReadOnlyList<ReviewBalloonSource> sources, Size size)
    {
        var visual = new DrawingVisual();
        if (sources.Count == 0)
            return visual;

        var options = new ReviewBalloonLayoutOptions();
        var stripLeft = Math.Max(0, size.Width - options.StripWidth);
        var layouts = ReviewBalloonLayoutPlanner.BuildLayout(sources, size.Height, options);

        using var dc = visual.RenderOpen();
        dc.DrawRectangle(
            ToBrush(ReviewBalloonStyleCatalog.PaneBackground),
            null,
            new Rect(stripLeft, 0, options.StripWidth, size.Height));

        var leaderPen = new Pen(ToBrush(ReviewBalloonStyleCatalog.Leader), 0.75)
        {
            DashStyle = DashStyles.Dash
        };
        foreach (var layout in layouts)
        {
            dc.DrawLine(
                leaderPen,
                new Point(stripLeft + layout.LeaderStartX, layout.LeaderStartY),
                new Point(stripLeft + layout.LeaderEndX, layout.LeaderEndY));

            var style = ReviewBalloonStyleCatalog.Resolve(layout.Source.Kind, layout.Source.Resolved);
            var rect = new Rect(stripLeft + layout.BalloonX, layout.BalloonY, layout.BalloonWidth, layout.BalloonHeight);
            dc.DrawRoundedRectangle(
                ToBrush(style.Fill),
                new Pen(ToBrush(style.Stroke), 1.0),
                rect,
                options.BalloonCornerRadius,
                options.BalloonCornerRadius);

            DrawBalloonText(
                dc,
                $"{layout.Source.HeaderText} – {layout.Source.KindLabel}",
                ReviewBalloonStyleCatalog.AuthorText,
                bold: true,
                new Point(rect.X + 4, rect.Y + 3),
                rect.Width - 8);
            DrawBalloonText(
                dc,
                layout.Source.MetadataText,
                ReviewBalloonStyleCatalog.MetadataText,
                bold: false,
                new Point(rect.X + 4, rect.Y + 15),
                rect.Width - 8);
            var preview = ReviewBalloonLayoutPlanner.TruncatePreview(layout.Source.BodyText, 90, "…");
            if (!string.IsNullOrEmpty(preview))
            {
                DrawBalloonText(
                    dc,
                    preview,
                    ReviewBalloonStyleCatalog.BodyText,
                    bold: false,
                    new Point(rect.X + 4, rect.Y + 27),
                    rect.Width - 8,
                    maxLines: 2);
            }
        }

        return visual;
    }

    private static void DrawBalloonText(
        DrawingContext dc,
        string text,
        ReviewBalloonColor color,
        bool bold,
        Point origin,
        double width,
        int maxLines = 1)
    {
        if (string.IsNullOrEmpty(text) || width <= 0)
            return;

        var formatted = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Calibri"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            PageLayout.PointsToDip(bold ? 7.5 : 7.0),
            ToBrush(color),
            1.0)
        {
            MaxTextWidth = width,
            MaxLineCount = maxLines,
            Trimming = TextTrimming.CharacterEllipsis
        };

        dc.DrawText(formatted, origin);
    }

    private static Brush ToBrush(ReviewBalloonColor color)
    {
        var brush = new SolidColorBrush(Color.FromRgb(color.Red, color.Green, color.Blue));
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// Draws footnote/endnote bodies at the foot of a single-page document: a short separator rule just
    /// below the content area, then each note as "N. text" in 9pt, stacked into the bottom margin. Word
    /// reserves space inside the content area for these; FreeW approximates by drawing them in the
    /// otherwise-empty bottom margin so the note text is visible (previously only the reference marker was).
    /// </summary>
    private ContainerVisual BuildNotesAtFoot(
        Size size,
        double marginLeft,
        double contentWidth,
        IReadOnlyList<int>? pageFootnoteIds,
        bool includeAllNotes,
        bool includeEndnotes,
        double? separatorYOverride = null,
        double? maxYOverride = null)
    {
        var visual = new ContainerVisual();
        if (contentWidth <= 0)
            return visual;

        // Print/Print Preview/PDF/XPS must show the same computed display sequence the body reference
        // marks and the interactive page-box note region show — not the note's raw internal dictionary
        // key, which stays fixed across deletions while the visible sequence shifts. Routing through
        // DocumentNoteRegionPlanner also picks up NoteNumberingOptions (Roman/letter/Chicago-symbol
        // formats, a non-1 Start At) and NumberRestart (EachSection/EachPage), which a bare id can
        // never reflect.
        var footnoteIds = includeAllNotes
            ? model.Footnotes.Keys.OrderBy(id => id).ToList()
            : model.Footnotes.Keys
                .Where(id => pageFootnoteIds?.Contains(id) == true)
                .OrderBy(id => id)
                .ToList();
        var noteRows = DocumentNoteRegionPlanner
            .BuildFootnoteRegion(model, footnoteIds, pageNumber: 1, contentWidth, WpfNoteTextMeasure.Measure)
            .Rows;
        if (includeEndnotes)
        {
            var endnoteIds = model.Endnotes.Keys.OrderBy(id => id).ToList();
            noteRows = noteRows
                .Concat(DocumentNoteRegionPlanner
                    .BuildEndnoteRegion(model, endnoteIds, pageNumber: 1, contentWidth, isSyntheticPage: false, WpfNoteTextMeasure.Measure)
                    .Rows)
                .ToList();
        }

        // DocumentNoteRegionPlanner.BuildRows already skips ids with no note at all -- every row that
        // reaches here is a note that genuinely exists, even if its content is empty. Word still prints
        // the separator plus a blank numbered line for an empty note, matching the interactive Page
        // Layout view and the footnote-continuation path, so this must not filter rows out by text.
        var notes = noteRows
            .Select(row => (
                Label: string.IsNullOrEmpty(row.Label)
                    ? row.NoteId.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    : row.Label,
                row.Text))
            .ToList();
        if (notes.Count == 0)
            return visual;

        var contentBottom = size.Height - PageLayout.PointsToDip(page.MarginBottomPt);
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)), 0.5);
        var sepY = separatorYOverride ?? contentBottom + PageLayout.PointsToDip(3);
        var separator = new DrawingVisual();
        using (var dc = separator.RenderOpen())
            dc.DrawLine(pen, new Point(marginLeft, sepY), new Point(marginLeft + contentWidth * 0.3, sepY));
        visual.Children.Add(separator);

        var y = sepY + PageLayout.PointsToDip(2);
        var maxY = maxYOverride ?? size.Height - PageLayout.PointsToDip(4); // stay on the sheet
        foreach (var (label, text) in notes)
        {
            if (y >= maxY)
                break;
            var row = PrintPlainText.Build(
                $"{label}. {text}",
                NoteFontFamily,
                PageLayout.PointsToDip(9.0),
                Brushes.Black,
                contentWidth,
                maxLines: 2);
            y += PrintPlainText.Place(visual, row, marginLeft, y) + PageLayout.PointsToDip(1);
        }
        return visual;
    }

    private static readonly FontFamily NoteFontFamily = new("Calibri");

    private ContainerVisual BuildContinuationNotesAtFoot(
        Size size,
        double marginLeft,
        double contentWidth,
        DocumentFootnoteContinuationPagePlan continuationPage)
    {
        var visual = new ContainerVisual();
        if (contentWidth <= 0)
            return visual;

        var plan = DocumentNoteRegionPlanner.BuildFootnoteContinuationRegion(
            continuationPage,
            contentWidth);
        const double trailingReserveDip = 15.0;
        var contentTop = PageLayout.PointsToDip(page.MarginTopPt);
        var contentBottom = size.Height - PageLayout.PointsToDip(page.MarginBottomPt);
        var y = Math.Max(contentTop, contentBottom - plan.EstimatedHeightDip - trailingReserveDip);
        if (continuationPage.SeparatorKind is not DocumentFootnoteSeparatorKind.None)
        {
            var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x80, 0x80, 0x80)), 0.5);
            var separator = new DrawingVisual();
            using (var dc = separator.RenderOpen())
            {
                dc.DrawLine(
                    pen,
                    new Point(marginLeft + plan.SeparatorXOffsetDip, y),
                    new Point(marginLeft + plan.SeparatorXOffsetDip + plan.SeparatorWidthDip, y));
            }
            visual.Children.Add(separator);
            y += 8;
        }

        foreach (var row in plan.Rows)
        {
            var label = string.IsNullOrEmpty(row.Label) ? string.Empty : $"{row.Label}. ";
            var text = PrintPlainText.Build(
                label + row.Text,
                NoteFontFamily,
                PageLayout.PointsToDip(plan.TextFontSizePt),
                Brushes.Black,
                contentWidth);
            y += Math.Max(row.EstimatedHeightDip, PrintPlainText.Place(visual, text, marginLeft, y));
        }
        return visual;
    }

    internal bool RequiresDedicatedEndnotePage
    {
        get
        {
            if (_requiresDedicatedEndnotePage is { } cached)
                return cached;

            inner.ComputePageCount();
            if (model.Endnotes.Count == 0 || inner.PageCount == 0)
            {
                _requiresDedicatedEndnotePage = false;
                return false;
            }

            var finalPage = inner.GetPage(inner.PageCount - 1);
            var size = finalPage.Size;
            var width = Math.Max(1, (int)Math.Ceiling(size.Width));
            var height = Math.Max(1, (int)Math.Ceiling(size.Height));
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, width, height));
                dc.DrawRectangle(
                    new VisualBrush(finalPage.Visual) { Stretch = Stretch.None },
                    null,
                    new Rect(0, 0, size.Width, size.Height));
            }
            bitmap.Render(visual);

            var marginLeft = PageLayout.PointsToDip(page.MarginLeftPt);
            var marginRight = PageLayout.PointsToDip(page.MarginRightPt);
            var contentWidth = Math.Max(0, size.Width - marginLeft - marginRight);
            var notePlan = DocumentNoteRegionPlanner.BuildEndnoteRegion(
                model,
                model.Endnotes.Keys.OrderBy(id => id).ToList(),
                pageNumber: inner.PageCount,
                contentWidth,
                isSyntheticPage: false, WpfNoteTextMeasure.Measure);
            var contentBottom = size.Height - PageLayout.PointsToDip(page.MarginBottomPt);
            var nextContentY = Math.Max(
                PageLayout.PointsToDip(page.MarginTopPt),
                FindLastPaintedRow(bitmap) + 16);
            _requiresDedicatedEndnotePage = nextContentY + notePlan.EstimatedHeightDip > contentBottom;
            return _requiresDedicatedEndnotePage.Value;
        }
    }

    private DocumentPage BuildDedicatedEndnotePage(int pageNumber)
    {
        var size = inner.PageSize;
        var visual = new ContainerVisual();
        var background = new DrawingVisual();
        using (var dc = background.RenderOpen())
            dc.DrawRectangle(Brushes.White, null, new Rect(new Point(), size));
        visual.Children.Add(background);

        if (!string.IsNullOrEmpty(page.Watermark))
            visual.Children.Add(BuildWatermark(page.Watermark!, size));
        var border = page.PageBorder;
        var hasBorder = border is not null
            && PageBorderVisibilityPlanner.ShouldRender(border.Display, pageNumber);
        if (hasBorder
            && PageBorderVisibilityPlanner.LayerFor(border!.ZOrder) == PageBorderRenderLayer.BehindText)
            visual.Children.Add(BuildPageBorder(border, size, page, model));

        var marginLeft = PageLayout.PointsToDip(page.MarginLeftPt);
        var contentWidth = Math.Max(0, size.Width - marginLeft - PageLayout.PointsToDip(page.MarginRightPt));
        AddHeaderFooterBands(visual, pageNumber, size, marginLeft, contentWidth);

        visual.Children.Add(BuildNotesAtFoot(
            size,
            marginLeft,
            contentWidth,
            pageFootnoteIds: null,
            includeAllNotes: false,
            includeEndnotes: true,
            separatorYOverride: PageLayout.PointsToDip(page.MarginTopPt) + 7,
            maxYOverride: size.Height - PageLayout.PointsToDip(page.MarginBottomPt)));

        if (hasBorder
            && PageBorderVisibilityPlanner.LayerFor(border!.ZOrder) == PageBorderRenderLayer.InFrontOfText)
            visual.Children.Add(BuildPageBorder(border, size, page, model));

        var contentBox = new Rect(
            marginLeft,
            PageLayout.PointsToDip(page.MarginTopPt),
            contentWidth,
            Math.Max(0, size.Height
                - PageLayout.PointsToDip(page.MarginTopPt)
                - PageLayout.PointsToDip(page.MarginBottomPt)));
        return new DocumentPage(visual, size, new Rect(new Point(), size), contentBox);
    }

    private static int FindLastPaintedRow(RenderTargetBitmap bitmap)
    {
        var stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);
        for (var y = bitmap.PixelHeight - 1; y >= 0; y--)
        {
            var row = y * stride;
            for (var x = 0; x < bitmap.PixelWidth; x++)
            {
                var offset = row + x * 4;
                if (pixels[offset] < 245 || pixels[offset + 1] < 245 || pixels[offset + 2] < 245)
                    return y;
            }
        }
        return 0;
    }

    private static IReadOnlyList<IReadOnlyList<int>> BuildFootnoteIdsByPage(
        TextDocument model,
        IReadOnlyList<int> blockPageAssignment,
        int pageCount)
    {
        var mutablePages = Enumerable.Range(0, Math.Max(1, pageCount))
            .Select(_ => new List<int>())
            .ToList();

        for (var blockIndex = 0; blockIndex < model.Blocks.Count; blockIndex++)
        {
            var pageIndex = blockIndex < blockPageAssignment.Count
                ? Math.Clamp(blockPageAssignment[blockIndex], 0, mutablePages.Count - 1)
                : 0;
            foreach (var footnoteId in FootnoteIds(model.Blocks[blockIndex]))
            {
                if (!mutablePages[pageIndex].Contains(footnoteId))
                    mutablePages[pageIndex].Add(footnoteId);
            }
        }

        return mutablePages;
    }

    private static IReadOnlyList<IReadOnlyList<int>> BuildFootnoteIdsByPage(
        TextDocument model,
        DocumentPaginator paginator)
    {
        if (paginator.Source is not FlowDocument flow
            || paginator is not DynamicDocumentPaginator dynamicPaginator)
            return [];

        var assignment = new int[model.Blocks.Count];
        var flowBlocks = flow.Blocks.ToArray();
        var pageCount = Math.Max(1, paginator.PageCount);
        var currentPage = 0;
        for (var blockIndex = 0; blockIndex < model.Blocks.Count && blockIndex < flowBlocks.Length; blockIndex++)
        {
            var markerPositions = DocumentView.CollectFootnoteMarkerPositions([flowBlocks[blockIndex]]);
            try
            {
                var page = markerPositions.Count > 0
                    ? markerPositions
                        .Select(dynamicPaginator.GetPageNumber)
                        .Where(pageNumber => pageNumber >= 0)
                        .DefaultIfEmpty(dynamicPaginator.GetPageNumber(flowBlocks[blockIndex].ContentStart))
                        .Max()
                    : dynamicPaginator.GetPageNumber(flowBlocks[blockIndex].ContentStart);
                if (page >= 0)
                    currentPage = Math.Clamp(page, 0, pageCount - 1);
            }
            catch (NotSupportedException) { }
            catch (InvalidOperationException) { }

            assignment[blockIndex] = currentPage;
        }

        return BuildFootnoteIdsByPage(model, assignment, pageCount);
    }

    private static IEnumerable<int> FootnoteIds(FreeW.Core.Model.Block block)
    {
        switch (block)
        {
            case FreeW.Core.Model.Paragraph paragraph:
                foreach (var run in paragraph.Runs)
                    if (run.FootnoteId is { } id)
                        yield return id;
                break;

            case FreeW.Core.Model.Table table:
                foreach (var row in table.Rows)
                    foreach (var cell in row.Cells)
                        foreach (var paragraph in cell.Paragraphs)
                            foreach (var run in paragraph.Runs)
                                if (run.FootnoteId is { } id)
                                    yield return id;
                break;
        }
    }

    /// <summary>
    /// Draws the whole-page border (w:pgBorders) as a rectangle just inside the page edge, matching the
    /// editor's BorderBrush/BorderThickness chrome so on-screen and printed pages agree.
    /// </summary>
    internal static DrawingVisual BuildPageBorder(PageBorder border, Size size, PageSettings page, TextDocument model)
    {
        var visual = new DrawingVisual();
        var color = ParseColor(border.ColorHex);
        var thickness = Math.Max(1, PageLayout.PointsToDip(border.WidthPt));
        Rect frame;
        double artInset;
        if (border.OffsetFrom == PageBorderOffsetFrom.Text)
        {
            var planned = PageBorderTextFramePlanner.Build(
                page,
                border,
                size.Width,
                size.Height,
                PageLayout.DipPerPoint,
                thickness,
                model.PageBordersDoNotSurroundHeader,
                model.PageBordersDoNotSurroundFooter);
            frame = new Rect(planned.X, planned.Y, planned.Width, planned.Height);
            artInset = 0;
        }
        else
        {
            frame = new Rect(0, 0, size.Width, size.Height);
            artInset = Math.Min(
                PageLayout.PointsToDip(Math.Max(0, border.SpacePt)),
                Math.Min(size.Width, size.Height) / 4);
        }

        using (var artContext = visual.RenderOpen())
        {
            if (PageBorderArtWpfRenderer.TryDraw(
                    artContext,
                    border,
                    frame,
                    artInset))
            {
                return visual;
            }
        }

        if (border.LineStyle == BorderLineStyle.Wave)
        {
            var waveColor = Color.FromArgb(
                (byte)Math.Round(255 * PageBorderWaveVisualPlanner.StrokeOpacity),
                color.R,
                color.G,
                color.B);
            var wavePen = new Pen(
                new SolidColorBrush(waveColor),
                PageBorderWaveVisualPlanner.StrokeWidthDip);
            using var waveContext = visual.RenderOpen();
            foreach (var segment in PageBorderWaveVisualPlanner.BuildFrame(frame.Width, frame.Height, artInset))
            {
                waveContext.DrawLine(
                    wavePen,
                    new Point(frame.X + segment.X1Dip, frame.Y + segment.Y1Dip),
                    new Point(frame.X + segment.X2Dip, frame.Y + segment.Y2Dip));
            }

            return visual;
        }

        var pen = new Pen(new SolidColorBrush(color), thickness);
        Rect rect;
        if (border.OffsetFrom == PageBorderOffsetFrom.Text)
        {
            var half = thickness / 2;
            rect = new Rect(
                frame.X + half,
                frame.Y + half,
                Math.Max(0, frame.Width - thickness),
                Math.Max(0, frame.Height - thickness));
        }
        else
        {
            // Inset by half the stroke width plus the 24pt offsetFrom="page" gap used on save, clamped so
            // the rectangle stays positive on small pages.
            var inset = thickness / 2 + Math.Min(PageLayout.PointsToDip(24), Math.Min(size.Width, size.Height) / 4);
            rect = new Rect(inset, inset, Math.Max(0, size.Width - 2 * inset), Math.Max(0, size.Height - 2 * inset));
        }
        using (var dc = visual.RenderOpen())
            dc.DrawRectangle(null, pen, rect);
        return visual;
    }

    /// <summary>
    /// Draws line numbers down the left margin of a page (w:lnNumType). Lines are detected best-effort:
    /// the page's text content box (the laid-out content area for this page) is divided by the
    /// estimated line height to get how many text lines this page holds, and a number is drawn at the
    /// baseline of each one. Only every Nth line (countBy) shows a number. For RestartEachPage the count
    /// restarts at 1 on each page; for Continuous the start is carried forward by estimating a uniform
    /// lines-per-page from the printable height (pageNumber * linesPerPage + local index).
    /// </summary>
    private DrawingVisual BuildLineNumbers(DocumentPage basePage, int zeroBasedPageNumber)
    {
        var visual = new DrawingVisual();
        var content = basePage.ContentBox;
        if (content.Height <= 0 || lineHeightDip <= 0)
            return visual;

        var linesThisPage = Math.Max(1, (int)Math.Floor(content.Height / lineHeightDip));
        var countBy = Math.Max(1, page.LineNumberCountBy);

        // For continuous numbering, estimate how many lines a full printable column holds so prior
        // pages' line counts can be carried forward without re-paginating them.
        var printableHeightDip = PageLayout.PointsToDip(
            page.HeightPt - page.MarginTopPt - page.MarginBottomPt);
        var linesPerPage = Math.Max(1, (int)Math.Floor(printableHeightDip / lineHeightDip));
        var startLine = page.LineNumberMode == LineNumberMode.RestartEachPage
            ? 0
            : zeroBasedPageNumber * linesPerPage;

        // Place numbers just left of the content box (in the left margin), right-aligned to a small gutter.
        var gutterRight = LineNumberGutterPlanner.RightEdgeDip(content.Left, 0, page.LineNumberDistanceTwips);

        using var dc = visual.RenderOpen();
        for (var i = 0; i < linesThisPage; i++)
        {
            var lineNumber = startLine + i + Math.Max(1, page.LineNumberStartAt);
            if (lineNumber % countBy != 0)
                continue;

            var formatted = new FormattedText(
                lineNumber.ToString(System.Globalization.CultureInfo.CurrentCulture),
                System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                new Typeface("Calibri"),
                PageLayout.PointsToDip(9.0),
                new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0x60)),
                1.0);

            var y = content.Top + i * lineHeightDip;
            var x = Math.Max(0, gutterRight - formatted.Width);
            dc.DrawText(formatted, new Point(x, y));
        }

        return visual;
    }

    /// <summary>
    /// Draws the Simple Markup change bar for each Y-band <see cref="PrintLayout.ResolveChangeBarBands"/>
    /// assigned to this page: a vertical bar in the left margin, colour-matched to the on-screen
    /// <c>ChangeBarAdorner</c> (FreeW.App.Host/Editing/DocumentView.cs), so the printed/exported page
    /// carries the same "something changed here" cue Simple Markup shows on screen.
    /// </summary>
    private static DrawingVisual BuildChangeBars(IReadOnlyList<(double Top, double Bottom)> bands, Rect content)
    {
        var visual = new DrawingVisual();
        if (bands.Count == 0 || content.Height <= 0)
            return visual;

        // Matches ChangeBarAdorner's BarPen/BarWidth/BarX exactly, so Print Layout on screen and the
        // printed/exported page show the identical bar colour, width, and left-margin inset.
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0xC0)), 3.0);
        const double barX = 2.0;
        using var dc = visual.RenderOpen();
        foreach (var (top, bottom) in bands)
        {
            var y1 = Math.Clamp(content.Top + top, content.Top, content.Bottom);
            var y2 = Math.Clamp(content.Top + bottom, content.Top, content.Bottom);
            if (y2 <= y1)
                y2 = Math.Min(content.Bottom, y1 + 1);
            dc.DrawLine(pen, new Point(barX, y1), new Point(barX, y2));
        }
        return visual;
    }

    /// <summary>Colour of Word's All Markup "changed lines" rule.</summary>
    internal static readonly Color ChangedLineRuleColor = Color.FromRgb(0x40, 0x40, 0x40);

    /// <summary>
    /// Draws Word's All Markup "changed lines" rule for each band: a hairline halfway across the left
    /// margin beside every block that carries an inline-marked tracked change. Unlike the Simple
    /// Markup bar (<see cref="BuildChangeBars"/>) it accompanies the inline colour/underline/strike.
    /// </summary>
    private static DrawingVisual BuildChangedLineRules(
        IReadOnlyList<(double Top, double Bottom)> bands,
        Rect content,
        double marginLeftDip)
    {
        var visual = new DrawingVisual();
        if (bands.Count == 0 || content.Height <= 0 || marginLeftDip <= 2)
            return visual;

        var pen = new Pen(new SolidColorBrush(ChangedLineRuleColor), 1.0);
        var x = Math.Round(marginLeftDip / 2) + 0.5;
        using var dc = visual.RenderOpen();
        foreach (var (top, bottom) in bands)
        {
            var y1 = Math.Clamp(content.Top + top, content.Top, content.Bottom);
            var y2 = Math.Clamp(content.Top + bottom, content.Top, content.Bottom);
            if (y2 > y1)
                dc.DrawLine(pen, new Point(x, y1), new Point(x, y2));
        }
        return visual;
    }

    /// <summary>
    /// Draws every floating object in <paramref name="snapshots"/> (already filtered to one z-order
    /// layer -- behind-text or in-front-of-text -- by the caller) into a single page-space
    /// <see cref="DrawingVisual"/>. freew-textbox-flow F1: this is the printed-page counterpart of
    /// <c>DocumentView.SyncFloatingObjectsCanvas</c>, which only ever draws these onto the live editor's
    /// overlay canvas. Fidelity here is intentionally simpler than the live overlay's (a plain fill/outline
    /// and its text for a shape, the real decoded picture for an image, plain text for WordArt, and a
    /// labelled placeholder frame for a chart/SmartArt/drawing group) -- the defect being fixed is that
    /// these objects were completely and silently missing from the printed page, not a pixel-perfect
    /// match with the live editor's rendering.
    /// </summary>
    private DrawingVisual BuildFloatingObjectsVisual(IReadOnlyList<DocumentFloatingObjectSnapshot> snapshots)
    {
        var visual = new DrawingVisual();
        using var dc = visual.RenderOpen();
        foreach (var snapshot in snapshots)
            DrawFloatingObject(dc, snapshot);
        return visual;
    }

    private void DrawFloatingObject(DrawingContext dc, DocumentFloatingObjectSnapshot snapshot)
    {
        if (snapshot.BlockIndex < 0 || snapshot.BlockIndex >= model.Blocks.Count
            || model.Blocks[snapshot.BlockIndex] is not FreeW.Core.Model.Paragraph paragraph
            || snapshot.RunIndex < 0 || snapshot.RunIndex >= paragraph.Runs.Count)
            return;

        DrawFloatingRun(dc, snapshot, paragraph.Runs[snapshot.RunIndex]);
    }

    /// <summary>
    /// Draws one floating object's <paramref name="run"/> at <paramref name="snapshot"/>'s page-space rect.
    /// Shared with header/footer composition (<see cref="HeaderFooterBandRenderer"/>), whose anchored
    /// drawings belong to the slot's paragraphs rather than the body blocks.
    /// </summary>
    internal static void DrawFloatingRun(DrawingContext dc, DocumentFloatingObjectSnapshot snapshot, FreeW.Core.Model.Run run)
    {
        var rect = new Rect(
            snapshot.Rect.XDip,
            snapshot.Rect.YDip,
            Math.Max(0, snapshot.Rect.WidthDip),
            Math.Max(0, snapshot.Rect.HeightDip));
        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        var pushedTransform = snapshot.RotationAngle != 0 || snapshot.FlipH || snapshot.FlipV;
        if (pushedTransform)
        {
            var center = new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2);
            var group = new TransformGroup();
            if (snapshot.FlipH || snapshot.FlipV)
                group.Children.Add(new ScaleTransform(snapshot.FlipH ? -1 : 1, snapshot.FlipV ? -1 : 1, center.X, center.Y));
            if (snapshot.RotationAngle != 0)
                group.Children.Add(new RotateTransform(snapshot.RotationAngle, center.X, center.Y));
            dc.PushTransform(group);
        }

        try
        {
            switch (snapshot.Kind)
            {
                case DocumentFloatingObjectKind.Shape when run.Shape is { } shape:
                    DrawFloatingShape(dc, shape, rect);
                    break;
                case DocumentFloatingObjectKind.Image when run.Image is { } image:
                    DrawFloatingImage(dc, image, rect);
                    break;
                case DocumentFloatingObjectKind.WordArt when run.WordArt is { } wordArt:
                    DrawFloatingWordArt(dc, wordArt, rect);
                    break;
                default:
                    // Chart/SmartArt/drawing-group print rendering (and any Shape/Image/WordArt snapshot
                    // whose backing run data went missing) draws a labelled placeholder frame rather than
                    // nothing: full-fidelity print rendering of those kinds is a larger follow-up, but the
                    // object must never again be silently absent from the printed page.
                    DrawFloatingPlaceholder(dc, snapshot.TypeTag, rect);
                    break;
            }
        }
        finally
        {
            if (pushedTransform)
                dc.Pop();
        }
    }

    private static void DrawFloatingShape(DrawingContext dc, FreeW.Core.Model.Shape shape, Rect rect)
    {
        var fillBrush = BuildOptionalBrush(shape.FillColorHex);
        Pen? pen = null;
        var outlineBrush = BuildOptionalBrush(shape.OutlineColorHex);
        if (outlineBrush is not null)
        {
            var widthDip = PageLayout.PointsToDip(shape.OutlineWidthPt > 0 ? shape.OutlineWidthPt : 1.0);
            pen = new Pen(outlineBrush, Math.Max(0.75, widthDip));
        }

        if (shape.Kind == ShapeKind.Ellipse)
            dc.DrawEllipse(fillBrush, pen, new Point(rect.X + rect.Width / 2, rect.Y + rect.Height / 2), rect.Width / 2, rect.Height / 2);
        else
            dc.DrawRectangle(fillBrush, pen, rect);

        var text = shape.PlainText;
        if (!string.IsNullOrEmpty(text))
            DrawFittedText(dc, text, rect, 11.0, Brushes.Black, System.Windows.TextAlignment.Left);
    }

    private static void DrawFloatingImage(DrawingContext dc, InlineImage image, Rect rect)
    {
        var bytes = image.DisplayBytes;
        if (bytes.Length == 0)
        {
            DrawFloatingPlaceholder(dc, "Picture", rect);
            return;
        }

        try
        {
            using var stream = new MemoryStream(bytes);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            dc.DrawImage(frame, rect);
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException)
        {
            // WIC cannot decode every format FreeW's picture model accepts (e.g. WMF/EMF metafiles) --
            // fall back to a labelled placeholder rather than leaving the picture silently missing.
            DrawFloatingPlaceholder(dc, "Picture", rect);
        }
    }

    private static void DrawFloatingWordArt(DrawingContext dc, WordArt wordArt, Rect rect)
    {
        if (string.IsNullOrEmpty(wordArt.Text))
            return;
        DrawFittedText(dc, wordArt.Text, rect, wordArt.FontSizePt > 0 ? wordArt.FontSizePt : 36.0, Brushes.Black, System.Windows.TextAlignment.Center);
    }

    private static void DrawFloatingPlaceholder(DrawingContext dc, string label, Rect rect)
    {
        var fill = new SolidColorBrush(Color.FromArgb(24, 0, 0, 0));
        fill.Freeze();
        var pen = new Pen(Brushes.Gray, 1.0) { DashStyle = DashStyles.Dash };
        dc.DrawRectangle(fill, pen, rect);
        DrawFittedText(dc, label, rect, 9.0, Brushes.DimGray, System.Windows.TextAlignment.Center);
    }

    private static SolidColorBrush? BuildOptionalBrush(string? hex)
    {
        if (string.IsNullOrEmpty(hex))
            return null;
        var brush = new SolidColorBrush(ParseColor(hex));
        brush.Freeze();
        return brush;
    }

    /// <summary>Draws <paramref name="text"/> clipped and wrapped to fit inside <paramref name="rect"/>.</summary>
    private static void DrawFittedText(
        DrawingContext dc, string text, Rect rect, double fontSizePt, Brush brush, System.Windows.TextAlignment alignment)
    {
        const double padding = 3.0;
        if (rect.Width <= padding * 2 || rect.Height <= padding * 2)
            return;

        var formatted = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Calibri"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            PageLayout.PointsToDip(fontSizePt),
            brush,
            1.0)
        {
            MaxTextWidth = rect.Width - padding * 2,
            MaxTextHeight = rect.Height - padding * 2,
            TextAlignment = alignment,
            Trimming = TextTrimming.CharacterEllipsis
        };

        dc.PushClip(new RectangleGeometry(rect));
        dc.DrawText(formatted, new Point(rect.X + padding, rect.Y + padding));
        dc.Pop();
    }

    /// <summary>Draws the faint, 45-degree page watermark text centred on the page, behind the content.</summary>
    internal static DrawingVisual BuildWatermark(string text, Size size)
    {
        var visual = new DrawingVisual();
        var formatted = new FormattedText(
            text,
            System.Globalization.CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Calibri"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            PageLayout.PointsToDip(48.0),
            new SolidColorBrush(Color.FromArgb(0x28, 0x80, 0x80, 0x80)),
            1.0);

        var center = new Point(size.Width / 2, size.Height / 2);
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new RotateTransform(-45, center.X, center.Y));
            dc.DrawText(formatted, new Point(center.X - formatted.Width / 2, center.Y - formatted.Height / 2));
            dc.Pop();
        }
        return visual;
    }

    private static Color ParseColor(string hex)
        => WpfRgbColorAdapter.ParseDrawingMlOrDefault(hex, Colors.Black);

    private readonly Dictionary<HeaderFooter, HeaderFooterBandMetrics> _bandMetrics = [];

    // Match the single-flow PAGEREF mapping: the renderer can expand one model block
    // into several flow blocks. Unknown/unmapped blocks must not be assigned to page zero.
    internal IReadOnlyList<int>? StyleReferencePages()
    {
        if (_styleReferencePagesComputed)
            return _styleReferencePages;
        _styleReferencePagesComputed = true;
        if (inner is not DynamicDocumentPaginator paginator || inner.Source is not FlowDocument flow)
            return null;
        try
        {
            paginator.ComputePageCount();
            var blocks = flow.Blocks.ToArray();
            var rendered = PaginationEngine.MapModelBlocksToRenderedBlocks(model, blocks.Length);
            if (rendered is null)
            {
                _styleReferencePages = Enumerable.Repeat(-1, model.Blocks.Count).ToArray();
                _styleReferenceSpans = Enumerable.Repeat(new StyleReferencePageSpan(-1, -1), model.Blocks.Count).ToArray();
                return _styleReferencePages;
            }
            var count = Math.Max(1, paginator.PageCount);
            _styleReferencePages = Enumerable.Range(0, model.Blocks.Count).Select(i =>
            {
                var index = rendered[i];
                return index >= 0 && index < blocks.Length
                    ? paginator.GetPageNumber(blocks[index].ContentStart) : -1;
            }).Select(p => p >= 0 && p < count ? p : -1).ToArray();
            _styleReferenceSpans = _styleReferencePages.Select((first, i) =>
            {
                var index = rendered[i];
                var last = first;
                if (first >= 0 && index >= 0 && index < blocks.Length
                    && model.Blocks[i] is FreeW.Core.Model.Paragraph
                    && blocks[index] is System.Windows.Documents.Paragraph paragraph)
                {
                    // Probe the last text character, not the paragraph terminator, which can
                    // be laid out on the following page even when all text fits here.
                    var position = paragraph.ContentEnd;
                    while (position is not null && position.CompareTo(paragraph.ContentStart) > 0)
                    {
                        if (position.GetPointerContext(LogicalDirection.Backward) == TextPointerContext.Text)
                        {
                            var probe = position.GetPositionAtOffset(-1, LogicalDirection.Backward);
                            var pageIndex = probe is null ? -1 : paginator.GetPageNumber(probe);
                            if (pageIndex >= first && pageIndex < count)
                                last = pageIndex;
                            break;
                        }
                        position = position.GetNextContextPosition(LogicalDirection.Backward);
                    }
                }
                return new StyleReferencePageSpan(first, last);
            }).ToArray();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            // The resolver keeps the cached value when the paginator cannot supply an assignment.
        }
        return _styleReferencePages;
    }

    internal IReadOnlyList<StyleReferencePageSpan>? StyleReferenceSpans()
    {
        _ = StyleReferencePages();
        return _styleReferenceSpans;
    }

    /// <summary>
    /// Composites the header into the top of the sheet at the section's "Header from edge" distance and
    /// the footer so that its last line ends at "Footer from edge" above the bottom of the sheet. Each is
    /// laid out by <see cref="HeaderFooterBandRenderer"/> -- every paragraph, with its own alignment, tab
    /// stops, run formatting and fields -- rather than as one flattened line.
    /// </summary>
    private void AddHeaderFooterBands(
        ContainerVisual visual,
        int zeroBasedPageNumber,
        Size size,
        double marginLeft,
        double contentWidth)
    {
        // No usable content width (margins meet/exceed the page width): nothing to draw. A non-positive
        // layout width would otherwise reach WPF's text formatter and fail the whole paginator.
        if (contentWidth <= 0)
            return;

        // PAGE resolves to the logical number: the section's w:pgNumType start and number format apply
        // (as in the section-aware paginator); slot selection below stays on the physical page.
        var logicalPageNumber = Math.Max(1, page.PageNumberStartAt ?? 1) + zeroBasedPageNumber;
        var context = new HeaderFooterBandContext(
            logicalPageNumber,
            FreeW.App.Presentation.Dialogs.PageNumberFormatDialogPlanner.FormatPageNumber(logicalPageNumber, page.PageNumberFormat),
            Math.Max(1, PageCount),
            PhysicalPageIndex: zeroBasedPageNumber,
            BlockPageIndices: StyleReferencePages(),
            BlockPageSpans: StyleReferenceSpans());
        var maxHeight = HeaderFooterBandRenderer.MaxBandHeightDip(page);
        // Different-first-page and different-odd-and-even select the slot per page, as in Word; a
        // selected slot that is absent prints nothing rather than falling back to the default one.
        var slots = FreeW.App.Presentation.Ribbon.HeaderFooterPagePlanner.ResolveSlots(
            model.FinalSectionHeadersFooters,
            zeroBasedPageNumber + 1,
            page,
            FreeW.App.Presentation.Ribbon.HeaderFooterPagePlanner.UsesDifferentOddEvenPages(model));

        if (slots.Header is { IsEmpty: false } header)
        {
            var metrics = ResolveBandMetrics(header, isHeader: true, contentWidth, maxHeight, context);
            var origin = new Point(marginLeft, HeaderFooterBandRenderer.HeaderDistanceDip(page));
            if (HeaderFooterBandRenderer.Render(model, header, true, context, contentWidth, metrics, maxHeight, page, origin) is { } band)
            {
                band.Offset = new Vector(origin.X, origin.Y);
                visual.Children.Add(band);
            }
        }

        if (slots.Footer is { IsEmpty: false } footer)
        {
            var metrics = ResolveBandMetrics(footer, isHeader: false, contentWidth, maxHeight, context);
            var top = size.Height - HeaderFooterBandRenderer.FooterDistanceDip(page) - metrics.HeightDip;
            var origin = new Point(marginLeft, Math.Max(0, top));
            if (HeaderFooterBandRenderer.Render(model, footer, false, context, contentWidth, metrics, maxHeight, page, origin) is { } band)
            {
                band.Offset = new Vector(origin.X, origin.Y);
                visual.Children.Add(band);
            }
        }
    }

    private HeaderFooterBandMetrics ResolveBandMetrics(
        HeaderFooter slot, bool isHeader, double contentWidth, double maxHeight, HeaderFooterBandContext context)
    {
        if (context.BlockPageIndices is not null && slot.Paragraphs.Any(p =>
                p.Runs.Any(r => r.ComplexField?.Keyword == "STYLEREF")))
            return HeaderFooterBandRenderer.Measure(model, slot, isHeader, contentWidth, maxHeight, fieldContext: context);
        if (!_bandMetrics.TryGetValue(slot, out var metrics))
            _bandMetrics[slot] = metrics = HeaderFooterBandRenderer.Measure(model, slot, isHeader, contentWidth, maxHeight);
        return metrics;
    }
}
