using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Services;

public enum PortablePdfExportPlanStatus
{
    Ready,
    ExportPrintPlanNotReady,
    OutputKindUnavailable,
    InvalidPageGrid
}

public sealed record PortablePdfExportPageSpans(
    IReadOnlyList<uint> TitleRows,
    IReadOnlyList<uint> BodyRows,
    IReadOnlyList<uint> TitleColumns,
    IReadOnlyList<uint> BodyColumns);

public sealed record PortablePdfExportPageRequest(
    int ExportPageNumber,
    int SheetIndex,
    string SheetName,
    int SheetPageNumber,
    GridRange PrintRange,
    WorkbookExportPrintRangeSource RangeSource,
    int RowPageIndex,
    int ColumnPageIndex,
    int RowPageCount,
    int ColumnPageCount,
    PortablePdfExportPageSpans PageSpans,
    WorksheetPageOrder PageOrder,
    IReadOnlyList<WorksheetDisplayedComment>? DisplayedComments = null,
    bool IsCommentSummaryPage = false,
    IReadOnlyList<PrintCommentSummaryEntry>? CommentSummaryEntries = null)
{
    public int RowPageNumber => RowPageIndex + 1;

    public int ColumnPageNumber => ColumnPageIndex + 1;

    // Retain the sheet's unfiltered page position for printed headers and footers.
    internal (int PageIndex, int PageCount)? OriginalSheetPagination { get; init; }

    // Document order includes comment appendices and every printed worksheet.
    internal (int PageNumber, int PageCount)? OriginalDocumentPagination { get; init; }

    public IReadOnlyList<uint> TitleRows => PageSpans.TitleRows;

    public IReadOnlyList<uint> BodyRows => PageSpans.BodyRows;

    public IReadOnlyList<uint> TitleColumns => PageSpans.TitleColumns;

    public IReadOnlyList<uint> BodyColumns => PageSpans.BodyColumns;

    /// <summary>
    /// "As displayed" comment overlays (Sheet.PrintComments == AsDisplayed) anchored to cells on this
    /// grid page, in page-relative row/column index order. Empty for grid pages when the sheet's
    /// comments setting isn't AsDisplayed, and always empty for comment-summary pages (see
    /// <see cref="IsCommentSummaryPage"/>).
    /// </summary>
    public IReadOnlyList<WorksheetDisplayedComment> DisplayedComments { get; init; } =
        DisplayedComments ?? [];

    /// <summary>
    /// The paginated "at end of sheet" comment summary entries for this page when
    /// <see cref="IsCommentSummaryPage"/> is true (Sheet.PrintComments == AtEnd); empty otherwise.
    /// </summary>
    public IReadOnlyList<PrintCommentSummaryEntry> CommentSummaryEntries { get; init; } =
        CommentSummaryEntries ?? [];
}

public sealed record PortablePdfExportPlan(
    PortablePdfExportPlanStatus Status,
    string StatusText,
    WorkbookExportPrintPlan ExportPrintPlan,
    IReadOnlyList<PortablePdfExportPageRequest> PageRequests)
{
    public bool IsReady => Status == PortablePdfExportPlanStatus.Ready;

    public int TotalPageCount => PageRequests.Count;

    public string? PdfLanguage { get; init; }

    public int? RasterDpi => OutputKind == WorkbookExportPrintOutputKind.Pdf && PublishOptions is { } options
        ? ExportPlanner.ResolvePdfRasterDpi(options.Quality)
        : null;

    public bool IncludeSelectableText => PublishOptions?.BitmapTextWhenFontsMayNotBeEmbedded != true;

    public bool RequiresSkiaRasterization =>
        OutputKind == WorkbookExportPrintOutputKind.Pdf &&
        (PublishOptions?.Quality == ExportQuality.MinimumSize || !IncludeSelectableText);

    private WorkbookExportPrintOutputKind OutputKind => ExportPrintPlan.Intent.OutputKind;

    internal ExportOptions? PublishOptions { get; init; }
}

public static class PortablePdfExportPlanner
{
    public static bool TryApplyOptions(
        PortablePdfExportPlan exportPlan,
        ExportOptions options,
        out PortablePdfExportPlan effectivePlan,
        out string? error,
        ExportPlannerTextResolver? textResolver = null)
    {
        ArgumentNullException.ThrowIfNull(exportPlan);
        ArgumentNullException.ThrowIfNull(options);

        effectivePlan = exportPlan;
        var format = ExportFormatCatalog.Get(exportPlan.ExportPrintPlan.Intent.OutputKind).Format;
        if (!ExportPlanner.TryValidatePublishOptions(options, format, out error, textResolver))
            return false;

        if (!ExportPlanner.TryValidatePageRange(options.PageRange, exportPlan.TotalPageCount, out error, textResolver))
            return false;

        var publishOptions = ExportPlanner.CreateEffectiveOptionsForFormat(options, format);
        effectivePlan = ApplyPageRange(exportPlan, publishOptions.PageRange) with
        {
            PdfLanguage = format == ExportFormat.Pdf ? publishOptions.PdfLanguage : null,
            PublishOptions = publishOptions
        };
        return true;
    }

    /// <summary>Expands a print-ready document into collated or uncollated copies.</summary>
    internal static PortablePdfExportPlan ApplyPrintCopies(PortablePdfExportPlan plan, int copies, bool collate)
    {
        if (!plan.IsReady || copies <= 1 || plan.TotalPageCount == 0)
            return plan;

        if ((long)plan.TotalPageCount * copies > int.MaxValue)
            return plan with
            {
                Status = PortablePdfExportPlanStatus.InvalidPageGrid,
                StatusText = "The requested print copies exceed the supported page count.",
                PageRequests = []
            };

        return plan with { PageRequests = new PrintCopyPages(plan.PageRequests, copies, collate) };
    }

    private sealed class PrintCopyPages(
        IReadOnlyList<PortablePdfExportPageRequest> pages, int copies, bool collate)
        : IReadOnlyList<PortablePdfExportPageRequest>
    {
        public int Count => pages.Count * copies;

        public PortablePdfExportPageRequest this[int index]
        {
            get
            {
                if ((uint)index >= (uint)Count)
                    throw new ArgumentOutOfRangeException(nameof(index));
                var sourceIndex = collate ? index % pages.Count : index / copies;
                return pages[sourceIndex] with { ExportPageNumber = index + 1 };
            }
        }

        public IEnumerator<PortablePdfExportPageRequest> GetEnumerator()
        {
            for (var index = 0; index < Count; index++)
                yield return this[index];
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public static PortablePdfExportPlan ApplyPageRange(
        PortablePdfExportPlan exportPlan,
        ExportPageRange? pageRange)
    {
        ArgumentNullException.ThrowIfNull(exportPlan);
        if (pageRange is null)
            return exportPlan;

        var sheetPageCounts = exportPlan.PageRequests.CountBy(page => page.PrintRange.Start.Sheet).ToDictionary();
        var sheetPageOffsets = new Dictionary<SheetId, int>();
        var pageRequests = new List<PortablePdfExportPageRequest>();
        foreach (var page in exportPlan.PageRequests)
        {
            var sheetId = page.PrintRange.Start.Sheet;
            var sheetPageIndex = sheetPageOffsets.GetValueOrDefault(sheetId);
            sheetPageOffsets[sheetId] = sheetPageIndex + 1;

            if (page.ExportPageNumber < pageRange.FromPage || page.ExportPageNumber > pageRange.ToPage)
                continue;

            pageRequests.Add(page with
            {
                ExportPageNumber = pageRequests.Count + 1,
                OriginalSheetPagination = page.OriginalSheetPagination ?? (sheetPageIndex, sheetPageCounts[sheetId]),
                OriginalDocumentPagination = page.OriginalDocumentPagination ?? (page.ExportPageNumber, exportPlan.TotalPageCount)
            });
        }
        return exportPlan with
        {
            PageRequests = pageRequests,
            StatusText = $"Ready to export portable {exportPlan.ExportPrintPlan.Intent.OutputKind.ToString().ToUpperInvariant()}: {pageRequests.Count} {(pageRequests.Count == 1 ? "page" : "pages")} from selected page range."
        };
    }

    /// <summary>
    /// Builds the portable PDF export plan. When <paramref name="workbook"/> is supplied, each
    /// sheet's <see cref="Sheet.PrintComments"/> setting is honored the same way the WPF
    /// PrintRenderer does: "As displayed" attaches cell-anchored comment overlays to the grid pages
    /// that contain them, and "At end of sheet" appends extra comment-summary page requests after
    /// that sheet's grid pages (see <see cref="PrintCommentSummaryPlanner"/>). Without a workbook
    /// (legacy callers), comments are omitted exactly as before.
    /// </summary>
    public static PortablePdfExportPlan CreatePlan(WorkbookExportPrintPlan exportPrintPlan, Workbook? workbook = null) =>
        CreatePlan(exportPrintPlan, WorkbookExportPrintOutputKind.Pdf, workbook);

    public static PortablePdfExportPlan CreateXpsPlan(WorkbookExportPrintPlan exportPrintPlan, Workbook? workbook = null) =>
        CreatePlan(exportPrintPlan, WorkbookExportPrintOutputKind.Xps, workbook);

    private static PortablePdfExportPlan CreatePlan(
        WorkbookExportPrintPlan exportPrintPlan,
        WorkbookExportPrintOutputKind outputKind,
        Workbook? workbook)
    {
        ArgumentNullException.ThrowIfNull(exportPrintPlan);
        var formatLabel = outputKind.ToString().ToUpperInvariant();

        if (!exportPrintPlan.IsReady)
        {
            return new PortablePdfExportPlan(
                PortablePdfExportPlanStatus.ExportPrintPlanNotReady,
                $"Portable {formatLabel} export cannot start because the export print plan is not ready: {exportPrintPlan.StatusText}",
                exportPrintPlan,
                []);
        }

        if (exportPrintPlan.Intent.OutputKind != outputKind)
        {
            return new PortablePdfExportPlan(
                PortablePdfExportPlanStatus.OutputKindUnavailable,
                $"Portable {formatLabel} export only accepts {formatLabel} export print plans.",
                exportPrintPlan,
                []);
        }

        if (!HasValidPageGrid(exportPrintPlan))
        {
            return new PortablePdfExportPlan(
                PortablePdfExportPlanStatus.InvalidPageGrid,
                $"Portable {formatLabel} export requires positive row and column page counts for every planned sheet.",
                exportPrintPlan,
                []);
        }

        var pageRequests = BuildPageRequests(exportPrintPlan.SheetPlans, workbook);
        return new PortablePdfExportPlan(
            PortablePdfExportPlanStatus.Ready,
            $"Ready to export portable {formatLabel}: {pageRequests.Count} {Pluralize(pageRequests.Count, "page")} across {exportPrintPlan.SheetPlans.Count} {Pluralize(exportPrintPlan.SheetPlans.Count, "sheet")}.",
            exportPrintPlan,
            pageRequests);
    }

    private static bool HasValidPageGrid(WorkbookExportPrintPlan exportPrintPlan)
    {
        if (exportPrintPlan.SheetPlans.Count == 0)
            return false;

        foreach (var sheetPlan in exportPrintPlan.SheetPlans)
        {
            if (sheetPlan.RowPageCount <= 0 ||
                sheetPlan.ColumnPageCount <= 0 ||
                sheetPlan.RowPagePlans.Count != sheetPlan.RowPageCount ||
                sheetPlan.ColumnPagePlans.Count != sheetPlan.ColumnPageCount ||
                sheetPlan.PageCount != (long)sheetPlan.RowPageCount * sheetPlan.ColumnPageCount)
            {
                return false;
            }
        }

        return true;
    }

    private static IReadOnlyList<PortablePdfExportPageRequest> BuildPageRequests(
        IReadOnlyList<WorkbookSheetExportPrintPlanSummary> sheetPlans,
        Workbook? workbook)
    {
        var pageRequests = new List<PortablePdfExportPageRequest>();
        var firstAreaIndex = 0;
        for (var sheetIndex = 0; sheetIndex < sheetPlans.Count; sheetIndex++)
        {
            var sheetPlan = sheetPlans[sheetIndex];

            // The plan's flattened sheetIndex is the print AREA's position within the export, not
            // the sheet's own index in the workbook (a sheet can contribute more than one print
            // area) -- resolve the actual Sheet by the SheetId the print range belongs to instead
            // (matches WorkbookPdfContentBuilder's N45/N46 resolution).
            var sheet = workbook?.GetSheet(sheetPlan.PrintRange.Start.Sheet);

            AddAreaPageRequests(sheetPlan, sheetIndex, sheet, pageRequests);

            // A sheet can contribute more than one consecutive sheetPlan entry here (one per
            // configured print area, all adjacent because ResolveVisibleWorkbookRanges/
            // ResolveSheetPrintRanges emit every area for a sheet together before moving to the
            // next sheet). Excel prints the "at end of sheet" comment appendix exactly ONCE per
            // sheet, after all of that sheet's printed pages -- never once per print area -- so
            // only emit it when this is the LAST area belonging to the current sheet. This mirrors
            // PrintRenderer.RenderWorksheet (WPF), which builds commentSummaryPages once from the
            // combined multi-area WorksheetPrintRenderPlan and appends them once after every area's
            // grid pages instead of interleaving a copy after each area.
            var isLastAreaForSheet = sheetIndex == sheetPlans.Count - 1 ||
                sheetPlans[sheetIndex + 1].PrintRange.Start.Sheet != sheetPlan.PrintRange.Start.Sheet;
            if (!isLastAreaForSheet)
                continue;

            if (sheet is { PrintComments: WorksheetPrintComments.AtEnd })
                AddCommentSummaryPageRequests(sheetPlans, firstAreaIndex, sheetIndex, sheet, pageRequests);

            firstAreaIndex = sheetIndex + 1;
        }

        // Preserve the original pagination for every page, including comment appendices.
        // Header/footer rendering can then resolve &P and &N in constant time per page.
        var sheetPageCounts = pageRequests.CountBy(page => page.PrintRange.Start.Sheet).ToDictionary();
        var sheetPageOffsets = new Dictionary<SheetId, int>();
        for (var index = 0; index < pageRequests.Count; index++)
        {
            var page = pageRequests[index];
            var sheetId = page.PrintRange.Start.Sheet;
            var sheetPageIndex = sheetPageOffsets.GetValueOrDefault(sheetId);
            sheetPageOffsets[sheetId] = sheetPageIndex + 1;
            pageRequests[index] = page with
            {
                OriginalSheetPagination = (sheetPageIndex, sheetPageCounts[sheetId]),
                OriginalDocumentPagination = (page.ExportPageNumber, pageRequests.Count)
            };
        }

        return pageRequests;
    }

    private static void AddAreaPageRequests(
        WorkbookSheetExportPrintPlanSummary sheetPlan,
        int sheetIndex,
        Sheet? sheet,
        List<PortablePdfExportPageRequest> pageRequests)
    {
        foreach (var page in PrintPageGridPlanner.Build(
                     sheetPlan.RowPagePlans,
                     sheetPlan.ColumnPagePlans,
                     sheetPlan.PageOrder))
            AddPageRequest(sheetPlan, sheetIndex, sheet, page, pageRequests);
    }

    private static void AddPageRequest(
        WorkbookSheetExportPrintPlanSummary sheetPlan,
        int sheetIndex,
        Sheet? sheet,
        PrintPageGridEntry page,
        List<PortablePdfExportPageRequest> pageRequests)
    {
        var displayedComments = sheet is not null && sheet.ShownComments.Count > 0
            ? PrintDisplayedCommentPlanner.GetOverlays(
                sheet,
                CombineSpan(page.RowPlan.TitleRows, page.RowPlan.BodyRows),
                CombineSpan(page.ColumnPlan.TitleColumns, page.ColumnPlan.BodyColumns))
            : [];

        pageRequests.Add(new PortablePdfExportPageRequest(
            pageRequests.Count + 1,
            sheetIndex,
            sheetPlan.SheetName,
            page.SheetPageNumber,
            sheetPlan.PrintRange,
            sheetPlan.RangeSource,
            page.RowPageIndex,
            page.ColumnPageIndex,
            sheetPlan.RowPageCount,
            sheetPlan.ColumnPageCount,
            new PortablePdfExportPageSpans(
                page.RowPlan.TitleRows.ToArray(),
                page.RowPlan.BodyRows.ToArray(),
                page.ColumnPlan.TitleColumns.ToArray(),
                page.ColumnPlan.BodyColumns.ToArray()),
            sheetPlan.PageOrder,
            DisplayedComments: displayedComments));
    }

    private static void AddCommentSummaryPageRequests(
        IReadOnlyList<WorkbookSheetExportPrintPlanSummary> sheetPlans,
        int firstAreaIndex,
        int lastAreaIndex,
        Sheet sheet,
        List<PortablePdfExportPageRequest> pageRequests)
    {
        var areas = sheetPlans.Skip(firstAreaIndex).Take(lastAreaIndex - firstAreaIndex + 1).ToArray();
        var printedComments = PrintCommentSummaryPlanner.FilterToPrintedCells(
            sheet,
            areas.Select(area => (
                area.RowPagePlans.SelectMany(page => CombineSpan(page.TitleRows, page.BodyRows)),
                area.ColumnPagePlans.SelectMany(page => CombineSpan(page.TitleColumns, page.BodyColumns)))));
        var metrics = WorksheetPrintRenderPlanner.BuildMetrics(sheet);
        var summaryPages = PrintCommentSummaryPlanner.BuildPages(
            printedComments.Comments,
            printedComments.ThreadedComments,
            metrics.PageHeight,
            metrics.MarginTop,
            metrics.PageWidth,
            metrics.MarginLeft);

        var sheetPlan = sheetPlans[lastAreaIndex];
        var gridPageCount = areas.Sum(area => area.PageCount);
        var emptySpans = new PortablePdfExportPageSpans([], [], [], []);
        foreach (var summaryPage in summaryPages)
        {
            pageRequests.Add(new PortablePdfExportPageRequest(
                pageRequests.Count + 1,
                lastAreaIndex,
                sheetPlan.SheetName,
                gridPageCount + summaryPage.PageIndex + 1,
                sheetPlan.PrintRange,
                sheetPlan.RangeSource,
                sheetPlan.RowPageCount,
                sheetPlan.ColumnPageCount,
                sheetPlan.RowPageCount,
                sheetPlan.ColumnPageCount,
                emptySpans,
                sheetPlan.PageOrder,
                IsCommentSummaryPage: true,
                CommentSummaryEntries: summaryPage.Entries));
        }
    }

    private static IReadOnlyList<uint> CombineSpan(IReadOnlyList<uint> title, IReadOnlyList<uint> body)
    {
        if (title.Count == 0)
            return body;
        if (body.Count == 0)
            return title;

        var combined = new List<uint>(title.Count + body.Count);
        combined.AddRange(title);
        combined.AddRange(body);
        return combined;
    }

    private static string Pluralize(int count, string singular) =>
        count == 1 ? singular : $"{singular}s";
}
