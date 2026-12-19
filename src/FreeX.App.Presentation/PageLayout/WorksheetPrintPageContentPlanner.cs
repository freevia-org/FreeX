using FreeX.App.Presentation;
using FreeX.App.Presentation.Comments;
using FreeX.App.Presentation.Rendering;
using FreeX.App.Presentation.Text;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.PageLayout;

/// <summary>
/// Explicit host capabilities for worksheet print materialization. Geometry and content policy stay
/// shared; native hosts opt into the richer materializers they already support.
/// </summary>
public sealed record WorksheetPrintMaterializationProfile(
    bool BakeScaleIntoGeometry,
    bool RenderHeaderFooterPictures,
    bool RenderDisplayedComments,
    bool RenderPrintableLinks,
    bool PreserveNativeCellFidelity,
    bool PreserveNativeChartFidelity,
    double HeaderFooterBaseLineHeight,
    bool SizeHeaderFooterBandsToContent)
{
    public static WorksheetPrintMaterializationProfile WpfNative { get; } = new(
        BakeScaleIntoGeometry: false,
        RenderHeaderFooterPictures: true,
        RenderDisplayedComments: true,
        RenderPrintableLinks: true,
        PreserveNativeCellFidelity: true,
        PreserveNativeChartFidelity: true,
        HeaderFooterBaseLineHeight: 18.0,
        SizeHeaderFooterBandsToContent: true);

    // R168-presentation-preview-headerfooter-picture-1: the two header/footer flags used to be false
    // here because the portable render model dropped header/footer pictures entirely and the preview
    // canvas had no image primitive to paint one with. Both are now true: the model resolves each
    // section's picture through the same shared geometry planner the export paths use, and the
    // preview paints it as a real image -- so a sheet's header/footer picture appears in the preview
    // on the platforms where this is the only preview, sized against the same grown band the printed
    // and exported page will use. Leaving them false would also have left this profile's own band
    // geometry disagreeing with the very layout it wraps.
    public static WorksheetPrintMaterializationProfile AvaloniaPreview { get; } = new(
        BakeScaleIntoGeometry: true,
        RenderHeaderFooterPictures: true,
        RenderDisplayedComments: true,
        RenderPrintableLinks: false,
        PreserveNativeCellFidelity: false,
        PreserveNativeChartFidelity: false,
        HeaderFooterBaseLineHeight: 16.0,
        SizeHeaderFooterBandsToContent: true);
}

public sealed record WorksheetPrintTransformPlan(
    double ScaleRatio,
    double HeaderFooterFontScale,
    LayoutPoint Anchor,
    bool ApplyNativeTransform,
    LayoutRect PageClip);

public sealed record WorksheetPrintCellLayerPlan(
    PrintGridMeasurement Measurement,
    IReadOnlyList<uint> Rows,
    IReadOnlyList<uint> Columns,
    IReadOnlyList<uint> BodyRows,
    IReadOnlyList<uint> BodyColumns,
    LayoutRect ContentBounds,
    LayoutRect GridBounds,
    bool PrintGridlines,
    bool PrintHeadings,
    bool BlackAndWhite,
    WorksheetPrintErrorValue PrintErrorValue,
    IReadOnlyList<PageCellBlock> PortableCells);

public sealed record WorksheetPrintHeaderFooterVariant(
    WorksheetHeaderFooter Header,
    WorksheetHeaderFooter Footer,
    WorksheetHeaderFooterPictureSet HeaderPictures,
    WorksheetHeaderFooterPictureSet FooterPictures);

public sealed record WorksheetPrintHeaderFooterBandGeometry(
    LayoutRect Left,
    LayoutRect Center,
    LayoutRect Right,
    double TextLineHeight);

public sealed record WorksheetPrintHeaderFooterPlan(
    WorksheetHeaderFooter Header,
    WorksheetHeaderFooter Footer,
    WorksheetHeaderFooterPictureSet HeaderPictures,
    WorksheetHeaderFooterPictureSet FooterPictures,
    bool AlignWithMargins,
    WorksheetPrintHeaderFooterBandGeometry HeaderBand,
    WorksheetPrintHeaderFooterBandGeometry FooterBand,
    IReadOnlyList<PageHeaderFooterRun> HeaderRuns,
    IReadOnlyList<PageHeaderFooterRun> FooterRuns);

public sealed record WorksheetPrintDrawingLayerPlan(
    bool RenderCharts,
    IReadOnlyList<PageChartBlock> PortableCharts,
    IReadOnlyList<PagePictureBlock> Pictures,
    IReadOnlyList<PageTextBoxBlock> TextBoxes)
{
    public IReadOnlyList<PageShapeBlock> Shapes { get; init; } = [];
    public IReadOnlyList<PageOleObjectBlock> OleObjects { get; init; } = [];
}

public sealed record WorksheetPrintCommentLayerPlan(
    bool RenderDisplayedComments,
    IReadOnlyDictionary<CellAddress, string> DisplayedCommentText,
    IReadOnlyList<PageDisplayedCommentBlock> DisplayedComments)
{
    internal IReadOnlyList<PrintPreviewPaintInstruction> PreviewInstructions { get; init; } = [];
}

public sealed record WorksheetPrintHyperlinkPlan(
    string Target,
    HyperlinkTargetKind TargetKind,
    CellAddress SourceAddress,
    CellAddress? TargetAddress);

/// <summary>
/// Complete UI-free policy for one worksheet page. Hosts materialize this plan with WPF or Avalonia
/// primitives and do not repeat page setup, variant, drawing, comment, link, clip, or transform rules.
/// </summary>
public sealed record WorksheetPrintPageContentPlan(
    WorksheetPrintMaterializationProfile Profile,
    WorksheetPrintPagePlan Page,
    WorksheetPrintRenderMetrics Metrics,
    PageContentLayout PortableLayout,
    WorksheetPrintTransformPlan Transform,
    WorksheetPrintCellLayerPlan Cells,
    WorksheetPrintHeaderFooterPlan HeaderFooter,
    WorksheetPrintDrawingLayerPlan Drawings,
    WorksheetPrintCommentLayerPlan Comments,
    IReadOnlyDictionary<(uint Row, uint Col), WorksheetPrintHyperlinkPlan> Hyperlinks,
    IReadOnlyDictionary<(uint Row, uint Col), CellAddress> CellDestinations,
    int DisplayedPageNumber,
    int TotalPageCount);

public static class WorksheetPrintPageContentPlanner
{
    public static WorksheetPrintPageContentPlan? Build(
        Workbook workbook,
        Sheet sheet,
        WorksheetPrintRenderPlan renderPlan,
        WorksheetPrintPagePlan page,
        ITextMeasurer textMeasurer,
        WorksheetPrintMaterializationProfile profile,
        DateTime? now = null,
        string workbookDirectory = "",
        int pageNumberOffset = 0,
        int? totalPageCountOverride = null)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(renderPlan);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(textMeasurer);
        ArgumentNullException.ThrowIfNull(profile);

        if (page.AreaIndex < 0 || page.AreaIndex >= renderPlan.AreaPlans.Count)
            return null;

        var area = renderPlan.AreaPlans[page.AreaIndex];
        var pagination = new PagePaginationResult(
            PagePaginationPlanner.BuildSegments(area.Pagination.RowPlans),
            PagePaginationPlanner.BuildSegments(area.Pagination.ColumnPlans),
            area.Pagination.EffectiveScalePercent);
        var displayedPageNumber = page.PageNumber + pageNumberOffset;
        var totalPages = totalPageCountOverride ?? renderPlan.GridPageCount;
        var layout = PageContentRenderModelBuilder.Build(
            workbook,
            sheet,
            pagination,
            page.AreaPageIndex,
            textMeasurer,
            now,
            workbookDirectory,
            displayedPageNumber,
            totalPages);
        if (layout is null)
            return null;

        var metrics = renderPlan.Metrics;
        var bodyTop = PageGeometryRules.ResolveBodyEdge(metrics.MarginTop, metrics.HeaderMargin);
        var bodyBottom = PageGeometryRules.ResolveBodyEdge(metrics.MarginBottom, metrics.FooterMargin);
        var bodyHeight = Math.Max(0, metrics.PageHeight - bodyTop - bodyBottom);
        var measurement = PrintLayoutPlanner.MeasurePrintableGrid(
            metrics.PrintableWidth,
            profile.BakeScaleIntoGeometry ? bodyHeight : metrics.PrintableHeight,
            page.Rows,
            page.Columns,
            sheet.RowHeights,
            BuildColumnWidthsPixels(sheet),
            sheet.PrintHeadings);

        var printedWidth = measurement.HeaderWidth + measurement.TotalColumnWidth(page.Columns.Count);
        var printedHeight = measurement.HeaderHeight + measurement.TotalRowHeight(page.Rows.Count);
        var scaleRatio = ResolveScaleRatio(
            area.Pagination.EffectiveScalePercent,
            printedWidth,
            printedHeight,
            metrics.PrintableWidth,
            profile.BakeScaleIntoGeometry ? bodyHeight : metrics.PrintableHeight);
        if (profile.BakeScaleIntoGeometry)
            measurement = ScaleMeasurement(measurement, scaleRatio);

        var materializedWidth = measurement.HeaderWidth + measurement.TotalColumnWidth(page.Columns.Count);
        var materializedHeight = measurement.HeaderHeight + measurement.TotalRowHeight(page.Rows.Count);
        var centeringWidth = profile.BakeScaleIntoGeometry ? materializedWidth : materializedWidth * scaleRatio;
        var centeringHeight = profile.BakeScaleIntoGeometry ? materializedHeight : materializedHeight * scaleRatio;
        var availableHeight = profile.BakeScaleIntoGeometry ? bodyHeight : metrics.PrintableHeight;
        var xOffset = sheet.CenterHorizontallyOnPage
            ? Math.Max(0, (metrics.PrintableWidth - centeringWidth) / 2)
            : 0;
        var yOffset = sheet.CenterVerticallyOnPage
            ? Math.Max(0, (availableHeight - centeringHeight) / 2)
            : 0;
        var contentLeft = metrics.MarginLeft + xOffset;
        var contentTop = bodyTop + yOffset;
        var gridLeft = contentLeft + measurement.HeaderWidth * (profile.BakeScaleIntoGeometry ? 1 : scaleRatio);
        var gridTop = contentTop + measurement.HeaderHeight * (profile.BakeScaleIntoGeometry ? 1 : scaleRatio);
        var gridBounds = new LayoutRect(
            gridLeft,
            gridTop,
            measurement.TotalColumnWidth(page.Columns.Count),
            measurement.TotalRowHeight(page.Rows.Count));
        var contentBounds = new LayoutRect(
            contentLeft,
            contentTop,
            materializedWidth,
            materializedHeight);

        // Workbook preview can override the sheet-local number with the displayed job number.
        // Use the same variant as the portable text layout and PDF export for bands and pictures.
        var headerFooter = ResolveHeaderFooterVariant(sheet, displayedPageNumber);
        var headerFooterFontScale = PageGeometryRules.ResolveHeaderFooterFontScale(
            sheet.HeaderFooterScaleWithDocument,
            scaleRatio);
        var headerPictures = profile.RenderHeaderFooterPictures
            ? headerFooter.HeaderPictures
            : WorksheetHeaderFooterPictureSet.Empty;
        var footerPictures = profile.RenderHeaderFooterPictures
            ? headerFooter.FooterPictures
            : WorksheetHeaderFooterPictureSet.Empty;
        var headerBand = WorksheetPrintHeaderFooterGeometryPlanner.BuildBand(
            headerFooter.Header,
            headerPictures,
            metrics.PageWidth,
            metrics.PageHeight,
            metrics.MarginLeft,
            metrics.MarginRight,
            metrics.MarginBottom,
            metrics.HeaderMargin,
            sheet.HeaderFooterAlignWithMargins,
            isFooter: false,
            draftQuality: sheet.PrintDraftQuality,
            fontScale: headerFooterFontScale,
            baseLineHeight: profile.HeaderFooterBaseLineHeight,
            sizeToContent: profile.SizeHeaderFooterBandsToContent);
        var footerBand = WorksheetPrintHeaderFooterGeometryPlanner.BuildBand(
            headerFooter.Footer,
            footerPictures,
            metrics.PageWidth,
            metrics.PageHeight,
            metrics.MarginLeft,
            metrics.MarginRight,
            metrics.MarginBottom,
            metrics.FooterMargin,
            sheet.HeaderFooterAlignWithMargins,
            isFooter: true,
            draftQuality: sheet.PrintDraftQuality,
            fontScale: headerFooterFontScale,
            baseLineHeight: profile.HeaderFooterBaseLineHeight,
            sizeToContent: profile.SizeHeaderFooterBandsToContent);
        var commentScale = profile.BakeScaleIntoGeometry ? scaleRatio : 1;
        // WPF lays out comments before scaling the worksheet at its content origin. Give the
        // preview's baked geometry the same scaled page bounds for clamping comment boxes.
        var commentPageBounds = new LayoutRect(
            contentLeft * (1 - commentScale),
            contentTop * (1 - commentScale),
            metrics.PageWidth * commentScale,
            metrics.PageHeight * commentScale);
        var displayedComments = profile.RenderDisplayedComments
            ? BuildDisplayedComments(sheet, page, measurement, gridLeft, gridTop, commentPageBounds, textMeasurer, commentScale)
            : [];
        layout = layout with { Comments = displayedComments };

        var pictures = profile.BakeScaleIntoGeometry
            ? layout.Pictures
            : sheet.PrintDraftQuality
                ? []
                : PagePictureLayoutPlanner.Build(
                    sheet.Pictures,
                    page.Rows,
                    page.Columns,
                    gridLeft,
                    gridTop,
                    measurement)
                    .Concat(PageOlePreviewLayoutPlanner.Build(sheet, page.Rows, page.Columns, gridLeft, gridTop,
                        measurement, 1, page.RowPlan.BodyRows, page.ColumnPlan.BodyColumns)).ToArray();
        var textBoxes = profile.BakeScaleIntoGeometry
            ? layout.TextBoxes
            : PageTextBoxLayoutPlanner.Build(
                sheet.TextBoxes,
                workbook.Theme,
                page.Rows,
                page.Columns,
                gridLeft,
                gridTop,
                measurement,
                sheet: sheet,
                bodyRows: page.RowPlan.BodyRows,
                bodyColumns: page.ColumnPlan.BodyColumns);

        return new WorksheetPrintPageContentPlan(
            profile,
            page,
            metrics,
            layout,
            new WorksheetPrintTransformPlan(
                scaleRatio,
                headerFooterFontScale,
                new LayoutPoint(contentLeft, contentTop),
                ApplyNativeTransform: !profile.BakeScaleIntoGeometry && scaleRatio != 1.0,
                PageClip: new LayoutRect(0, 0, metrics.PageWidth, metrics.PageHeight)),
            new WorksheetPrintCellLayerPlan(
                measurement,
                page.Rows,
                page.Columns,
                page.RowPlan.BodyRows,
                page.ColumnPlan.BodyColumns,
                contentBounds,
                gridBounds,
                sheet.PrintGridlines,
                sheet.PrintHeadings,
                sheet.PrintBlackAndWhite,
                sheet.PrintErrorValue,
                layout.Cells),
            new WorksheetPrintHeaderFooterPlan(
                headerFooter.Header,
                headerFooter.Footer,
                headerPictures,
                footerPictures,
                sheet.HeaderFooterAlignWithMargins,
                headerBand,
                footerBand,
                layout.HeaderRuns,
                layout.FooterRuns),
            new WorksheetPrintDrawingLayerPlan(
                RenderCharts: !sheet.PrintDraftQuality,
                PortableCharts: layout.Charts,
                Pictures: pictures,
                TextBoxes: textBoxes)
            {
                OleObjects = sheet.PrintDraftQuality ? [] : profile.BakeScaleIntoGeometry ? layout.OleObjects :
                    PageOleObjectLayoutPlanner.Build(sheet.OleObjects, sheet, page.Rows, page.Columns,
                        gridLeft, gridTop, measurement, bodyRows: page.RowPlan.BodyRows,
                        bodyColumns: page.ColumnPlan.BodyColumns),
                Shapes = sheet.PrintDraftQuality ? [] : profile.BakeScaleIntoGeometry ? layout.Shapes : PageShapeLayoutPlanner.Build(
                    sheet.DrawingShapes, sheet, workbook.Theme, page.Rows, page.Columns, gridLeft, gridTop, measurement,
                    bodyRows: page.RowPlan.BodyRows, bodyColumns: page.ColumnPlan.BodyColumns)
            },
            new WorksheetPrintCommentLayerPlan(
                displayedComments.Count > 0,
                ResolveDisplayedCommentText(sheet),
                displayedComments)
            {
                PreviewInstructions = profile.BakeScaleIntoGeometry
                    ? displayedComments.SelectMany(comment => PrintDisplayedCommentPlanner.BuildInstructions(
                        comment, sheet.PrintBlackAndWhite, textMeasurer, commentScale)).ToArray()
                    : [],
            },
            profile.RenderPrintableLinks
                ? WorksheetPrintHyperlinkPlanner.BuildPrintableHyperlinks(workbook, sheet)
                : new Dictionary<(uint Row, uint Col), WorksheetPrintHyperlinkPlan>(),
            profile.RenderPrintableLinks
                ? WorksheetPrintHyperlinkPlanner.BuildPrintableCellDestinations(workbook, sheet)
                : new Dictionary<(uint Row, uint Col), CellAddress>(),
            displayedPageNumber,
            totalPages);
    }

    public static int ComputeTotalPageCount(Sheet sheet, WorksheetPrintRenderPlan renderPlan)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        ArgumentNullException.ThrowIfNull(renderPlan);
        if (sheet.PrintComments != WorksheetPrintComments.AtEnd)
            return renderPlan.GridPageCount;

        var printed = PrintCommentSummaryPlanner.FilterToPrintedCells(sheet, renderPlan);
        return renderPlan.GridPageCount + PrintCommentSummaryPlanner.BuildPages(
            printed.Comments,
            printed.ThreadedComments,
            renderPlan.Metrics.PageHeight,
            renderPlan.Metrics.MarginTop,
            renderPlan.Metrics.PageWidth,
            renderPlan.Metrics.MarginLeft).Count;
    }

    public static IReadOnlyList<PrintCommentSummaryPagePlan> BuildCommentSummaryPages(
        Sheet sheet,
        WorksheetPrintRenderPlan renderPlan)
    {
        if (sheet.PrintComments != WorksheetPrintComments.AtEnd)
            return [];

        var printed = PrintCommentSummaryPlanner.FilterToPrintedCells(sheet, renderPlan);
        return PrintCommentSummaryPlanner.BuildPages(
            printed.Comments,
            printed.ThreadedComments,
            renderPlan.Metrics.PageHeight,
            renderPlan.Metrics.MarginTop,
            renderPlan.Metrics.PageWidth,
            renderPlan.Metrics.MarginLeft);
    }

    public static double ResolveScaleRatio(
        double effectiveScalePercent,
        double printedWidth,
        double printedHeight,
        double printableWidth,
        double printableHeight)
    {
        var scaleRatio = double.IsFinite(effectiveScalePercent) && effectiveScalePercent > 0
            ? Math.Max(0.001, effectiveScalePercent / 100.0)
            : 1.0;
        // An explicit scale above 100% is authored enlargement. Pagination already uses that
        // percentage to reduce the page capacity; shrinking it back to the printable bounds here
        // would silently turn Adjust-to-200% into 100% for a default-width single-column page.
        if (scaleRatio > 1.0)
            return scaleRatio;

        var scaledWidth = printedWidth * scaleRatio;
        var scaledHeight = printedHeight * scaleRatio;
        var widthFitScale = scaledWidth > printableWidth && scaledWidth > 0
            ? printableWidth / scaledWidth
            : 1.0;
        var heightFitScale = scaledHeight > printableHeight && scaledHeight > 0
            ? printableHeight / scaledHeight
            : 1.0;
        scaleRatio *= PageGeometryRules.ResolveUniformScale(widthFitScale, heightFitScale);
        return double.IsFinite(scaleRatio) && scaleRatio > 0 ? scaleRatio : 1.0;
    }

    public static PrintGridMeasurement ScaleMeasurement(PrintGridMeasurement measurement, double scaleRatio)
    {
        if (scaleRatio == 1.0)
            return measurement;

        return measurement with
        {
            HeaderWidth = measurement.HeaderWidth * scaleRatio,
            HeaderHeight = measurement.HeaderHeight * scaleRatio,
            ColumnWidth = measurement.ColumnWidth * scaleRatio,
            RowHeight = measurement.RowHeight * scaleRatio,
            ColumnOffsets = measurement.ColumnOffsets?.Select(offset => offset * scaleRatio).ToArray(),
            RowOffsets = measurement.RowOffsets?.Select(offset => offset * scaleRatio).ToArray(),
        };
    }

    public static IReadOnlyDictionary<uint, double> BuildColumnWidthsPixels(Sheet sheet)
    {
        var pixels = new Dictionary<uint, double>(sheet.ColumnWidths.Count);
        foreach (var (column, width) in sheet.ColumnWidths)
            pixels[column] = ColumnWidthPixelMapper.ColumnWidthToPixels(width);
        return pixels;
    }

    public static WorksheetPrintHeaderFooterVariant ResolveHeaderFooterVariant(Sheet sheet, int pageNumber)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        if (sheet.DifferentFirstPageHeaderFooter && pageNumber == (sheet.FirstPageNumber ?? 1))
        {
            return new WorksheetPrintHeaderFooterVariant(
                sheet.FirstPageHeader,
                sheet.FirstPageFooter,
                sheet.FirstPageHeaderPictures,
                sheet.FirstPageFooterPictures);
        }

        if (sheet.DifferentOddEvenHeaderFooter && pageNumber % 2 == 0)
        {
            return new WorksheetPrintHeaderFooterVariant(
                sheet.EvenPageHeader,
                sheet.EvenPageFooter,
                sheet.EvenPageHeaderPictures,
                sheet.EvenPageFooterPictures);
        }

        return new WorksheetPrintHeaderFooterVariant(
            sheet.PageHeader,
            sheet.PageFooter,
            sheet.PageHeaderPictures,
            sheet.PageFooterPictures);
    }

    private static IReadOnlyDictionary<CellAddress, string> ResolveDisplayedCommentText(Sheet sheet)
    {
        if (sheet.ThreadedComments.Count == 0)
            return sheet.Comments;

        var result = new Dictionary<CellAddress, string>(sheet.Comments);
        foreach (var (address, comment) in sheet.ThreadedComments)
            result[address] = CommentNavigationPlanner.FormatThreadedComment(comment);
        return result;
    }

    private static IReadOnlyList<PageDisplayedCommentBlock> BuildDisplayedComments(
        Sheet sheet,
        WorksheetPrintPagePlan page,
        PrintGridMeasurement measurement,
        double gridLeft,
        double gridTop,
        LayoutRect pageBounds,
        ITextMeasurer textMeasurer,
        double scale)
    {
        var overlays = PrintDisplayedCommentPlanner.GetOverlays(sheet, page.Rows, page.Columns);
        var result = new List<PageDisplayedCommentBlock>(overlays.Count);
        foreach (var overlay in overlays)
        {
            var cellBounds = new LayoutRect(
                gridLeft + measurement.ColumnOffset(overlay.ColumnIndex),
                gridTop + measurement.RowOffset(overlay.RowIndex),
                measurement.ColumnWidthAt(overlay.ColumnIndex),
                measurement.RowHeightAt(overlay.RowIndex));
            result.Add(PrintDisplayedCommentPlanner.BuildBlock(overlay, cellBounds, pageBounds, textMeasurer, scale));
        }

        return result;
    }
}

public static class WorksheetPrintHeaderFooterGeometryPlanner
{
    private const double UnalignedMargin = 0.3 * 96.0;

    public static WorksheetPrintHeaderFooterBandGeometry BuildBand(
        WorksheetHeaderFooter value,
        WorksheetHeaderFooterPictureSet pictures,
        double pageWidth,
        double pageHeight,
        double marginLeft,
        double marginRight,
        double marginBottom,
        double bandMargin,
        bool alignWithMargins,
        bool isFooter,
        bool draftQuality,
        double fontScale,
        double baseLineHeight,
        bool sizeToContent)
    {
        var lineHeight = ResolveLineHeight(
            value,
            pictures,
            draftQuality,
            fontScale,
            baseLineHeight,
            sizeToContent,
            pageHeight);
        // R168-presentation-headerfooter-footer-band-page-1: the footer takes the LOWER of its two
        // anchors so it never overlaps the grid's own bottom edge -- but that anchor sits only one
        // bottom margin above the page's edge, so a band grown to fit a picture (up to the 25% cap
        // ResolveLineHeight applies) started there and ran straight off the bottom of the paper,
        // taking its picture with it. Hold the band on the page, which for an oversized band means
        // sitting flush against the bottom edge and overlapping the grid upward -- the mirror image
        // of the header branch below, which has always been pinned 4 units inside the top edge and
        // overlaps the grid downward. An ordinary text-sized footer band is nowhere near the edge, so
        // this clamp never moves it.
        var y = isFooter
            ? Math.Min(
                Math.Max(
                    Math.Max(4, pageHeight - bandMargin - lineHeight),
                    pageHeight - PageGeometryRules.ResolveBodyEdge(marginBottom, bandMargin)),
                Math.Max(0, pageHeight - lineHeight))
            : Math.Max(4, bandMargin - lineHeight);
        var leftInset = alignWithMargins ? marginLeft : UnalignedMargin;
        var rightInset = alignWithMargins ? marginRight : UnalignedMargin;
        return ResolveSectionBounds(
            pageWidth,
            leftInset,
            rightInset,
            y,
            lineHeight,
            baseLineHeight * fontScale);
    }

    public static WorksheetPrintHeaderFooterBandGeometry ResolveSectionBounds(
        double pageWidth,
        double leftInset,
        double rightInset,
        double y,
        double lineHeight,
        double textLineHeight)
    {
        var availableWidth = Math.Max(1, pageWidth - leftInset - rightInset);
        var sectionWidth = Math.Max(1, availableWidth / 3);
        return new WorksheetPrintHeaderFooterBandGeometry(
            new LayoutRect(leftInset, y, sectionWidth, lineHeight),
            new LayoutRect(leftInset + sectionWidth, y, sectionWidth, lineHeight),
            new LayoutRect(pageWidth - rightInset - sectionWidth, y, sectionWidth, lineHeight),
            textLineHeight);
    }

    /// <summary>
    /// Resolves the header/footer band's line height. <paramref name="pageHeight"/> (added
    /// R168-shared-headerfooter-band-cap-1) supplies the page context this method needs to apply the
    /// shared band cap; it defaults to <see cref="double.PositiveInfinity"/> -- i.e. uncapped -- for
    /// callers that only want the content-derived height and have no page geometry to hand
    /// (<c>PrintRenderer.CalculateHeaderFooterLineHeight</c>). <see cref="BuildBand"/>, which does
    /// have the page height, passes it so the band stays bounded exactly as its own inline
    /// <c>Math.Min</c> used to bound it.
    /// </summary>
    public static double ResolveLineHeight(
        WorksheetHeaderFooter value,
        WorksheetHeaderFooterPictureSet pictures,
        bool draftQuality,
        double fontScale,
        double baseLineHeight,
        bool sizeToContent,
        double pageHeight = double.PositiveInfinity)
    {
        var normalizedBaseHeight = double.IsFinite(baseLineHeight) && baseLineHeight > 0
            ? baseLineHeight
            : 1.0;
        if (!sizeToContent || draftQuality)
            return PageGeometryRules.ResolveHeaderFooterBandHeight(normalizedBaseHeight, 0, pageHeight);

        var maxLines = Math.Max(1, Math.Max(
            PagePrintTextPlanner.CountSectionLines(value.Left),
            Math.Max(
                PagePrintTextPlanner.CountSectionLines(value.Center),
                PagePrintTextPlanner.CountSectionLines(value.Right))));
        var height = normalizedBaseHeight * fontScale * maxLines;

        var tallestPicture = 0.0;
        if (HasPictureToken(value.Left) && pictures.Left is { } left)
            tallestPicture = Math.Max(tallestPicture, Math.Max(1, left.Height));
        if (HasPictureToken(value.Center) && pictures.Center is { } center)
            tallestPicture = Math.Max(tallestPicture, Math.Max(1, center.Height));
        if (HasPictureToken(value.Right) && pictures.Right is { } right)
            tallestPicture = Math.Max(tallestPicture, Math.Max(1, right.Height));

        // R168-shared-headerfooter-band-cap-1: the grow-to-the-tallest-picture-then-cap-at-a-fraction
        // -of-the-page arithmetic now lives once in PageGeometryRules (alongside ResolveUniformScale /
        // ResolveBodyEdge / ResolveHeaderFooterFontScale), so the Avalonia/Skia PDF export path --
        // which builds its own geometry and cannot reuse this planner's LayoutRect band model -- caps
        // against the same single source of truth instead of a duplicated 0.25 constant.
        return PageGeometryRules.ResolveHeaderFooterBandHeight(height, tallestPicture, pageHeight);
    }

    /// <summary>
    /// R167-presentation-headerfooter-band-bound-1: fits the picture inside the section by shrinking
    /// it, never by squashing it. The prior implementation clamped width and height with two
    /// independent <c>Math.Min</c> calls, each against its own axis of <paramref name="section"/> --
    /// so a picture that overflowed one axis far more than the other (e.g. a wide, short picture
    /// dropped into a narrow, tall section) came out at the wrong aspect ratio instead of merely
    /// smaller. Reuses <see cref="PageGeometryRules.ResolveContainScale"/>, which layers the
    /// shrink-only clamp over the same "take whichever axis needs the bigger shrink and apply it to
    /// both" rule this app already applies to page-level fit-to-N-pages scaling (R101/R20/R100), so a
    /// picture that needs to shrink is scaled uniformly and a picture that already fits both axes is
    /// left at its original size unchanged (scale 1.0), exactly matching prior behavior for that
    /// common case. R168-shared-picture-contain-scale-1 moved the clamp pair into that shared rule
    /// too -- round 167 shared only the innermost <c>ResolveUniformScale</c> step, leaving this file
    /// and the Avalonia/Skia PDF builder each spelling out their own identical
    /// <c>Math.Min(1, available / content)</c> pair around it.
    /// </summary>
    public static LayoutRect ResolvePictureBounds(
        WorksheetHeaderFooterPicture picture,
        LayoutRect section,
        PageTextAlignment alignment)
    {
        var pictureWidth = Math.Max(1, picture.Width);
        var pictureHeight = Math.Max(1, picture.Height);
        var scale = PageGeometryRules.ResolveContainScale(
            pictureWidth, pictureHeight, section.Width, section.Height);
        var width = pictureWidth * scale;
        var height = pictureHeight * scale;
        // R168-headerfooter-section-padding-1: a left/right-aligned picture sits flush against its
        // section's edge, which -- with "Align with margins" on -- is the page margin itself. Excel
        // aligns header/footer content with the margins exactly (that is what the setting means: the
        // left section's content lines up with the body's left edge); it inserts no padding inside a
        // section. This used to inset by 2, a home-grown pad the Avalonia/Skia PDF export path never
        // had, so the same picture landed 2 units apart in the two exports.
        var left = alignment switch
        {
            PageTextAlignment.Center => section.Left + (section.Width - width) / 2,
            PageTextAlignment.Right => Math.Max(section.Left, section.Right - width),
            _ => section.Left,
        };
        return new LayoutRect(left, section.Top + (section.Height - height) / 2, width, height);
    }

    /// <summary>
    /// R168-presentation-headerfooter-text-inset-1: reserves the space a left/right-aligned
    /// header/footer picture actually occupies so the section's text draws beside it rather than
    /// underneath it -- derived from <see cref="ResolvePictureBounds"/>'s own rect, the single place
    /// that decides where and how big the picture is drawn.
    ///
    /// This used to reserve the picture's RAW authored width (clamped to the section) instead, which
    /// diverged from what is drawn in two ways once rounds 166/167 landed. A picture that must shrink
    /// to fit its section is drawn at a uniformly SCALED width (see
    /// <see cref="PageGeometryRules.ResolveContainScale"/>), so a tall, narrow picture reserved many
    /// times the width it actually occupies and shoved the text far to the right of -- or clean out
    /// of -- its own section. And even for a picture that needs no scaling, measuring the inset from
    /// the section's edge ignored the 2-unit inset <see cref="ResolvePictureBounds"/> gives a
    /// left/right-aligned picture, so the visible gap came out at half the intended
    /// <c>gap</c>. The Avalonia/Skia PDF export path
    /// (<c>WorkbookPdfContentBuilder.RenderHeaderFooterSection</c>) already reserved its drawn image
    /// width; only this WPF-side path used the raw one.
    /// </summary>
    public static LayoutRect ResolveTextBounds(
        LayoutRect section,
        WorksheetHeaderFooterPicture? picture,
        PageTextAlignment alignment)
    {
        if (picture is null)
            return section;

        const double gap = 4;
        var pictureBounds = ResolvePictureBounds(picture, section, alignment);
        return alignment switch
        {
            PageTextAlignment.Left => FromEdges(
                Math.Min(pictureBounds.Right + gap, section.Right),
                section.Right),
            PageTextAlignment.Right => FromEdges(
                section.Left,
                Math.Max(pictureBounds.Left - gap, section.Left)),
            _ => section,
        };

        LayoutRect FromEdges(double left, double right) =>
            new(left, section.Top, Math.Max(1, right - left), section.Height);
    }

    /// <summary>
    /// R168-shared-headerfooter-picture-token-1: delegates to
    /// <see cref="PagePrintTextPlanner.HasPictureToken"/>, the single escape-aware implementation
    /// that lives beside the tokenizer whose rules it has to agree with. This used to be its own
    /// <c>Contains("&amp;G")</c> substring test (duplicated verbatim in the Avalonia/Skia PDF
    /// builder), which mistook an escaped literal ampersand followed by a G -- <c>"R&amp;&amp;G"</c>
    /// -- for a picture token.
    /// </summary>
    public static bool HasPictureToken(string text) =>
        PagePrintTextPlanner.HasPictureToken(text);
}

public static class WorksheetPrintHyperlinkPlanner
{
    public static IReadOnlyDictionary<(uint Row, uint Col), WorksheetPrintHyperlinkPlan> BuildPrintableHyperlinks(
        Workbook workbook,
        Sheet sheet)
    {
        var result = new Dictionary<(uint Row, uint Col), WorksheetPrintHyperlinkPlan>();
        foreach (var (address, target) in sheet.Hyperlinks)
        {
            if (address.Sheet != sheet.Id || string.IsNullOrWhiteSpace(target))
                continue;

            sheet.HyperlinkMetadata.TryGetValue(address, out var metadata);
            var targetKind = metadata?.LinkType ?? HyperlinkTargetKind.ExistingFileOrWebPage;
            CellAddress? targetAddress = null;
            if (targetKind == HyperlinkTargetKind.PlaceInThisDocument)
            {
                if (!TryResolveInternalDestination(workbook, sheet, target, metadata, out var resolved))
                    continue;
                targetAddress = resolved;
            }

            result[(address.Row, address.Col)] = new WorksheetPrintHyperlinkPlan(
                target,
                targetKind,
                address,
                targetAddress);
        }

        return result;
    }

    public static IReadOnlyDictionary<(uint Row, uint Col), CellAddress> BuildPrintableCellDestinations(
        Workbook workbook,
        Sheet destinationSheet)
    {
        var result = new Dictionary<(uint Row, uint Col), CellAddress>();
        foreach (var sourceSheet in workbook.Sheets)
        {
            foreach (var (address, target) in sourceSheet.Hyperlinks)
            {
                if (address.Sheet != sourceSheet.Id || string.IsNullOrWhiteSpace(target))
                    continue;

                sourceSheet.HyperlinkMetadata.TryGetValue(address, out var metadata);
                if ((metadata?.LinkType ?? HyperlinkTargetKind.ExistingFileOrWebPage) != HyperlinkTargetKind.PlaceInThisDocument ||
                    !TryResolveInternalDestination(workbook, sourceSheet, target, metadata, out var targetAddress) ||
                    targetAddress.Sheet != destinationSheet.Id)
                {
                    continue;
                }

                result[(targetAddress.Row, targetAddress.Col)] = targetAddress;
            }
        }

        return result;
    }

    private static bool TryResolveInternalDestination(
        Workbook workbook,
        Sheet sourceSheet,
        string target,
        HyperlinkMetadata? metadata,
        out CellAddress address)
    {
        address = default;
        var reference = !string.IsNullOrWhiteSpace(metadata?.Bookmark) ? metadata.Bookmark : target;
        reference = reference.Trim();
        if (reference.StartsWith("#", StringComparison.Ordinal))
            reference = reference[1..].Trim();
        if (reference.Length == 0)
            return false;

        if (!WorkbookRangeTextCodec.TryParse(
                sourceSheet.Id,
                reference,
                sheetName => ResolveSheetIdByName(workbook, sheetName),
                out var range) ||
            range.Start.Row != range.End.Row ||
            range.Start.Col != range.End.Col)
        {
            return false;
        }

        address = range.Start;
        return true;
    }

    private static SheetId? ResolveSheetIdByName(Workbook workbook, string sheetName) =>
        workbook.GetSheet(sheetName)?.Id;
}

public static class WorksheetPrintCellGeometryPlanner
{
    public static double MeasureMergedColumnSpan(
        PrintGridMeasurement measurement,
        IReadOnlyList<uint> pageColumns,
        int columnIndex,
        uint mergeEndColumn)
    {
        var width = measurement.ColumnWidthAt(columnIndex);
        for (var index = columnIndex + 1;
             index < pageColumns.Count && pageColumns[index] <= mergeEndColumn;
             index++)
        {
            width += measurement.ColumnWidthAt(index);
        }

        return width;
    }

    public static double MeasureMergedRowSpan(
        PrintGridMeasurement measurement,
        IReadOnlyList<uint> pageRows,
        int rowIndex,
        uint mergeEndRow)
    {
        var height = measurement.RowHeightAt(rowIndex);
        for (var index = rowIndex + 1;
             index < pageRows.Count && pageRows[index] <= mergeEndRow;
             index++)
        {
            height += measurement.RowHeightAt(index);
        }

        return height;
    }

    public static double MeasureOverflowWidth(
        PrintGridMeasurement measurement,
        IReadOnlyList<uint> pageColumns,
        int columnIndex,
        uint row,
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> cells,
        Sheet? sheet,
        bool scanLeft)
    {
        var width = measurement.ColumnWidthAt(columnIndex);
        for (var index = columnIndex + (scanLeft ? -1 : 1);
             index >= 0 && index < pageColumns.Count;
             index += scanLeft ? -1 : 1)
        {
            var column = pageColumns[index];
            if (sheet?.GetMergeRegion(new CellAddress(sheet.Id, row, column)) is not null)
                break;
            if (cells.TryGetValue((row, column), out var cell) &&
                CellTextOverflowPlanner.IsOverflowOccupied(cell, editingCell: null, merge: null))
            {
                break;
            }

            width += measurement.ColumnWidthAt(index);
        }

        return width;
    }

    public static CellBorder ResolveNeighborBorder(
        IReadOnlyDictionary<(uint Row, uint Col), DisplayCell> cells,
        uint row,
        uint column,
        Func<CellStyle, CellBorder> selector) =>
        cells.TryGetValue((row, column), out var neighbor) && neighbor.Style is { } style
            ? selector(style)
            : default;

    public static CellBorder ResolveBorderWinner(CellBorder mine, CellBorder neighbor) =>
        CellBorderVisualPlanner.ResolveEdgeWinner(mine, neighbor);

    public static bool HasVisibleFill(CellStyle style) =>
        style.FillColor.HasValue ||
        style.FillPatternStyle != CellFillPatternStyle.None ||
        style.GradientFill is not null;
}
