using Free.Shared.Drawing.ConditionalFormatting;
using System.Globalization;
using FreeX.App.Presentation.Charts;
using FreeX.App.Presentation.ConditionalFormatting;
using FreeX.App.Presentation.PageLayout;
using FreeX.App.Presentation.DrawingUI;
using FreeX.App.Presentation.Rendering;
using FreeX.App.Presentation.Sparklines;
using FreeX.App.Presentation.Text;
using FreeX.Core.Calc;
using FreeX.Core.Formula;
using FreeX.Core.Model;
using Free.Shared.Pdf;

namespace FreeX.App.Services;

/// <summary>
/// FreeX's Workbook → shared <see cref="PdfContentDocument"/> adapter. This is the FreeX-specific
/// half of the PDF export: it turns a workbook + export plan into the app-agnostic draw-op page
/// model (geometry, styles, number formatting, header/footer) that any shared PDF backend — the
/// dependency-free <see cref="PortablePdfWriter"/> or the Unicode-capable Skia writer — can emit.
/// Both FreeX exporters build identical pages from this builder, so portable and Skia output share
/// one geometry.
///
/// <para>
/// <b>Page-setup-aware path</b> (<see cref="BuildWithPageSetup"/>): honors each sheet's
/// <see cref="Sheet.PaperSize"/>, <see cref="Sheet.PageOrientation"/>, <see cref="Sheet.PageMargins"/>,
/// <see cref="Sheet.HeaderMargin"/>/<see cref="Sheet.FooterMargin"/>, <see cref="Sheet.PrintGridlines"/>,
/// <see cref="Sheet.ScaleToFit"/>, and header/footer format strings. Each page emits the correct
/// MediaBox (PDF points) and renders the cell grid, optional gridlines, and header/footer text bands.
/// </para>
/// <para>
/// <b>Legacy path</b> (<see cref="Build"/>): accepts caller-supplied <see cref="PortablePdfDocumentOptions"/>
/// so existing tests and usages that supply fixed geometry are unaffected.
/// </para>
/// </summary>
public static partial class WorkbookPdfContentBuilder
{
    private static readonly PdfColor GridStrokeColor  = new(196, 202, 210);
    private static readonly PdfColor TitleFillColor   = new(238, 242, 247);
    private static readonly PdfColor HeaderTextColor  = new(31, 41, 55);
    private static readonly PdfColor FooterTextColor  = new(97, 106, 117);
    private static readonly PdfColor GridLineColor    = new(180, 185, 190);
    private static readonly PdfColor HeadingFillColor   = new(242, 242, 242);
    private static readonly PdfColor HeadingBorderColor = new(211, 211, 211);

    // R79-services-pagesetup-print-5-2: row/column heading gutter size in PDF points, converted from
    // the same fixed 40px (row-number gutter width) / 20px (column-letter band height) pixel constants
    // PrintLayoutPlanner.MeasurePrintableGrid uses for the WPF print/preview path -- unscaled by the
    // sheet's Scale%/Fit-to-pages ratio, matching PrintRenderer.HeaderFooter.cs (the heading gutter is
    // reserved from the printable area, not shrunk/grown with the grid content).
    private const double HeadingGutterWidthPx  = 40.0;
    private const double HeadingGutterHeightPx = 20.0;
    private const double HeadingFontSize = 9.0;

    // R168-shared-headerfooter-band-cap-1: thin alias for the single shared definition of the bound
    // (PageGeometryRules.MaxHeaderFooterBandHeightFraction), kept only so this file's local doc
    // comments can keep naming it. Round 167 declared an independent 0.25 here that had to stay equal
    // to the WPF-side planner's own constant "by inspection"; it no longer does -- both sides now read
    // the same constant and call the same PageGeometryRules.ResolveHeaderFooterBandHeight rule, so a
    // future round changing the bound changes it in exactly one place.
    private const double MaxHeaderFooterBandHeightFraction =
        PageGeometryRules.MaxHeaderFooterBandHeightFraction;

    // R96-render-cf-databar-iconset-1 / R96-render-sparkline-pdf-1: fixed 96dpi(px)->72dpi(pt)
    // conversion for the "device pixels at 100% zoom" constants the portable conditional-format
    // (ConditionalDataBarLayoutPlanner/ConditionalIconCellLayoutPlanner) and sparkline
    // (GridView.Overlays.Sparklines.cs's 3px cell inset) layout planners use -- independent of any
    // sheet Scale%/Fit-to-pages ratio, matching the identical ptPerPx conversion already used for the
    // heading gutter and indent above.
    private const double PixelToPointRatio = SheetPdfPageSetupResolver.PdfPointsPerInch / 96.0;
    private static readonly PdfColor CfIconOutlineColor = new(96, 96, 96);
    private static readonly CellColor SparklineDefaultSeriesCellColor = new(33, 115, 70);
    private static readonly CellColor SparklineDefaultAxisCellColor = new(0, 0, 0);
    private static readonly CellColor SparklineDefaultNegativeCellColor = new(192, 0, 0);
    private static readonly CellColor SparklineDefaultHighCellColor = new(216, 0, 0);
    private static readonly CellColor SparklineDefaultLowCellColor = new(216, 0, 0);
    private static readonly CellColor SparklineDefaultFirstCellColor = new(33, 115, 70);
    private static readonly CellColor SparklineDefaultLastCellColor = new(33, 115, 70);

    // -----------------------------------------------------------------------
    // Page-setup-aware path (new)
    // -----------------------------------------------------------------------

    /// <summary>
    /// Builds a PDF document where each page's dimensions, margins, scale, gridlines, and
    /// header/footer are derived from the exporting sheet's OOXML page setup. Prefers this path
    /// over <see cref="Build(Workbook,PortablePdfExportPlan,PortablePdfDocumentOptions)"/> for
    /// the Avalonia/Skia PDF export.
    /// </summary>
    /// <param name="textMeasurer">
    /// font-text-measurement-F1: the text measurer used to position aligned cell/heading/chart/
    /// header-footer text (see <see cref="BuildPageWithPageSetup"/>). Defaults to the dependency-free
    /// <see cref="PortablePdfTextMeasurer"/> character-count heuristic when null, preserving every
    /// existing caller's behavior unchanged. A caller whose PDF backend draws with real font glyphs
    /// (e.g. the Skia writer, which measures every run's actual advance via SKFont.MeasureText) should
    /// pass a matching real measurer here so the precomputed text position agrees with what that
    /// backend actually draws -- otherwise the heuristic's up-to-~135% per-string width error (flat
    /// per-character estimate vs. real glyph widths) leaves right/center/justify/distribute-aligned
    /// text visibly offset from, or overflowing past, the cell/page edge Print Preview showed.
    /// </param>
    public static PdfContentDocument BuildWithPageSetup(
        Workbook workbook,
        PortablePdfExportPlan exportPlan,
        string workbookDirectory = "",
        ITextMeasurer? textMeasurer = null)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(exportPlan);

        var pages = exportPlan.PageRequests
            .Select(request => BuildPageWithPageSetup(workbook, exportPlan, request, workbookDirectory, textMeasurer))
            .ToArray();
        return CreateDocument(workbook, exportPlan, pages);
    }

    /// <summary>
    /// Builds one PDF page honoring the sheet's page setup.
    /// </summary>
    /// <param name="workbookDirectory">
    /// Directory that contains the workbook file, with a trailing path separator (e.g.
    /// <c>C:\Docs\</c>). Substituted for <c>&amp;Z</c> / <c>&amp;[Path]</c>; pass an empty string
    /// when the workbook is unsaved.
    /// </param>
    /// <param name="textMeasurer">
    /// font-text-measurement-F1: see <see cref="BuildWithPageSetup"/>'s parameter of the same name.
    /// Null (the default) keeps the existing <see cref="PortablePdfTextMeasurer"/> heuristic.
    /// </param>
    public static PdfContentPage BuildPageWithPageSetup(
        Workbook workbook,
        PortablePdfExportPlan exportPlan,
        PortablePdfExportPageRequest request,
        string workbookDirectory = "",
        ITextMeasurer? textMeasurer = null)
    {
        // font-text-measurement-F1: resolve once and thread through every downstream measurement call
        // on this page (cell text, row/column headings, chart axis/label layout, header/footer runs)
        // so they all agree with each other and with whichever backend actually draws the glyphs.
        var measurer = textMeasurer ?? PortablePdfTextMeasurer.Instance;

        var contentPlan = PortablePdfPageContentPlanner.CreatePlan(workbook, request);
        if (!contentPlan.IsReady)
            throw new InvalidOperationException(contentPlan.StatusText);

        // Resolve the sheet that actually owns this page's print range rather than indexing by
        // request.SheetIndex -- SheetIndex is the position of the print AREA within the export
        // plan's flattened SheetPlans list, which is not the same as the sheet's index in the
        // workbook once any earlier sheet has more than one configured print area (see N45/N46).
        var sheet = workbook.GetSheet(request.PrintRange.Start.Sheet)
            ?? workbook.GetSheetAt(request.SheetIndex);

        var (pageW, pageH, mL, mR, mT, mB, _, _) =
            SheetPdfPageSetupResolver.ComputePdfGeometry(sheet);
        if (request.IsCommentSummaryPage)
            return BuildCommentSummaryPage(request, pageW, pageH, mL, mT, measurer);

        // Effective scale for rendering (percent / 100).
        var scaleRatio = ResolveScaleRatio(sheet, exportPlan, request);

        // Header band: sits between the top of the page and the content rect.
        // In PDF y-up: header band top = pageH - headerEdge, header band bottom = pageH - mT.
        // Footer band: sits between the bottom of the content rect and the bottom of the page.
        var headerEdgePt  = sheet.HeaderMargin * SheetPdfPageSetupResolver.PdfPointsPerInch;
        var footerEdgePt  = sheet.FooterMargin * SheetPdfPageSetupResolver.PdfPointsPerInch;
        // (ComputePdfGeometry's HeaderBandPt/FooterBandPt tuple members are these same raw
        // header/footer margin-edge distances; discarded above via `_` rather than recomputed twice
        // under two names.)

        // R99-services-pagesetup-header-band-2: Excel's model -- the header/footer margin is the
        // distance from the page edge to the header/footer TEXT band, which sits WITHIN the top/bottom
        // margin band as long as it doesn't exceed it. The cell grid's own top/bottom edge is pushed
        // out to max(margin, header/footer edge), NOT the plain margin, once the header/footer margin
        // is the larger of the two -- exactly like SheetPdfPageSetupResolver.ResolveCapacityDetail's
        // bodyTopPx/bodyBottomPx (R96-services-pagesetup-header-band-1, which already computed the
        // capacity/row-count this way) and PrintRenderer.HeaderFooter.cs's contentTop
        // (R99-app-host-header-footer-margin-overlap-1, the WPF rendering-geometry twin of this bug).
        // Previously this method used the plain mT/mB unconditionally, so the PDF content renderer's
        // actual drawn grid disagreed with both Excel and its own sibling pagination-capacity method
        // whenever a Header/Footer margin exceeded the Top/Bottom margin -- the header text (drawn
        // independently below at headerY = pageH - headerEdgePt - 8) visually overlapped the first
        // printed row.
        var bodyTopEdgePt    = PageGeometryRules.ResolveBodyEdge(mT, headerEdgePt);
        var bodyBottomEdgePt = PageGeometryRules.ResolveBodyEdge(mB, footerEdgePt);

        // Content rect: page minus margins. y-origin is bottom-left in PDF space.
        var contentLeft   = mL;
        var contentBottom = bodyBottomEdgePt;
        var contentRight  = pageW - mR;
        var contentTop    = pageH - bodyTopEdgePt;
        var contentWidth  = Math.Max(1.0, contentRight - contentLeft);
        var contentHeight = Math.Max(1.0, contentTop - contentBottom);

        var ops = new List<PdfDrawOp>();

        // ── Cell grid ──────────────────────────────────────────────────────────
        var columnCount = Math.Max(1, contentPlan.ColumnCount);
        var rowCount    = Math.Max(1, contentPlan.RowCount);

        // R79-services-pagesetup-print-5-2: reserve a row-number/column-letter heading gutter from the
        // content rect when the sheet has "Print row and column headings" enabled, matching
        // PrintLayoutPlanner.MeasurePrintableGrid's fixed 40px/20px reservation for the WPF print path
        // -- the gutter eats into the space available for the cell grid rather than being layered on
        // top of it.
        const double ptPerPx = SheetPdfPageSetupResolver.PdfPointsPerInch / 96.0;
        var headingWidthPt  = sheet.PrintHeadings ? HeadingGutterWidthPx  * ptPerPx : 0.0;
        var headingHeightPt = sheet.PrintHeadings ? HeadingGutterHeightPx * ptPerPx : 0.0;
        var gridAvailableWidth  = Math.Max(1.0, contentWidth  - headingWidthPt * scaleRatio);
        var gridAvailableHeight = Math.Max(1.0, contentHeight - headingHeightPt * scaleRatio);

        // Distribute available width/height proportionally to actual column/row sizes, then apply
        // the sheet's Scale%/Fit-to-pages ratio directly to the grid geometry -- matching the WPF
        // PrintRenderer path (PrintRenderer.HeaderFooter.cs), which always applies
        // ScaleTransform(scaleRatio, scaleRatio) once scaleRatio&lt;1, regardless of whether the
        // unscaled content already fits the page. Excel shrinks/grows every printed element in
        // direct proportion to the configured scale, not merely "when it would otherwise overflow".
        var (colWidths, rowHeights, effectiveScaleRatio) = ComputeActualGridSizes(
            sheet, contentPlan, gridAvailableWidth, gridAvailableHeight, scaleRatio);
        headingWidthPt *= effectiveScaleRatio;
        headingHeightPt *= effectiveScaleRatio;

        // R79-services-pagesetup-print-5-1: Page Setup > Margins > Center on page (Horizontally /
        // Vertically) offsets the whole printed block (heading gutter + grid) within the content rect,
        // matching PageContentRenderModelBuilder.cs's xOffset/yOffset for the WPF print-preview path --
        // pre-fix, the grid was always pinned flush to the top-left content margin regardless of these
        // flags.
        var printedWidth  = headingWidthPt  + colWidths.Sum();
        var printedHeight = headingHeightPt + rowHeights.Sum();
        var centerXOffset = sheet.CenterHorizontallyOnPage
            ? Math.Max(0.0, (contentWidth - printedWidth) / 2.0)
            : sheet.IsRightToLeft ? Math.Max(0.0, contentWidth - printedWidth) : 0.0;
        var centerYOffset = sheet.CenterVerticallyOnPage   ? Math.Max(0.0, (contentHeight - printedHeight) / 2.0) : 0.0;
        var offsetContentLeft = contentLeft + centerXOffset;
        var offsetContentTop  = contentTop  - centerYOffset;

        // Grid origin: top-left corner in PDF y-up (top = high y), shifted past the heading gutter (if
        // any) and by the center-on-page offset (if any).
        var gridLeft = offsetContentLeft + (sheet.IsRightToLeft ? 0 : headingWidthPt);
        var gridTop  = offsetContentTop  - headingHeightPt;   // PDF y-up: top edge = high y value

        // Build a cumulative column-x lookup (left edge of each column).
        var colXs  = BuildCumulative(colWidths,  gridLeft);
        var gridRight = gridLeft + colWidths.Sum();
        if (sheet.IsRightToLeft)
            for (var index = 0; index < colXs.Length; index++)
                colXs[index] = gridRight - (colXs[index] - gridLeft) - colWidths[index];
        var rowYs  = BuildCumulativeDown(rowHeights, gridTop);  // row y-bottom (PDF y-up, going down)

        // R96-render-sparkline-pdf-1: precompute this page's sparkline lookup (by anchor cell) and the
        // group axis-scaling bounds once, mirroring GridView.RenderSparklines'/PrintRenderer.GridCells.cs's
        // DrawPrintedSparklines' own pre-compute step, so the Avalonia/portable PDF export draws the
        // exact same sparklines the interactive grid and the WPF print path already show instead of
        // silently omitting them.
        var sparklinesByCell = BuildSparklinesByCell(sheet);
        var sparklineValues = sparklinesByCell.Count > 0
            ? SparklineSeriesReader.BuildValues(workbook, sheet)
            : EmptySparklineValues;
        var sparklineDatePositions = sparklinesByCell.Count > 0
            ? SparklineSeriesReader.BuildDateAxisPositions(workbook, sheet)
            : EmptySparklineValues;
        var axisScalePlan = SparklineAxisScalePlanner.Build(sheet.Sparklines, sparklineValues);

        // ── Draw cell fills and text ───────────────────────────────────────────
        var validationCircleCellBounds = new List<LayoutRect>();
        // Excel paints every cell's fill and border before any text, so text that overflows into an
        // empty neighbor stays visible over that neighbor's fill. Text ops are collected here and
        // appended after the cell pass.
        var textOps = new List<PdfDrawOp>();
        var mergedBorderOps = new List<PdfDrawOp>();
        var pageGrid = new PdfPageCellGrid(contentPlan, workbook, sheet, colXs, colWidths, rowYs, rowHeights);
        var spillBoundaries = new HashSet<(int Row, int Boundary)>();
        foreach (var cell in contentPlan.Cells)
        {
            var rowIndex = FindRowIndex(contentPlan.Rows, cell.Row);
            var colIndex = FindColumnIndex(contentPlan.Columns, cell.Column);
            if (rowIndex < 0 || colIndex < 0)
                continue;

            if (rowIndex >= rowHeights.Length || colIndex >= colWidths.Length)
                continue;

            var x = colXs[colIndex];
            var w = colWidths[colIndex];
            var h = rowHeights[rowIndex];
            var y = rowYs[rowIndex];  // bottom of this row in PDF y-up
            if (cell.HasValidationCircle)
                validationCircleCellBounds.Add(new LayoutRect(x, y, w, h));

            var style = workbook.GetStyle(cell.StyleId);

            // A merged area prints as one cell: the top-left cell's fill covers the whole area, its
            // text is laid out across it, and only the area's outer border edges print. The other
            // cells of the area contribute only the outer edges of their own borders.
            var merge = pageGrid.GetMerge(cell.Row, cell.Column);
            if (merge is { } mergeArea)
            {
                DrawMergedCellBorders(mergedBorderOps, style, cell.ConditionalStyle, mergeArea, cell.Row,
                    cell.Column, sheet.IsRightToLeft, x, y, w, h, sheet.PrintBlackAndWhite, workbook.Theme);
                if (cell.MergeContentAddress is null &&
                    (mergeArea.Start.Row != cell.Row || mergeArea.Start.Col != cell.Column))
                    continue;
                if (pageGrid.TryGetMergeBounds(mergeArea, out var mx, out var my, out var mw, out var mh))
                    (x, y, w, h) = (mx, my, mw, mh);
                DrawCellDiagonals(mergedBorderOps, style, x, y, w, h, sheet.PrintBlackAndWhite, workbook.Theme);
            }
            // R72-render-cf-visual-4-1: a conditional-format fill (color scale or a matched
            // highlight/AboveAverage rule) overrides the cell's raw style fill, matching the WPF PDF
            // path (which reads DisplayCell.Style already merged with CF by the viewport) and the
            // Avalonia print-preview path (PageContentRenderModelBuilder).
            var fill = cell.ConditionalFillColor ?? style.ResolveFillColor(workbook.Theme);

            // B&W mode: suppress colored cell fills (treat as white / transparent).
            // The page background is already white so simply omitting the fill rect is correct.
            var bw = sheet.PrintBlackAndWhite;
            var hasGradient = !bw && cell.ConditionalFillColor is null &&
                AddCellGradientFill(ops, style, x, y, w, h);
            if (!bw && !hasGradient && (fill is not null || cell.IsTitle))
                ops.Add(new PdfFillRect(x, y, w, h, fill is { } fillColor ? ToPdfColor(fillColor) : TitleFillColor));
            if (!bw && cell.ConditionalFillColor is null)
                AddCellPatternFill(ops, style, fill, x, y, w, h,
                    PixelToPointRatio * effectiveScaleRatio, PixelToPointRatio * effectiveScaleRatio, workbook.Theme, hasGradient);

            // R127-services-pdf-cell-borders-1: Format Cells > Border (style.BorderTop/Right/Bottom/
            // Left) was never drawn on this page-setup-aware PDF export path -- fills, gridlines
            // (Sheet.PrintGridlines), text, CF overlays and sparklines all printed, but an explicit
            // user-authored border (a boxed header, a totals-row underline) silently vanished, even
            // though it always renders in the on-screen print preview (PageContentRenderModelBuilder.
            // ResolveBorders/AddCellBorders) and in the WPF native print/PDF path (PrintRenderer.
            // GridCells.cs's DrawPrintedBorderEdge). This is independent of PrintGridlines (which
            // defaults off, like Excel) -- an explicit border must always print, matching Excel.
            // Mirrors the print-preview path's own edge resolution (each cell paints its own
            // top/right/bottom/left border, no neighbor-precedence winner and no merge-bounds
            // widening -- neither of which this per-grid-cell PDF loop implements for fills either)
            // rather than the WPF path's more elaborate shared-edge-winner/merge-suppression model, so
            // the exported PDF matches what the user already sees in Print Preview.
            //
            // freex-conditional-format-F1: a matched CF rule's per-edge border (cell.ConditionalStyle)
            // overrides the raw style's border on that edge, matching the CF fill override immediately
            // above -- previously an Excel-authored dxf border (e.g. a CF-highlighted totals row) never
            // drew here even though the raw R127 fix above already drew a plain, non-CF border.
            if (merge is null)
                DrawCellBorders(ops, style, cell.ConditionalStyle, x, y, w, h, bw, workbook.Theme);

            var isEffectivelyRightToLeft = CellTextOrientationLayoutPlanner.ResolveIsEffectivelyRightToLeft(
                style.ReadingOrder, sheet.IsRightToLeft);

            // R96-render-cf-databar-iconset-1: a data-bar or icon-set conditional format is a separate
            // per-cell overlay from the style-merged fill above (PortablePdfPageCell.DataBar/IconSet are
            // populated independently of ConditionalFillColor, matching DisplayCell's own separate
            // ConditionalDataBar/ConditionalIcon fields) -- without these calls the bar/glyph a user sees
            // on screen (ConditionalDataBarPanel.cs/ConditionalFormatIconGlyphFactory.cs) silently never
            // appeared in the exported PDF or Avalonia print preview, even though the plain fill/text CF
            // gap was already fixed (R72).
            var iconGutterPt = 0.0;
            if (!bw && cell.DataBar is { } dataBar)
                DrawConditionalDataBar(ops, dataBar, x, y, w, h,
                    fill is { } barBackground ? ToPdfColor(barBackground) : cell.IsTitle ? TitleFillColor : new PdfColor(255, 255, 255));
            if (!bw && cell.IconSet is { } iconSet)
                iconGutterPt = DrawConditionalIconSet(ops, iconSet, x, y, w, h, sheet.IsRightToLeft);

            // R96-render-sparkline-pdf-1: a sparkline anchored on this cell is a screen-only overlay
            // above the grid on every shell -- draw it into the cell rect the same 3px-inset way
            // PrintRenderer.GridCells.cs's DrawPrintedSparklines does for the WPF print path.
            if (sparklinesByCell.TryGetValue((cell.Row, cell.Column), out var sparkline) &&
                sparklineValues.TryGetValue(sparkline.Id, out var sparklineSeries) &&
                sparklineSeries.Count > 0)
            {
                DrawSparklineIntoCell(
                    ops,
                    sparkline,
                    sparklineSeries,
                    sparklineDatePositions.GetValueOrDefault(sparkline.Id),
                    x, y, w, h, axisScalePlan, sheet.PrintBlackAndWhite);
            }

            if (!string.IsNullOrEmpty(cell.DisplayText))
            {
                var textLayout = AddCellTextOps(textOps, workbook, sheet, cell, style, pageGrid, merge is not null,
                    x, y, w, h, effectiveScaleRatio, iconGutterPt, isEffectivelyRightToLeft, measurer);
                if (textLayout is not null && merge is null)
                {
                    PrintedGridlinePlanner.AddSpillBoundaries(spillBoundaries, rowIndex, textLayout,
                        boundary => sheet.IsRightToLeft
                            ? boundary < colXs.Length ? colXs[boundary] + colWidths[boundary] : gridLeft
                            : boundary < colXs.Length ? colXs[boundary] : colXs[^1] + colWidths[^1],
                        Math.Min(colXs.Length, colWidths.Length));
                }
            }
        }

        // ── Gridlines ─────────────────────────────────────────────────────────
        // Gridlines print under the cell text, and never inside a merged area or under text that
        // spills across empty neighbors (PrintedGridlinePlanner, shared with the print preview).
        if (sheet.PrintGridlines)
        {
            var gridLineColor = sheet.PrintBlackAndWhite ? PdfColor.Black : GridLineColor;
            var gridRows = Math.Min(rowYs.Length, rowHeights.Length);
            var gridColumns = Math.Min(colXs.Length, colWidths.Length);
            double ColumnEdge(int boundary) => sheet.IsRightToLeft
                ? boundary < gridColumns ? colXs[boundary] + colWidths[boundary] : gridLeft
                : boundary < gridColumns ? colXs[boundary] : colXs[gridColumns - 1] + colWidths[gridColumns - 1];
            double RowEdge(int boundary) =>
                boundary == 0 ? gridTop : rowYs[boundary - 1];
            if (gridRows > 0 && gridColumns > 0)
            {
                var runs = PrintedGridlinePlanner.Plan(
                    gridRows,
                    gridColumns,
                    (rowIndex, columnIndex) => pageGrid.GetMerge(contentPlan.Rows[rowIndex].Row, contentPlan.Columns[columnIndex].Column),
                    spillBoundaries);
                foreach (var run in runs)
                {
                    if (run.Vertical)
                    {
                        var lineX = ColumnEdge(run.Line);
                        ops.Add(new PdfLine(lineX, RowEdge(run.From), lineX, RowEdge(run.To), gridLineColor, 0.4));
                    }
                    else
                    {
                        var lineY = RowEdge(run.Line);
                        ops.Add(new PdfLine(ColumnEdge(run.From), lineY, ColumnEdge(run.To), lineY, gridLineColor, 0.4));
                    }
                }
            }
        }

        ops.AddRange(mergedBorderOps);
        ops.AddRange(textOps);


        // ── Row/column headings ──────────────────────────────────────────────
        // R79-services-pagesetup-print-5-2: draw the A/B/C.../1/2/3... heading gutter when the sheet's
        // Page Setup > Sheet > "Row and column headings" is enabled, matching PrintRenderer.Headings.cs
        // (DrawPrintHeadings) for the WPF print path.
        foreach (var cellBounds in validationCircleCellBounds)
            DrawValidationCircle(ops, cellBounds);



        if (sheet.PrintHeadings)
        {
            AddPrintHeadings(ops, offsetContentLeft, offsetContentTop, headingWidthPt, headingHeightPt,
                colWidths, rowHeights, colXs, rowYs, contentPlan, measurer, effectiveScaleRatio, sheet.IsRightToLeft);
        }

        AddVectorDrawingOps(workbook, sheet, exportPlan, request, ops, pageW, pageH, measurer);

        var (pageNumber, totalPages) = ResolveHeaderFooterPagination(exportPlan, request, sheet);
        var headerFooter = WorksheetPrintPageContentPlanner.ResolveHeaderFooterVariant(
            sheet, ResolvePhysicalSheetPageNumber(exportPlan, request));
        var header = headerFooter.Header;
        var footer = headerFooter.Footer;
        // Draft Quality suppresses raster pictures in the header and footer as it does on the sheet.
        var (headerPictures, footerPictures) = sheet.PrintDraftQuality
            ? (WorksheetHeaderFooterPictureSet.Empty, WorksheetHeaderFooterPictureSet.Empty)
            : (headerFooter.HeaderPictures, headerFooter.FooterPictures);

        // Header text: rendered just below the header margin from the top of the page. The band
        // height (mT - headerEdgePt, the gap between the header edge and the content's top margin)
        // bounds how large an &G header picture may draw before it starts to overlap the grid.
        //
        // R99-services-header-band-2: when the Header margin is larger than the Top margin,
        // bodyTopEdgePt (above) already pushed the grid's own top edge down to headerEdgePt -- but
        // the natural "8pt below the header edge" baseline still landed 8pt further down than that
        // same line, i.e. INSIDE the now-lowered grid, because this line never accounted for where
        // contentTop actually ended up. Clamp the baseline to never sit below contentTop (never a
        // smaller y in this y-up space) so the header text can, at most, touch the grid's own top
        // edge -- matching PrintRenderer.HeaderFooterDrawing.cs's headerY (WPF path, R99-app-host-
        // header-footer-margin-overlap-1), whose Math.Max(marginTop, headerMargin)-derived body top
        // the header band is anchored against by construction, never drawing past it.
        var headerY = Math.Max(pageH - headerEdgePt - 8, contentTop);   // baseline approx 8pt below header edge, never past the grid's own top
        // R111-services-multiline-header-footer-1: a section may contain a literal Alt+Enter line
        // break (preserved verbatim by TokenizeSectionText as an embedded '\n'). Grow the band height
        // to fit the tallest section's line count -- mirroring PrintRenderer.HeaderFooterPictures.cs's
        // CalculateHeaderFooterLineHeight fix for the WPF path -- and lay every extra line out at its
        // own baseline instead of the previous single fixed baselineY, which silently overwrote/hid
        // every line after the first (a single PdfText op per section, one fixed Y).
        //
        // headerY above is already clamped to never sit below contentTop (the grid's own top edge),
        // so it is the SAFE anchor for whichever line sits closest to the grid. For a header that is
        // the LAST line (reading top-to-bottom the last-typed line ends up nearest the grid below it);
        // earlier lines extend upward (larger Y, away from the grid, toward the page's top edge) --
        // never toward the already-validated-safe grid boundary.
        //
        // R112-services-headerfooter-scale-with-document-1: Sheet.HeaderFooterScaleWithDocument
        // ("Scale with document") was round-tripped and user-editable but never consulted by this PDF
        // export tier -- only the WPF native print/print-preview renderer honored it (R111-app-host-
        // headerfooter-scale-with-document-1). Resolve the same multiplier here via the shared
        // PageGeometryRules.ResolveHeaderFooterFontScale rule (using effectiveScaleRatio, this tier's
        // own fully-resolved grid/content scale, as the WPF path's scaleRatio twin) and apply it to
        // both the per-line row step/band height (mirroring CalculateHeaderFooterLineHeight's `height =
        // HeaderFooterSingleLineHeight * fontScale * maxLines`) and each run's font size (mirroring
        // DrawHeaderFooterFormattedRunsLine's `fontSize = (run.FontSize ?? PrintFontSize) * fontScale`)
        // so Save-As-PDF on both Windows and Linux/macOS reflects the setting exactly like WPF print
        // does, instead of always rendering header/footer text at its authored size regardless of the
        // page's print scale.
        var headerFooterFontScale = PageGeometryRules.ResolveHeaderFooterFontScale(
            sheet.HeaderFooterScaleWithDocument, effectiveScaleRatio);
        var headerFooterLineHeightPt = HeaderFooterLineHeightPt * headerFooterFontScale;

        var headerMaxLines = ResolveMaxSectionLines(header);
        var headerBandHeightPt = GrowHeaderFooterBandHeightForPictures(
            Math.Max(headerFooterLineHeightPt * headerMaxLines, mT - headerEdgePt), header, headerPictures, pageH);
        RenderHeaderFooterBand(ops, header, headerPictures, pageW, pageH, mL, mR, headerY, headerMaxLines, headerBandHeightPt, 8,
            headerFooterFontScale, workbook.Name, workbookDirectory, sheet.Name, pageNumber, totalPages, HeaderTextColor,
            lineIndex => headerY + ((headerMaxLines - 1 - lineIndex) * headerFooterLineHeightPt), measurer, workbook.Theme);

        // Footer text: rendered just above the footer edge from the bottom. R99-services-header-band-2:
        // symmetric clamp -- never draw above (a larger y-up value than) contentBottom, the grid's own
        // bottom edge, once Footer margin exceeds Bottom margin and bodyBottomEdgePt has already
        // raised the grid's bottom edge to footerEdgePt.
        var footerY = Math.Min(footerEdgePt + 2, contentBottom);            // baseline approx 2pt above footer edge, never past the grid's own bottom
        // R111-services-multiline-header-footer-1 (footer half): footerY is already clamped to never
        // sit above contentBottom (the grid's own bottom edge), so it is the safe anchor for whichever
        // line sits closest to the grid -- for a footer that is the FIRST line (it reads immediately
        // below the grid); later lines extend downward (smaller Y, away from the grid, toward the
        // page's bottom edge).
        var footerMaxLines = ResolveMaxSectionLines(footer);
        var footerBandHeightPt = GrowHeaderFooterBandHeightForPictures(
            Math.Max(headerFooterLineHeightPt * footerMaxLines, mB - footerEdgePt), footer, footerPictures, pageH);
        RenderHeaderFooterBand(ops, footer, footerPictures, pageW, pageH, mL, mR, footerY, footerMaxLines, footerBandHeightPt, 8,
            headerFooterFontScale, workbook.Name, workbookDirectory, sheet.Name, pageNumber, totalPages, FooterTextColor,
            lineIndex => footerY - (lineIndex * headerFooterLineHeightPt), measurer, workbook.Theme);

        if (request.DisplayedComments.Count > 0)
        {
            // WPF clamps comment boxes before scaling the sheet at its content origin.
            var commentPage = new LayoutRect(
                offsetContentLeft * (1 - effectiveScaleRatio),
                (pageH - offsetContentTop) * (1 - effectiveScaleRatio),
                pageW * effectiveScaleRatio,
                pageH * effectiveScaleRatio);
            AddDisplayedCommentOps(
                ops, request.DisplayedComments, commentPage, pageH, sheet.PrintBlackAndWhite, measurer,
                PixelToPointRatio * effectiveScaleRatio,
                (row, column) => new LayoutRect(
                    colXs[column], pageH - rowYs[row] - rowHeights[row], colWidths[column], rowHeights[row]));
        }

        return new PdfContentPage(pageW, pageH, ops);
    }

    // -----------------------------------------------------------------------
    // Legacy path (unchanged API — options supplied by caller)
    // -----------------------------------------------------------------------

    /// <summary>
    /// Builds the full draw-op document using caller-supplied <paramref name="options"/>. Assumes
    /// <paramref name="exportPlan"/> is ready (callers validate); throws if a page's content plan
    /// is not ready.
    /// </summary>
    public static PdfContentDocument Build(
        Workbook workbook,
        PortablePdfExportPlan exportPlan,
        PortablePdfDocumentOptions options)
    {
        ArgumentNullException.ThrowIfNull(workbook);
        ArgumentNullException.ThrowIfNull(exportPlan);
        ArgumentNullException.ThrowIfNull(options);

        var pages = exportPlan.PageRequests
            .Select(request => BuildPage(workbook, exportPlan, request, options))
            .ToArray();
        return CreateDocument(workbook, exportPlan, pages);
    }

    private static PdfContentDocument CreateDocument(
        Workbook workbook,
        PortablePdfExportPlan plan,
        IReadOnlyList<PdfContentPage> pages)
    {
        if (plan.PublishOptions is not { } options)
            return new(pages, plan.PdfLanguage is { } language ? new PdfDocumentProperties { Language = language } : null);

        var metadata = ExportDocumentPropertiesPlanner.FromWorkbook(workbook, options);
        if (plan.ExportPrintPlan.Intent.OutputKind == WorkbookExportPrintOutputKind.Xps)
        {
            return new PdfContentDocument(pages, metadata is null
                ? null
                : new PdfDocumentProperties(metadata.Title, metadata.Creator, metadata.Subject, metadata.Keywords));
        }

        var pageLayout = options.InitialView switch
        {
            PdfInitialView.OneColumn => PdfViewerPageLayout.OneColumn,
            PdfInitialView.TwoColumnLeft => PdfViewerPageLayout.TwoColumnLeft,
            PdfInitialView.TwoColumnRight => PdfViewerPageLayout.TwoColumnRight,
            _ => PdfViewerPageLayout.SinglePage
        };
        var openMode = options.OpenMode switch
        {
            PdfOpenMode.Outlines => PdfViewerOpenMode.Outlines,
            PdfOpenMode.FullScreen => PdfViewerOpenMode.FullScreen,
            _ => PdfViewerOpenMode.Normal
        };
        var properties = new PdfDocumentProperties(
            metadata?.Title, metadata?.Creator, metadata?.Subject, metadata?.Keywords, ExportDocumentPropertiesPlanner.DefaultCreator)
        {
            Language = plan.PdfLanguage,
            ViewerSettings = new PdfDocumentViewerSettings(pageLayout, openMode, DisplayDocumentTitle: metadata?.Title is not null),
            Outlines = PortablePdfOutlinePlanner.Build(workbook, plan.PageRequests, options.EffectiveBookmarkMode)
        };
        return new PdfContentDocument(pages, properties);
    }

    private static PdfContentPage BuildCommentSummaryPage(
        PortablePdfExportPageRequest request,
        double width,
        double height,
        double marginLeft,
        double marginTop,
        ITextMeasurer measurer)
    {
        var page = new PrintPreviewCommentSummaryPage(
            request.SheetPageNumber,
            new LayoutRect(0, 0, width / PixelToPointRatio, height / PixelToPointRatio),
            marginLeft / PixelToPointRatio,
            marginTop / PixelToPointRatio,
            request.CommentSummaryEntries);
        var drawing = PrintPreviewCommentSummaryInstructionBuilder.Build(page, measurer);
        // The PDF page is white by default. Convert preview text origins from top-left DIPs to
        // bottom-left PDF points, using the font size to offset the baseline below the top edge.
        var ops = new List<PdfDrawOp>();
        foreach (var instruction in drawing.Instructions)
        {
            if (instruction.Kind != PrintPreviewPaintKind.Text)
                continue;

            AddPrintTextOp(ops, instruction, height, PixelToPointRatio);
        }

        return new PdfContentPage(width, height, ops);
    }

    public static PdfContentPage BuildPage(
        Workbook workbook,
        PortablePdfExportPlan exportPlan,
        PortablePdfExportPageRequest request,
        PortablePdfDocumentOptions options)
    {
        var contentPlan = PortablePdfPageContentPlanner.CreatePlan(workbook, request);
        if (!contentPlan.IsReady)
            throw new InvalidOperationException(contentPlan.StatusText);

        if (request.IsCommentSummaryPage)
        {
            return BuildCommentSummaryPage(
                request, options.PageWidthPoints, options.PageHeightPoints,
                options.MarginPoints, options.MarginPoints, PortablePdfTextMeasurer.Instance);
        }

        // shared-localization-rtl-F1: resolve the same sheet the page-setup-aware path resolves
        // (BuildPageWithPageSetup above) -- by the print AREA that owns this page's PrintRange
        // rather than blindly indexing by request.SheetIndex, which is the print area's position
        // within the export plan's flattened SheetPlans list, not the sheet's index in the
        // workbook (see N45/N46) -- so this legacy fixed-geometry path can resolve Sheet.IsRightToLeft
        // and Format Cells > Alignment the same way the page-setup-aware path already does.
        var sheet = workbook.GetSheet(request.PrintRange.Start.Sheet)
            ?? workbook.GetSheetAt(request.SheetIndex);

        var ops = new List<PdfDrawOp>();
        var title = string.IsNullOrWhiteSpace(workbook.Name) ? "FreeX Workbook" : workbook.Name.Trim();
        ops.Add(new PdfText(
            options.MarginPoints,
            options.PageHeightPoints - options.MarginPoints,
            14,
            PdfFontFace.Bold,
            HeaderTextColor,
            title));
        ops.Add(new PdfText(
            options.MarginPoints,
            options.PageHeightPoints - options.MarginPoints - 18,
            9,
            PdfFontFace.Regular,
            FooterTextColor,
            $"{request.SheetName} - sheet page {request.SheetPageNumber} - export page {request.ExportPageNumber} of {exportPlan.TotalPageCount}"));

        var columnCount = Math.Max(1, contentPlan.ColumnCount);
        var availableWidth = options.PageWidthPoints - (options.MarginPoints * 2);
        var columnWidth = ResolveColumnWidth(availableWidth, columnCount, options);
        var gridTop = options.PageHeightPoints - options.MarginPoints - options.HeaderHeightPoints;
        var gridLeft = options.MarginPoints;

        var validationCircleCellBounds = new List<LayoutRect>();
        foreach (var cell in contentPlan.Cells)
        {
            var rowIndex = FindRowIndex(contentPlan.Rows, cell.Row);
            var columnIndex = FindColumnIndex(contentPlan.Columns, cell.Column);
            if (rowIndex < 0 || columnIndex < 0)
                continue;

            var x = gridLeft + (columnIndex * columnWidth);
            var y = gridTop - ((rowIndex + 1) * options.RowHeightPoints);
            if (cell.HasValidationCircle)
            {
                validationCircleCellBounds.Add(new LayoutRect(
                    x,
                    y,
                    columnWidth,
                    options.RowHeightPoints));
            }
            var style = workbook.GetStyle(cell.StyleId);
            // R72-render-cf-visual-4-1: same conditional-format fill override as the page-setup-aware
            // path above.
            var fill = cell.ConditionalFillColor ?? style.ResolveFillColor(workbook.Theme);
            var hasGradient = cell.ConditionalFillColor is null &&
                AddCellGradientFill(ops, style, x, y, columnWidth, options.RowHeightPoints);
            if (!hasGradient && (fill is not null || cell.IsTitle))
                ops.Add(new PdfFillRect(x, y, columnWidth, options.RowHeightPoints, fill is { } fillColor ? ToPdfColor(fillColor) : TitleFillColor));
            if (cell.ConditionalFillColor is null)
                AddCellPatternFill(ops, style, fill, x, y, columnWidth, options.RowHeightPoints,
                    PixelToPointRatio, PixelToPointRatio, workbook.Theme, hasGradient);

            ops.Add(new PdfStrokeRect(x, y, columnWidth, options.RowHeightPoints, GridStrokeColor, 0.5));

            // R127B-services-pdf-cell-borders-legacy-1: same Format Cells > Border gap as the
            // page-setup-aware path had before R127-services-pdf-cell-borders-1 -- this legacy
            // fixed-geometry path shares the same PortablePdfPageCell/CellStyle border fields, and is
            // unconditionally reachable from PortablePdfDocumentExporter.CreateDocument (which never
            // calls BuildWithPageSetup) and, through it, from AvaloniaPdfDocumentExporter's
            // Skia-unavailable fallback -- so it must not silently drop explicit borders either.
            // PortablePdfDocumentOptions has no Black-and-White flag (this legacy path never modeled
            // Page Setup > Sheet > "Black and white" for fills either), so pass false to match this
            // path's existing behavior.
            //
            // freex-conditional-format-F1: same CF border override as the page-setup-aware path above.
            DrawCellBorders(ops, style, cell.ConditionalStyle, x, y, columnWidth, options.RowHeightPoints, blackAndWhite: false, theme: workbook.Theme);

            // shared-localization-rtl-F1: resolve the cell's effective reading order the same way the
            // page-setup-aware path does above (CellTextOrientationLayoutPlanner.
            // ResolveIsEffectivelyRightToLeft) -- this legacy fixed-geometry path shares the same
            // Sheet.IsRightToLeft/CellStyle.ReadingOrder fields, so an RTL sheet or cell must not
            // silently render as LTR here either.
            var isEffectivelyRightToLeft = CellTextOrientationLayoutPlanner.ResolveIsEffectivelyRightToLeft(
                style.ReadingOrder, sheet.IsRightToLeft);

            // R96-render-cf-databar-iconset-1: same data-bar/icon-set overlay as the page-setup-aware
            // path above -- this legacy fixed-geometry path shares the same PortablePdfPageCell fields,
            // so it must not silently drop them either.
            var iconGutterPt = 0.0;
            if (cell.DataBar is { } dataBar)
                DrawConditionalDataBar(ops, dataBar, x, y, columnWidth, options.RowHeightPoints,
                    fill is { } barBackground ? ToPdfColor(barBackground) : cell.IsTitle ? TitleFillColor : new PdfColor(255, 255, 255));
            if (cell.IconSet is { } iconSet)
                iconGutterPt = DrawConditionalIconSet(ops, iconSet, x, y, columnWidth, options.RowHeightPoints, sheet.IsRightToLeft);

            if (string.IsNullOrEmpty(cell.DisplayText))
                continue;

            // freex-conditional-format-F1: same CF Bold/Italic/FontColor override as the page-setup-aware
            // path above.
            var legacyCfStyle = cell.ConditionalStyle;
            var fontSize = double.IsFinite(style.FontSize) && style.FontSize > 0
                ? style.FontSize : CellStyle.Default.FontSize;
            var effectiveBold = cell.IsTitle ||
                (legacyCfStyle?.BoldOverride ?? (style.Bold || (legacyCfStyle?.Bold ?? false)));
            var effectiveItalic = legacyCfStyle?.ItalicOverride ??
                (style.Italic || (legacyCfStyle?.Italic ?? false));
            var fontFace = ToPdfFontFace(effectiveBold, effectiveItalic);
            var fontColor = ToPdfColor(legacyCfStyle?.FontColor ?? style.ResolveFontColor(workbook.Theme));
            var displayText = PdfWinAnsiTextCapability.Truncate(cell.DisplayText, options.MaximumCellTextLength);

            void AddAccountingUnderline()
            {
                if (!style.AccountingUnderline)
                    return;
                foreach (var stroke in AccountingUnderlineLayout.Plan(
                    new LayoutRect(x, -(y + options.RowHeightPoints), columnWidth, options.RowHeightPoints),
                    style.DoubleUnderline, 1))
                    ops.Add(new PdfLine(stroke.X1, -stroke.Y, stroke.X2, -stroke.Y, fontColor, stroke.Thickness));
            }


            // shared-localization-rtl-F1: resolve the cell's effective horizontal alignment the same
            // way the page-setup-aware path does above (General resolves to Right for numeric/date
            // content -- left in an RTL context -- and Left otherwise; explicit Left/Center/Right/
            // Justify/Distributed/Fill are honored as authored). Without this every cell -- including
            // right-aligned numbers and centered titles -- rendered flush-left on this legacy path.
            var isNumeric = sheet.GetValue(cell.Row, cell.Column) is NumberValue or DateTimeValue;
            var effectiveAlign = CellTextOrientationLayoutPlanner.ResolveEffectiveHorizontalAlignment(
                style.HorizontalAlignment, isNumeric, isEffectivelyRightToLeft);
            if (effectiveAlign == HorizontalAlignment.Distributed ||
                effectiveAlign == HorizontalAlignment.Justify && !isNumeric)
            {
                var gutter = Math.Min(columnWidth, iconGutterPt);
                var bounds = new LayoutRect(x + (sheet.IsRightToLeft ? 0 : gutter),
                    -(y + options.RowHeightPoints), Math.Max(0, columnWidth - gutter), options.RowHeightPoints);
                var layout = PrintedCellTextLayoutPlanner.Plan(displayText, style,
                    sheet.GetValue(cell.Row, cell.Column), legacyCfStyle?.NumberFormat ?? style.NumberFormat,
                    workbook, new PrintedCellTextFont(style.ResolveEffectiveFontName(workbook.Theme), fontSize,
                        effectiveBold, effectiveItalic, style.Underline && !style.AccountingUnderline,
                        style.DoubleUnderline && !style.AccountingUnderline, style.Strikethrough),
                    bounds, 1, 1, 0, true, isEffectivelyRightToLeft, (_, edge) => edge,
                    PortablePdfTextMeasurer.Instance);
                if (layout is not null)
                {
                    var textOps = new List<PdfDrawOp>();
                    foreach (var line in layout.Lines)
                        textOps.Add(new PdfText(line.X, -line.Baseline, layout.FontSize, fontFace, fontColor,
                            line.Text, style.ResolveEffectiveFontName(workbook.Theme)));
                    foreach (var stroke in layout.Decorations)
                        textOps.Add(new PdfLine(stroke.X1, -stroke.Y, stroke.X2, -stroke.Y, fontColor, stroke.Thickness));
                    IReadOnlyList<PdfDrawOp> transformed = layout.Rotation is { } rotation
                        ? [new PdfRotationGroup(rotation.Origin.X, -rotation.Origin.Y, rotation.Degrees, textOps)]
                        : textOps;
                    if (layout.Clip is { } clip)
                        ops.Add(new PdfClipGroup(clip.Left, -clip.Bottom, clip.Width, clip.Height, transformed));
                    else
                        ops.AddRange(transformed);
                }
                AddAccountingUnderline();
                continue;
            }
            var textWidth = PortablePdfTextMeasurer.Instance.Measure(
                displayText, null, fontSize, effectiveBold, effectiveItalic).Width;
            var textLeft = x + (sheet.IsRightToLeft ? 0 : iconGutterPt);
            var textCellWidth = Math.Max(0, columnWidth - iconGutterPt);
            if (style.HorizontalAlignment == HorizontalAlignment.CenterAcrossSelection &&
                CenterAcrossSelectionPlanner.FindSpan(workbook, sheet, cell.Row, cell.Column) is { } span &&
                span.Start == cell.Column)
            {
                var last = columnIndex;
                while (last + 1 < contentPlan.Columns.Count &&
                    contentPlan.Columns[last + 1].Column == contentPlan.Columns[last].Column + 1 &&
                    contentPlan.Columns[last + 1].Column <= span.End)
                    last++;
                textCellWidth = Math.Max(0, (last - columnIndex + 1) * columnWidth - iconGutterPt);
            }
            var textX = effectiveAlign switch
            {
                // Right: anchor the text's right edge inside the cell, matching the page-setup-aware
                // path's identical Right branch (deliberately not clamped -- a too-wide right-aligned
                // value overflows leftward, exactly like Excel and the on-screen viewport).
                HorizontalAlignment.Right => textLeft + textCellWidth - textWidth - 4,
                HorizontalAlignment.Center => textLeft + ((textCellWidth - textWidth) / 2.0),
                HorizontalAlignment.Fill => textLeft + 4,
                _ => textLeft + 4
            };
            ops.Add(new PdfText(
                textX,
                y + Math.Max(7, options.RowHeightPoints - 14),
                fontSize,
                fontFace,
                fontColor,
                displayText,
                style.ResolveEffectiveFontName(workbook.Theme)));
            AddAccountingUnderline();
        }

        foreach (var cellBounds in validationCircleCellBounds)
            DrawValidationCircle(ops, cellBounds);

        if (!sheet.PrintDraftQuality && sheet.DrawingShapes.Count > 0)
        {
            var shapes = BuildLegacyShapeBlocks(workbook, sheet, contentPlan, options).ToDictionary(shape => shape.Id);
            foreach (var entry in DrawingObjectZOrder.GetNormalizedOrder(sheet))
            {
                if (entry.Kind != SelectionPaneObjectKind.Shape || !shapes.TryGetValue(entry.Id, out var shape)) continue;
                var shapeOps = new List<PdfDrawOp>();
                AddShapeOps(shapeOps, shape, options.PageHeightPoints, PixelToPointRatio, PixelToPointRatio, PortablePdfTextMeasurer.Instance);
                var clip = shape.BodyClip;
                ops.Add(new PdfClipGroup(clip.Left * PixelToPointRatio, options.PageHeightPoints - clip.Bottom * PixelToPointRatio,
                    clip.Width * PixelToPointRatio, clip.Height * PixelToPointRatio, shapeOps));
            }
        }

        ops.Add(new PdfText(
            options.MarginPoints,
            options.MarginPoints - 12,
            8,
            PdfFontFace.Regular,
            FooterTextColor,
            $"FreeX portable PDF - {request.SheetName} page {request.SheetPageNumber}"));

        if (request.DisplayedComments.Count > 0)
        {
            AddDisplayedCommentOps(
                ops, request.DisplayedComments,
                new LayoutRect(0, 0, options.PageWidthPoints, options.PageHeightPoints), options.PageHeightPoints,
                sheet.PrintBlackAndWhite, PortablePdfTextMeasurer.Instance, PixelToPointRatio,
                (row, column) => new LayoutRect(
                    gridLeft + (column * columnWidth),
                    options.PageHeightPoints - gridTop + (row * options.RowHeightPoints),
                    columnWidth, options.RowHeightPoints));
        }

        return new PdfContentPage(options.PageWidthPoints, options.PageHeightPoints, ops);
    }

    internal static IReadOnlyList<PageShapeBlock> BuildLegacyShapeBlocks(Workbook workbook, Sheet sheet,
        PortablePdfPageContentPlan contentPlan, PortablePdfDocumentOptions options)
    {
        if (sheet.PrintDraftQuality || sheet.DrawingShapes.Count == 0) return [];
        var rows = contentPlan.Rows.Select(row => row.Row).ToArray();
        var columns = contentPlan.Columns.Select(column => column.Column).ToArray();
        var bodyRows = contentPlan.Rows.Where(row => row.Role == PortablePdfPageAxisRole.Body).Select(row => row.Row).ToArray();
        var bodyColumns = contentPlan.Columns.Where(column => column.Role == PortablePdfPageAxisRole.Body).Select(column => column.Column).ToArray();
        var columnWidth = ResolveColumnWidth(options.PageWidthPoints - options.MarginPoints * 2, Math.Max(1, contentPlan.ColumnCount), options);
        var measurement = new PrintGridMeasurement(0, 0, columnWidth / PixelToPointRatio, options.RowHeightPoints / PixelToPointRatio);
        return PageShapeLayoutPlanner.Build(sheet.DrawingShapes, sheet, workbook.Theme, rows, columns,
            options.MarginPoints / PixelToPointRatio, (options.MarginPoints + options.HeaderHeightPoints) / PixelToPointRatio,
            measurement, bodyRows: bodyRows, bodyColumns: bodyColumns, uniformGrid: true);
    }

    // -----------------------------------------------------------------------
    // Page-setup helpers
    // -----------------------------------------------------------------------

    private static void AddDisplayedCommentOps(
        List<PdfDrawOp> ops,
        IReadOnlyList<WorksheetDisplayedComment> comments,
        LayoutRect pageBounds,
        double pageHeight,
        bool blackAndWhite,
        ITextMeasurer measurer,
        double geometryScale,
        Func<int, int, LayoutRect> getCellBounds)
    {
        foreach (var comment in comments)
        {
            var block = PrintDisplayedCommentPlanner.BuildBlock(
                comment, getCellBounds(comment.RowIndex, comment.ColumnIndex), pageBounds, measurer, geometryScale);
            foreach (var instruction in PrintDisplayedCommentPlanner.BuildInstructions(block, blackAndWhite, measurer, geometryScale))
            {
                switch (instruction.Kind)
                {
                    case PrintPreviewPaintKind.Polygon when instruction.Points is { Count: 3 } points && instruction.Fill is { } color:
                        ops.Add(new PdfFilledTriangle(
                            points[0].X, pageHeight - points[0].Y,
                            points[1].X, pageHeight - points[1].Y,
                            points[2].X, pageHeight - points[2].Y,
                            ToPdfColor(color)));
                        break;

                    case PrintPreviewPaintKind.Rectangle:
                        var bottom = pageHeight - instruction.Top - instruction.Height;
                        if (instruction.Fill is { } fill)
                        {
                            ops.Add(new PdfFillRect(
                                instruction.Left, bottom, instruction.Width, instruction.Height, ToPdfColor(fill)));
                        }

                        if (instruction.Stroke is { } stroke)
                        {
                            ops.Add(new PdfStrokeRect(
                                instruction.Left, bottom, instruction.Width, instruction.Height,
                                ToPdfColor(stroke), instruction.StrokeThickness));
                        }

                        break;

                    case PrintPreviewPaintKind.Text:
                        AddPrintTextOp(ops, instruction, pageHeight);
                        break;
                }
            }
        }
    }

    private static void AddPrintTextOp(
        List<PdfDrawOp> ops,
        PrintPreviewPaintInstruction instruction,
        double pageHeight,
        double coordinateScale = 1.0)
    {
        var font = instruction.Font;
        ops.Add(new PdfText(
            instruction.X1 * coordinateScale,
            pageHeight - (instruction.Y1 + font.FontSize) * coordinateScale,
            font.FontSize * coordinateScale,
            ToPdfFontFace(font.Bold, font.Italic),
            ToPdfColor(font.Color),
            instruction.Text,
            font.FontFamily));
    }

    private static void DrawValidationCircle(List<PdfDrawOp> ops, LayoutRect cellBounds)
    {
        var ellipse = ValidationCircleLayoutPlanner.CalculateEllipseBounds(cellBounds);
        ops.Add(new PdfStrokeEllipse(
            ellipse.Left,
            ellipse.Top,
            ellipse.Width,
            ellipse.Height,
            ToPdfColor(ValidationCircleLayoutPlanner.StrokeColor),
            ValidationCircleLayoutPlanner.StrokeThickness));
    }

    /// <summary>
    /// Resolves the sheet's Scale%/Fit-to-pages setting to a single shrink ratio for this page, using
    /// <see cref="PagePaginationPlanner.CalculateEffectiveScalePercent"/> as the single source of truth
    /// so this PDF path can never silently disagree with the neutral pagination plan (O42) -- it feeds
    /// the same actual row/column page counts that were used to slice this sheet into pages, rather
    /// than re-deriving an independent ratio here.
    /// </summary>
    private static double ResolveScaleRatio(
        Sheet sheet,
        PortablePdfExportPlan exportPlan,
        PortablePdfExportPageRequest request)
    {
        var sheetPlan = exportPlan.ExportPrintPlan.SheetPlans[request.SheetIndex];
        var effectiveScalePercent = PagePaginationPlanner.CalculateEffectiveScalePercent(
            sheet.ScaleToFit,
            sheetPlan.RowPageCount,
            sheetPlan.ColumnPageCount);

        return Math.Max(0.1, effectiveScalePercent / 100.0);
    }

    /// <summary>
    /// Computes per-column widths and per-row heights in PDF points for the content plan.
    /// Sizes start from the sheet's actual (unscaled) column/row dimensions, are shrunk to fit
    /// <paramref name="availableWidth"/>/<paramref name="availableHeight"/> only if they would
    /// otherwise overflow the page, and are then multiplied by <paramref name="scaleRatio"/> so the
    /// sheet's Page Setup &gt; Scaling (Scale%/Fit-to-pages) always shrinks the grid geometry in
    /// direct proportion to the configured scale -- matching the WPF PrintRenderer path, which
    /// applies its ScaleTransform unconditionally once scaleRatio&lt;1, never only "on overflow".
    /// </summary>
    internal static (double[] ColWidths, double[] RowHeights, double EffectiveScaleRatio) ComputeActualGridSizes(
        Sheet sheet,
        PortablePdfPageContentPlan contentPlan,
        double availableWidth,
        double availableHeight,
        double scaleRatio)
    {
        const double layoutDpi = 96.0;
        const double ptPerPx   = SheetPdfPageSetupResolver.PdfPointsPerInch / layoutDpi;

        // Convert actual column widths from character units → pixels → points.
        var colWidthsPt = new double[contentPlan.ColumnCount];
        var totalColWidthPt = 0.0;
        for (var i = 0; i < contentPlan.Columns.Count; i++)
        {
            var col = contentPlan.Columns[i].Column;
            var chars = sheet.ColumnWidths.TryGetValue(col, out var w) && w > 0
                ? w
                : sheet.DefaultColumnWidth;
            var px  = Math.Max(4.0, ColumnWidthPixelMapper.ColumnWidthToPixels(chars));
            var pt  = px * ptPerPx;
            colWidthsPt[i]   = pt;
            totalColWidthPt += pt;
        }

        // Convert actual row heights from pixels → points.
        var rowHeightsPt = new double[contentPlan.RowCount];
        var totalRowHeightPt = 0.0;
        for (var i = 0; i < contentPlan.Rows.Count; i++)
        {
            var row = contentPlan.Rows[i].Row;
            var px  = sheet.RowHeights.TryGetValue(row, out var h) && h > 0 ? h : sheet.DefaultRowHeight;
            var pt  = Math.Max(1.0, px * ptPerPx);
            rowHeightsPt[i]   = pt;
            totalRowHeightPt += pt;
        }

        // Apply the sheet's configured Scale%/Fit-to-pages ratio directly and unconditionally first,
        // for both shrink (&lt;100%) and grow (&gt;100%) -- matching the WPF PrintRenderer path, whose
        // single ScaleTransform(scaleRatio, scaleRatio) is pushed whenever scaleRatio != 1.0
        // (PrintRenderer.HeaderFooter.cs:138), not merely when it shrinks. This is what makes
        // "Adjust to 50% normal size" visibly shrink a grid whose real size already fit the page, and
        // "Adjust to 200% normal size" visibly grow one, matching Excel: Scale% is a direct multiplier
        // on every printed element, not merely a repagination hint that only matters once content
        // overflows.
        if (scaleRatio != 1.0)
        {
            for (var i = 0; i < colWidthsPt.Length; i++)
                colWidthsPt[i] *= scaleRatio;
            for (var i = 0; i < rowHeightsPt.Length; i++)
                rowHeightsPt[i] *= scaleRatio;
            totalColWidthPt  *= scaleRatio;
            totalRowHeightPt *= scaleRatio;
        }

        // Defensive fit-to-page shrink: even after applying the configured scale, guard against
        // residual overflow (e.g. a merged/oversized row that still doesn't fit) the same way the
        // legacy path always has, but relative to the now-already-scaled sizes so a page whose
        // scaled content exactly matches the available budget is never shrunk a second time.
        // R18-print-pagination-exact-2: use a SINGLE uniform scale -- the smaller of the width and
        // height overflow ratios -- applied to BOTH axes, mirroring PrintRenderer.HeaderFooter.cs's
        // uniform scaleRatio (and Excel's own fit-to-page behavior). Shrinking width/height
        // independently distorts the aspect ratio (e.g. columns squished to fit while rows keep
        // their full scaled height), which never happens on the WPF print path this PDF path mirrors.
        var widthFitScale = totalColWidthPt > 0 && totalColWidthPt > availableWidth
            ? availableWidth / totalColWidthPt
            : 1.0;
        var heightFitScale = totalRowHeightPt > 0 && totalRowHeightPt > availableHeight
            ? availableHeight / totalRowHeightPt
            : 1.0;
        var uniformFitScale = PageGeometryRules.ResolveUniformScale(widthFitScale, heightFitScale);

        if (uniformFitScale < 1.0)
        {
            for (var i = 0; i < colWidthsPt.Length; i++)
                colWidthsPt[i] *= uniformFitScale;
            for (var i = 0; i < rowHeightsPt.Length; i++)
                rowHeightsPt[i] *= uniformFitScale;
        }

        // Surface the defensive correction to the caller so text rendered inside these cells can be
        // scaled by the SAME ratio the grid geometry actually ended up using, not just the raw
        // configured scaleRatio (see the R50 pagination-3-1 fix at the textScale call site).
        return (colWidthsPt, rowHeightsPt, scaleRatio * uniformFitScale);
    }

    /// <summary>
    /// Builds cumulative left-x positions for each column from a starting x.
    /// </summary>
    private static double[] BuildCumulative(double[] widths, double startX)
    {
        var xs = new double[widths.Length];
        var x = startX;
        for (var i = 0; i < widths.Length; i++)
        {
            xs[i] = x;
            x += widths[i];
        }

        return xs;
    }

    /// <summary>
    /// Builds bottom-y positions for each row going down from the top edge (PDF y-up).
    /// Row 0's bottom = topY - rowHeight[0]; row 1's bottom = topY - rowHeight[0] - rowHeight[1]; etc.
    /// </summary>
    private static double[] BuildCumulativeDown(double[] heights, double topY)
    {
        var ys = new double[heights.Length];
        var y = topY;
        for (var i = 0; i < heights.Length; i++)
        {
            y -= heights[i];
            ys[i] = y;
        }

        return ys;
    }

    /// <summary>
    /// Draws the row-number / column-letter heading gutter for one page, matching
    /// PrintRenderer.Headings.cs's <c>DrawPrintHeadings</c> for the WPF print path: a light-gray fill +
    /// border behind each heading cell (plus the top-left corner box), with the column letter / row
    /// number centered inside.
    /// </summary>
    private static void AddPrintHeadings(
        List<PdfDrawOp> ops,
        double contentLeft,
        double contentTop,
        double headingWidthPt,
        double headingHeightPt,
        double[] colWidths,
        double[] rowHeights,
        double[] colXs,
        double[] rowYs,
        PortablePdfPageContentPlan contentPlan,
        ITextMeasurer textMeasurer,
        double scaleRatio,
        bool rightToLeft)
    {
        var bandTop = contentTop;
        var bandBottom = contentTop - headingHeightPt;

        // Top-left corner box (blank -- no label).
        var headingLeft = rightToLeft ? contentLeft + colWidths.Sum() : contentLeft;
        ops.Add(new PdfFillRect(headingLeft, bandBottom, headingWidthPt, headingHeightPt, HeadingFillColor));
        ops.Add(new PdfStrokeRect(headingLeft, bandBottom, headingWidthPt, headingHeightPt, HeadingBorderColor, 0.4));

        // Column letters, spanning the same column widths/offsets as the cell grid.
        for (var colIndex = 0; colIndex < colXs.Length && colIndex < colWidths.Length; colIndex++)
        {
            var x = colXs[colIndex];
            var w = colWidths[colIndex];
            ops.Add(new PdfFillRect(x, bandBottom, w, headingHeightPt, HeadingFillColor));
            ops.Add(new PdfStrokeRect(x, bandBottom, w, headingHeightPt, HeadingBorderColor, 0.4));

            var label = CellAddress.NumberToColumnName(contentPlan.Columns[colIndex].Column);
            AddCenteredHeadingText(ops, label, x, w, bandBottom, headingHeightPt, textMeasurer, scaleRatio);
        }

        // Row numbers, spanning the same row heights/offsets as the cell grid.
        for (var rowIndex = 0; rowIndex < rowYs.Length && rowIndex < rowHeights.Length; rowIndex++)
        {
            var y = rowYs[rowIndex];
            var h = rowHeights[rowIndex];
            ops.Add(new PdfFillRect(headingLeft, y, headingWidthPt, h, HeadingFillColor));
            ops.Add(new PdfStrokeRect(headingLeft, y, headingWidthPt, h, HeadingBorderColor, 0.4));

            var label = contentPlan.Rows[rowIndex].Row.ToString(CultureInfo.InvariantCulture);
            AddCenteredHeadingText(ops, label, headingLeft, headingWidthPt, y, h, textMeasurer, scaleRatio);
        }
    }

    /// <summary>Centers <paramref name="label"/> horizontally and vertically inside a heading cell rect.</summary>
    private static void AddCenteredHeadingText(
        List<PdfDrawOp> ops, string label, double cellX, double cellWidth, double cellBottomY, double cellHeight,
        ITextMeasurer textMeasurer, double scaleRatio)
    {
        var fontSize = HeadingFontSize * scaleRatio;
        var textWidth = textMeasurer.Measure(
            label, null, fontSize, bold: false, italic: false).Width;
        var textX = cellX + Math.Max(0.0, (cellWidth - textWidth) / 2.0);
        var baseline = cellBottomY + Math.Max(0.0, (cellHeight - fontSize) / 2.0) + (fontSize * 0.3);
        ops.Add(new PdfText(textX, baseline, fontSize, PdfFontFace.Regular, HeaderTextColor, label));
    }

    private static void AddVectorDrawingOps(
        Workbook workbook,
        Sheet sheet,
        PortablePdfExportPlan exportPlan,
        PortablePdfExportPageRequest request,
        List<PdfDrawOp> ops,
        double pageWidthPoints,
        double pageHeightPoints,
        ITextMeasurer textMeasurer)
    {
        if (request.IsCommentSummaryPage)
            return;

        var layout = BuildPageContentLayout(workbook, sheet, exportPlan, request, textMeasurer);
        if (layout is null ||
            (layout.Charts.Count == 0 && layout.TextBoxes.Count == 0 && layout.Pictures.Count == 0 && layout.Shapes.Count == 0 && layout.OleObjects.Count == 0 && layout.FormControls.Count == 0))
        {
            return;
        }

        var scaleX = pageWidthPoints / layout.PageBounds.Width;
        var scaleY = pageHeightPoints / layout.PageBounds.Height;

        var shapeMap = layout.Shapes.ToDictionary(item => item.Id);
        var chartMap = layout.Charts.ToDictionary(item => item.Id);
        var pictureMap = layout.Pictures.ToDictionary(item => item.Id);
        var oleMap = layout.OleObjects.ToDictionary(item => item.Id);
        var textMap = layout.TextBoxes.ToDictionary(item => item.Id);
        CellColor[]? seriesPalette = null;
        if (layout.Charts.Count > 0)
        {
            seriesPalette = ChartStylePlanner.BuildExcelSeriesPalette(workbook.Theme);
        }
        foreach (var entry in layout.GetDrawingOrder())
        {
            switch (entry.Kind)
            {
                case SelectionPaneObjectKind.Shape when shapeMap.TryGetValue(entry.Id, out var shape):
                    var shapeOps = new List<PdfDrawOp>();
                    AddShapeOps(shapeOps, shape, pageHeightPoints, scaleX, scaleY, textMeasurer);
                    var clip = shape.BodyClip;
                    ops.Add(new PdfClipGroup(clip.Left * scaleX, pageHeightPoints - clip.Bottom * scaleY,
                        clip.Width * scaleX, clip.Height * scaleY, shapeOps));
                    break;
                case SelectionPaneObjectKind.Chart when chartMap.TryGetValue(entry.Id, out var chart):
                    var chartOps = new List<PdfDrawOp>();
                    if (chart.Fill is { } chartFill)
                        AddFillRect(chartOps, chart.Bounds, chartFill, pageHeightPoints, scaleX, scaleY);
                    AddStrokeRect(chartOps, chart.Bounds, chart.Outline, chart.OutlineThickness, pageHeightPoints, scaleX, scaleY);
                    var renderedWithChartLayout = AddChartPlotOps(workbook, sheet, chart, seriesPalette!, chartOps, pageHeightPoints, scaleX, scaleY, textMeasurer);
                    var chartModel = sheet.Charts.FirstOrDefault(candidate => candidate.Id == chart.Id);
                    var titleRuns = chartModel is null ? null :
                        ChartAxisTitleRuns.Read(chartModel.TitleVerbatimXml,
                            LiveChartTitleResolver.Apply(workbook, chartModel, sheet.Id).Title ?? "", workbook.Theme);
                    var titleLines = titleRuns is null ? null : SplitChartTitleRuns(titleRuns);
                    var titleLineIndex = 0;
                    foreach (var overlay in chart.TextOverlays)
                    {
                        if (overlay.Role == PrintChartTextOverlayRole.ChartTitle && titleLines is not null &&
                            titleLineIndex < titleLines.Count)
                        {
                            var line = FitRichChartTitleLine(titleLines[titleLineIndex++], overlay.Text);
                            if (line is not null)
                            {
                                AddRichChartTitleOverlay(chartOps, overlay, line, textMeasurer, pageHeightPoints, scaleX, scaleY);
                                continue;
                            }
                        }
                        var isLayoutText = overlay.Role is
                            PrintChartTextOverlayRole.LegendEntry or
                            PrintChartTextOverlayRole.CategoryTickLabel or
                            PrintChartTextOverlayRole.ValueTickLabel or
                            PrintChartTextOverlayRole.SecondaryAxisTitle or
                            PrintChartTextOverlayRole.DataLabel ||
                            overlay.Role == PrintChartTextOverlayRole.CategoryAxisTitle && chartModel?.XAxisTitleLayout is null ||
                            overlay.Role == PrintChartTextOverlayRole.ValueAxisTitle && chartModel?.YAxisTitleLayout is null ||
                            overlay.Role == PrintChartTextOverlayRole.CategoryAxisTitle && chartModel is not null &&
                                ChartAxisTitleRuns.Read(chartModel.XAxisTitleVerbatimXml, chartModel.XAxisTitle ?? "", workbook.Theme) is not null ||
                            overlay.Role == PrintChartTextOverlayRole.ValueAxisTitle && chartModel is not null &&
                                ChartAxisTitleRuns.Read(chartModel.YAxisTitleVerbatimXml, chartModel.YAxisTitle ?? "", workbook.Theme) is not null;
                        if (!renderedWithChartLayout || !isLayoutText)
                            AddTextOverlay(chartOps, overlay, pageHeightPoints, scaleX, scaleY);
                    }
                    if (chartModel is not null)
                        AddPivotChartFieldButtonOps(chartModel, chart.Bounds, textMeasurer, chartOps,
                            pageHeightPoints, scaleX, scaleY);
                    if (sheet.PrintBlackAndWhite)
                        chartOps = ChartPrintPdfColors.Apply(chartOps);
                    if (chart.BodyClip is { } chartClip)
                        ops.Add(new PdfClipGroup(chartClip.Left * scaleX, pageHeightPoints - chartClip.Bottom * scaleY,
                            chartClip.Width * scaleX, chartClip.Height * scaleY, chartOps));
                    else
                        ops.AddRange(chartOps);
                    break;
                case SelectionPaneObjectKind.Picture when pictureMap.TryGetValue(entry.Id, out var picture):
                    if (picture.OlePreview is not null)
                    {
                        OlePreviewPdfRenderer.Add(ops, picture, pageHeightPoints, scaleX, scaleY);
                        break;
                    }
                    var pictureOps = new List<PdfDrawOp>();
                    if (picture.CellRangeSnapshot is { } snapshot)
                        AddPictureCellRangeSnapshot(pictureOps, picture, snapshot, pageHeightPoints, scaleX, scaleY,
                            workbook.Theme, textMeasurer);
                    else
                        AddPictureImage(pictureOps, picture, pageHeightPoints, scaleX, scaleY);

                    IReadOnlyList<PdfDrawOp> transformedPicture = pictureOps;
                    if (picture.RotationDegrees != 0 || picture.FlipHorizontal || picture.FlipVertical)
                        transformedPicture = [new PdfRotationGroup(
                            (picture.Bounds.Left + picture.Bounds.Width / 2) * scaleX,
                            pageHeightPoints - (picture.Bounds.Top + picture.Bounds.Height / 2) * scaleY,
                            picture.RotationDegrees, pictureOps, picture.FlipHorizontal, picture.FlipVertical)];
                    if (picture.BodyClip is { } pictureClip)
                        ops.Add(new PdfClipGroup(pictureClip.Left * scaleX, pageHeightPoints - pictureClip.Bottom * scaleY,
                            pictureClip.Width * scaleX, pictureClip.Height * scaleY, transformedPicture));
                    else
                        ops.AddRange(transformedPicture);
                    break;
                case SelectionPaneObjectKind.OleObject when oleMap.TryGetValue(entry.Id, out var ole):
                    AddOleObjectOps(ops, ole, pageHeightPoints, scaleX, scaleY);
                    break;
                case SelectionPaneObjectKind.TextBox when textMap.TryGetValue(entry.Id, out var textBox):
                    var textBoxOps = new List<PdfDrawOp>();
                    AddTextBoxOps(textBoxOps, textBox, pageHeightPoints, scaleX, scaleY, textMeasurer);
                    if (textBox.BodyClip is { } textBoxClip)
                        ops.Add(new PdfClipGroup(textBoxClip.Left * scaleX, pageHeightPoints - textBoxClip.Bottom * scaleY,
                            textBoxClip.Width * scaleX, textBoxClip.Height * scaleY, textBoxOps));
                    else
                        ops.AddRange(textBoxOps);
                    break;
            }
        }
        foreach (var control in layout.FormControls)
        {
            var controlOps = new List<PdfDrawOp>();
            foreach (var instruction in PrintFormControlPlanner.BuildInstructions(control, layout.PrintBlackAndWhite))
            {
                var painted = new List<PdfDrawOp>();
                AddFormControlInstruction(painted, instruction, pageHeightPoints, scaleX, scaleY, textMeasurer);
                if (instruction.Clip is { } clip && clip.Width > 0 && clip.Height > 0)
                    controlOps.Add(new PdfClipGroup(clip.Left * scaleX, pageHeightPoints - clip.Bottom * scaleY,
                        clip.Width * scaleX, clip.Height * scaleY, painted));
            }
            ops.AddRange(controlOps);
        }
    }

    private static void AddFormControlInstruction(
        List<PdfDrawOp> ops, PrintPreviewPaintInstruction instruction, double pageHeight,
        double scaleX, double scaleY, ITextMeasurer measurer)
    {
        double X(double x) => x * scaleX;
        double Y(double y) => pageHeight - y * scaleY;
        var width = instruction.Width * scaleX;
        var height = instruction.Height * scaleY;
        var bottom = Y(instruction.Top + instruction.Height);
        var strokeWidth = instruction.StrokeThickness * Math.Min(scaleX, scaleY);
        switch (instruction.Kind)
        {
            case PrintPreviewPaintKind.Rectangle:
                if (instruction.Fill is { } fill)
                    ops.Add(new PdfFillRect(X(instruction.Left), bottom, width, height, ToPdfColor(fill)));
                if (instruction.Stroke is { } stroke)
                    ops.Add(new PdfStrokeRect(X(instruction.Left), bottom, width, height, ToPdfColor(stroke), strokeWidth));
                break;
            case PrintPreviewPaintKind.Ellipse:
                if (instruction.Fill is { } ellipseFill)
                    ops.Add(new PdfFillEllipse(X(instruction.Left), bottom, width, height, ToPdfColor(ellipseFill)));
                if (instruction.Stroke is { } ellipseStroke)
                    ops.Add(new PdfStrokeEllipse(X(instruction.Left), bottom, width, height, ToPdfColor(ellipseStroke), strokeWidth));
                break;
            case PrintPreviewPaintKind.Line when instruction.Stroke is { } line:
                ops.Add(new PdfLine(X(instruction.X1), Y(instruction.Y1), X(instruction.X2), Y(instruction.Y2),
                    ToPdfColor(line), strokeWidth));
                break;
            case PrintPreviewPaintKind.Polygon when instruction.Points is { Count: 3 } points && instruction.Fill is { } polygon:
                ops.Add(new PdfFilledTriangle(X(points[0].X), Y(points[0].Y), X(points[1].X), Y(points[1].Y),
                    X(points[2].X), Y(points[2].Y), ToPdfColor(polygon)));
                break;
            case PrintPreviewPaintKind.Text:
                var font = instruction.Font;
                var textWidth = measurer.Measure(instruction.Text, font.FontFamily, font.FontSize, font.Bold, font.Italic).Width;
                var offset = instruction.Alignment switch
                {
                    PageTextAlignment.Center => Math.Max(0, (instruction.Width - textWidth) / 2),
                    PageTextAlignment.Right => Math.Max(0, instruction.Width - textWidth),
                    _ => 0
                };
                ops.Add(new PdfText(X(instruction.Left + offset), Y(instruction.Top + font.FontSize),
                    font.FontSize * scaleY, ToPdfFontFace(font.Bold, font.Italic), ToPdfColor(font.Color),
                    instruction.Text, font.FontFamily));
                break;
        }
    }

    private static void AddTextBoxOps(List<PdfDrawOp> output, PageTextBoxBlock box, double pageHeight,
        double scaleX, double scaleY, ITextMeasurer textMeasurer)
    {
        var frame = new List<PdfDrawOp>();
        if (box.Fill is { } fill)
            AddFillRect(frame, box.Bounds, fill, pageHeight, scaleX, scaleY, box.FillAlpha / 255d);
        if (box.Outline is { } outline)
            AddStrokeRect(frame, box.Bounds, outline, box.OutlineThickness, pageHeight, scaleX, scaleY);

        var centerX = (box.Bounds.Left + box.Bounds.Width / 2) * scaleX;
        var centerY = pageHeight - (box.Bounds.Top + box.Bounds.Height / 2) * scaleY;
        if (Math.Abs(box.RotationDegrees) > 0.0001 || box.FlipHorizontal || box.FlipVertical)
            output.Add(new PdfRotationGroup(centerX, centerY, box.RotationDegrees, frame, box.FlipHorizontal, box.FlipVertical));
        else
            output.AddRange(frame);
        if (string.IsNullOrEmpty(box.Text))
            return;

        if (box.RichText is { } rich)
        {
            AddTextBoxRichTextOps(output, box, rich, pageHeight, scaleX, scaleY, textMeasurer);
            return;
        }

        var font = box.Font;
        var lineHeight = textMeasurer.Measure("Ag", font.FontFamily, font.FontSize, font.Bold, font.Italic).Height;
        if (!double.IsFinite(lineHeight) || lineHeight <= 0)
            lineHeight = font.FontSize;
        var lines = WrapShapeText(box.Text, font, box.TextBounds.Width, true, textMeasurer);
        var available = Math.Max(0, box.TextBounds.Height);
        var totalHeight = Math.Min(available, lines.Count * lineHeight);
        var top = box.TextBounds.Top + (box.VerticalAlignment switch
        {
            DrawingShapeTextVAnchor.Middle => Math.Max(0, (available - totalHeight) / 2),
            DrawingShapeTextVAnchor.Bottom => Math.Max(0, available - totalHeight),
            _ => 0
        });
        var textOps = new List<PdfDrawOp>();
        for (var index = 0; index < lines.Count && index * lineHeight < available; index++)
        {
            var line = lines[index];
            var width = textMeasurer.Measure(line, font.FontFamily, font.FontSize, font.Bold, font.Italic).Width;
            var left = box.TextBounds.Left + (box.HorizontalAlignment switch
            {
                DrawingShapeTextHAlign.Center => Math.Max(0, (box.TextBounds.Width - width) / 2),
                DrawingShapeTextHAlign.Right => Math.Max(0, box.TextBounds.Width - width),
                _ => 0
            });
            var size = Math.Max(1, font.FontSize * scaleY);
            textOps.Add(new PdfText(left * scaleX, pageHeight - ((top + index * lineHeight) * scaleY + size),
                size, ToPdfFontFace(font.Bold, font.Italic),
                box.ForceBlackText ? PdfColor.Black : ToPdfColor(font.Color), line, font.FontFamily));
        }
        if (Math.Abs(box.RotationDegrees) > 0.0001)
        {
            var clip = new PdfClipGroup(box.TextBounds.Left * scaleX, pageHeight - box.TextBounds.Bottom * scaleY,
                box.TextBounds.Width * scaleX, box.TextBounds.Height * scaleY, textOps);
            output.Add(new PdfRotationGroup(centerX, centerY, box.RotationDegrees, [clip]));
        }
        else
            output.AddRange(textOps);
    }

    private static void AddTextBoxRichTextOps(List<PdfDrawOp> output, PageTextBoxBlock box,
        IReadOnlyList<ResolvedShapeTextParagraph> paragraphs, double pageHeight, double scaleX, double scaleY,
        ITextMeasurer measurer)
    {
        var bounds = box.TextBounds;
        var defaultFont = new PageTextFont(box.DefaultTextFamily ?? box.Font.FontFamily,
            12 * box.TextScale, false, false, new PresentationRgb(0, 0, 0));
        var lines = ShapeRichTextLayout.Layout(paragraphs, defaultFont, box.TextScale, bounds.Width, true, measurer);
        var height = lines.Sum(line => line.Height);
        var y = bounds.Top + (box.VerticalAlignment switch
        {
            DrawingShapeTextVAnchor.Middle => Math.Max(0, (bounds.Height - height) / 2),
            DrawingShapeTextVAnchor.Bottom => Math.Max(0, bounds.Height - height),
            _ => 0
        });
        var textOps = new List<PdfDrawOp>();
        foreach (var line in lines)
        {
            if (y >= bounds.Bottom) break;
            var x = bounds.Left + (line.Alignment switch
            {
                DrawingShapeTextHAlign.Center => Math.Max(0, (bounds.Width - line.Width) / 2),
                DrawingShapeTextHAlign.Right => Math.Max(0, bounds.Width - line.Width),
                _ => 0
            });
            foreach (var visual in ShapeRichTextLayout.VisualRuns(line, measurer))
            {
                var run = visual.Run;
                var baseline = pageHeight - (y + line.Baseline - run.BaselineShift) * scaleY;
                var color = box.ForceBlackText ? PdfColor.Black : ToPdfColor(run.Font.Color);
                if (run.Visible)
                {
                    textOps.Add(CreateRichTextPdfText(run, x, baseline, color, visual.RightToLeft, scaleX, scaleY, measurer));
                    if (run.Underline && run.Width > 0)
                    {
                        var underlineY = baseline - run.Font.FontSize * scaleY * 0.1;
                        textOps.Add(new PdfLine(x * scaleX, underlineY, (x + run.Width) * scaleX, underlineY,
                            color, Math.Max(0.25, run.Font.FontSize * scaleY / 16)));
                        if (run.DoubleUnderline)
                        {
                            var secondY = underlineY - Math.Max(0.5, run.Font.FontSize * scaleY * 0.12);
                            textOps.Add(new PdfLine(x * scaleX, secondY, (x + run.Width) * scaleX, secondY,
                                color, Math.Max(0.25, run.Font.FontSize * scaleY / 16)));
                        }
                    }
                }
                x += run.Width;
            }
            y += line.Height;
        }
        var clip = new PdfClipGroup(bounds.Left * scaleX, pageHeight - bounds.Bottom * scaleY,
            bounds.Width * scaleX, bounds.Height * scaleY, textOps);
        if (Math.Abs(box.RotationDegrees) > 0.0001)
            output.Add(new PdfRotationGroup((box.Bounds.Left + box.Bounds.Width / 2) * scaleX,
                pageHeight - (box.Bounds.Top + box.Bounds.Height / 2) * scaleY, box.RotationDegrees,
                [clip]));
        else output.Add(clip);
    }

    private static List<PdfTextCluster> ShapeWordArtLine(string text, string? family, PdfFontFace face,
        double size, bool rightToLeft, ITextMeasurer measurer)
    {
        if (measurer is IPdfBidirectionalTextShaper bidi &&
            bidi.GetVisualRuns(text, rightToLeft) is { Count: > 0 } runs)
        {
            var result = new List<PdfTextCluster>();
            var covered = new bool[text.Length];
            foreach (var run in runs)
            {
                if (run.Start < 0 || run.Length <= 0 || run.Start > text.Length - run.Length)
                    return Fallback();
                for (var i = run.Start; i < run.Start + run.Length; i++)
                {
                    if (covered[i]) return Fallback();
                    covered[i] = true;
                }
                var clusters = bidi.ShapeDirectionalClusters(text.Substring(run.Start, run.Length),
                    family, face, size, run.RightToLeft);
                if (clusters.Count == 0) return Fallback();
                result.AddRange(clusters.Select(cluster => cluster.TextOffset < 0
                    ? cluster : cluster with { TextOffset = run.Start + cluster.TextOffset }));
            }
            if (covered.All(value => value)) return result;
        }
        return Fallback();

        List<PdfTextCluster> Fallback() => measurer is IPdfTextClusterShaper shaper
            ? shaper.ShapeClusters(text, family, face, size).ToList() : [];
    }

    private static PdfText CreateRichTextPdfText(ShapeTextLayoutRun run, double x, double baseline, PdfColor color,
        bool? rightToLeft, double scaleX, double scaleY, ITextMeasurer measurer)
    {
        var fontSize = Math.Max(1, run.Font.FontSize * scaleY);
        var face = ToPdfFontFace(run.Font.Bold, run.Font.Italic);
        var text = new PdfText(x * scaleX, baseline, fontSize, face, color, run.Text, run.Font.FontFamily);
        var ratio = scaleX / scaleY;
        if (rightToLeft is { } direction && measurer is IPdfDirectionalTextClusterShaper shaper &&
            run.Font.FontSize > 0 && double.IsFinite(ratio) && ratio > 0)
        {
            var clusters = shaper.ShapeDirectionalClusters(run.Text, run.Font.FontFamily, face, run.Font.FontSize, direction);
            if (clusters.Count > 0 && clusters.All(cluster => cluster.Glyphs.Count > 0))
                return PositionPdfGlyphs(text, clusters, run.Font.FontSize, ratio);
        }
        return rightToLeft == true ? ShapePdfText(text, run.Font.FontSize, ratio, measurer) : text;
    }

    private static PdfText ShapePdfText(PdfText text, double layoutFontSize, double horizontalRatio, ITextMeasurer measurer)
    {
        if (measurer is not IPdfTextClusterShaper shaper || layoutFontSize <= 0 ||
            !double.IsFinite(horizontalRatio) || horizontalRatio <= 0)
            return text;

        var clusters = shaper.ShapeClusters(text.Text, text.FontFamily, text.Face, layoutFontSize);
        if (clusters.Count == 0 || clusters.Any(cluster => cluster.Glyphs.Count == 0))
            return text;

        return PositionPdfGlyphs(text, clusters, layoutFontSize, horizontalRatio);
    }

    private static PdfText PositionPdfGlyphs(PdfText text, IReadOnlyList<PdfTextCluster> clusters,
        double layoutFontSize, double horizontalRatio)
    {
        var glyphs = new List<PdfGlyphPlacement>();
        double cursor = 0;
        foreach (var cluster in clusters)
        {
            foreach (var glyph in cluster.Glyphs)
                glyphs.Add(glyph with { X = (cursor / layoutFontSize + glyph.X) * horizontalRatio, TextOffset = cluster.TextOffset });
            cursor += cluster.Width;
        }
        return text with { Glyphs = glyphs };
    }

    private static void AddShapeOps(List<PdfDrawOp> output, PageShapeBlock shape, double pageHeight, double scaleX, double scaleY, ITextMeasurer textMeasurer)
    {
        PdfPathPoint Point(Free.Shared.Drawing.LayoutPoint point) => new(point.X * scaleX, pageHeight - point.Y * scaleY);
        var children = new List<PdfDrawOp>();
        foreach (var (contour, isArrowhead) in shape.Geometry.Contours.Select(item => (item, false))
                     .Concat(shape.Arrowheads.SelectMany(arrow => arrow.Contours).Select(item => (item, true))))
        {
            var segments = new List<PdfPathSegment>();
            var previous = contour.Start;
            foreach (var segment in contour.Segments)
            {
                var pieces = segment.Kind == Free.Shared.Drawing.ShapeSegmentKind.Arc
                    ? Free.Shared.Drawing.ShapeArcToBezier.Convert(previous, segment)
                    : [segment];
                foreach (var piece in pieces)
                    segments.Add(piece.Kind == Free.Shared.Drawing.ShapeSegmentKind.CubicBezier
                        ? PdfPathSegment.BezierTo(Point(piece.Control1), Point(piece.Control2), Point(piece.End))
                        : PdfPathSegment.LineTo(Point(piece.End)));
                previous = segment.End;
            }
            var paint = shape.Appearance.Paint;
            var path = new PdfPathContour(Point(contour.Start), segments, contour.Closed);
            if (isArrowhead)
            {
                children.Add(new PdfPath([path], shape.BlackAndWhite ? PdfColor.Black : ToPdfColor(paint.Outline), null, 0));
                continue;
            }
            var strokeWidth = paint.HasOutline ? shape.Appearance.Outline.ThicknessDip * (scaleX + scaleY) / 2 : 0;
            var dash = Enum.TryParse<Free.Shared.Drawing.DrawingMlPresetDash>(shape.Appearance.Outline.Dash.ToString(), out var preset)
                && Free.Shared.Drawing.DrawingMlPresetDashPattern.Get(preset) is { } pattern
                ? new PdfDashPattern(pattern.Select(value => value * strokeWidth).ToArray()) : null;
            var fill = contour.Filled && paint.HasFill && !shape.BlackAndWhite ? ToPdfColor(paint.Fill) : (PdfColor?)null;
            var stroke = paint.HasOutline ? shape.BlackAndWhite ? PdfColor.Black : ToPdfColor(paint.Outline) : (PdfColor?)null;
            if (fill is not null && shape.Appearance.FillGradient is { } gradient)
            {
                var left = shape.Bounds.Left * scaleX;
                var right = shape.Bounds.Right * scaleX;
                var top = pageHeight - shape.Bounds.Top * scaleY;
                var bottom = pageHeight - shape.Bounds.Bottom * scaleY;
                var (startX, startY, endX, endY) = gradient.Direction switch
                {
                    DrawingShapeGradientDirection.Horizontal => (left, top, right, top),
                    DrawingShapeGradientDirection.Vertical => (left, top, left, bottom),
                    DrawingShapeGradientDirection.DiagonalUp => (left, bottom, right, top),
                    _ => (left, top, right, bottom)
                };
                var gradientFill = new PdfLinearGradient(startX, startY, endX, endY,
                    [new PdfGradientStop(0, fill.Value), new PdfGradientStop(1, ToPdfColor(gradient.EndColor))]);
                children.Add(new PdfPathLinearGradient([path], gradientFill, fill, null, stroke, strokeWidth, dash));
            }
            else children.Add(new PdfPath([path], fill, stroke, strokeWidth, dash));
        }
        var transform = shape.Appearance.Transform;
        var centerX = (shape.Bounds.Left + shape.Bounds.Width / 2) * scaleX;
        var centerY = pageHeight - (shape.Bounds.Top + shape.Bounds.Height / 2) * scaleY;
        var painted = AddShapePdfEffects(shape, children, pageHeight, scaleX, scaleY);
        output.Add(new PdfRotationGroup(centerX, centerY, transform.RotationDegrees,
            painted, transform.FlipHorizontal, transform.FlipVertical));
        if (shape.RichText is { } rich)
        {
            AddShapeRichTextOps(output, shape, rich, pageHeight, scaleX, scaleY, textMeasurer);
        }
        else if (!string.IsNullOrWhiteSpace(shape.Text))
        {
            var fontSize = Math.Max(1, shape.TextFont.FontSize * scaleY);
            var leftInset = shape.EffectiveTextInsets.Left;
            var rightInset = shape.EffectiveTextInsets.Right;
            var topInset = shape.EffectiveTextInsets.Top;
            var bottomInset = shape.EffectiveTextInsets.Bottom;
            var availableWidth = Math.Max(0, shape.Bounds.Width - leftInset - rightInset);
            var availableHeight = Math.Max(0, shape.Bounds.Height - topInset - bottomInset);
            var lineHeight = textMeasurer.Measure("Ag", shape.TextFont.FontFamily, shape.TextFont.FontSize, shape.TextFont.Bold, shape.TextFont.Italic).Height;
            if (!double.IsFinite(lineHeight) || lineHeight <= 0) lineHeight = shape.TextFont.FontSize;
            var lines = WrapShapeText(shape.Text, shape.TextFont, availableWidth, shape.TextWrap, textMeasurer);
            var totalHeight = lines.Count * lineHeight;
            var textTop = shape.TextVerticalAlignment switch
            {
                DrawingShapeTextVAnchor.Middle => shape.Bounds.Top + topInset + Math.Max(0, (availableHeight - totalHeight) / 2),
                DrawingShapeTextVAnchor.Bottom => shape.Bounds.Bottom - bottomInset - Math.Min(availableHeight, totalHeight),
                _ => shape.Bounds.Top + topInset
            };
            var textOps = new List<PdfDrawOp>();
            PdfLinearGradient? wordArtGradient = null;
            if (!shape.BlackAndWhite && shape.WordArt is { Color: { } start, GradientEndColor: { } end } art && !art.HasNoFill)
            {
                var angle = (art.GradientAngle % 21600000) / 60000d * Math.PI / 180;
                var dx = Math.Cos(angle);
                var dy = -Math.Sin(angle);
                var extent = (Math.Abs(shape.Bounds.Width * scaleX * dx) + Math.Abs(shape.Bounds.Height * scaleY * dy)) / 2;
                var cx = (shape.Bounds.Left + shape.Bounds.Width / 2) * scaleX;
                var cy = pageHeight - (shape.Bounds.Top + shape.Bounds.Height / 2) * scaleY;
                wordArtGradient = new PdfLinearGradient(cx - dx * extent, cy - dy * extent, cx + dx * extent, cy + dy * extent,
                    [new PdfGradientStop(0, new PdfColor(start.R, start.G, start.B)), new PdfGradientStop(1, new PdfColor(end.R, end.G, end.B))]);
            }
            PdfText ApplyWordArt(PdfText textOp)
            {
                if (shape.WordArt is { } wordArt)
                    return textOp with
                    {
                        FillText = !wordArt.HasNoFill,
                        FillGradient = wordArtGradient,
                        Color = shape.BlackAndWhite ? PdfColor.Black : wordArt.Color is { } color ? new PdfColor(color.R, color.G, color.B) : textOp.Color,
                        StrokeColor = wordArt.OutlineColor is { } outline
                            ? shape.BlackAndWhite ? PdfColor.Black : new PdfColor(outline.R, outline.G, outline.B) : null,
                        StrokeWidth = (wordArt.OutlineWidthPoints > 0 ? wordArt.OutlineWidthPoints * (96d / 72) : 0.5 * (96d / 72)) * scaleY
                    };
                return textOp;
            }

            if (shape.WordArt is not null && WordArtWarpPlanner.Supports(shape.WordArtWarpPreset) &&
                availableWidth > 0 && availableHeight > 0)
            {
                var amplitude = WordArtWarpPlanner.Amplitude(availableWidth, availableHeight);
                var envelope = WordArtWarpPlanner.IsEnvelope(shape.WordArtWarpPreset);
                var size = Math.Max(1, envelope ? shape.TextFont.FontSize :
                    Math.Min(shape.TextFont.FontSize, (availableHeight - 2 * amplitude) * 0.90));
                var measuredHeight = textMeasurer.Measure("Ag", shape.TextFont.FontFamily, size,
                    shape.TextFont.Bold, shape.TextFont.Italic).Height;
                if (!double.IsFinite(measuredHeight) || measuredHeight <= 0) measuredHeight = size;
                var warpLines = shape.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                for (var lineIndex = 0; lineIndex < warpLines.Length; lineIndex++)
                {
                    var face = ToPdfFontFace(shape.TextFont.Bold, shape.TextFont.Italic);
                    var rightToLeft = lineIndex < shape.WordArtParagraphDirections.Count &&
                        shape.WordArtParagraphDirections[lineIndex];
                    var glyphs = ShapeWordArtLine(warpLines[lineIndex], shape.TextFont.FontFamily, face, size,
                        rightToLeft, textMeasurer);
                    if (glyphs.Count == 0)
                    {
                        var elements = StringInfo.GetTextElementEnumerator(warpLines[lineIndex]);
                        while (elements.MoveNext())
                        {
                            var element = elements.GetTextElement();
                            var width = textMeasurer.Measure(element, shape.TextFont.FontFamily, size, shape.TextFont.Bold, shape.TextFont.Italic).Width;
                            glyphs.Add(new PdfTextCluster(element, width, []));
                        }
                    }
                    var naturalWidth = glyphs.Sum(glyph => glyph.Width);
                    if (naturalWidth > 0 && double.IsFinite(naturalWidth))
                    {
                        var circular = WordArtWarpPlanner.IsCircular(shape.WordArtWarpPreset)
                            ? new WordArtCircularPath(shape.WordArtWarpPreset!, availableWidth, availableHeight, measuredHeight,
                                shape.WordArtWarpAdjustValues, warpLines.Length) : null;
                        var horizontalScale = (circular?.Length ?? availableWidth) / naturalWidth;
                        var button = WordArtWarpPlanner.IsButton(shape.WordArtWarpPreset)
                            ? new WordArtButtonPaths(shape.WordArtWarpPreset!, availableWidth, availableHeight, shape.WordArtWarpAdjustValues) : null;
                        var waveOffset = WordArtWarpPlanner.WaveHorizontalOffset(shape.WordArtWarpPreset, shape.WordArtWarpAdjustValues);
                        var baseline = shape.Bounds.Top + topInset + (availableHeight + size * 0.6) / 2;
                        double cursor = 0;
                        foreach (var cluster in glyphs)
                        {
                            var (element, width, _) = cluster;
                            var center = cursor + width * horizontalScale / 2;
                            double glyphSize = size, angle = 0, glyphBaseline, shear = 0, glyphScaleX = horizontalScale;
                            var glyphX = cursor;
                            double? warpPivotX = null;
                            if (button is not null)
                            {
                                var point = button.Map((cursor / horizontalScale + width / 2) / naturalWidth,
                                    Math.Clamp(0.5 + size * 0.3 / measuredHeight, 0, 1), lineIndex, warpLines.Length,
                                    naturalWidth, measuredHeight);
                                if (Math.Abs(point.ScaleY) < 0.000001 || point.ScaleX < 0.000001)
                                {
                                    cursor += width * horizontalScale;
                                    continue;
                                }
                                var flip = point.ScaleY < 0;
                                glyphSize = size * Math.Abs(point.ScaleY);
                                glyphScaleX = point.ScaleX * (flip ? -1 : 1);
                                angle = Math.Atan2(Math.Sin(point.Angle) * scaleY, Math.Cos(point.Angle) * scaleX) * 180 / Math.PI
                                    + (flip ? 180 : 0);
                                shear = -point.Shear * scaleX / scaleY;
                                glyphX = point.X - width * glyphScaleX / 2;
                                warpPivotX = point.X;
                                glyphBaseline = shape.Bounds.Top + topInset + point.Y;
                            }
                            else if (circular is not null)
                            {
                                var point = circular.Baseline((cursor / horizontalScale + width / 2) / naturalWidth,
                                    Math.Clamp(0.5 + size * 0.3 / measuredHeight, 0, 1), lineIndex);
                                glyphX = point.X - width * horizontalScale / 2;
                                glyphBaseline = shape.Bounds.Top + topInset + point.Y;
                                glyphSize = size * point.Height / measuredHeight;
                                if (glyphSize <= 0.000001)
                                {
                                    cursor += width * horizontalScale;
                                    continue;
                                }
                                angle = Math.Atan2(Math.Sin(point.Angle) * scaleY, Math.Cos(point.Angle) * scaleX) * 180 / Math.PI;
                            }
                            else if (envelope)
                            {
                                var (top, bottom) = WordArtWarpPlanner.LineEnvelope(
                                    shape.WordArtWarpPreset!, center / availableWidth, availableWidth, availableHeight,
                                    shape.WordArtWarpAdjustValues, lineIndex, warpLines.Length);
                                var height = (bottom - top) * availableHeight;
                                if (height <= 0.000001)
                                {
                                    cursor += width * horizontalScale;
                                    continue;
                                }
                                glyphSize = size * height / measuredHeight;
                                var baselineFraction = Math.Clamp(0.5 + size * 0.3 / measuredHeight, 0, 1);
                                glyphBaseline = shape.Bounds.Top + topInset + top * availableHeight + height * baselineFraction;
                                if (waveOffset != 0 && height > 0)
                                {
                                    glyphX = availableWidth * WordArtWarpPlanner.WaveBaselineX(
                                        cursor / availableWidth, waveOffset, baselineFraction);
                                    glyphScaleX *= 1 - Math.Abs(waveOffset);
                                    shear = -waveOffset * availableWidth / height * scaleX / scaleY;
                                }
                                else if (shape.WordArtWarpPreset is "textFadeUp" or "textFadeDown")
                                {
                                    var taper = WordArtWarpPlanner.VerticalFade(shape.WordArtWarpPreset,
                                        center / availableWidth, baselineFraction, availableWidth, availableHeight,
                                        shape.WordArtWarpAdjustValues);
                                    var glyphStart = WordArtWarpPlanner.VerticalFade(shape.WordArtWarpPreset,
                                        cursor / availableWidth, baselineFraction, availableWidth, availableHeight,
                                        shape.WordArtWarpAdjustValues);
                                    glyphX = availableWidth * glyphStart.X;
                                    glyphScaleX *= taper.Scale;
                                    shear = -taper.Shear * scaleX / scaleY;
                                }
                            }
                            else
                            {
                                var (offset, slope) = WordArtWarpPlanner.Curve(shape.WordArtWarpPreset!, center / availableWidth);
                                glyphBaseline = baseline + amplitude * offset;
                                angle = Math.Atan(amplitude * slope / availableWidth * scaleY / scaleX) * 180 / Math.PI;
                            }
                            var y = pageHeight - glyphBaseline * scaleY;
                            var x = (shape.Bounds.Left + leftInset + glyphX) * scaleX;
                            if (!string.IsNullOrWhiteSpace(element))
                            {
                                var glyph = ApplyWordArt(new PdfText(x, y, glyphSize * scaleY,
                                    ToPdfFontFace(shape.TextFont.Bold, shape.TextFont.Italic),
                                    shape.BlackAndWhite ? PdfColor.Black : ToPdfColor(shape.TextFont.Color),
                                    element, shape.TextFont.FontFamily)
                                {
                                    HorizontalScale = glyphScaleX * size / glyphSize * scaleX / scaleY,
                                    HorizontalShear = shear,
                                    Glyphs = cluster.Glyphs.Count > 0 ? cluster.Glyphs : null
                                });
                                var pivot = (shape.Bounds.Left + leftInset + (warpPivotX ?? (glyphX + width * horizontalScale / 2))) * scaleX;
                                textOps.Add(new PdfRotationGroup(pivot, y, angle, [glyph]));
                            }
                            cursor += width * horizontalScale;
                        }
                    }
                }
            }
            else
            {
                var sourceText = shape.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
                var sourceOffset = 0;
                for (var index = 0; index < lines.Count && index * lineHeight < availableHeight; index++)
                {
                    var line = lines[index];
                    var lineStart = sourceText.IndexOf(line, sourceOffset, StringComparison.Ordinal);
                    var paragraphIndex = lineStart >= 0 ? sourceText.Take(lineStart).Count(c => c == '\n') : index;
                    if (lineStart >= 0) sourceOffset = lineStart + line.Length;
                    var direction = paragraphIndex < shape.WordArtParagraphDirections.Count &&
                        shape.WordArtParagraphDirections[paragraphIndex];
                    var face = ToPdfFontFace(shape.TextFont.Bold, shape.TextFont.Italic);
                    var clusters = shape.WordArt is not null
                        ? ShapeWordArtLine(line, shape.TextFont.FontFamily, face, shape.TextFont.FontSize, direction, textMeasurer)
                        : [];
                    var hasGlyphs = clusters.Count > 0 && clusters.All(cluster => cluster.Glyphs.Count > 0 &&
                        double.IsFinite(cluster.Width) && cluster.Width >= 0);
                    var lineWidth = hasGlyphs ? clusters.Sum(cluster => cluster.Width) :
                        textMeasurer.Measure(line, shape.TextFont.FontFamily, shape.TextFont.FontSize, shape.TextFont.Bold, shape.TextFont.Italic).Width;
                    var left = shape.TextHorizontalAlignment switch
                    {
                        DrawingShapeTextHAlign.Center => shape.Bounds.Left + leftInset + Math.Max(0, (availableWidth - lineWidth) / 2),
                        DrawingShapeTextHAlign.Right => shape.Bounds.Right - rightInset - Math.Min(availableWidth, lineWidth),
                        _ => shape.Bounds.Left + leftInset
                    };
                    var textOp = new PdfText(left * scaleX, pageHeight - ((textTop + index * lineHeight) * scaleY + fontSize), fontSize,
                        ToPdfFontFace(shape.TextFont.Bold, shape.TextFont.Italic), shape.BlackAndWhite ? PdfColor.Black : ToPdfColor(shape.TextFont.Color),
                        line, shape.TextFont.FontFamily);
                    if (hasGlyphs && scaleY > 0 && scaleX > 0)
                        textOp = PositionPdfGlyphs(textOp, clusters, shape.TextFont.FontSize, scaleX / scaleY);
                    textOp = ApplyWordArt(textOp);
                    textOps.Add(textOp);
                    if (shape.TextUnderline && lineWidth > 0)
                    {
                        var underlineY = textOp.Y - fontSize * 0.1;
                        textOps.Add(new PdfLine(left * scaleX, underlineY, (left + lineWidth) * scaleX, underlineY,
                            textOp.Color, Math.Max(0.25, fontSize / 16)));
                    }
                }
            }
            var clip = new PdfClipGroup(shape.Bounds.Left * scaleX, pageHeight - shape.Bounds.Bottom * scaleY,
                shape.Bounds.Width * scaleX, shape.Bounds.Height * scaleY, textOps);
            output.Add(new PdfRotationGroup(centerX, centerY, transform.RotationDegrees, [clip]));
        }
    }

    private static IReadOnlyList<PdfDrawOp> AddShapePdfEffects(
        PageShapeBlock shape, IReadOnlyList<PdfDrawOp> body, double pageHeight, double scaleX, double scaleY)
    {
        if (shape.Effect is not { } effect || body.Count == 0) return body;

        var result = new List<PdfDrawOp>();
        var x = shape.Bounds.Left * scaleX;
        var y = pageHeight - shape.Bounds.Bottom * scaleY;
        var width = shape.Bounds.Width * scaleX;
        var height = shape.Bounds.Height * scaleY;
        var unit = (scaleX + scaleY) / 2;
        PdfColor Color(CellColor? color) => shape.BlackAndWhite || color is null ? PdfColor.Black : ToPdfColor(color.Value);
        void Add(PdfEffectKind kind, PdfEffectParameters parameters) =>
            result.Add(new PdfEffectGroup(kind, x, y, width, height, parameters, body));

        if (effect.HasShadow)
            Add(PdfEffectKind.Shadow, new(Color(effect.Color), effect.Opacity, effect.BlurRadius * unit,
                effect.OffsetX * scaleX, -effect.OffsetY * scaleY));
        else if (effect.HasGlow)
            Add(PdfEffectKind.Glow, new(Color(effect.Color), effect.Opacity, effect.BlurRadius * unit));
        else if (effect.HasSoftEdges)
            Add(PdfEffectKind.SoftEdge, new(null, effect.Opacity, effect.BlurRadius * unit));
        else if (effect.ThemeEffect is { } theme)
        {
            if (theme.HasShadow)
                Add(PdfEffectKind.Shadow, new(PdfColor.Black, theme.ShadowOpacity, 4 * unit,
                    theme.ShadowOffsetX * scaleX, -theme.ShadowOffsetY * scaleY));
            else if (theme.HasGlow)
                Add(PdfEffectKind.Glow, new(Color(theme.GlowColor ?? new CellColor(91, 155, 213)), theme.GlowOpacity, theme.GlowRadius * unit));
            else if (theme.HasSoftEdge)
                Add(PdfEffectKind.SoftEdge, new(null, 0.34, theme.SoftEdgeRadius * unit));
        }

        var themeEffect = effect.ThemeEffect;
        var (reflection, bevel, threeD) = ShapeEffectGeometryPlanner.ResolveGeometryEffects(effect.Preset, themeEffect);
        if (reflection)
        {
            var authored = effect.Preset == DrawingShapeEffectPreset.Reflection;
            Add(PdfEffectKind.Reflection, new(null,
                authored ? ShapeEffectGeometryPlanner.AuthoredReflectionStartOpacity : themeEffect!.ReflectionStartOpacity,
                0, ReflectionGap: (authored ? ShapeEffectGeometryPlanner.AuthoredReflectionDistancePixels * shape.TextScale
                    : themeEffect!.ReflectionDistance) * scaleY,
                ReflectionEndOpacity: authored ? 0 : themeEffect!.ReflectionEndOpacity,
                ReflectionEndPosition: authored ? ShapeEffectGeometryPlanner.AuthoredReflectionEndPosition : themeEffect!.ReflectionEndPosition));
        }
        if (threeD)
        {
            var plan = ShapeEffectGeometryPlanner.PlanThreeD(shape.Bounds.Width, shape.Bounds.Height);
            var dx = plan.OffsetX * scaleX;
            var dy = -plan.OffsetY * scaleY;
            var paint = shape.Appearance.Paint;
            var face = Color(paint.HasFill ? paint.Fill : null);
            var edge = Color(paint.HasOutline ? paint.Outline : null);
            if (!shape.Appearance.IsLineLike)
            {
                PdfPath Polygon(params PdfPathPoint[] points) => new(
                    [new PdfPathContour(points[0], points.Skip(1).Select(PdfPathSegment.LineTo).ToArray(), true)],
                    face, edge, plan.EdgeThickness * unit);
                result.Add(new PdfOpacityGroup(plan.FaceAlpha / 255d,
                [
                    Polygon(new(x, y + height), new(x + width, y + height),
                        new(x + width + dx, y + height + dy), new(x + dx, y + height + dy)),
                    Polygon(new(x + width, y + height), new(x + width, y),
                        new(x + width + dx, y + dy), new(x + width + dx, y + height + dy))
                ]));
            }
            Add(PdfEffectKind.Shadow, new(face, plan.FaceAlpha / 255d, 0, dx, dy));
        }
        result.AddRange(body);
        if (bevel)
        {
            var plan = ShapeEffectGeometryPlanner.PlanBevel(shape.Bounds.Width, shape.Bounds.Height);
            Add(PdfEffectKind.Bevel, new(new PdfColor(255, 255, 255), 0.67, plan.Thickness * unit,
                SecondaryColor: PdfColor.Black, BevelWidth: plan.Thickness * unit, BevelHeight: plan.Thickness * unit));
        }
        return result;
    }

    private static void AddShapeRichTextOps(List<PdfDrawOp> output, PageShapeBlock shape,
        IReadOnlyList<ResolvedShapeTextParagraph> paragraphs, double pageHeight, double scaleX, double scaleY,
        ITextMeasurer measurer)
    {
        var left = shape.EffectiveTextInsets.Left;
        var right = shape.EffectiveTextInsets.Right;
        var top = shape.EffectiveTextInsets.Top;
        var bottom = shape.EffectiveTextInsets.Bottom;
        var width = Math.Max(0, shape.Bounds.Width - left - right);
        var height = Math.Max(0, shape.Bounds.Height - top - bottom);
        var defaultColor = FreeX.App.Presentation.DrawingUI.ShapeTextStyleResolver.DefaultTextColor(
            shape.Appearance.Paint.HasFill ? shape.Appearance.Paint.Fill : null);
        var defaultFont = new PageTextFont(shape.DefaultTextFamily ?? shape.TextFont.FontFamily,
            11 * (96d / 72) * shape.TextScale, false, false, PresentationRgb.FromCellColor(defaultColor));
        var lines = ShapeRichTextLayout.Layout(paragraphs, defaultFont, shape.TextScale, width, shape.TextWrap, measurer);
        var totalHeight = lines.Sum(line => line.Height);
        var y = shape.Bounds.Top + top + (shape.TextVerticalAlignment switch
        {
            DrawingShapeTextVAnchor.Middle => Math.Max(0, (height - totalHeight) / 2),
            DrawingShapeTextVAnchor.Bottom => Math.Max(0, height - totalHeight),
            _ => 0
        });
        var textOps = new List<PdfDrawOp>();
        foreach (var line in lines)
        {
            if (y >= shape.Bounds.Top + top + height) break;
            var x = shape.Bounds.Left + left + (line.Alignment switch
            {
                DrawingShapeTextHAlign.Center => Math.Max(0, (width - line.Width) / 2),
                DrawingShapeTextHAlign.Right => Math.Max(0, width - line.Width),
                _ => 0
            });
            foreach (var visual in ShapeRichTextLayout.VisualRuns(line, measurer))
            {
                var run = visual.Run;
                var baseline = pageHeight - (y + line.Baseline - run.BaselineShift) * scaleY;
                var color = shape.BlackAndWhite ? PdfColor.Black : ToPdfColor(run.Font.Color);
                if (run.Visible)
                {
                    textOps.Add(CreateRichTextPdfText(run, x, baseline, color, visual.RightToLeft, scaleX, scaleY, measurer));
                    if (run.Underline && run.Width > 0)
                    {
                        var underlineY = baseline - run.Font.FontSize * scaleY * 0.1;
                        textOps.Add(new PdfLine(x * scaleX, underlineY, (x + run.Width) * scaleX, underlineY,
                            color, Math.Max(0.25, run.Font.FontSize * scaleY / 16)));
                        if (run.DoubleUnderline)
                        {
                            var secondY = underlineY - Math.Max(0.5, run.Font.FontSize * scaleY * 0.12);
                            textOps.Add(new PdfLine(x * scaleX, secondY, (x + run.Width) * scaleX, secondY,
                                color, Math.Max(0.25, run.Font.FontSize * scaleY / 16)));
                        }
                    }
                }
                x += run.Width;
            }
            y += line.Height;
        }
        var clip = new PdfClipGroup(shape.Bounds.Left * scaleX, pageHeight - shape.Bounds.Bottom * scaleY,
            shape.Bounds.Width * scaleX, shape.Bounds.Height * scaleY, textOps);
        output.Add(new PdfRotationGroup((shape.Bounds.Left + shape.Bounds.Width / 2) * scaleX,
            pageHeight - (shape.Bounds.Top + shape.Bounds.Height / 2) * scaleY,
            shape.Appearance.Transform.RotationDegrees, [clip]));
    }

    private static IReadOnlyList<string> WrapShapeText(string text, PageTextFont font, double width, bool wrap, ITextMeasurer measurer)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            if (!wrap || width <= 0) { lines.Add(paragraph); continue; }
            var current = "";
            foreach (var word in paragraph.Split(' '))
            {
                var candidate = current.Length == 0 ? word : current + " " + word;
                if (current.Length > 0 && measurer.Measure(candidate, font.FontFamily, font.FontSize, font.Bold, font.Italic).Width > width)
                {
                    lines.Add(current);
                    current = "";
                }
                else if (current.Length > 0) { current = candidate; continue; }
                var elements = StringInfo.GetTextElementEnumerator(word);
                while (elements.MoveNext())
                {
                    var part = elements.GetTextElement();
                    var next = current + part;
                    if (current.Length > 0 && measurer.Measure(next, font.FontFamily, font.FontSize, font.Bold, font.Italic).Width > width)
                    {
                        lines.Add(current);
                        current = part;
                    }
                    else current = next;
                }
            }
            lines.Add(current);
        }
        return lines;
    }

    private static void AddPivotChartFieldButtonOps(
        ChartModel chart,
        LayoutRect bounds,
        ITextMeasurer textMeasurer,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        if (!chart.IsPivotChart || !chart.ShowPivotChartFieldButtons ||
            !double.IsFinite(chart.Width) || chart.Width <= 0 ||
            !double.IsFinite(chart.Height) || chart.Height <= 0 ||
            bounds.Width <= 0 || bounds.Height <= 0)
            return;

        var buttons = PivotChartFieldButtonPlanner.Build(chart, textMeasurer);
        if (buttons.Count == 0)
            return;

        var sx = bounds.Width / chart.Width;
        var sy = bounds.Height / chart.Height;
        var buttonOps = new List<PdfDrawOp>();
        foreach (var button in buttons)
        {
            var local = button.Bounds;
            var rect = new LayoutRect(bounds.Left + local.Left * sx, bounds.Top + local.Top * sy,
                local.Width * sx, local.Height * sy);
            AddFillRect(buttonOps, rect, new PresentationRgb(242, 242, 242), pageHeightPoints, scaleX, scaleY);
            AddStrokeRect(buttonOps, rect, new PresentationRgb(128, 128, 128),
                PivotChartFieldButtonPlanner.BorderThickness * Math.Min(sx, sy), pageHeightPoints, scaleX, scaleY);
            var textLeft = rect.Left + (PivotChartFieldButtonPlanner.HorizontalPadding +
                PivotChartFieldButtonPlanner.BorderThickness) * sx;
            var baseline = rect.Top + (PivotChartFieldButtonPlanner.VerticalPadding +
                PivotChartFieldButtonPlanner.BorderThickness + PivotChartFieldButtonPlanner.FontSize) * sy;
            buttonOps.Add(new PdfText(textLeft * scaleX, pageHeightPoints - baseline * scaleY,
                PivotChartFieldButtonPlanner.FontSize * sy * scaleY, PdfFontFace.Regular,
                new PdfColor(64, 64, 64), button.Text, PrintChartTextOverlayPlanner.FontFamily)
            {
                HorizontalScale = sx * scaleX / (sy * scaleY)
            });
        }
        // The chart canvas clips field labels at its authored edges.
        ops.Add(new PdfClipGroup(bounds.Left * scaleX, pageHeightPoints - bounds.Bottom * scaleY,
            bounds.Width * scaleX, bounds.Height * scaleY, buttonOps));
    }

    private static bool AddChartPlotOps(
        Workbook workbook,
        Sheet sheet,
        PageChartBlock chartBlock,
        IReadOnlyList<CellColor> palette,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY,
        ITextMeasurer textMeasurer)
    {
        var chart = sheet.Charts.FirstOrDefault(candidate => candidate.Id == chartBlock.Id);
        if (chart is null || !ChartLayoutEngine.IsSupported(chart.Type))
            return false;

        var chartBounds = chartBlock.Bounds;
        if ((SurfaceChartPlanner.IsSurface(chart.Type) ||
             Math.Abs(chartBounds.Height - chart.Height) > 0.00001) &&
            double.IsFinite(chart.Width) && chart.Width > 0 &&
            double.IsFinite(chart.Height) && chart.Height > 0 &&
            chartBounds.Width > 0 && chartBounds.Height > 0)
        {
            // Preview scales the authored chart as a unit when the page scales it.
            // Preserve the label gutters and projection at the authored size. Surface
            // charts also depend on the authored aspect ratio at normal print scale.
            var widthScale = chartBounds.Width / chart.Width;
            var heightScale = chartBounds.Height / chart.Height;
            chartBlock = chartBlock with { Bounds = new LayoutRect(
                chartBounds.Left / widthScale, chartBounds.Top / heightScale,
                chart.Width, chart.Height) };
            scaleX *= widthScale;
            scaleY *= heightScale;
        }

        var chartCellAccessor = BuildChartCellAccessor(workbook, chart);

        var inset = Math.Min(28, Math.Min(chartBlock.Bounds.Width, chartBlock.Bounds.Height) / 4);
        var plotArea = new PlotRect(
            inset,
            inset,
            Math.Max(1, chartBlock.Bounds.Width - (2 * inset)),
            Math.Max(1, chartBlock.Bounds.Height - (2 * inset)));
        var request = ChartLayoutRequestBuilder.TryBuild(
            chart,
            plotArea,
            chartCellAccessor,
            textMeasurer,
            workbook.GetSheet(chart.DataRange.Start.Sheet),
            ChartSeriesNameResolver.Create(workbook, chart), ChartSeriesValueResolver.Create(workbook, chart));
        if (request is null)
            return false;
        request = ChartErrorBarRangeResolver.Apply(workbook, request, sheet.Id);
        request = ChartRangeDataLabelResolver.Apply(workbook, request, sheet.Id);
        request = ChartDataTableLayoutPlanner.PrepareCategoryLabels(request).WithTheme(workbook.Theme);
        chart = request.Chart;
        request = request.WithChartSize(chartBlock.Bounds.Width, chartBlock.Bounds.Height);

        var dataTableRows = chart.DataTable is null || request.Series.Count == 0
            ? null
            : request.DataTableRows ?? ChartDataTableRowsPlanner.Build(chart, request.Series, request.Categories);
        if (dataTableRows is { Count: 0 })
            dataTableRows = null;
        var dataTableHeight = 0d;
        var dataTableFontSize = 9d;
        if (dataTableRows is not null)
        {
            dataTableFontSize = chart.DataTable!.FontSize is { } requestedFontSize && double.IsFinite(requestedFontSize)
                ? Math.Clamp(requestedFontSize, 1, 96)
                : 9;
            var rowHeight = Math.Max(14, textMeasurer.Measure("Ag", null, dataTableFontSize, false, false).Height + 5);
            dataTableHeight = Math.Min(rowHeight * dataTableRows.Count, Math.Max(1, plotArea.Height * 0.45));
            var fittedFontSize = Math.Clamp(
                Math.Min(dataTableFontSize, (dataTableHeight / dataTableRows.Count) - 4),
                Math.Min(5, dataTableFontSize),
                dataTableFontSize);
            dataTableFontSize = fittedFontSize;
            double axisGutter;
            try
            {
                var initialLayout = ChartLayoutEngine.Layout(request);
                axisGutter = ChartDataTableLayoutPlanner.ResolveBottomAxisGutter(chart, initialLayout, textMeasurer);
            }
            catch (NotSupportedException)
            {
                return false;
            }
            request = request.WithPlotArea(new PlotRect(
                plotArea.X,
                plotArea.Y,
                plotArea.Width,
                Math.Max(1, plotArea.Height - dataTableHeight - axisGutter)));
        }

        ChartLayout chartLayout;
        try
        {
            chartLayout = ChartLayoutEngine.Layout(request);
        }
        catch (NotSupportedException)
        {
            return false;
        }

        // The series-by-category table's series-name column sits left of the plot area; make room
        // for it when the value axis labels leave too little (as the Avalonia chart visual does).
        if (dataTableRows is not null && ChartDataTableRowsPlanner.UsesSeriesRows(chart))
        {
            var nameWidth = ChartDataTableLayoutPlanner.MeasureSeriesNameColumn(
                dataTableRows, ChartDataTableLegendKeyPlanner.GetKeys(chart, request, dataTableRows),
                dataTableFontSize, textMeasurer);
            // At most 40% of the plot goes to the names; longer names are trimmed.
            var shortfall = Math.Min(nameWidth + 2 - chartLayout.PlotArea.Left, request.PlotArea.Width * 0.4);
            if (shortfall > 0.5 && request.PlotArea.Width - shortfall > 1)
            {
                request = request.WithPlotArea(new PlotRect(
                    request.PlotArea.X + shortfall,
                    request.PlotArea.Y,
                    request.PlotArea.Width - shortfall,
                    request.PlotArea.Height));
                try
                {
                    chartLayout = ChartLayoutEngine.Layout(request);
                }
                catch (NotSupportedException)
                {
                    return false;
                }
            }
        }

        AddChartPlotAreaBackgroundOps(
            chart,
            workbook.Theme,
            chartBlock.Bounds,
            chartLayout,
            ops,
            pageHeightPoints,
            scaleX,
            scaleY);
        AddChartGridlineOps(chart, chartBlock.Bounds, chartLayout, ops, pageHeightPoints, scaleX, scaleY);
        if (chartLayout.Radar is { } radarGrid)
            AddChartRadarGridOps(chartBlock.Bounds, radarGrid, ops, pageHeightPoints, scaleX, scaleY);

        var barSeriesCount = chartLayout.Series.Count(series =>
            series.Kind is SeriesGeometryKind.Columns or SeriesGeometryKind.Bars);

        var threeDBarDepth = chart.Type is ChartType.ThreeDColumn or ChartType.ThreeDBar
            ? ChartBarShapeGeometry.ResolveChartDepth(chartLayout, chart.Type == ChartType.ThreeDBar, chart.ThreeDView) : null;
        // Combo overlays sit above the underlying stack even when declared first in the chart XML.
        foreach (var series in chartLayout.Series.OrderBy(s =>
                     ChartRenderPolicyPlanner.IsComboScatterSeries(chart, s.SeriesIndex) ||
                     ChartRenderPolicyPlanner.IsComboLineSeries(chart, s.SeriesIndex) ? 1 : 0))
        {
            switch (series.Kind)
            {
                case SeriesGeometryKind.Columns:
                case SeriesGeometryKind.Bars:
                    AddChartBarOps(workbook, chart, chartBlock.Bounds, series, barSeriesCount, palette, ops, pageHeightPoints, scaleX, scaleY, chartLayout.PlotArea, threeDBarDepth);
                    break;
                case SeriesGeometryKind.Line:
                    AddChartLineOps(workbook, chart, chartBlock.Bounds, series, palette, ops, pageHeightPoints, scaleX, scaleY);
                    break;
                // R128-services-pdf-chart-plot-kinds-4: the remaining SeriesGeometryKind values the
                // layout engine emits for Area/StackedArea, Scatter, Pie/3DPie/Doughnut, Bubble,
                // Radar, Stock, BoxAndWhisker, Treemap/Sunburst, and Surface/3DSurface charts --
                // previously unhandled here, so those chart types printed/exported as an empty
                // bordered box (only the chart-area fill/outline drawn above, never the plotted
                // data). Mirrors AvaloniaChartRenderer.RenderSeries, the on-screen renderer that
                // already covers every one of these kinds.
                case SeriesGeometryKind.Area:
                    AddChartAreaOps(workbook, chart, chartBlock.Bounds, series, palette, ops, pageHeightPoints, scaleX, scaleY);
                    break;
                case SeriesGeometryKind.ScatterPoints:
                    AddChartScatterOps(workbook, chart, chartBlock.Bounds, series, palette, ops, pageHeightPoints, scaleX, scaleY);
                    break;
                case SeriesGeometryKind.PieSlices:
                    AddChartPieOps(workbook, chart, chartBlock.Bounds, series, palette, ops, pageHeightPoints, scaleX, scaleY);
                    break;
                case SeriesGeometryKind.Bubbles:
                    AddChartBubbleOps(workbook, chart, chartBlock.Bounds, series, palette, ops, pageHeightPoints, scaleX, scaleY);
                    break;
                case SeriesGeometryKind.RadarPolyline:
                    AddChartRadarOps(workbook, chart, chartBlock.Bounds, series, palette, ops, pageHeightPoints, scaleX, scaleY);
                    break;
                case SeriesGeometryKind.StockBars:
                    AddChartStockOps(workbook, chart, chartBlock.Bounds, chartLayout.CategoryAxis?.Scale, chartLayout.SecondaryValueAxis?.Scale ?? chartLayout.ValueAxis?.Scale, series, ops, pageHeightPoints, scaleX, scaleY);
                    break;
                case SeriesGeometryKind.BoxWhiskers:
                    AddChartBoxWhiskerOps(chartBlock.Bounds, series, ops, pageHeightPoints, scaleX, scaleY);
                    break;
                case SeriesGeometryKind.TreemapTiles:
                    AddChartTreemapOps(chartBlock.Bounds, series, palette, ops, pageHeightPoints, scaleX, scaleY);
                    break;
                case SeriesGeometryKind.SurfaceCells:
                    AddChartSurfaceOps(chartBlock.Bounds, series, ops, pageHeightPoints, scaleX, scaleY);
                    break;
                case SeriesGeometryKind.SurfacePolygons:
                    AddChartSurfacePrimitiveOps(chart, workbook.Theme, chartBlock.Bounds, series, palette, ops, pageHeightPoints, scaleX, scaleY);
                    break;
            }

            if (series.Trendline is { } trendline)
                AddChartTrendlineOps(workbook, chartBlock.Bounds, trendline, textMeasurer, ops, pageHeightPoints, scaleX, scaleY);
            foreach (var additional in series.AdditionalTrendlines)
                AddChartTrendlineOps(workbook, chartBlock.Bounds, additional, textMeasurer, ops, pageHeightPoints, scaleX, scaleY);
        }

        if (chartLayout.StackedSeriesLines.Count > 0)
        {
            var (color, thickness, dash) = ChartStylePlanner.ResolveSeriesLineStroke(chart, workbook.Theme);
            if (thickness > 0)
            {
                var lines = new List<PdfDrawOp>();
                foreach (var (from, to) in chartLayout.StackedSeriesLines)
                    AddChartStyledPolyline(chartBlock.Bounds, [from, to], color, thickness, dash,
                        lines, pageHeightPoints, scaleX, scaleY);
                var plot = chartLayout.PlotArea;
                ops.Add(new PdfClipGroup(
                    ToPdfX(chartBlock.Bounds.Left + plot.Left, scaleX),
                    ToPdfY(chartBlock.Bounds.Top + plot.Bottom, pageHeightPoints, scaleY),
                    plot.Width * scaleX, plot.Height * scaleY, lines));
            }
        }

        // Draw the up/down bars above the plotted series, using the same geometry as the screen.
        foreach (var bar in chartLayout.DeviationBars)
        {
            var rect = bar.Rect;
            var fill = (bar.IsRising ? chart.UpBarFillThemeColor : chart.DownBarFillThemeColor)
                ?.Resolve(workbook.Theme) ?? bar.FillColor;
            ops.Add(new PdfFillRect(
                ToPdfX(chartBlock.Bounds.Left + rect.Left, scaleX),
                ToPdfY(chartBlock.Bounds.Top + rect.Bottom, pageHeightPoints, scaleY),
                rect.Width * scaleX,
                rect.Height * scaleY,
                ToPdfColor(fill)));
        }

        // Keep whiskers above every series fill in stacked and overlapping charts.
        foreach (var series in chartLayout.Series)
        {
            if (series.ErrorBars is { } errorBars)
                AddChartErrorBarOps(workbook, chartBlock.Bounds, errorBars, ops, pageHeightPoints, scaleX, scaleY);
            foreach (var additional in series.AdditionalErrorBars)
                AddChartErrorBarOps(workbook, chartBlock.Bounds, additional, ops, pageHeightPoints, scaleX, scaleY);
        }

        AddChartAxisLineOps(chart, chartBlock.Bounds, chartLayout, ops, pageHeightPoints, scaleX, scaleY);
        AddChartAxisLabelOps(workbook, chart, chartBlock.Bounds, chartLayout, textMeasurer, ops, pageHeightPoints, scaleX, scaleY);
        if (chartLayout.Radar is { } radarLabels)
            AddChartRadarLabelOps(workbook, chart, chartBlock.Bounds, radarLabels, textMeasurer, ops, pageHeightPoints, scaleX, scaleY);
        AddChartAxisTitleOps(workbook, chart, chartBlock.Bounds, chartLayout, textMeasurer, ops, pageHeightPoints, scaleX, scaleY);
        AddChartLegendOps(workbook, chart, chartBlock.Bounds, chartLayout, palette, textMeasurer, ops, pageHeightPoints, scaleX, scaleY);

        AddChartFreeLabelOps(chart, workbook.Theme, chartBlock.Bounds, chartLayout.FreeLabels, textMeasurer, ops, pageHeightPoints, scaleX, scaleY);
        AddChartDataLabelOps(workbook, chart, chartBlock.Bounds, chartLayout, textMeasurer, ops, pageHeightPoints, scaleX, scaleY);
        if (dataTableRows is not null)
        {
            // The final chart layout may move/shrink the plot to fit axis labels and titles.
            // Keep the footer below the originally reserved vertical band, but align its columns
            // to the final horizontal plot bounds just like the Avalonia chart visual.
            var dataTablePlotArea = new PlotRect(
                chartLayout.PlotArea.Left,
                plotArea.Y,
                chartLayout.PlotArea.Width,
                plotArea.Height);
            AddChartDataTableOps(
                chart,
                workbook.Theme,
                palette,
                ChartDataTableLegendKeyPlanner.GetKeys(chart, request, dataTableRows),
                chartLayout,
                chartBlock.Bounds,
                dataTablePlotArea,
                dataTableRows,
                dataTableHeight,
                dataTableFontSize,
                textMeasurer,
                ops,
                pageHeightPoints,
                scaleX,
                scaleY);
        }

        return true;
    }

    private static void AddChartPlotAreaBackgroundOps(
        ChartModel chart,
        WorkbookTheme theme,
        LayoutRect chartBounds,
        ChartLayout layout,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        var plot = layout.PlotArea;
        if (plot.Width <= 0 || plot.Height <= 0)
            return;

        var bounds = new LayoutRect(
            chartBounds.Left + plot.Left,
            chartBounds.Top + plot.Top,
            plot.Width,
            plot.Height);

        if (!chart.IsPlotAreaFillSuppressed)
        {
            var fill = chart.ResolvePlotAreaFillColor(theme) ?? CellColor.White;
            AddFillRect(ops, bounds, PresentationRgb.FromCellColor(fill), pageHeightPoints, scaleX, scaleY);
        }

        if (!ChartStylePlanner.IsPlotAreaBorderSuppressed(chart) && chart.PlotAreaBorderThickness > 0)
        {
            var outline = chart.ResolvePlotAreaBorderColor(theme) ?? new CellColor(0xD9, 0xD9, 0xD9);
            AddStrokeRect(
                ops,
                bounds,
                PresentationRgb.FromCellColor(outline),
                chart.PlotAreaBorderThickness,
                pageHeightPoints,
                scaleX,
                scaleY);
        }
    }

    private static void AddChartGridlineOps(
        ChartModel chart,
        LayoutRect chartBounds,
        ChartLayout layout,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        AddGridlines(layout.ValueAxis);
        AddGridlines(layout.CategoryAxis);

        void AddGridlines(AxisLayout? axis)
        {
            if (axis is null)
                return;

            var horizontal = axis.Side is AxisSide.Bottom or AxisSide.Top;
            var showMajor = horizontal ? chart.ShowXAxisMajorGridlines : chart.ShowYAxisMajorGridlines;
            var majorColor = horizontal ? chart.XAxisMajorGridlineColor : chart.YAxisMajorGridlineColor;
            var minorColor = horizontal ? chart.XAxisMinorGridlineColor : chart.YAxisMinorGridlineColor;
            var thickness = horizontal ? chart.XAxisGridlineThickness : chart.YAxisGridlineThickness;
            var authoredMinorThickness = horizontal ? chart.XAxisMinorGridlineThickness : chart.YAxisMinorGridlineThickness;
            var minorThickness = authoredMinorThickness is { } width && double.IsFinite(width)
                ? Math.Clamp(width, 0.25, 10) : Math.Max(0.25, thickness * 0.75);
            var majorStroke = ToPdfColor(majorColor ?? new CellColor(0xDC, 0xDC, 0xDC));
            var minorStroke = ToPdfColor(minorColor ?? new CellColor(0xEB, 0xEB, 0xEB));

            var showMinor = horizontal ? chart.ShowXAxisMinorGridlines : chart.ShowYAxisMinorGridlines;
            if (showMinor && axis.MinorTicks is { Count: > 0 } minorTicks)
            {
                foreach (var tick in minorTicks)
                    AddGridLine(tick.Position, minorStroke, minorThickness, dotted: true);
            }

            if (showMajor)
            {
                foreach (var tick in axis.Ticks)
                    AddGridLine(tick.Position, majorStroke, Math.Max(0.25, thickness));
            }

            void AddGridLine(double position, PdfColor color, double width, bool dotted = false)
            {
                if (horizontal)
                {
                    var x = ToPdfX(chartBounds.Left + position, scaleX);
                    var top = layout.PlotArea.Top;
                    var bottom = layout.PlotArea.Bottom;
                    if (dotted)
                    {
                        for (var y = top; y < bottom; y += 3)
                        {
                            var end = Math.Min(bottom, y + 1.5);
                            ops.Add(new PdfLine(
                                x,
                                ToPdfY(chartBounds.Top + end, pageHeightPoints, scaleY),
                                x,
                                ToPdfY(chartBounds.Top + y, pageHeightPoints, scaleY),
                                color,
                                width * Math.Min(scaleX, scaleY)));
                        }
                    }
                    else
                    {
                        ops.Add(new PdfLine(
                            x,
                            ToPdfY(chartBounds.Top + bottom, pageHeightPoints, scaleY),
                            x,
                            ToPdfY(chartBounds.Top + top, pageHeightPoints, scaleY),
                            color,
                            width * Math.Min(scaleX, scaleY)));
                    }
                }
                else
                {
                    var y = ToPdfY(chartBounds.Top + position, pageHeightPoints, scaleY);
                    var left = layout.PlotArea.Left;
                    var right = layout.PlotArea.Right;
                    if (dotted)
                    {
                        for (var x = left; x < right; x += 3)
                        {
                            var end = Math.Min(right, x + 1.5);
                            ops.Add(new PdfLine(
                                ToPdfX(chartBounds.Left + x, scaleX),
                                y,
                                ToPdfX(chartBounds.Left + end, scaleX),
                                y,
                                color,
                                width * Math.Min(scaleX, scaleY)));
                        }
                    }
                    else
                    {
                        ops.Add(new PdfLine(
                            ToPdfX(chartBounds.Left + left, scaleX),
                            y,
                            ToPdfX(chartBounds.Left + right, scaleX),
                            y,
                            color,
                            width * Math.Min(scaleX, scaleY)));
                    }
                }
            }
        }
    }

    private static void AddChartAxisLineOps(
        ChartModel chart,
        LayoutRect chartBounds,
        ChartLayout layout,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        AddAxis(layout.CategoryAxis, isValueAxis: false, secondary: false);
        AddAxis(layout.ValueAxis, isValueAxis: true, secondary: false);
        AddAxis(layout.SecondaryValueAxis, isValueAxis: true, secondary: true);

        void AddAxis(AxisLayout? axis, bool isValueAxis, bool secondary)
        {
            if (axis is null)
                return;

            var horizontal = axis.Side is AxisSide.Bottom or AxisSide.Top;
            var authoredLine = ChartAxisLabelPlacement.LineColor(chart, horizontal, secondary);
            var drawLine = !ChartAxisLabelPlacement.LineSuppressed(chart, horizontal, secondary) &&
                (authoredLine is not null || (!isValueAxis && chart.Type is not (ChartType.Scatter or ChartType.Bubble)));
            var color = ToPdfColor(authoredLine ?? new CellColor(0xD9, 0xD9, 0xD9));
            var lineWidth = Math.Max(0.5, ChartAxisLabelPlacement.LineThickness(chart, horizontal, secondary)) * Math.Min(scaleX, scaleY);
            if (drawLine)
            {
                if (horizontal)
                    AddLine(axis.Scale.ScreenMin, axis.LinePosition, axis.Scale.ScreenMax, axis.LinePosition);
                else
                    AddLine(axis.LinePosition, axis.Scale.ScreenMin, axis.LinePosition, axis.Scale.ScreenMax);
            }

            var majorStyle = secondary
                ? chart.SecondaryAxisMajorTickStyle ?? chart.YAxisMajorTickStyle
                : horizontal ? chart.XAxisMajorTickStyle : chart.YAxisMajorTickStyle;
            var minorStyle = secondary
                ? chart.SecondaryAxisMinorTickStyle ?? chart.YAxisMinorTickStyle
                : horizontal ? chart.XAxisMinorTickStyle : chart.YAxisMinorTickStyle;
            foreach (var tick in axis.Ticks)
                if (tick.DrawTickMark)
                    AddTick(tick.Position, majorStyle, 4);
            if (axis.MinorTicks is { Count: > 0 } minorTicks)
                foreach (var tick in minorTicks)
                    AddTick(tick.Position, minorStyle, 2.4);

            void AddTick(double position, ChartAxisTickStyle style, double length)
            {
                var (outer, inner) = style switch
                {
                    ChartAxisTickStyle.None => (0d, 0d),
                    ChartAxisTickStyle.Inside => (0d, length),
                    ChartAxisTickStyle.Cross => (length, length),
                    _ => (length, 0d),
                };
                if (outer == 0 && inner == 0)
                    return;
                var direction = axis.Side is AxisSide.Bottom or AxisSide.Right ? 1d : -1d;
                if (horizontal)
                    AddLine(position, axis.LinePosition + direction * outer, position, axis.LinePosition - direction * inner);
                else
                    AddLine(axis.LinePosition + direction * outer, position, axis.LinePosition - direction * inner, position);
            }

            void AddLine(double x1, double y1, double x2, double y2) => ops.Add(new PdfLine(
                ToPdfX(chartBounds.Left + x1, scaleX),
                ToPdfY(chartBounds.Top + y1, pageHeightPoints, scaleY),
                ToPdfX(chartBounds.Left + x2, scaleX),
                ToPdfY(chartBounds.Top + y2, pageHeightPoints, scaleY),
                color,
                lineWidth));
        }
    }

    private static void AddChartAxisLabelOps(
        Workbook workbook,
        ChartModel chart,
        LayoutRect chartBounds,
        ChartLayout layout,
        ITextMeasurer textMeasurer,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        AddAxisLabels(layout.CategoryAxis);
        AddAxisLabels(layout.ValueAxis, valueAxis: true);
        AddAxisLabels(layout.SecondaryValueAxis, secondary: true, valueAxis: true);

        void AddAxisLabels(AxisLayout? axis, bool secondary = false, bool valueAxis = false)
        {
            if (axis is null)
                return;

            var horizontal = axis.Side is AxisSide.Bottom or AxisSide.Top;
            var showLabels = ChartAxisLabelPlacement.ShowLabels(chart, horizontal, secondary);
            if (!showLabels)
                return;

            var fontSize = ChartAxisLabelStyle.FontSize(chart, horizontal, secondary);
            var color = ChartAxisLabelStyle.Color(chart, workbook.Theme, horizontal, secondary);
            var textColor = ToPdfColor(color ?? new CellColor(0x40, 0x40, 0x40));

            var alignment = !valueAxis && chart.Type is not (ChartType.Scatter or ChartType.Bubble) && !chart.XAxisIsDateAxis
                ? chart.XAxisLabelAlignment : ChartAxisLabelAlignment.Center;
            var position = ChartAxisLabelPlacement.GetPosition(chart, axis.Side, secondary);
            var gap = valueAxis || chart.Type is ChartType.Scatter or ChartType.Bubble ? 5 : ChartAxisLabelPlacement.CategoryGap(fontSize, chart.XAxisLabelOffset);
            var labelSide = ChartAxisLabelPlacement.ResolveSide(axis.Side, position);
            var labelLine = position == ChartAxisTickLabelPosition.NextTo ? axis.LinePosition : labelSide switch
            {
                AxisSide.Bottom => layout.PlotArea.Bottom,
                AxisSide.Top => layout.PlotArea.Top,
                AxisSide.Left => layout.PlotArea.Left,
                _ => layout.PlotArea.Right
            };

            var categoryColumnWidth = !horizontal && alignment != ChartAxisLabelAlignment.Center
                ? axis.Ticks.Select(tick => textMeasurer.Measure(tick.Label, PrintChartTextOverlayPlanner.FontFamily,
                    fontSize, false, false).Width).DefaultIfEmpty(0).Max()
                : 0;
            for (var tickIndex = 0; tickIndex < axis.Ticks.Count; tickIndex++)
            {
                var tick = axis.Ticks[tickIndex];
                if (string.IsNullOrWhiteSpace(tick.Label))
                    continue;

                var lines = tick.Label.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
                var sizes = lines.Select(line => textMeasurer.Measure(line.Length == 0 ? " " : line,
                    PrintChartTextOverlayPlanner.FontFamily, fontSize, false, false)).ToArray();
                var measuredWidth = sizes.Max(size => size.Width);
                var measuredHeight = sizes.Max(size => size.Height);
                var width = measuredWidth > 0 ? measuredWidth : 40;
                var lineHeight = measuredHeight > 0 ? measuredHeight : fontSize + 4;
                var height = lineHeight * lines.Length;
                var centerHorizontally = horizontal;
                var rightAligned = !horizontal && (alignment == ChartAxisLabelAlignment.Center
                    ? labelSide != AxisSide.Right : alignment == ChartAxisLabelAlignment.Right);
                var bounds = ChartAxisLabelPlacement.CategoryBounds(axis.Ticks, tickIndex, tickIndex, axis.Scale);
                var anchor = ChartAxisLabelPlacement.CategoryAnchor(tick.Position, bounds.Start, bounds.End, alignment);
                var left = horizontal
                    ? ChartAxisLabelPlacement.AlignedLeft(anchor, width, alignment)
                    : labelSide == AxisSide.Right
                        ? labelLine + gap
                        : labelLine - gap - width;
                if (!horizontal && alignment != ChartAxisLabelAlignment.Center)
                    left = labelSide == AxisSide.Right
                        ? labelLine + gap + (rightAligned ? categoryColumnWidth - width : 0)
                        : labelLine - gap - categoryColumnWidth + (rightAligned ? categoryColumnWidth - width : 0);
                var top = horizontal
                    ? labelSide == AxisSide.Top
                        ? labelLine - gap - height
                        : labelLine + gap
                    : tick.Position - height / 2;

                var textOps = new List<PdfDrawOp>();
                for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
                {
                    if (lines[lineIndex].Length == 0)
                        continue;
                    var lineWidth = sizes[lineIndex].Width;
                    var lineLeft = left + (alignment == ChartAxisLabelAlignment.Center
                        ? (width - lineWidth) / 2
                        : (width - lineWidth) * ChartAxisLabelPlacement.AlignmentFraction(alignment));
                    if (!horizontal && valueAxis)
                        lineLeft = left + (rightAligned ? width - lineWidth : 0);
                    var lineBottom = top + (lineIndex + 1) * lineHeight;
                    textOps.Add(new PdfText(
                        ToPdfX(chartBounds.Left + lineLeft, scaleX),
                        pageHeightPoints - ((chartBounds.Top + lineBottom) * scaleY),
                        fontSize * scaleY, PdfFontFace.Regular, textColor,
                        PdfWinAnsiTextCapability.Truncate(lines[lineIndex], 128),
                        PrintChartTextOverlayPlanner.FontFamily));
                }

                if (Math.Abs(axis.LabelAngle) < 0.5)
                {
                    ops.AddRange(textOps);
                    continue;
                }

                var pivotX = centerHorizontally
                    ? anchor
                    : left + (rightAligned ? width : 0);
                var pivotY = centerHorizontally
                    ? labelSide == AxisSide.Top ? top + height : top
                    : top + height / 2;
                ops.Add(new PdfRotationGroup(
                    ToPdfX(chartBounds.Left + pivotX, scaleX),
                    pageHeightPoints - ((chartBounds.Top + pivotY) * scaleY),
                    axis.LabelAngle,
                    textOps));
            }

            foreach (var group in axis.GroupLabels)
            {
                var size = textMeasurer.Measure(group.Text, PrintChartTextOverlayPlanner.FontFamily, fontSize, false, false);
                var width = size.Width > 0 ? size.Width : 40;
                var height = size.Height > 0 ? size.Height : fontSize + 4;
                var anchor = ChartAxisLabelPlacement.CategoryAnchor(group.Position, group.Start, group.End, alignment);
                var left = horizontal ? ChartAxisLabelPlacement.AlignedLeft(anchor, width, alignment) :
                    labelSide == AxisSide.Right ? labelLine + group.OutwardOffset : labelLine - group.OutwardOffset - width;
                var top = horizontal
                    ? labelSide == AxisSide.Top ? labelLine - group.OutwardOffset - height : labelLine + group.OutwardOffset
                    : group.Position - height / 2;
                ops.Add(new PdfText(ToPdfX(chartBounds.Left + left, scaleX),
                    pageHeightPoints - ((chartBounds.Top + top + height) * scaleY), fontSize * scaleY,
                    PdfFontFace.Regular, textColor, PdfWinAnsiTextCapability.Truncate(group.Text, 128),
                    PrintChartTextOverlayPlanner.FontFamily));
            }
        }
    }

    private static double PositiveChartTextSize(double value, double fallback) =>
        double.IsFinite(value) && value > 0 ? value : fallback;

    private static void AddChartAxisTitleOps(
        Workbook workbook,
        ChartModel chart,
        LayoutRect chartBounds,
        ChartLayout layout,
        ITextMeasurer textMeasurer,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        AddAxisTitle(layout.CategoryAxis, isSecondary: false, categoryAxis: true);
        AddAxisTitle(layout.ValueAxis, isSecondary: false);
        AddAxisTitle(layout.SecondaryValueAxis, isSecondary: true);

        void AddAxisTitle(AxisLayout? axis, bool isSecondary, bool categoryAxis = false)
        {
            if (axis is null || string.IsNullOrWhiteSpace(axis.Title))
                return;

            var horizontal = axis.Side is AxisSide.Bottom or AxisSide.Top;
            var groupExtent = axis.GroupLabels.Select(label => label.OutwardOffset + label.Extent).DefaultIfEmpty(0).Max();
            if (ChartAxisLabelPlacement.ResolveSide(axis.Side, ChartAxisLabelPlacement.GetPosition(chart, axis.Side, isSecondary)) != axis.Side)
                groupExtent = 0;
            var categoryGapExtra = categoryAxis && chart.Type is not (ChartType.Scatter or ChartType.Bubble)
                ? Math.Max(0, ChartAxisLabelPlacement.CategoryGap(ChartAxisLabelStyle.FontSize(chart, horizontal), chart.XAxisLabelOffset) - 5)
                : 0;
            var titleXml = isSecondary ? chart.SecondaryAxisTitleVerbatimXml
                : horizontal ? chart.XAxisTitleVerbatimXml : chart.YAxisTitleVerbatimXml;
            var runs = ChartAxisTitleRuns.Read(titleXml, axis.Title, workbook.Theme);
            var manualTitle = isSecondary ? chart.SecondaryAxisTitleLayout
                : horizontal ? chart.XAxisTitleLayout : chart.YAxisTitleLayout;
            if (!isSecondary && manualTitle is not null && runs is null)
                return;

            var fontSize = ChartAxisTitleStyle.FontSize(chart, horizontal, isSecondary);
            var textSize = textMeasurer.Measure(axis.Title, PrintChartTextOverlayPlanner.FontFamily, fontSize, false, false);
            var width = textSize.Width > 0 ? textSize.Width : 60;
            var height = textSize.Height > 0 ? textSize.Height : fontSize + 4;
            var labelOutwardExtent = horizontal
                ? MeasureHorizontalAxisLabelOutwardExtent(chart, axis, textMeasurer)
                : ChartAxisTitleStyle.VerticalLabelOutwardExtent(chart, axis, textMeasurer, PrintChartTextOverlayPlanner.FontFamily, isSecondary);
            var titleGap = Math.Max(5 + categoryGapExtra + labelOutwardExtent + 2, groupExtent + 2);
            var color = ToPdfColor(ChartAxisTitleStyle.Color(chart, workbook.Theme, horizontal, isSecondary) ?? new CellColor(0x40, 0x40, 0x40));
            var titleRotation = ChartAxisTitleStyle.Rotation(chart, horizontal, isSecondary);
            if (runs is not null)
            {
                AddRichAxisTitle(runs, axis, fontSize, titleRotation ?? (horizontal ? 0 : axis.Side == AxisSide.Right ? 90 : -90),
                    titleGap, manualTitle, color, layout, chartBounds, textMeasurer, ops, pageHeightPoints, scaleX, scaleY);
                return;
            }

            var titleLines = ChartDataLabelTextPlanner.SplitLines(axis.Title);
            if (titleRotation is not null || isSecondary && chart.SecondaryAxisTitleLayout is not null || titleLines.Length > 1)
            {
                var authoredRotation = titleRotation ?? (horizontal ? 0 : axis.Side == AxisSide.Right ? 90 : -90);
                var gap = titleGap;
                var manual = isSecondary ? chart.SecondaryAxisTitleLayout : null;
                var fitted = ChartAxisTitleStyle.FitFontSize(axis.Side, layout.PlotArea, axis.LinePosition,
                    fontSize, width, height, authoredRotation, gap, manual, chartBounds.Width, chartBounds.Height);
                if (fitted < fontSize)
                {
                    fontSize = fitted;
                    textSize = textMeasurer.Measure(axis.Title, PrintChartTextOverlayPlanner.FontFamily, fontSize, false, false);
                    width = textSize.Width > 0 ? textSize.Width : width * fitted / Math.Max(1, ChartAxisTitleStyle.FontSize(chart, horizontal, isSecondary));
                    height = textSize.Height > 0 ? textSize.Height : fontSize + 4;
                }
                var bounds = ChartAxisTitleStyle.Place(axis.Side, layout.PlotArea, axis.LinePosition,
                    width, height, authoredRotation, gap, manual,
                    chartBounds.Width, chartBounds.Height);
                var titleOps = new List<PdfDrawOp>();
                var lineHeight = bounds.Height / titleLines.Length;
                for (var index = 0; index < titleLines.Length; index++)
                {
                    if (titleLines[index].Length == 0)
                        continue;
                    var lineWidth = titleLines.Length == 1 ? bounds.Width : textMeasurer.Measure(
                        titleLines[index], PrintChartTextOverlayPlanner.FontFamily, fontSize, false, false).Width;
                    titleOps.Add(new PdfText(
                        ToPdfX(chartBounds.Left + bounds.Left + Math.Max(0, (bounds.Width - lineWidth) / 2), scaleX),
                        pageHeightPoints - ((chartBounds.Top + bounds.Top + lineHeight * (index + 1)) * scaleY),
                        fontSize * scaleY, PdfFontFace.Regular, color,
                        PdfWinAnsiTextCapability.Truncate(titleLines[index], 128), PrintChartTextOverlayPlanner.FontFamily));
                }
                ops.Add(new PdfRotationGroup(
                    ToPdfX(chartBounds.Left + bounds.Center.X, scaleX),
                    pageHeightPoints - ((chartBounds.Top + bounds.Center.Y) * scaleY),
                    authoredRotation, titleOps));
                return;
            }
            double left;
            double top;
            double rotation;

            if (horizontal)
            {
                left = (layout.PlotArea.Left + layout.PlotArea.Right - width) / 2;
                top = axis.Side == AxisSide.Top
                    ? axis.LinePosition - titleGap - height
                    : axis.LinePosition + titleGap;
                rotation = 0;
            }
            else
            {
                var centerY = (layout.PlotArea.Top + layout.PlotArea.Bottom) / 2;
                if (axis.Side == AxisSide.Right)
                {
                    left = axis.LinePosition + titleGap + height;
                    top = centerY - width / 2;
                    rotation = 90;
                }
                else
                {
                    left = axis.LinePosition - titleGap - height;
                    top = centerY + width / 2;
                    rotation = -90;
                }
            }

            var pdfText = new PdfText(
                ToPdfX(chartBounds.Left + left, scaleX),
                pageHeightPoints - ((chartBounds.Top + top + height) * scaleY),
                fontSize * scaleY,
                PdfFontFace.Regular,
                color,
                PdfWinAnsiTextCapability.Truncate(axis.Title, 128),
                PrintChartTextOverlayPlanner.FontFamily);
            if (Math.Abs(rotation) < 0.01)
            {
                ops.Add(pdfText);
                return;
            }

            ops.Add(new PdfRotationGroup(
                ToPdfX(chartBounds.Left + left, scaleX),
                pageHeightPoints - ((chartBounds.Top + top) * scaleY),
                rotation,
                [pdfText]));
        }
    }

    private static void AddRichAxisTitle(
        IReadOnlyList<ChartAxisTitleRuns.TitleRun> runs, AxisLayout axis, double defaultSize,
        double rotation, double gap, ChartManualLayoutModel? manual, PdfColor defaultColor,
        ChartLayout layout, LayoutRect chartBounds, ITextMeasurer textMeasurer, List<PdfDrawOp> ops,
        double pageHeightPoints, double scaleX, double scaleY)
    {
        var lines = new List<List<ChartAxisTitleRuns.TitleRun>> { new() };
        foreach (var run in runs)
        {
            var parts = run.Text.Split('\n');
            for (var index = 0; index < parts.Length; index++)
            {
                if (index > 0) lines.Add(new());
                if (parts[index].Length > 0) lines[^1].Add(run with { Text = parts[index] });
            }
        }

        double Size(ChartAxisTitleRuns.TitleRun run) => run.FontSize ?? defaultSize;
        double Width(ChartAxisTitleRuns.TitleRun run) => textMeasurer.Measure(run.Text,
            run.FontFamily ?? PrintChartTextOverlayPlanner.FontFamily, Size(run), run.Bold == true, run.Italic == true).Width;
        var widths = lines.Select(line => line.Sum(Width)).ToArray();
        var heights = lines.Select(line => line.Select(Size).DefaultIfEmpty(defaultSize).Max() * 1.2).ToArray();
        var width = widths.Max();
        var height = heights.Sum();
        var fitted = ChartAxisTitleStyle.FitFontSize(axis.Side, layout.PlotArea, axis.LinePosition,
            defaultSize, width, height, rotation, gap, manual, chartBounds.Width, chartBounds.Height);
        var factor = fitted / defaultSize;
        var bounds = ChartAxisTitleStyle.Place(axis.Side, layout.PlotArea, axis.LinePosition,
            width * factor, height * factor, rotation, gap, manual, chartBounds.Width, chartBounds.Height);
        var titleOps = new List<PdfDrawOp>();
        var y = bounds.Top;
        for (var index = 0; index < lines.Count; index++)
        {
            var x = bounds.Left + Math.Max(0, (bounds.Width - widths[index] * factor) / 2);
            y += heights[index] * factor;
            foreach (var run in lines[index])
            {
                var size = Size(run) * factor;
                var runWidth = Width(run) * factor;
                var baseline = run.Baseline / 100000d * size;
                var px = ToPdfX(chartBounds.Left + x, scaleX);
                var py = pageHeightPoints - (chartBounds.Top + y - baseline) * scaleY;
                var color = run.Color is { } c ? ToPdfColor(c) : defaultColor;
                var runOps = new List<PdfDrawOp>();
                runOps.Add(new PdfText(px, py, size * scaleY, ToPdfFontFace(run.Bold == true, run.Italic == true),
                    color, run.Text, run.FontFamily ?? PrintChartTextOverlayPlanner.FontFamily));
                if (run.Underline == true)
                    runOps.Add(new PdfLine(px, py - size * scaleY * .12, px + runWidth * scaleX,
                        py - size * scaleY * .12, color, Math.Max(.5, size * scaleY / 16)));
                if (run.Strike)
                    runOps.Add(new PdfLine(px, py + size * scaleY * .3, px + runWidth * scaleX,
                        py + size * scaleY * .3, color, Math.Max(.5, size * scaleY / 16)));
                if (run.Opacity >= 1) titleOps.AddRange(runOps);
                else if (run.Opacity > 0) titleOps.Add(new PdfOpacityGroup(run.Opacity, runOps));
                x += runWidth;
            }
        }
        ops.Add(new PdfRotationGroup(ToPdfX(chartBounds.Left + bounds.Center.X, scaleX),
            pageHeightPoints - (chartBounds.Top + bounds.Center.Y) * scaleY, rotation, titleOps));
    }

    private static double MeasureHorizontalAxisLabelOutwardExtent(
        ChartModel chart,
        AxisLayout axis,
        ITextMeasurer textMeasurer)
    {
        if (!chart.ShowXAxisLabels || axis.Ticks.Count == 0)
            return 0;

        var fontSize = PositiveChartTextSize(chart.XAxisLabelFontSize, 10);
        var radians = Math.Abs(axis.LabelAngle) * Math.PI / 180;
        var sin = Math.Abs(Math.Sin(radians));
        var cos = Math.Abs(Math.Cos(radians));
        return axis.Ticks
            .Where(tick => !string.IsNullOrEmpty(tick.Label))
            .Select(tick =>
            {
                var size = textMeasurer.Measure(tick.Label, PrintChartTextOverlayPlanner.FontFamily, fontSize, false, false);
                return (size.Width / 2 * sin) + (size.Height * cos);
            })
            .DefaultIfEmpty(0)
            .Max();
    }

    private static void AddChartDataLabelOps(
        Workbook workbook,
        ChartModel chart,
        LayoutRect chartBounds,
        ChartLayout layout,
        ITextMeasurer textMeasurer,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        // Treemap labels are part of each tile's geometry and are already emitted by AddChartTreemapOps.
        if (layout.Type == ChartType.Treemap)
            return;

        var isFunnel = chart.Type == ChartType.Funnel;
        var defaultFontSize = isFunnel ? 10 : PositiveChartTextSize(chart.DataLabelFontSize, 10);
        var palette = ChartStylePlanner.BuildExcelSeriesPalette(workbook.Theme);

        foreach (var label in layout.DataLabels)
        {
            if (string.IsNullOrEmpty(label.Text) && label.LegendKeyWidth <= 0)
                continue;

            var seriesFormat = chart.SeriesDataLabelFormats.LastOrDefault(format => format.SeriesIndex == label.SeriesIndex);
            var pointFormat = chart.PointDataLabelFormats.LastOrDefault(format =>
                format.SeriesIndex == label.SeriesIndex && format.PointIndex == label.PointIndex);
            if (pointFormat?.IsDeleted == true)
                continue;
            if (seriesFormat?.IsDeleted == true && pointFormat?.IsDeleted != false)
                continue;

            var fill = isFunnel ? null : pointFormat?.ResolveFillColor(workbook.Theme)
                ?? seriesFormat?.ResolveFillColor(workbook.Theme)
                ?? chart.ResolveDataLabelFillColor(workbook.Theme);
            var border = isFunnel ? null : pointFormat?.ResolveBorderColor(workbook.Theme)
                ?? seriesFormat?.ResolveBorderColor(workbook.Theme)
                ?? chart.ResolveDataLabelBorderColor(workbook.Theme);
            var borderThickness = isFunnel
                ? 0
                : pointFormat?.BorderThickness
                  ?? seriesFormat?.BorderThickness
                  ?? (chart.DataLabelBorderThickness > 0
                      ? chart.DataLabelBorderThickness
                      : chart.ShowDataLabelCallouts ? chart.DataLabelLeaderLineThickness : 0);
            if (!double.IsFinite(borderThickness))
                borderThickness = 0;
            borderThickness = Math.Max(0, borderThickness);
            var textColor = ToPdfColor(isFunnel
                ? new CellColor(0xFF, 0xFF, 0xFF)
                : pointFormat?.ResolveTextColor(workbook.Theme)
                  ?? seriesFormat?.ResolveTextColor(workbook.Theme)
                  ?? chart.ResolveDataLabelTextColor(workbook.Theme)
                  ?? new CellColor(0x40, 0x40, 0x40));
            var requestedFontSize = pointFormat?.FontSize ?? seriesFormat?.FontSize ?? chart.DataLabelFontSize;
            var fontSize = isFunnel
                ? 10
                : label.FontSize ?? PositiveChartTextSize(requestedFontSize, 10);

            var bounds = label.Bounds;
            var fontScale = label.FontSize.HasValue ? 1 : defaultFontSize > 0 ? fontSize / defaultFontSize : 1;
            if (!isFunnel && double.IsFinite(fontScale) && Math.Abs(fontScale - 1) > 0.001)
            {
                var labelWidth = Math.Max(1, bounds.Width * fontScale);
                var labelHeight = Math.Max(1, bounds.Height * fontScale);
                bounds = new LayoutRect(label.Anchor.X - (labelWidth / 2), label.Anchor.Y - (labelHeight / 2), labelWidth, labelHeight);
            }
            var pdfX = ToPdfX(chartBounds.Left + bounds.Left, scaleX);
            var pdfTop = ToPdfY(chartBounds.Top + bounds.Top, pageHeightPoints, scaleY);
            var width = Math.Max(1, bounds.Width * scaleX);
            var height = Math.Max(1, bounds.Height * scaleY);
            if (label.LeaderLinePoints is { Count: > 1 } leaderPoints)
            {
                var leaderWidth = (double.IsFinite(chart.DataLabelLeaderLineThickness) && chart.DataLabelLeaderLineThickness > 0
                    ? chart.DataLabelLeaderLineThickness : 1) * Math.Min(scaleX, scaleY);
                var color = ToPdfColor(chart.ResolveDataLabelLeaderLineColor(workbook.Theme) ?? new CellColor(0x80, 0x80, 0x80));
                if (ChartPdfDash(chart.DataLabelLeaderLineDashStyle, leaderWidth) is { } dash)
                {
                    // Keep the dash phase continuous across the leader's elbow.
                    var contour = BuildSeriesContour(chartBounds, leaderPoints, scaleX, scaleY, pageHeightPoints) with { Closed = false };
                    ops.Add(new PdfPath([contour], null, color, leaderWidth, dash));
                }
                else
                {
                    for (var pointIndex = 1; pointIndex < leaderPoints.Count; pointIndex++)
                    {
                        var from = leaderPoints[pointIndex - 1];
                        var to = leaderPoints[pointIndex];
                        ops.Add(new PdfLine(
                            ToPdfX(chartBounds.Left + from.X, scaleX),
                            pageHeightPoints - ((chartBounds.Top + from.Y) * scaleY),
                            ToPdfX(chartBounds.Left + to.X, scaleX),
                            pageHeightPoints - ((chartBounds.Top + to.Y) * scaleY),
                            color, leaderWidth));
                    }
                }
            }
            var labelOps = new List<PdfDrawOp>();
            if (fill is { } fillColor)
                labelOps.Add(new PdfFillRect(pdfX, pdfTop - height, width, height, ToPdfColor(fillColor)));
            else if (!isFunnel && chart.ShowDataLabelCallouts)
                labelOps.Add(new PdfOpacityGroup(235d / 255, [new PdfFillRect(pdfX, pdfTop - height, width, height, new PdfColor(255, 255, 255))]));
            if (border is { } borderColor && borderThickness > 0)
                labelOps.Add(new PdfStrokeRect(
                    pdfX,
                    pdfTop - height,
                    width,
                    height,
                    ToPdfColor(borderColor),
                    borderThickness * Math.Min(scaleX, scaleY)));
            else if (!isFunnel && chart.ShowDataLabelCallouts && borderThickness > 0)
                labelOps.Add(new PdfStrokeRect(
                    pdfX,
                    pdfTop - height,
                    width,
                    height,
                    ToPdfColor(chart.ResolveDataLabelLeaderLineColor(workbook.Theme) ?? new CellColor(0x80, 0x80, 0x80)),
                    borderThickness * Math.Min(scaleX, scaleY)));

            var keyGutter = label.LegendKeyWidth * fontScale;
            if (keyGutter > 0)
            {
                var keySize = Math.Min(bounds.Height, Math.Max(1, keyGutter - (string.IsNullOrEmpty(label.Text) ? 0 : 3 * fontScale)));
                var key = ChartDataLabelLegendKeyPlanner.Resolve(chart, label.SeriesIndex, label.PointIndex, layout.Series, workbook.Theme, palette);
                var centerY = bounds.Top + bounds.Height / 2;
                if (key.IsSymbol)
                {
                    if (key.DrawLine)
                        AddChartStyledPolyline(chartBounds,
                            [new LayoutPoint(bounds.Left, centerY), new LayoutPoint(bounds.Left + keySize, centerY)],
                            key.Stroke, Math.Min(keySize / 2, key.StrokeWidth), key.Dash ?? ChartLineDashStyle.Solid,
                            labelOps, pageHeightPoints, scaleX, scaleY, key.StrokeOpacity);
                    if (key.Marker != ChartMarkerStyle.None)
                        AddChartMarker(chartBounds, new LayoutPoint(bounds.Left + keySize / 2, centerY),
                            Math.Min(keySize / 2, ChartMarkerSizing.RadiusInDips(key.MarkerSize)), key.Marker,
                            ToPdfColor(key.MarkerFill), ToPdfColor(key.MarkerStroke), key.MarkerFillOpacity, key.MarkerStrokeOpacity,
                            key.MarkerStrokeWidth, labelOps, pageHeightPoints, scaleX, scaleY);
                }
                else if (key.Fill is { } keyColor)
                    AddSeriesFillOp(labelOps, new PdfFillRect(pdfX, pdfTop - ((bounds.Height + keySize) / 2) * scaleY,
                        keySize * scaleX, keySize * scaleY, ToPdfColor(keyColor)), key.FillOpacity);
            }
            if (!string.IsNullOrEmpty(label.Text))
            {
                var runs = isFunnel ? null :
                    ChartAxisTitleRuns.ReadStyledDataLabel(pointFormat?.CustomTextXml, label.Text, workbook.Theme);
                if (runs is not null)
                {
                    AddRichChartDataLabel(runs, bounds, chartBounds, keyGutter, fontSize, textColor,
                        textMeasurer, labelOps, pageHeightPoints, scaleX, scaleY);
                }
                else
                {
                    var lines = ChartDataLabelTextPlanner.SplitLines(label.Text);
                    var lineHeight = bounds.Height / lines.Length;
                    for (var index = 0; index < lines.Length; index++)
                    {
                        if (lines[index].Length == 0)
                            continue;
                        var lineWidth = lines.Length == 1 ? 0 : textMeasurer.Measure(
                            lines[index], PrintChartTextOverlayPlanner.FontFamily, fontSize, false, false).Width;
                        var lineOffset = lines.Length == 1 ? 0 : Math.Max(0, (bounds.Width - keyGutter - lineWidth) / 2);
                        labelOps.Add(new PdfText(
                            pdfX + (keyGutter + lineOffset) * scaleX,
                            pageHeightPoints - ((chartBounds.Top + bounds.Top + lineHeight * (index + 1)) * scaleY),
                            fontSize * scaleY,
                            PdfFontFace.Regular,
                            textColor,
                            PdfWinAnsiTextCapability.Truncate(lines[index], 128),
                            PrintChartTextOverlayPlanner.FontFamily));
                    }
                }
            }

            var labelAngle = !isFunnel && double.IsFinite(chart.DataLabelAngle)
                ? chart.DataLabelAngle
                : 0;
            if (Math.Abs(labelAngle) > 0.5)
            {
                ops.Add(new PdfRotationGroup(
                    ToPdfX(chartBounds.Left + label.Anchor.X, scaleX),
                    pageHeightPoints - ((chartBounds.Top + label.Anchor.Y) * scaleY),
                    labelAngle,
                    labelOps));
            }
            else
            {
                ops.AddRange(labelOps);
            }
        }
    }

    private static void AddRichChartDataLabel(
        IReadOnlyList<ChartAxisTitleRuns.TitleRun> runs, LayoutRect bounds, LayoutRect chartBounds,
        double keyGutter, double fontSize, PdfColor defaultColor, ITextMeasurer measurer,
        List<PdfDrawOp> ops, double pageHeightPoints, double scaleX, double scaleY)
    {
        var lines = new List<List<ChartAxisTitleRuns.TitleRun>> { new() };
        foreach (var run in runs)
        {
            var parts = run.Text.Split('\n');
            for (var index = 0; index < parts.Length; index++)
            {
                if (index > 0) lines.Add(new());
                if (parts[index].Length > 0) lines[^1].Add(run with { Text = parts[index] });
            }
        }
        double Size(ChartAxisTitleRuns.TitleRun run) => run.FontSize ?? fontSize;
        double Width(ChartAxisTitleRuns.TitleRun run) => measurer.Measure(run.Text,
            run.FontFamily ?? PrintChartTextOverlayPlanner.FontFamily, Size(run), run.Bold == true, run.Italic == true).Width;
        var lineHeight = bounds.Height / lines.Count;
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var x = bounds.Left + keyGutter + Math.Max(0, (bounds.Width - keyGutter - line.Sum(Width)) / 2);
            foreach (var run in line)
            {
                var size = Size(run);
                var width = Width(run);
                var px = ToPdfX(chartBounds.Left + x, scaleX);
                var py = pageHeightPoints - (chartBounds.Top + bounds.Top + lineHeight * (index + 1)
                    - run.Baseline / 100000d * size) * scaleY;
                var color = run.Color is { } c ? ToPdfColor(c) : defaultColor;
                var runOps = new List<PdfDrawOp>
                {
                    new PdfText(px, py, size * scaleY, ToPdfFontFace(run.Bold == true, run.Italic == true),
                        color, run.Text, run.FontFamily ?? PrintChartTextOverlayPlanner.FontFamily)
                };
                if (run.Underline == true)
                    runOps.Add(new PdfLine(px, py - size * scaleY * .12, px + width * scaleX,
                        py - size * scaleY * .12, color, Math.Max(.5, size * scaleY / 16)));
                if (run.Strike)
                    runOps.Add(new PdfLine(px, py + size * scaleY * .3, px + width * scaleX,
                        py + size * scaleY * .3, color, Math.Max(.5, size * scaleY / 16)));
                if (run.Opacity >= 1) ops.AddRange(runOps);
                else if (run.Opacity > 0) ops.Add(new PdfOpacityGroup(run.Opacity, runOps));
                x += width;
            }
        }
    }

    private static void AddChartLegendOps(
        Workbook workbook,
        ChartModel chart,
        LayoutRect chartBounds,
        ChartLayout layout,
        IReadOnlyList<CellColor> palette,
        ITextMeasurer textMeasurer,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        if (layout.Legend.Position == ChartLegendPosition.None)
            return;

        var legendBounds = layout.Legend.Bounds;
        if (legendBounds.Width > 0 && legendBounds.Height > 0)
        {
            if (chart.ResolveLegendFillColor(workbook.Theme) is { } legendFill)
                ops.Add(new PdfFillRect(
                    ToPdfX(chartBounds.Left + legendBounds.Left, scaleX),
                    ToPdfY(chartBounds.Top + legendBounds.Bottom, pageHeightPoints, scaleY),
                    legendBounds.Width * scaleX,
                    legendBounds.Height * scaleY,
                    ToPdfColor(legendFill)));

            if (chart.ResolveLegendBorderColor(workbook.Theme) is { } legendBorder && chart.LegendBorderThickness > 0)
                ops.Add(new PdfStrokeRect(
                    ToPdfX(chartBounds.Left + legendBounds.Left, scaleX),
                    ToPdfY(chartBounds.Top + legendBounds.Bottom, pageHeightPoints, scaleY),
                    legendBounds.Width * scaleX,
                    legendBounds.Height * scaleY,
                    ToPdfColor(legendBorder),
                    chart.LegendBorderThickness * Math.Min(scaleX, scaleY)));
        }

        foreach (var entry in layout.Legend.Entries)
        {
            if (!string.IsNullOrWhiteSpace(entry.Label))
            {
                var format = ChartLegendTextStyle.Entry(chart, entry);
                var fontSize = ChartLegendTextStyle.FontSize(chart, format);
                var bold = ChartLegendTextStyle.Bold(chart, format);
                var italic = ChartLegendTextStyle.Italic(chart, format);
                var fontFamily = ChartLegendTextStyle.FontFamily(chart, format, workbook.Theme) ?? PrintChartTextOverlayPlanner.FontFamily;
                var textColor = ToPdfColor(ChartLegendTextStyle.Color(chart, workbook.Theme, format) ?? new CellColor(0x40, 0x40, 0x40));
                var fittedLabel = ChartLegendTextStyle.FitLabel(entry.Label, entry.LabelRect.Width, textMeasurer,
                    fontFamily, fontSize, bold, italic);
                var fontHeight = textMeasurer.Measure(entry.Label, fontFamily, fontSize, bold, italic).Height;
                var baseline = ToPdfY(
                    chartBounds.Top + entry.LabelRect.Top + Math.Max(0, (entry.LabelRect.Height - fontHeight) / 2) + fontHeight,
                    pageHeightPoints,
                    scaleY);
                ops.Add(new PdfText(
                    ToPdfX(chartBounds.Left + entry.LabelRect.Left, scaleX),
                    baseline,
                    fontSize * scaleY,
                    ToPdfFontFace(bold, italic),
                    textColor,
                    PdfWinAnsiTextCapability.Truncate(fittedLabel, 128),
                    fontFamily));
            }

            if (entry.HideSwatch || entry.SwatchRect.Width <= 0 || entry.SwatchRect.Height <= 0)
                continue;

            var swatch = entry.SwatchRect;
            var series = layout.Series.FirstOrDefault(candidate => candidate.SeriesIndex == entry.SeriesIndex);
            if (entry.IsTrendline)
            {
                var style = entry.TrendlineStyle ?? chart;
                var color = style.ResolveTrendlineColor(workbook.Theme) ?? new CellColor(0x44, 0x72, 0xC4);
                var centerY = swatch.Top + swatch.Height / 2;
                AddChartStyledPolyline(chartBounds,
                    [new LayoutPoint(swatch.Left, centerY), new LayoutPoint(swatch.Right, centerY)],
                    color, style.TrendlineThickness > 0 ? style.TrendlineThickness : 1.5,
                    style.TrendlineDashStyle, ops, pageHeightPoints, scaleX, scaleY);
                continue;
            }

            var isLine = series?.Kind is SeriesGeometryKind.Line or SeriesGeometryKind.RadarPolyline;
            var isScatter = series?.Kind == SeriesGeometryKind.ScatterPoints;
            var isBubble = series?.Kind == SeriesGeometryKind.Bubbles;
            if (isLine || isScatter || isBubble)
            {
                var format = ChartStylePlanner.FindSeriesFormat(chart, entry.SeriesIndex);
                var paint = ChartStylePlanner.ResolveSeriesPaint(chart, entry.SeriesIndex, workbook.Theme, palette);
                var connects = isLine || isScatter && ChartStylePlanner.ScatterConnectsPoints(chart, entry.SeriesIndex);
                if (connects && format?.NoLine != true)
                {
                    var centerY = swatch.Top + swatch.Height / 2;
                    AddChartStyledPolyline(chartBounds,
                        [new LayoutPoint(swatch.Left, centerY), new LayoutPoint(swatch.Right, centerY)],
                        paint.StrokeColor, format?.StrokeThickness ?? (isScatter ? 1 : 2),
                        format?.DashStyle ?? ChartLineDashStyle.Solid, ops, pageHeightPoints, scaleX, scaleY,
                        ResolveSeriesStrokeOpacity(chart, entry.SeriesIndex, workbook.Theme));
                }

                var defaultMarker = series?.Kind == SeriesGeometryKind.RadarPolyline && chart.RadarFilled != true
                    ? ChartMarkerStyle.Circle
                    : isLine ? ChartMarkerStyle.None : ChartMarkerStyle.Circle;
                var marker = format?.MarkerStyle ?? defaultMarker;
                if (series?.Kind == SeriesGeometryKind.RadarPolyline && chart.RadarFilled == true)
                    marker = ChartMarkerStyle.None;
                if (marker != ChartMarkerStyle.None)
                {
                    var center = new LayoutPoint(swatch.Left + swatch.Width / 2, swatch.Top + swatch.Height / 2);
                    var sample = new SeriesLayout
                    {
                        SeriesIndex = entry.SeriesIndex,
                        Kind = series!.Kind,
                        Points = [new SeriesPoint(-1, 0, 0, center)],
                    };
                    AddChartSeriesMarkers(chart, workbook.Theme, chartBounds, sample, paint, marker,
                        isBubble ? 5.25 : format?.MarkerSize, ops, pageHeightPoints, scaleX, scaleY);
                }
                continue;
            }

            CellColor? fill;
            var fillOpacity = 1d;
            if (entry.IsStockVolume)
            {
                fill = palette.Count > 0 ? palette[0] : null;
            }
            else if (entry.WaterfallKind is { } waterfallKind)
            {
                fill = ChartRenderPolicyPlanner.ResolveWaterfallBarColor(waterfallKind, palette);
            }
            else if (entry.IsSurfaceBand)
            {
                fill = SurfaceChartPlanner.ResolveBandFillColor(palette, entry.SeriesIndex, chart, workbook.Theme);
            }
            else if (ChartTypeSupport.IsPieFamily(chart.Type))
            {
                // Pie legend entries identify points, while formatting is keyed by series.
                var pieSeriesIndex = layout.Series.FirstOrDefault(candidate => candidate.Kind == SeriesGeometryKind.PieSlices)?.SeriesIndex ?? 0;
                var pointFormat = ChartStylePlanner.FindPointFillFormat(chart, pieSeriesIndex, entry.SeriesIndex);
                var pointFill = pointFormat?.ResolveFillColor(workbook.Theme);
                var seriesFormat = ChartStylePlanner.FindSeriesFormat(chart, pieSeriesIndex);
                var seriesFill = seriesFormat?.ResolveFillColor(workbook.Theme);
                fill = pointFill ?? (seriesFormat?.NoFill == true
                    ? null
                    : seriesFill ?? (palette.Count > 0 ? palette[Math.Abs(entry.SeriesIndex) % palette.Count] : null));
                fillOpacity = pointFill is not null
                    ? ResolvePointFillOpacity(pointFormat)
                    : seriesFill is not null ? ResolveSeriesFillOpacity(chart, pieSeriesIndex) : 1;
            }
            else
            {
                var format = ChartStylePlanner.FindSeriesFormat(chart, entry.SeriesIndex);
                fill = format?.NoFill == true
                    ? null
                    : ChartStylePlanner.ResolveSeriesPaint(chart, entry.SeriesIndex, workbook.Theme, palette).FillColor;
                fillOpacity = ResolveSeriesFillOpacity(chart, entry.SeriesIndex);
            }

            if (fill is not { } fillColor)
                continue;

            var pdfX = ToPdfX(chartBounds.Left + swatch.Left, scaleX);
            var pdfTop = ToPdfY(chartBounds.Top + swatch.Top, pageHeightPoints, scaleY);
            var width = swatch.Width * scaleX;
            var height = swatch.Height * scaleY;
            AddSeriesFillOp(ops, new PdfFillRect(pdfX, pdfTop - height, width, height, ToPdfColor(fillColor)), fillOpacity);


        }
    }

    private static void AddChartDataTableOps(
        ChartModel chart,
        WorkbookTheme theme,
        IReadOnlyList<CellColor> palette,
        IReadOnlyDictionary<int, int> legendKeys,
        ChartLayout chartLayout,
        LayoutRect chartBounds,
        PlotRect originalPlotArea,
        IReadOnlyList<IReadOnlyList<string>> rows,
        double height,
        double fontSize,
        ITextMeasurer textMeasurer,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        if (chart.DataTable is not { } table || rows.Count == 0 || height <= 0)
            return;

        var left = originalPlotArea.X;
        var width = originalPlotArea.Width;
        var top = originalPlotArea.Y + originalPlotArea.Height - height;
        var rowHeight = height / rows.Count;
        var seriesRows = ChartDataTableRowsPlanner.UsesSeriesRows(chart);
        IReadOnlyList<double> columnWidths;
        if (seriesRows)
        {
            // Excel's series-by-category grid: series names left of the plot, one column per
            // category slot (shared with the Avalonia chart visual).
            var grid = ChartDataTableLayoutPlanner.PlanSeriesRowColumns(rows, legendKeys, left, width, fontSize, textMeasurer);
            columnWidths = grid.Widths;
            fontSize = grid.FontSize;
            left = grid.Left;
            width = grid.Widths.Sum();
        }
        else
        {
            var columns = ChartDataTableLayoutPlanner.PlanColumns(rows, legendKeys, width, fontSize, textMeasurer);
            columnWidths = columns.Widths;
            fontSize = columns.FontSize;
        }
        var headerLeft = seriesRows && columnWidths.Count > 0 ? left + columnWidths[0] : left;

        var tableFill = table.ResolveFillColor(theme) ?? CellColor.White;
        var tableText = table.ResolveTextColor(theme) ?? new CellColor(64, 64, 64);
        var tableBorder = table.ResolveBorderColor(theme) ?? new CellColor(166, 166, 166);
        var borderThickness = table.BorderThickness is { } requestedThickness && double.IsFinite(requestedThickness)
            ? Math.Clamp(requestedThickness, 0, 20)
            : 1;
        var showOutline = table.ShowOutline != false;
        var showHorizontal = table.ShowHorizontalBorder != false;
        var showVertical = table.ShowVerticalBorder != false;

        void AddFill(double x, double y, double w, double h)
        {
            if (w <= 0 || h <= 0)
                return;
            ops.Add(new PdfFillRect(
                ToPdfX(chartBounds.Left + x, scaleX),
                ToPdfY(chartBounds.Top + y + h, pageHeightPoints, scaleY),
                w * scaleX,
                h * scaleY,
                ToPdfColor(tableFill)));
        }

        // A series-by-category table leaves its top-left cell (above the series names) empty and
        // unframed, as Excel does: the header row starts at the plot area's left edge.
        AddFill(headerLeft, top, left + width - headerLeft, seriesRows ? rowHeight : height);
        if (seriesRows)
            AddFill(left, top + rowHeight, width, height - rowHeight);

        var borderColor = ToPdfColor(tableBorder);
        var lineWidth = borderThickness * ((scaleX + scaleY) / 2);
        void AddLine(double x1, double y1, double x2, double y2)
        {
            ops.Add(new PdfLine(
                ToPdfX(chartBounds.Left + x1, scaleX),
                ToPdfY(chartBounds.Top + y1, pageHeightPoints, scaleY),
                ToPdfX(chartBounds.Left + x2, scaleX),
                ToPdfY(chartBounds.Top + y2, pageHeightPoints, scaleY),
                borderColor,
                lineWidth));
        }

        void AddHorizontal(double y) => AddLine(left, y, left + width, y);

        if (lineWidth > 0 && showOutline)
        {
            AddLine(headerLeft, top, left + width, top);
            AddHorizontal(top + height);
            AddLine(left, seriesRows ? top + rowHeight : top, left, top + height);
            AddLine(left + width, top, left + width, top + height);
            if (seriesRows)
            {
                AddLine(left, top + rowHeight, headerLeft, top + rowHeight);
                AddLine(headerLeft, top, headerLeft, top + rowHeight);
            }
        }

        var columnLeft = left;
        for (var column = 0; column < columnWidths.Count - 1; column++)
        {
            columnLeft += columnWidths[column];
            if (lineWidth > 0 && showVertical)
                AddLine(columnLeft, seriesRows && column == 0 ? top + rowHeight : top, columnLeft, top + height);
        }

        var textColor = ToPdfColor(tableText);
        for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
        {
            var cellLeft = left;
            for (var column = 0; column < columnWidths.Count; column++)
            {
                var text = column < rows[rowIndex].Count ? rows[rowIndex][column] : string.Empty;
                if (!string.IsNullOrEmpty(text))
                {
                    var cellWidth = columnWidths[column];
                    var hasKey = ChartDataTableLegendKeyPlanner.TryGetKey(seriesRows, legendKeys, rowIndex, column, out var seriesIndex);
                    var keyWidth = hasKey ? Math.Min(12, Math.Max(0, cellWidth - 8)) : 0;
                    if (hasKey)
                    {
                        var size = Math.Min(8, Math.Min(keyWidth, rowHeight));
                        var keyLeft = cellLeft + 4;
                        var keyCenterY = top + (rowIndex + 0.5) * rowHeight;
                        if (seriesIndex < 0)
                        {
                            var color = seriesIndex == ChartDataTableLegendKeyPlanner.StockVolume
                                ? ChartStylePlanner.GetPaletteColor(palette, 0) : new CellColor(0x59, 0x59, 0x59);
                            AddSeriesFillOp(ops, new PdfFillRect(
                                ToPdfX(chartBounds.Left + keyLeft, scaleX),
                                ToPdfY(chartBounds.Top + keyCenterY + size / 2, pageHeightPoints, scaleY),
                                size * scaleX, size * scaleY, ToPdfColor(color)), 1);
                        }
                        else
                        {
                            var key = ChartDataLabelLegendKeyPlanner.Resolve(chart, seriesIndex, -1, chartLayout.Series, theme, palette);
                            if (key.IsSymbol)
                            {
                                if (key.DrawLine)
                                    AddChartStyledPolyline(chartBounds,
                                        [new LayoutPoint(keyLeft, keyCenterY), new LayoutPoint(keyLeft + size, keyCenterY)],
                                        key.Stroke, Math.Min(size / 2, key.StrokeWidth), key.Dash ?? ChartLineDashStyle.Solid,
                                        ops, pageHeightPoints, scaleX, scaleY, key.StrokeOpacity);
                                if (key.Marker != ChartMarkerStyle.None)
                                    AddChartMarker(chartBounds, new LayoutPoint(keyLeft + size / 2, keyCenterY),
                                        Math.Min(size / 2, ChartMarkerSizing.RadiusInDips(key.MarkerSize)), key.Marker,
                                        ToPdfColor(key.MarkerFill), ToPdfColor(key.MarkerStroke), key.MarkerFillOpacity,
                                        key.MarkerStrokeOpacity, key.MarkerStrokeWidth, ops, pageHeightPoints, scaleX, scaleY);
                            }
                            else if (key.Fill is { } fill)
                                AddSeriesFillOp(ops, new PdfFillRect(
                                    ToPdfX(chartBounds.Left + keyLeft, scaleX),
                                    ToPdfY(chartBounds.Top + keyCenterY + size / 2, pageHeightPoints, scaleY),
                                    size * scaleX, size * scaleY, ToPdfColor(fill)), key.FillOpacity);
                        }
                    }
                    var fittedText = FitPdfChartDataTableText(
                        ChartDataTableLegendKeyPlanner.GetLabel(text, hasKey),
                        Math.Max(0, cellWidth - 8 - keyWidth),
                        fontSize,
                        textMeasurer);
                    var baseline = ToPdfY(
                        chartBounds.Top + top + ((rowIndex + 0.68) * rowHeight),
                        pageHeightPoints,
                        scaleY);
                    if (fittedText.Length > 0)
                    {
                        // Category headers and values are centered in their columns in Excel.
                        var textLeft = seriesRows && column > 0
                            ? cellLeft + ((cellWidth - textMeasurer.Measure(fittedText, null, fontSize, false, false).Width) / 2)
                            : cellLeft + 4 + keyWidth;
                        ops.Add(new PdfText(
                            ToPdfX(chartBounds.Left + textLeft, scaleX),
                            baseline,
                            Math.Max(1, fontSize * scaleY),
                            PdfFontFace.Regular,
                            textColor,
                            fittedText));
                    }
                }
                cellLeft += columnWidths[column];
            }

            if (lineWidth > 0 && showHorizontal && rowIndex > 0)
                AddHorizontal(top + rowIndex * rowHeight);
        }
    }

    private static string FitPdfChartDataTableText(
        string text,
        double availableWidth,
        double fontSize,
        ITextMeasurer textMeasurer)
    {
        var fitted = PdfWinAnsiTextCapability.Truncate(text, 128);
        if (textMeasurer.Measure(fitted, null, fontSize, false, false).Width <= availableWidth)
            return fitted;

        const string ellipsis = "…";
        if (availableWidth <= 0 || textMeasurer.Measure(ellipsis, null, fontSize, false, false).Width > availableWidth)
            return string.Empty;

        while (fitted.Length > 0 && textMeasurer.Measure(fitted + ellipsis, null, fontSize, false, false).Width > availableWidth)
            fitted = fitted[..^1];
        return fitted + ellipsis;
    }

    // Surface charts (3-D surface, wireframe, contour): band-coloured pieces, walls and gridlines in
    // painting order, matching AvaloniaChartRenderer.RenderSurfacePrimitives.
    private static void AddChartSurfacePrimitiveOps(
        ChartModel chart,
        WorkbookTheme theme,
        LayoutRect chartBounds,
        SeriesLayout series,
        IReadOnlyList<CellColor> palette,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        foreach (var primitive in series.SurfacePrimitives)
        {
            if (primitive.Points.Count < 2)
                continue;

            var paint = SurfaceChartPlanner.ResolvePaint(primitive, palette, chart, theme);
            var pathPoints = primitive.Points.Select(p => ToSeriesPathPoint(chartBounds, p, scaleX, scaleY, pageHeightPoints)).ToList();
            var contour = new PdfPathContour(pathPoints[0], pathPoints.Skip(1).Select(PdfPathSegment.LineTo).ToList(), Closed: primitive.Closed);
            ops.Add(new PdfPath(
                [contour],
                primitive.Closed && paint.Fill is { } fill ? ToPdfColor(fill) : null,
                paint.Stroke is { } stroke ? ToPdfColor(stroke) : null,
                Math.Max(0.25, paint.StrokeThickness * Math.Min(scaleX, scaleY))));
        }
    }

    // Axis labels of a projected surface box / contour plot (ChartLayout.FreeLabels).
    private static void AddChartFreeLabelOps(
        ChartModel chart,
        WorkbookTheme theme,
        LayoutRect chartBounds,
        IReadOnlyList<ChartFreeLabel> labels,
        ITextMeasurer textMeasurer,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        if (labels.Count == 0)
            return;

        var color = ToPdfColor(chart.ResolveYAxisLabelTextColor(theme) ?? new CellColor(0x40, 0x40, 0x40));
        foreach (var label in labels)
        {
            var size = textMeasurer.Measure(label.Text, null, label.FontSize, false, false);
            var bounds = label.Bounds(size);
            var fontSize = Math.Max(1, label.FontSize * scaleY);
            ops.Add(new PdfText(
                ToPdfX(chartBounds.Left + bounds.Left, scaleX),
                pageHeightPoints - (((chartBounds.Top + bounds.Top) * scaleY) + fontSize),
                fontSize,
                PdfFontFace.Regular,
                color,
                PdfWinAnsiTextCapability.Truncate(label.Text, 128)));
        }
    }

    private static void AddChartBarOps(
        Workbook workbook,
        ChartModel chart,
        LayoutRect chartBounds,
        SeriesLayout series,
        int barSeriesCount,
        IReadOnlyList<CellColor> palette,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY,
        LayoutRect plotArea,
        LayoutPoint? chartDepth)
    {
        var isBoxPlot = chart.Type == ChartType.BoxAndWhisker;
        var isFunnel = chart.Type == ChartType.Funnel;
        var isParetoBars = chart.Type == ChartType.Pareto && series.SeriesIndex != -1;
        var paint = isBoxPlot
            ? new ChartBarPaint(new CellColor(0x5B, 0x9B, 0xD5), new CellColor(0x1F, 0x49, 0x7D), 1.5)
            : isFunnel
                ? new ChartBarPaint(palette[0], new CellColor(0xFF, 0xFF, 0xFF), 1.5)
            : isParetoBars
                ? new ChartBarPaint(new CellColor(0x44, 0x72, 0xC4), null, 0)
            : series.IsStockVolumeSeries
                ? new ChartBarPaint(palette[0], null, 0)
                : ChartStylePlanner.ResolveBarPaint(chart, series.SeriesIndex, workbook.Theme, palette);
        var funnelPaletteIndex = 0;
        foreach (var bar in series.Bars)
        {
            var funnelPointIndex = funnelPaletteIndex++;
            if (bar.Rect.Width <= 0 || bar.Rect.Height <= 0)
                continue;

            var varyColorsFill = series.IsStockVolumeSeries
                ? null
                : ChartStylePlanner.ResolveVaryColorsPointFill(
                    chart,
                    series.SeriesIndex,
                    bar.PointIndex,
                    barSeriesCount,
                    workbook.Theme,
                    palette);
            var waterfallColor = bar.WaterfallKind is { } waterfallKind
                ? ChartRenderPolicyPlanner.ResolveWaterfallBarColor(waterfallKind, palette)
                : (CellColor?)null;
            var invertNegative = !isBoxPlot && !isFunnel && !isParetoBars && !series.IsStockVolumeSeries &&
                waterfallColor is null && bar.Value < 0 &&
                ChartStylePlanner.FindSeriesFormat(chart, series.SeriesIndex) is { InvertIfNegative: true, NoFill: false };
            var fill = invertNegative ? CellColor.White
                : isParetoBars
                ? new CellColor(0x44, 0x72, 0xC4)
                : isFunnel
                ? ChartStylePlanner.GetPaletteColor(palette, funnelPointIndex)
                : series.IsStockVolumeSeries
                ? palette[0]
                : waterfallColor ?? bar.FillColorOverride
                    ?? varyColorsFill
                    ?? paint.FillColor;
            var pointFillFormat = ChartStylePlanner.FindPointFillFormat(chart, series.SeriesIndex, bar.PointIndex);
            var usesSeriesFill = !isBoxPlot
                && !series.IsStockVolumeSeries
                && waterfallColor is null
                && bar.FillColorOverride is null
                && varyColorsFill is null;
            var fillOpacity = invertNegative ? 1
                : isFunnel
                ? 210 / 255d
                : isParetoBars
                ? 1
                : usesSeriesFill
                ? ResolveSeriesFillOpacity(chart, series.SeriesIndex)
                : ResolvePointFillOpacity(pointFillFormat);

            // Cylinder / cone / pyramid 3-D columns: paint the projected faces instead of the box.
            var shape = chart.Type is ChartType.ThreeDColumn or ChartType.ThreeDBar
                ? chart.ResolveBarShape(series.SeriesIndex)
                : ChartBarShape.Box;
            if (shape != ChartBarShape.Box)
            {
                var faces = ChartBarShapeGeometry.BuildPixelFaces(
                    shape, chart.Type == ChartType.ThreeDBar, bar.Rect, bar.Value, plotArea, chartDepth);
                if (fill is { } shapeFill)
                {
                    foreach (var face in faces)
                    {
                        var faceColor = ToPdfColor(ChartBarShapeGeometry.Shade(shapeFill, face.Shade));
                        AddSeriesFillOp(ops, new PdfPath(
                            [BuildSeriesContour(chartBounds, face.Points, scaleX, scaleY, pageHeightPoints)],
                            faceColor, faceColor, Math.Max(0.25, 0.5 * Math.Min(scaleX, scaleY))), fillOpacity);
                    }
                }
                var outline = pointFillFormat?.NoLine == true ? null :
                    pointFillFormat?.ResolveStrokeColor(workbook.Theme) ?? paint.StrokeColor;
                var thickness = pointFillFormat?.StrokeThickness ??
                    (paint.StrokeThickness > 0 ? paint.StrokeThickness :
                     pointFillFormat?.ResolveStrokeColor(workbook.Theme) is not null ? 0.75 : 0);
                var seriesFormat = ChartStylePlanner.FindSeriesFormat(chart, series.SeriesIndex);
                var hasAuthoredOutline = seriesFormat?.ResolveStrokeColor(workbook.Theme) is not null ||
                    seriesFormat?.StrokeThickness is not null || pointFillFormat?.ResolveStrokeColor(workbook.Theme) is not null ||
                    pointFillFormat?.StrokeThickness is not null;
                var silhouette = ChartBarShapeGeometry.Outline(faces);
                if (hasAuthoredOutline && outline is { } outlineColor && thickness > 0 && silhouette.Count >= 3)
                {
                    var pdfWidth = Math.Max(0.25, thickness * Math.Min(scaleX, scaleY));
                    var path = new PdfPath([BuildSeriesContour(chartBounds, silhouette, scaleX, scaleY, pageHeightPoints)],
                        null, ToPdfColor(outlineColor), pdfWidth, ChartPdfDash(seriesFormat?.DashStyle, pdfWidth));
                    if (pointFillFormat?.ResolveStrokeColor(workbook.Theme) is not null || pointFillFormat?.StrokeAlpha is not null)
                        AddSeriesStrokeOp(ops, path, ResolvePointStrokeOpacity(pointFillFormat));
                    else
                        AddSeriesStrokeOp(ops, path, chart, series.SeriesIndex, workbook.Theme);
                }

                continue;
            }

            var isThreeD = chart.Type is ChartType.ThreeDColumn or ChartType.ThreeDBar;
            var depth = ChartBarShapeGeometry.ResolveBarDepth(chartDepth, chart.Type == ChartType.ThreeDBar, bar.Value);
            var facets = depth is { } d ? ChartBarShapeGeometry.BuildBoxPixelFacets(bar.Rect, d)
                : ChartBarShapeGeometry.BuildBoxPixelFacets(bar.Rect);
            if (isThreeD && fill is { } sideFill)
                AddBoxFacet(facets.Side,
                    ChartBarShapeGeometry.ShadePixelFacet(sideFill, 0.66), fillOpacity);

            if (fill is { } fillColor)
            {
                AddSeriesFillOp(ops, new PdfFillRect(
                    ToPdfX(chartBounds.Left + bar.Rect.Left, scaleX),
                    ToPdfY(chartBounds.Top + bar.Rect.Bottom, pageHeightPoints, scaleY),
                    bar.Rect.Width * scaleX,
                    bar.Rect.Height * scaleY,
                    ToPdfColor(fillColor)), fillOpacity);
            }

            var stroke = chart.Type == ChartType.Waterfall ? (CellColor?)null
                : chart.Type == ChartType.Histogram && paint.StrokeColor is null ? CellColor.White
                : paint.StrokeColor;
            var strokeThickness = chart.Type == ChartType.Histogram && paint.StrokeColor is null ? 1 : paint.StrokeThickness;
            var pointStroke = pointFillFormat?.ResolveStrokeColor(workbook.Theme);
            if (pointFillFormat?.NoLine == true)
                stroke = null;
            else if (pointStroke is not null)
                stroke = pointStroke;
            strokeThickness = pointFillFormat?.StrokeThickness ?? (strokeThickness > 0 ? strokeThickness : pointStroke is not null ? 0.75 : 0);
            if (stroke is { } strokeColor && strokeThickness > 0)
            {
                var strokeOp = new PdfStrokeRect(
                    ToPdfX(chartBounds.Left + bar.Rect.Left, scaleX),
                    ToPdfY(chartBounds.Top + bar.Rect.Bottom, pageHeightPoints, scaleY),
                    bar.Rect.Width * scaleX,
                    bar.Rect.Height * scaleY,
                    ToPdfColor(strokeColor),
                    Math.Max(0.25, strokeThickness * Math.Min(scaleX, scaleY)));
                if (pointStroke is not null || pointFillFormat?.StrokeAlpha is not null)
                    AddSeriesStrokeOp(ops, strokeOp, ResolvePointStrokeOpacity(pointFillFormat));
                else if (isBoxPlot || isFunnel || chart.Type == ChartType.Histogram)
                    AddSeriesStrokeOp(ops, strokeOp, 1);
                else
                    AddSeriesStrokeOp(ops, strokeOp, chart, series.SeriesIndex, workbook.Theme);
            }

            if (isThreeD && fill is { } topFill)
                AddBoxFacet(facets.Top,
                    ChartBarShapeGeometry.ShadePixelFacet(topFill, 0.82), fillOpacity);

        }

        if (chart.ShowSeriesLines && series.WaterfallConnectors.Count > 0)
        {
            var (color, thickness, dash) = ChartStylePlanner.ResolveSeriesLineStroke(chart, workbook.Theme);
            if (thickness <= 0)
                return;
            foreach (var (left, right) in series.WaterfallConnectors)
                AddChartStyledPolyline(chartBounds, [left, right], color, thickness, dash,
                    ops, pageHeightPoints, scaleX, scaleY);
        }

        void AddBoxFacet(IReadOnlyList<LayoutPoint> points, CellColor color, double opacity)
        {
            var contour = BuildSeriesContour(chartBounds, points, scaleX, scaleY, pageHeightPoints);
            AddSeriesFillOp(ops, new PdfPath([contour], ToPdfColor(color),
                ToPdfColor(ChartBarShapeGeometry.ShadePixelFacet(color, 0.8)),
                Math.Max(0.25, 0.5 * Math.Min(scaleX, scaleY))), opacity);
        }
    }

    private static void AddChartLineOps(
        Workbook workbook,
        ChartModel chart,
        LayoutRect chartBounds,
        SeriesLayout series,
        IReadOnlyList<CellColor> palette,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        var format = ChartStylePlanner.FindSeriesFormat(chart, series.SeriesIndex);
        if (series.Points.Count == 0)
            return;

        if (chart.Type == ChartType.Pareto && series.SeriesIndex == -1)
        {
            var paretoColor = ToPdfColor(new CellColor(0xFF, 0x45, 0x00));
            AddChartStyledPolyline(
                chartBounds,
                series.CurvePoints.Count > 1 ? series.CurvePoints : series.Points.Select(point => point.Position).ToArray(),
                new CellColor(0xFF, 0x45, 0x00),
                2,
                ChartLineDashStyle.Solid,
                ops,
                pageHeightPoints,
                scaleX,
                scaleY,
                1);
            foreach (var point in series.Points)
            {
                AddSeriesFillEllipse(ops, chartBounds, point.Position, 4, paretoColor,
                    pageHeightPoints, scaleX, scaleY);
                AddSeriesStrokeEllipse(ops, chartBounds, point.Position, 4, paretoColor, 2,
                    pageHeightPoints, scaleX, scaleY);
            }
            return;
        }

        var paint = ChartStylePlanner.ResolveSeriesPaint(chart, series.SeriesIndex, workbook.Theme, palette);
        var strokeWidth = format?.StrokeThickness ?? 2.0;
        if (format?.NoLine != true)
        {
            var color = paint.StrokeColor;
            var shade = new CellColor((byte)(color.R * 0.8), (byte)(color.G * 0.8), (byte)(color.B * 0.8));
            foreach (var ribbon in ThreeDLineProjection.Ribbons(series))
            {
                var contour = BuildSeriesContour(chartBounds, ribbon, scaleX, scaleY, pageHeightPoints);
                ops.Add(new PdfOpacityGroup(ResolveSeriesStrokeOpacity(chart, series.SeriesIndex, workbook.Theme),
                    [new PdfPath([contour], ToPdfColor(shade), null, 0)]));
            }
        }
        if (format?.NoLine != true)
        {
            var points = series.CurvePoints.Count > 1
                ? series.CurvePoints
                : series.Points.Select(point => point.Position).ToArray();
            AddChartStyledPolyline(
                chartBounds,
                points,
                paint.StrokeColor,
                strokeWidth,
                format?.DashStyle ?? ChartLineDashStyle.Solid,
                ops,
                pageHeightPoints,
                scaleX,
                scaleY,
                ResolveSeriesStrokeOpacity(chart, series.SeriesIndex, workbook.Theme));
        }

        AddChartSeriesMarkers(chart, workbook.Theme, chartBounds, series, paint, format?.MarkerStyle ?? ChartMarkerStyle.None,
            format?.MarkerSize, ops, pageHeightPoints, scaleX, scaleY);
    }

    private static void AddChartSeriesMarkers(
        ChartModel chart,
        WorkbookTheme theme,
        LayoutRect chartBounds,
        SeriesLayout series,
        ChartSeriesPaint paint,
        ChartMarkerStyle defaultStyle,
        double? seriesMarkerSize,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY,
        double markerStrokeThickness = 1)
    {
        var fillOpacity = ResolveSeriesFillOpacity(chart, series.SeriesIndex);
        var seriesFormat = ChartStylePlanner.FindSeriesFormat(chart, series.SeriesIndex);
        var markerBorder = ChartStylePlanner.ResolveMarkerBorderColor(seriesFormat, theme);
        var strokeOpacity = ResolveSeriesStrokeOpacity(chart, series.SeriesIndex, theme);
        foreach (var point in series.Points)
        {
            if (!double.IsFinite(point.Position.X) || !double.IsFinite(point.Position.Y))
                continue;
            var pointFormat = FindPointMarkerFormat(chart, series.SeriesIndex, point.PointIndex);
            var style = pointFormat?.MarkerStyle ?? defaultStyle;
            if (style == ChartMarkerStyle.None)
                continue;

            var radius = ChartMarkerSizing.RadiusInDips(pointFormat?.MarkerSize ?? seriesMarkerSize);
            var center = point.Position;
            var pointFillOverride = pointFormat?.ResolveFillColor(theme);
            var pointStrokeOverride = pointFormat?.ResolveBorderColor(theme);
            var pointFillOpacity = pointFormat?.FillAlpha ?? (pointFillOverride is null ? fillOpacity : 1);
            var pointStrokeOpacity = pointFormat?.BorderAlpha ?? (pointStrokeOverride is not null || markerBorder is not null ? 1 : strokeOpacity);
            var pointStrokeThickness = pointFormat?.BorderThickness ?? seriesFormat?.MarkerBorderThickness
                ?? seriesFormat?.StrokeThickness ?? (series.Kind is SeriesGeometryKind.Line or SeriesGeometryKind.Area ? 2 : markerStrokeThickness);
            var fillColor = pointFillOverride ?? paint.FillColor;
            var strokeColor = pointStrokeOverride ?? markerBorder ?? paint.StrokeColor;
            var fill = ToPdfColor(fillColor);
            var stroke = ToPdfColor(strokeColor);

            AddChartMarker(chartBounds, center, radius, style, fill, stroke,
                pointFillOpacity, pointStrokeOpacity, pointStrokeThickness,
                ops, pageHeightPoints, scaleX, scaleY);
        }
    }

    private static void AddChartMarker(
        LayoutRect chartBounds,
        LayoutPoint center,
        double radius,
        ChartMarkerStyle style,
        PdfColor fill,
        PdfColor stroke,
        double pointFillOpacity,
        double pointStrokeOpacity,
        double pointStrokeThickness,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        switch (style)
        {
            case ChartMarkerStyle.X:
                AddMarkerLine(center.X - radius, center.Y - radius, center.X + radius, center.Y + radius, pointStrokeThickness);
                AddMarkerLine(center.X - radius, center.Y + radius, center.X + radius, center.Y - radius, pointStrokeThickness);
                break;
            case ChartMarkerStyle.Plus:
                AddMarkerLine(center.X - radius, center.Y, center.X + radius, center.Y, pointStrokeThickness);
                AddMarkerLine(center.X, center.Y - radius, center.X, center.Y + radius, pointStrokeThickness);
                break;
            case ChartMarkerStyle.Star:
                var diagonal = radius * 0.7071067811865476;
                AddMarkerLine(center.X - radius, center.Y, center.X + radius, center.Y, pointStrokeThickness);
                AddMarkerLine(center.X, center.Y - radius, center.X, center.Y + radius, pointStrokeThickness);
                AddMarkerLine(center.X - diagonal, center.Y - diagonal, center.X + diagonal, center.Y + diagonal, pointStrokeThickness);
                AddMarkerLine(center.X - diagonal, center.Y + diagonal, center.X + diagonal, center.Y - diagonal, pointStrokeThickness);
                break;
            // The Windows and Avalonia chart renderers map Excel's Dash marker to a square.
            case ChartMarkerStyle.Dash:
            case ChartMarkerStyle.Square:
                AddSeriesFillOp(ops, new PdfFillRect(
                    ToPdfX(chartBounds.Left + center.X - radius, scaleX),
                    ToPdfY(chartBounds.Top + center.Y + radius, pageHeightPoints, scaleY),
                    2 * radius * scaleX, 2 * radius * scaleY, fill), pointFillOpacity);
                AddSeriesStrokeOp(ops, new PdfStrokeRect(
                    ToPdfX(chartBounds.Left + center.X - radius, scaleX),
                    ToPdfY(chartBounds.Top + center.Y + radius, pageHeightPoints, scaleY),
                    2 * radius * scaleX, 2 * radius * scaleY, stroke, Math.Max(0.25, pointStrokeThickness * Math.Min(scaleX, scaleY))), pointStrokeOpacity);
                break;
            case ChartMarkerStyle.Diamond:
                AddClosedMarker([new LayoutPoint(center.X, center.Y - radius),
                    new LayoutPoint(center.X + radius, center.Y), new LayoutPoint(center.X, center.Y + radius),
                    new LayoutPoint(center.X - radius, center.Y)]);
                break;
            case ChartMarkerStyle.Triangle:
                var halfHeight = radius * 1.732 / 2;
                AddClosedMarker([new LayoutPoint(center.X, center.Y - radius),
                    new LayoutPoint(center.X + radius, center.Y + halfHeight),
                    new LayoutPoint(center.X - radius, center.Y + halfHeight)]);
                break;
            case ChartMarkerStyle.Dot:
                AddSeriesFillEllipse(ops, chartBounds, center, radius * 0.45, fill, pageHeightPoints, scaleX, scaleY, pointFillOpacity);
                AddSeriesStrokeEllipse(ops, chartBounds, center, radius * 0.45, stroke, pointStrokeThickness, pageHeightPoints, scaleX, scaleY, pointStrokeOpacity);
                break;
            default:
                AddSeriesFillEllipse(ops, chartBounds, center, radius, fill, pageHeightPoints, scaleX, scaleY, pointFillOpacity);
                AddSeriesStrokeEllipse(ops, chartBounds, center, radius, stroke, pointStrokeThickness, pageHeightPoints, scaleX, scaleY, pointStrokeOpacity);
                break;
        }

        void AddMarkerLine(double x1, double y1, double x2, double y2, double width) =>
            AddSeriesLine(ops, chartBounds, new LayoutPoint(x1, y1), new LayoutPoint(x2, y2),
                stroke, width, pageHeightPoints, scaleX, scaleY, pointStrokeOpacity);

        void AddClosedMarker(IReadOnlyList<LayoutPoint> points)
        {
            var pdfPoints = points.Select(p => ToSeriesPathPoint(chartBounds, p, scaleX, scaleY, pageHeightPoints)).ToArray();
            var contour = new PdfPathContour(pdfPoints[0], pdfPoints.Skip(1).Select(PdfPathSegment.LineTo).ToList(), Closed: true);
            AddSeriesFillOp(ops, new PdfPath([contour], fill, null, 0), pointFillOpacity);
            AddSeriesStrokeOp(ops, new PdfPath([contour], null, stroke, Math.Max(0.25, pointStrokeThickness * Math.Min(scaleX, scaleY))), pointStrokeOpacity);
        }
    }

    private static ChartPointMarkerFormat? FindPointMarkerFormat(ChartModel chart, int seriesIndex, int pointIndex)
    {
        for (var index = chart.PointMarkerFormats.Count - 1; index >= 0; index--)
        {
            var format = chart.PointMarkerFormats[index];
            if (format.SeriesIndex == seriesIndex && format.PointIndex == pointIndex)
                return format;
        }

        return null;
    }

    private static void AddChartTrendlineOps(
        Workbook workbook,
        LayoutRect chartBounds,
        TrendlineLayout trendline,
        ITextMeasurer textMeasurer,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        var style = trendline.Style;
        var color = style?.ResolveTrendlineColor(workbook.Theme) ?? new CellColor(0x80, 0x80, 0x80);
        var thickness = style is { TrendlineThickness: > 0 } ? style.TrendlineThickness : 1.5;
        foreach (var run in trendline.VisibleRuns())
            AddChartStyledPolyline(
                chartBounds,
                run,
                color,
                thickness,
                style?.TrendlineDashStyle ?? ChartLineDashStyle.Dash,
                ops,
                pageHeightPoints,
                scaleX,
                scaleY);

        if (trendline.AnnotationLines.Count == 0)
            return;

        var fontSize = style?.TrendlineLabelFontSize is { } size && double.IsFinite(size) && size > 0
            ? Math.Clamp(size, 6, 72)
            : 10;
        const double padding = 4;
        var textColor = ToPdfColor(style?.TrendlineLabelTextThemeColor?.Resolve(workbook.Theme)
            ?? style?.TrendlineLabelTextColor ?? new CellColor(0x40, 0x40, 0x40));
        var fillColor = style?.TrendlineLabelFillThemeColor?.Resolve(workbook.Theme) ?? style?.TrendlineLabelFillColor;
        var borderColor = ToPdfColor(style?.TrendlineLabelBorderThemeColor?.Resolve(workbook.Theme)
            ?? style?.TrendlineLabelBorderColor ?? new CellColor(0xDC, 0xDC, 0xDC));
        var borderThickness = style?.TrendlineLabelBorderThickness is { } requested && double.IsFinite(requested)
            ? Math.Clamp(requested, 0, 10)
            : 1;
        var metrics = trendline.AnnotationLines
            .Select(line => textMeasurer.Measure(line, PrintChartTextOverlayPlanner.FontFamily, fontSize, false, false))
            .ToArray();
        var textWidth = Math.Max(40, metrics.Max(item => item.Width));
        var lineHeight = Math.Max(fontSize + 4, metrics.Max(item => item.Height));
        var bounds = new LayoutRect(trendline.AnnotationAnchor.X, trendline.AnnotationAnchor.Y,
            textWidth + padding * 2, lineHeight * trendline.AnnotationLines.Count + padding * 2);
        if (ChartManualLayoutGeometry.TryResolveRect(style?.TrendlineLabelLayout, chartBounds.Width, chartBounds.Height, bounds, out var manual)
            && manual.Width > 0 && manual.Height > 0)
            bounds = manual;

        var left = chartBounds.Left + bounds.Left;
        var top = chartBounds.Top + bounds.Top;
        var pdfX = ToPdfX(left, scaleX);
        var pdfTop = ToPdfY(top, pageHeightPoints, scaleY);
        var pdfWidth = bounds.Width * scaleX;
        var pdfHeight = bounds.Height * scaleY;
        var labelOps = new List<PdfDrawOp>();
        if (fillColor is { } fill)
            labelOps.Add(new PdfFillRect(pdfX, pdfTop - pdfHeight, pdfWidth, pdfHeight, ToPdfColor(fill)));
        else
            labelOps.Add(new PdfOpacityGroup(0xDC / 255d,
                [new PdfFillRect(pdfX, pdfTop - pdfHeight, pdfWidth, pdfHeight, ChartWhite)]));
        if (borderThickness > 0)
            labelOps.Add(new PdfStrokeRect(pdfX, pdfTop - pdfHeight, pdfWidth, pdfHeight,
                borderColor, borderThickness * Math.Min(scaleX, scaleY)));

        for (var index = 0; index < trendline.AnnotationLines.Count; index++)
        {
            var textTop = top + padding + index * lineHeight;
            var fontSizePoints = fontSize * scaleY;
            labelOps.Add(new PdfText(
                ToPdfX(left + padding, scaleX),
                pageHeightPoints - ((textTop * scaleY) + fontSizePoints),
                fontSizePoints,
                PdfFontFace.Regular,
                textColor,
                PdfWinAnsiTextCapability.Truncate(trendline.AnnotationLines[index], 128),
                PrintChartTextOverlayPlanner.FontFamily));
        }

        var angle = style?.TrendlineLabelAngle is { } rotation && double.IsFinite(rotation)
            ? Math.Clamp(rotation, -90, 90)
            : 0;
        if (Math.Abs(angle) > 0.5)
            ops.Add(new PdfRotationGroup(pdfX + pdfWidth / 2, pdfTop - pdfHeight / 2, angle, labelOps));
        else
            ops.AddRange(labelOps);
    }

    private static void AddChartErrorBarOps(
        Workbook workbook,
        LayoutRect chartBounds,
        ErrorBarLayout errorBars,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        var style = errorBars.Style;
        var color = style?.ErrorBarThemeColor?.Resolve(workbook.Theme) ?? style?.ErrorBarColor ?? CellColor.Black;
        var thickness = style is { ErrorBarThickness: > 0 } ? style.ErrorBarThickness : 1;

        foreach (var whisker in errorBars.Whiskers)
        {
            if (whisker.HasPlus)
            {
                AddChartStyledLine(chartBounds, whisker.Center, whisker.PlusEnd, color, thickness,
                    style?.ErrorBarDashStyle ?? ChartLineDashStyle.Solid, ops, pageHeightPoints, scaleX, scaleY);
                if (errorBars.EndCaps)
                    AddChartStyledLine(chartBounds, whisker.PlusCapStart, whisker.PlusCapEnd, color, thickness,
                        style?.ErrorBarDashStyle ?? ChartLineDashStyle.Solid, ops, pageHeightPoints, scaleX, scaleY);
            }

            if (whisker.HasMinus)
            {
                AddChartStyledLine(chartBounds, whisker.Center, whisker.MinusEnd, color, thickness,
                    style?.ErrorBarDashStyle ?? ChartLineDashStyle.Solid, ops, pageHeightPoints, scaleX, scaleY);
                if (errorBars.EndCaps)
                    AddChartStyledLine(chartBounds, whisker.MinusCapStart, whisker.MinusCapEnd, color, thickness,
                        style?.ErrorBarDashStyle ?? ChartLineDashStyle.Solid, ops, pageHeightPoints, scaleX, scaleY);
            }
        }
    }

    private static void AddChartStyledPolyline(
        LayoutRect chartBounds,
        IReadOnlyList<LayoutPoint> points,
        CellColor color,
        double thickness,
        ChartLineDashStyle dashStyle,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY,
        double opacity = 1.0)
    {
        // A single path per finite run preserves joins and carries the dash pattern through
        // vertices, as the worksheet polyline does.
        var strokeWidth = Math.Max(0.25, thickness * Math.Min(scaleX, scaleY));
        var dash = ChartPdfDash(dashStyle, strokeWidth);
        var run = new List<LayoutPoint>();
        void Flush()
        {
            if (run.Count >= 2)
            {
                var contour = BuildSeriesContour(chartBounds, run, scaleX, scaleY, pageHeightPoints) with { Closed = false };
                AddSeriesStrokeOp(ops, new PdfPath([contour], null, ToPdfColor(color), strokeWidth, dash), opacity);
            }
            run.Clear();
        }

        foreach (var point in points)
        {
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                Flush();
            else
                run.Add(point);
        }
        Flush();
    }

    private static PdfDashPattern? ChartPdfDash(ChartLineDashStyle? style, double strokeWidth) => style switch
    {
        ChartLineDashStyle.Dash => new PdfDashPattern([4 * strokeWidth, 3 * strokeWidth]),
        ChartLineDashStyle.Dot => new PdfDashPattern([1.5 * strokeWidth, 1.5 * strokeWidth]),
        _ => null,
    };

    private static void AddChartStyledLine(
        LayoutRect chartBounds,
        LayoutPoint from,
        LayoutPoint to,
        CellColor color,
        double thickness,
        ChartLineDashStyle dashStyle,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY,
        double opacity = 1.0)
    {
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length <= 0)
            return;

        var strokeWidth = Math.Max(0.25, thickness * Math.Min(scaleX, scaleY));
        var dashUnit = double.IsFinite(thickness) && thickness > 0 ? thickness : 1;
        var (onLength, offLength) = dashStyle switch
        {
            ChartLineDashStyle.Dash => (4 * dashUnit, 3 * dashUnit),
            ChartLineDashStyle.Dot => (1.5 * dashUnit, 1.5 * dashUnit),
            _ => (length, 0d),
        };

        for (var offset = 0d; offset < length; offset += onLength + offLength)
        {
            var endOffset = Math.Min(length, offset + onLength);
            var startRatio = offset / length;
            var endRatio = endOffset / length;
            var start = new LayoutPoint(from.X + dx * startRatio, from.Y + dy * startRatio);
            var end = new LayoutPoint(from.X + dx * endRatio, from.Y + dy * endRatio);
            AddSeriesStrokeOp(ops, new PdfLine(
                ToPdfX(chartBounds.Left + start.X, scaleX),
                ToPdfY(chartBounds.Top + start.Y, pageHeightPoints, scaleY),
                ToPdfX(chartBounds.Left + end.X, scaleX),
                ToPdfY(chartBounds.Top + end.Y, pageHeightPoints, scaleY),
                ToPdfColor(color),
                strokeWidth), opacity);
        }
    }

    // Default translucent fills for Area (OxyPlot AreaSeries alpha 100) and Bubble charts; Filled
    // Radar uses opaque fill unless the workbook authors an explicit series FillAlpha.
    private const double ChartAreaFillOpacity = 0x64 / 255.0;
    private const double ChartBubbleFillOpacity = 0x99 / 255.0;
    private static readonly PdfColor ChartWhite = new(0xFF, 0xFF, 0xFF);

    private static void AddChartAreaOps(
        Workbook workbook,
        ChartModel chart,
        LayoutRect chartBounds,
        SeriesLayout series,
        IReadOnlyList<CellColor> palette,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        if (series.Points.Count == 0)
            return;

        var paint = ChartStylePlanner.ResolveSeriesPaint(chart, series.SeriesIndex, workbook.Theme, palette);
        var format = ChartStylePlanner.FindSeriesFormat(chart, series.SeriesIndex);
        var strokeWidth = Math.Max(0.25, (format?.StrokeThickness ?? 2.0) * Math.Min(scaleX, scaleY));

        if (format?.NoFill != true)
        {
            foreach (var face in ThreeDAreaProjection.Faces(series))
            {
                var factor = face.EndFace ? 0.66 : 0.85;
                var fill = paint.FillColor;
                var shade = new CellColor((byte)(fill.R * factor), (byte)(fill.G * factor), (byte)(fill.B * factor));
                var contour = BuildSeriesContour(chartBounds, face.Points, scaleX, scaleY, pageHeightPoints);
                ops.Add(new PdfOpacityGroup(
                    ResolveSeriesFillOpacity(chart, series.SeriesIndex, ChartAreaFillOpacity),
                    [new PdfPath([contour], ToPdfColor(shade), null, 0)]));
            }
        }

        // A missing value breaks an area into separate closed runs. Keep invalid coordinates
        // out of PDF paths and close each run against its corresponding baseline.
        var start = 0;
        while (start < series.Points.Count)
        {
            bool IsFinite(int index)
            {
                var point = series.Points[index].Position;
                if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                    return false;
                if (series.BaselinePoints.Count == 0)
                    return true;
                var baseline = series.BaselinePoints[index].Position;
                return double.IsFinite(baseline.X) && double.IsFinite(baseline.Y);
            }

            while (start < series.Points.Count && !IsFinite(start))
                start++;
            var end = start;
            while (end < series.Points.Count && IsFinite(end))
                end++;
            if (end - start >= 2)
            {
                var points = new List<LayoutPoint>();
                for (var i = start; i < end; i++)
                    points.Add(series.Points[i].Position);
                if (series.BaselinePoints.Count > 0)
                {
                    for (var i = end - 1; i >= start; i--)
                        points.Add(series.BaselinePoints[i].Position);
                }
                else
                {
                    points.Add(new LayoutPoint(series.Points[end - 1].Position.X, series.AreaBaseline));
                    points.Add(new LayoutPoint(series.Points[start].Position.X, series.AreaBaseline));
                }

                var contour = BuildSeriesContour(chartBounds, points, scaleX, scaleY, pageHeightPoints);
                if (format?.NoFill != true)
                    ops.Add(new PdfOpacityGroup(
                        ResolveSeriesFillOpacity(chart, series.SeriesIndex, ChartAreaFillOpacity),
                        [new PdfPath([contour], ToPdfColor(paint.FillColor), null, 0)]));
                if (format?.NoLine != true)
                    AddSeriesStrokeOp(ops, new PdfPath([contour], null, ToPdfColor(paint.StrokeColor), strokeWidth,
                        ChartPdfDash(format?.DashStyle, strokeWidth)), chart, series.SeriesIndex, workbook.Theme);
            }

            start = end + 1;
        }
        AddChartSeriesMarkers(chart, workbook.Theme, chartBounds, series, paint,
            format?.MarkerStyle ?? ChartMarkerStyle.None, format?.MarkerSize, ops, pageHeightPoints, scaleX, scaleY);
    }

    private static void AddChartScatterOps(
        Workbook workbook,
        ChartModel chart,
        LayoutRect chartBounds,
        SeriesLayout series,
        IReadOnlyList<CellColor> palette,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        if (chart.Type == ChartType.BoxAndWhisker && series.SeriesIndex == -3)
        {
            var boxPaint = new ChartSeriesPaint(
                new CellColor(0x5B, 0x9B, 0xD5),
                new CellColor(0x1F, 0x49, 0x7D));
            AddChartSeriesMarkers(chart, workbook.Theme, chartBounds, series, boxPaint,
                ChartMarkerStyle.Circle,
                seriesMarkerSize: 2,
                ops,
                pageHeightPoints,
                scaleX,
                scaleY,
                markerStrokeThickness: 1.5);
            return;
        }

        var paint = ChartStylePlanner.ResolveSeriesPaint(chart, series.SeriesIndex, workbook.Theme, palette);
        var format = ChartStylePlanner.FindSeriesFormat(chart, series.SeriesIndex);
        if (series.ConnectPoints && format?.NoLine != true && series.Points.Count > 1)
        {
            var points = series.CurvePoints.Count > 1
                ? series.CurvePoints
                : series.Points.Select(point => point.Position).ToArray();
            AddChartStyledPolyline(
                chartBounds,
                points,
                paint.StrokeColor,
                format?.StrokeThickness ?? 2.0,
                format?.DashStyle ?? ChartLineDashStyle.Solid,
                ops,
                pageHeightPoints,
                scaleX,
                scaleY,
                ResolveSeriesStrokeOpacity(chart, series.SeriesIndex, workbook.Theme));
        }

        AddChartSeriesMarkers(chart, workbook.Theme, chartBounds, series, paint,
            format?.MarkerStyle ?? ChartMarkerStyle.Circle,
            format?.MarkerSize,
            ops, pageHeightPoints, scaleX, scaleY);
    }

    private static void AddChartPieOps(
        Workbook workbook,
        ChartModel chart,
        LayoutRect chartBounds,
        SeriesLayout series,
        IReadOnlyList<CellColor> palette,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        var format = ChartStylePlanner.FindSeriesFormat(chart, series.SeriesIndex);
        var seriesFill = format?.ResolveFillColor(workbook.Theme);
        var customStroke = format?.ResolveStrokeColor(workbook.Theme);
        var strokeColor = customStroke is { } authoredStroke ? ToPdfColor(authoredStroke) : ChartWhite;
        var strokeOpacity = customStroke is null
            ? 1
            : ResolveSeriesStrokeOpacity(chart, series.SeriesIndex, workbook.Theme);
        var defaultStrokeThickness = chart.Type == ChartType.Sunburst ? 1.5 : 1;
        foreach (var slice in series.Slices)
        {
            if (slice.Arc.Depth <= 0 || slice.Arc.OuterRadius <= 0)
                continue;
            var pointFormat = ChartStylePlanner.FindPointFillFormat(chart, series.SeriesIndex, slice.PointIndex);
            var pointFill = pointFormat?.ResolveFillColor(workbook.Theme);
            if (format?.NoFill == true && pointFill is null)
                continue;
            var fill = pointFill ?? seriesFill ??
                ChartStylePlanner.GetPaletteColor(palette, slice.PaletteIndex >= 0 ? slice.PaletteIndex : slice.PointIndex);
            var opacity = pointFill is not null ? ResolvePointFillOpacity(pointFormat)
                : seriesFill is null ? 1 : ResolveSeriesFillOpacity(chart, series.SeriesIndex);
            var shade = new CellColor((byte)(fill.R * 0.66), (byte)(fill.G * 0.66), (byte)(fill.B * 0.66));
            foreach (var (start, end) in slice.Arc.FrontEdges())
            {
                var wall = BuildPieWallContour(chartBounds, slice.Arc, start, end, scaleX, scaleY, pageHeightPoints);
                AddSeriesFillOp(ops, new PdfPath([wall], ToPdfColor(shade), null, 0), opacity);
            }
        }
        foreach (var slice in series.Slices)
        {
            if (slice.Arc.SweepAngleDegrees <= 0 || slice.Arc.OuterRadius <= 0)
                continue;

            // Per-slice fill override (Format Data Point) takes priority over the theme-palette-by-
            // point-index color, matching Avalonia's RenderPie / WPF's ChartRenderer.
            var pointFillFormat = ChartStylePlanner.FindPointFillFormat(chart, series.SeriesIndex, slice.PointIndex);
            var pointFill = pointFillFormat?.ResolveFillColor(workbook.Theme);
            var fillColor = pointFill
                ?? seriesFill
                ?? ChartStylePlanner.GetPaletteColor(palette, slice.PaletteIndex >= 0 ? slice.PaletteIndex : slice.PointIndex);
            var fillOpacity = pointFill is not null
                ? ResolvePointFillOpacity(pointFillFormat)
                : seriesFill is null
                    ? 1
                    : ResolveSeriesFillOpacity(chart, series.SeriesIndex);

            var pointStroke = pointFillFormat?.ResolveStrokeColor(workbook.Theme);
            var drawStroke = pointFillFormat?.NoLine != true && (pointStroke is not null || format?.NoLine != true);
            var pointStrokeColor = pointStroke is { } color ? ToPdfColor(color) : strokeColor;
            var pointStrokeWidth = Math.Max(0.25, (pointFillFormat?.StrokeThickness ?? format?.StrokeThickness ?? defaultStrokeThickness) * Math.Min(scaleX, scaleY));
            var pointStrokeOpacity = pointFillFormat?.StrokeAlpha is not null
                ? ResolvePointStrokeOpacity(pointFillFormat)
                : pointStroke is not null ? 1 : strokeOpacity;
            var contour = BuildPieSliceContour(chartBounds, slice.Arc, scaleX, scaleY, pageHeightPoints);
            var drawFill = format?.NoFill != true || pointFill is not null;
            if (slice.Arc.SweepAngleDegrees >= 360 - 1e-9)
            {
                // A full slice has no radial edge. Stroke the circular boundaries separately
                // so the PDF does not show a seam from the center to the circumference.
                var outer = BuildPieCircleContour(chartBounds, slice.Arc, slice.Arc.OuterRadius, scaleX, scaleY, pageHeightPoints);
                var fillContour = slice.Arc.InnerRadius > 0 ? contour : outer;
                if (drawFill)
                    AddSeriesFillOp(ops, new PdfPath([fillContour], ToPdfColor(fillColor), null, 0), fillOpacity);
                if (drawStroke)
                {
                    AddSeriesStrokeOp(ops, new PdfPath([outer], null, pointStrokeColor, pointStrokeWidth), pointStrokeOpacity);
                    if (slice.Arc.InnerRadius > 0)
                    {
                        var inner = BuildPieCircleContour(chartBounds, slice.Arc, slice.Arc.InnerRadius, scaleX, scaleY, pageHeightPoints);
                        AddSeriesStrokeOp(ops, new PdfPath([inner], null, pointStrokeColor, pointStrokeWidth), pointStrokeOpacity);
                    }
                }
            }
            else
            {
                AddPieSlicePath(ops, contour, drawFill ? ToPdfColor(fillColor) : null,
                    drawStroke ? pointStrokeColor : null, pointStrokeWidth, fillOpacity, pointStrokeOpacity);
            }
        }

        // Bar of Pie: the secondary stacked bar, coloured per point like the slices.
        foreach (var bar in series.SecondaryBars)
        {
            var pointFillFormat = ChartStylePlanner.FindPointFillFormat(chart, series.SeriesIndex, bar.PointIndex);
            var pointFill = pointFillFormat?.ResolveFillColor(workbook.Theme);
            var fillColor = pointFill ?? seriesFill ?? ChartStylePlanner.GetPaletteColor(palette, bar.PointIndex);
            var fillOpacity = pointFill is not null
                ? ResolvePointFillOpacity(pointFillFormat)
                : seriesFill is null
                    ? 1
                    : ResolveSeriesFillOpacity(chart, series.SeriesIndex);
            if (format?.NoFill != true || pointFill is not null)
                AddSeriesFillRect(ops, chartBounds, bar.Rect, ToPdfColor(fillColor),
                    pageHeightPoints, scaleX, scaleY, fillOpacity);
            var pointStroke = pointFillFormat?.ResolveStrokeColor(workbook.Theme);
            if (pointFillFormat?.NoLine != true && (pointStroke is not null || format?.NoLine != true))
                AddSeriesStrokeRect(ops, chartBounds, bar.Rect, pointStroke is { } color ? ToPdfColor(color) : strokeColor,
                    pointFillFormat?.StrokeThickness ?? format?.StrokeThickness ?? 1, pageHeightPoints, scaleX, scaleY,
                    pointFillFormat?.StrokeAlpha is not null ? ResolvePointStrokeOpacity(pointFillFormat) : pointStroke is not null ? 1 : strokeOpacity);
        }

        if (series.OfPieSeriesLines.Count > 0)
        {
            var (lineColor, thickness, _) = ChartStylePlanner.ResolveSeriesLineStroke(chart, workbook.Theme);
            foreach (var (from, to) in series.OfPieSeriesLines)
                AddSeriesLine(ops, chartBounds, from, to, ToPdfColor(lineColor), thickness, pageHeightPoints, scaleX, scaleY);
        }
    }

    private static void AddPieSlicePath(
        List<PdfDrawOp> ops,
        PdfPathContour contour,
        PdfColor? fillColor,
        PdfColor? strokeColor,
        double strokeWidth,
        double fillOpacity,
        double strokeOpacity)
    {
        if (fillColor is not null && strokeColor is not null && fillOpacity >= 0.999 && strokeOpacity >= 0.999)
        {
            ops.Add(new PdfPath([contour], fillColor, strokeColor, strokeWidth));
            return;
        }

        if (fillColor is not null)
            AddSeriesFillOp(ops, new PdfPath([contour], fillColor, null, 0), fillOpacity);
        if (strokeColor is not null)
            AddSeriesStrokeOp(ops, new PdfPath([contour], null, strokeColor, strokeWidth), strokeOpacity);
    }

    private static void AddChartBubbleOps(
        Workbook workbook,
        ChartModel chart,
        LayoutRect chartBounds,
        SeriesLayout series,
        IReadOnlyList<CellColor> palette,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        var paint = ChartStylePlanner.ResolveSeriesPaint(chart, series.SeriesIndex, workbook.Theme, palette);
        var format = ChartStylePlanner.FindSeriesFormat(chart, series.SeriesIndex);
        var markerBorder = ChartStylePlanner.ResolveMarkerBorderColor(format, workbook.Theme);
        var fillOpacity = ResolveSeriesFillOpacity(chart, series.SeriesIndex, ChartBubbleFillOpacity);
        var strokeOpacity = markerBorder is null ? ResolveSeriesStrokeOpacity(chart, series.SeriesIndex, workbook.Theme) : 1;

        foreach (var bubble in series.Bubbles)
        {
            if (bubble.Radius <= 0)
                continue;

            var pointFormat = FindPointMarkerFormat(chart, series.SeriesIndex, bubble.PointIndex);
            var style = pointFormat?.MarkerStyle ?? format?.MarkerStyle ?? ChartMarkerStyle.Circle;
            if (style == ChartMarkerStyle.None)
                continue;
            var pointFill = pointFormat?.ResolveFillColor(workbook.Theme);
            var pointBorder = pointFormat?.ResolveBorderColor(workbook.Theme);
            AddChartMarker(chartBounds, bubble.Center, bubble.Radius, style,
                ToPdfColor(pointFill ?? paint.FillColor),
                ToPdfColor(pointBorder ?? markerBorder ?? paint.StrokeColor),
                pointFormat?.FillAlpha ?? (pointFill is null ? fillOpacity : 1),
                pointFormat?.BorderAlpha ?? (pointBorder is null ? strokeOpacity : 1),
                pointFormat?.BorderThickness ?? format?.MarkerBorderThickness ?? format?.StrokeThickness ?? 1,
                ops, pageHeightPoints, scaleX, scaleY);
        }
    }

    private static void AddChartRadarGridOps(
        LayoutRect bounds, RadarLayout radar, List<PdfDrawOp> ops, double pageHeight, double scaleX, double scaleY)
    {
        var color = new PdfColor(0x40, 0, 0);
        var thickness = Math.Min(scaleX, scaleY);
        foreach (var ring in radar.Rings)
        {
            if (ring.Radius <= 0)
                continue;
            ops.Add(new PdfStrokeEllipse(
                ToPdfX(bounds.Left + radar.Center.X - ring.Radius, scaleX),
                ToPdfY(bounds.Top + radar.Center.Y + ring.Radius, pageHeight, scaleY),
                2 * ring.Radius * scaleX, 2 * ring.Radius * scaleY, color, thickness));
        }
        foreach (var spoke in radar.Spokes)
            ops.Add(new PdfLine(
                ToPdfX(bounds.Left + radar.Center.X, scaleX), ToPdfY(bounds.Top + radar.Center.Y, pageHeight, scaleY),
                ToPdfX(bounds.Left + spoke.Outer.X, scaleX), ToPdfY(bounds.Top + spoke.Outer.Y, pageHeight, scaleY),
                color, thickness));
    }

    private static void AddChartRadarLabelOps(
        Workbook workbook, ChartModel chart, LayoutRect bounds, RadarLayout radar, ITextMeasurer measurer,
        List<PdfDrawOp> ops, double pageHeight, double scaleX, double scaleY)
    {
        if (!chart.HideXAxis && chart.ShowXAxisLabels)
        {
            foreach (var spoke in radar.Spokes)
            {
                if (spoke.CategoryIndex >= radar.CategoryLabels.Count)
                    continue;
                var label = radar.CategoryLabels[spoke.CategoryIndex];
                if (string.IsNullOrWhiteSpace(label))
                    continue;
                var fontSize = ChartAxisLabelStyle.FontSize(chart, horizontal: true);
                label = RadarLabelPlacement.Fit(label, radar.PlotBounds.Width, measurer, fontSize, PrintChartTextOverlayPlanner.FontFamily);
                var size = Measure(label, horizontal: true);
                var origin = RadarLabelPlacement.CategoryOrigin(radar, spoke.AngleDegrees, size, chart.XAxisLabelAngle);
                AddLabel(label, origin.X, origin.Y, size, horizontal: true);
            }
        }
        if (!chart.HideYAxis && chart.ShowYAxisLabels)
        {
            AddRadiusLabel(0, 0);
            foreach (var ring in radar.Rings)
                AddRadiusLabel(ring.Value, ring.Radius);
        }

        void AddRadiusLabel(double value, double radius)
        {
            var label = string.IsNullOrWhiteSpace(chart.YAxisNumberFormatCode) &&
                        chart.YAxisNumberFormat == ChartDataLabelNumberFormat.General
                ? value.ToString("0.##", CultureInfo.CurrentCulture)
                : ChartDataLabelTextPlanner.FormatAxisValue(chart.YAxisNumberFormat, value, chart.YAxisNumberFormatCode);
            var fontSize = ChartAxisLabelStyle.FontSize(chart, horizontal: false);
            label = RadarLabelPlacement.Fit(label, RadarLabelPlacement.ValueLabelWidth(radar), measurer,
                fontSize, PrintChartTextOverlayPlanner.FontFamily);
            var size = Measure(label, horizontal: false);
            var origin = RadarLabelPlacement.ValueOrigin(radar, radius, size, chart.YAxisLabelAngle);
            AddLabel(label, origin.X, origin.Y, size, horizontal: false);
        }

        TextSize Measure(string label, bool horizontal) => measurer.Measure(label, PrintChartTextOverlayPlanner.FontFamily,
            ChartAxisLabelStyle.FontSize(chart, horizontal), false, false);

        void AddLabel(string label, double left, double top, TextSize size, bool horizontal)
        {
            var color = ChartAxisLabelStyle.Color(chart, workbook.Theme, horizontal) ?? new CellColor(0x40, 0x40, 0x40);
            var text = new PdfText(ToPdfX(bounds.Left + left, scaleX),
                ToPdfY(bounds.Top + top + size.Height, pageHeight, scaleY),
                ChartAxisLabelStyle.FontSize(chart, horizontal) * scaleY, PdfFontFace.Regular,
                ToPdfColor(color), PdfWinAnsiTextCapability.Truncate(label, 128), PrintChartTextOverlayPlanner.FontFamily);
            var angle = RadarLabelPlacement.Rotation(horizontal ? chart.XAxisLabelAngle : chart.YAxisLabelAngle);
            if (Math.Abs(angle) < 0.5)
                ops.Add(text);
            else
                ops.Add(new PdfRotationGroup(ToPdfX(bounds.Left + left + size.Width / 2, scaleX),
                    ToPdfY(bounds.Top + top + size.Height / 2, pageHeight, scaleY), angle, [text]));
        }
    }

    private static void AddChartRadarOps(
        Workbook workbook,
        ChartModel chart,
        LayoutRect chartBounds,
        SeriesLayout series,
        IReadOnlyList<CellColor> palette,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        if (series.Points.Count == 0)
            return;

        var paint = ChartStylePlanner.ResolveSeriesPaint(chart, series.SeriesIndex, workbook.Theme, palette);
        var format = ChartStylePlanner.FindSeriesFormat(chart, series.SeriesIndex);
        var strokeWidth = Math.Max(0.25, (format?.StrokeThickness ?? 2.0) * Math.Min(scaleX, scaleY));

        var contour = BuildSeriesContour(
            chartBounds, series.Points.Select(p => p.Position).ToList(), scaleX, scaleY, pageHeightPoints);

        if (chart.RadarFilled == true && format?.NoFill != true)
        {
            var fillOpacity = ResolveSeriesFillOpacity(chart, series.SeriesIndex);
            ops.Add(new PdfOpacityGroup(fillOpacity, [new PdfPath([contour], ToPdfColor(paint.FillColor), null, 0)]));
        }
        AddSeriesStrokeOp(ops, new PdfPath([contour], null, ToPdfColor(paint.StrokeColor), strokeWidth),
            chart, series.SeriesIndex, workbook.Theme);

        if (chart.RadarFilled != true)
        {
            AddChartSeriesMarkers(chart, workbook.Theme, chartBounds, series, paint,
                format?.MarkerStyle ?? ChartMarkerStyle.Circle,
                format?.MarkerSize,
                ops, pageHeightPoints, scaleX, scaleY);
        }
    }

    private static void AddChartStockOps(
        Workbook workbook,
        ChartModel chart,
        LayoutRect chartBounds,
        AxisScale? categoryAxisScale,
        AxisScale? priceScale,
        SeriesLayout series,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        var upBorder = ToPdfColor(chart.UpBarBorderThemeColor?.Resolve(workbook.Theme) ?? chart.UpBarBorderColor ?? CellColor.Black);
        var downBorder = ToPdfColor(chart.DownBarBorderThemeColor?.Resolve(workbook.Theme) ?? chart.DownBarBorderColor ?? CellColor.Black);
        static double BorderThickness(double? value) =>
            value is { } thickness && double.IsFinite(thickness) ? Math.Clamp(thickness, 1, 20) : 1.5;
        var upBorderThickness = BorderThickness(chart.UpBarBorderThickness);
        var downBorderThickness = BorderThickness(chart.DownBarBorderThickness);
        var candleWidthRatio = chart.UpDownBarGapWidth is { } gapWidth
            ? Math.Clamp(100d / (100d + Math.Max(0, gapWidth)), 0.05, 0.95)
            : 0.55;
        var categorySpan = categoryAxisScale is null ? 0 : categoryAxisScale.Maximum - categoryAxisScale.Minimum;
        var plotSpan = categoryAxisScale is null ? 0 : categoryAxisScale.ScreenMax - categoryAxisScale.ScreenMin;
        var candleHalfWidth = categorySpan > 0 && double.IsFinite(categorySpan) && double.IsFinite(plotSpan)
            ? Math.Max(0.5, Math.Abs(plotSpan / categorySpan) * candleWidthRatio / 2)
            : Math.Max(0.5, chartBounds.Width * candleWidthRatio / Math.Max(1, series.StockElements.Count - 1) / 2);
        var upFill = ToPdfColor(chart.UpBarFillThemeColor?.Resolve(workbook.Theme) ?? chart.UpBarFillColor ?? CellColor.White);
        var downFill = ToPdfColor(chart.DownBarFillThemeColor?.Resolve(workbook.Theme) ?? chart.DownBarFillColor ?? CellColor.Black);
        const double tickLength = 4;

        if (chart.ShowDropLines && priceScale is not null)
        {
            var thickness = double.IsFinite(chart.DropLineThickness) ? Math.Clamp(chart.DropLineThickness, 0, 20) : 1;
            var color = chart.DropLineThemeColor?.Resolve(workbook.Theme) ?? chart.DropLineColor ?? CellColor.Black;
            var baseline = ChartRenderPolicyPlanner.StockDropLineBaseline(priceScale);
            if (thickness > 0)
                foreach (var element in series.StockElements)
                    AddChartStyledLine(chartBounds, new LayoutPoint(element.X, baseline),
                        new LayoutPoint(element.X, element.CloseY), color, thickness, chart.DropLineDashStyle,
                        ops, pageHeightPoints, scaleX, scaleY);
        }

        foreach (var element in series.StockElements)
        {
            var candle = chart.ShowUpDownBars && element.HasOpen;
            var strokeColor = candle ? (element.IsUp ? upBorder : downBorder) : ToPdfColor(new CellColor(0x59, 0x59, 0x59));
            var candleBorderThickness = element.IsUp ? upBorderThickness : downBorderThickness;
            var stockStrokeWidth = candle ? candleBorderThickness : 1.0;
            AddSeriesLine(
                ops, chartBounds, new LayoutPoint(element.X, element.HighY), new LayoutPoint(element.X, element.LowY),
                strokeColor, stockStrokeWidth, pageHeightPoints, scaleX, scaleY);

            if (chart.ShowUpDownBars && element.HasOpen)
            {
                // Candlestick: authored up/down fills and borders take precedence over Excel defaults.
                var top = Math.Min(element.OpenY, element.CloseY);
                var bottom = Math.Max(element.OpenY, element.CloseY);
                var box = new LayoutRect(element.X - candleHalfWidth, top, candleHalfWidth * 2, Math.Max(1, bottom - top));
                var boxFill = element.IsUp ? upFill : downFill;
                AddSeriesFillRect(ops, chartBounds, box, boxFill, pageHeightPoints, scaleX, scaleY);
                AddSeriesStrokeRect(ops, chartBounds, box, strokeColor, candleBorderThickness, pageHeightPoints, scaleX, scaleY);
            }
            else
            {
                // Only OHLC points have an open tick; HLC points have a close tick alone.
                if (element.HasOpen)
                    AddSeriesLine(
                        ops, chartBounds, new LayoutPoint(element.X - tickLength, element.OpenY), new LayoutPoint(element.X, element.OpenY),
                        strokeColor, 1.0, pageHeightPoints, scaleX, scaleY);
                AddSeriesLine(
                    ops, chartBounds, new LayoutPoint(element.X, element.CloseY), new LayoutPoint(element.X + tickLength, element.CloseY),
                    strokeColor, 1.0, pageHeightPoints, scaleX, scaleY);
            }
        }

        if (chart.ShowHighLowLines)
        {
            var thickness = double.IsFinite(chart.HighLowLineThickness) ? Math.Clamp(chart.HighLowLineThickness, 0, 20) : 1;
            var color = chart.HighLowLineThemeColor?.Resolve(workbook.Theme) ?? chart.HighLowLineColor ?? CellColor.Black;
            if (thickness > 0)
                foreach (var element in series.StockElements)
                    AddChartStyledLine(chartBounds, new LayoutPoint(element.X, element.HighY),
                        new LayoutPoint(element.X, element.LowY), color, thickness, chart.HighLowLineDashStyle,
                        ops, pageHeightPoints, scaleX, scaleY);
        }
    }

    // Box-and-whisker overlay -- paired SeriesPoints encode whisker/median segments, mirroring
    // AvaloniaChartRenderer.RenderBoxWhiskers. Points arrive in groups of 6 per box:
    // [medL, medR, lowW, Q1, Q3, upW].
    private static void AddChartBoxWhiskerOps(
        LayoutRect chartBounds,
        SeriesLayout series,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        var pts = series.Points;
        if (pts.Count == 0)
            return;

        var stroke = new PdfColor(0x1F, 0x49, 0x7D); // dark blue, matches Avalonia/WPF
        const double thickness = 1.5;

        var i = 0;
        while (i + 5 < pts.Count)
        {
            var medL = pts[i + 0].Position;
            var medR = pts[i + 1].Position;
            var lowW = pts[i + 2].Position;
            var q1Pt = pts[i + 3].Position;
            var q3Pt = pts[i + 4].Position;
            var upW = pts[i + 5].Position;

            AddSeriesLine(ops, chartBounds, medL, medR, stroke, thickness + 0.5, pageHeightPoints, scaleX, scaleY);
            AddSeriesLine(ops, chartBounds, lowW, q1Pt, stroke, thickness, pageHeightPoints, scaleX, scaleY);
            AddSeriesLine(ops, chartBounds, q3Pt, upW, stroke, thickness, pageHeightPoints, scaleX, scaleY);

            var cx = (medL.X + medR.X) / 2.0;
            var capHalf = (medR.X - medL.X) * 0.25;
            AddSeriesLine(
                ops, chartBounds, new LayoutPoint(cx - capHalf, lowW.Y), new LayoutPoint(cx + capHalf, lowW.Y),
                stroke, thickness, pageHeightPoints, scaleX, scaleY);
            AddSeriesLine(
                ops, chartBounds, new LayoutPoint(cx - capHalf, upW.Y), new LayoutPoint(cx + capHalf, upW.Y),
                stroke, thickness, pageHeightPoints, scaleX, scaleY);

            i += 6;
        }
    }

    // Treemap tiles use the workbook Accent palette in positive-item order, matching WPF and
    // AvaloniaChartRenderer.RenderTreemapTiles. Tile labels are drawn separately via chart.TextOverlays.
    private static void AddChartTreemapOps(
        LayoutRect chartBounds,
        SeriesLayout series,
        IReadOnlyList<CellColor> palette,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        var paletteIndex = 0;
        foreach (var bar in series.Bars)
        {
            if (bar.Rect.Width <= 0 || bar.Rect.Height <= 0)
                continue;

            var fillColor = ChartStylePlanner.GetPaletteColor(palette, paletteIndex++);
            AddSeriesFillRect(ops, chartBounds, bar.Rect, ToPdfColor(fillColor), pageHeightPoints, scaleX, scaleY);
            AddSeriesStrokeRect(ops, chartBounds, bar.Rect, ChartWhite, 2.0, pageHeightPoints, scaleX, scaleY);
        }
    }

    // Surface/heatmap cells -- pre-colored grid, no stroke, matching AvaloniaChartRenderer.RenderSurfaceCells.
    private static void AddChartSurfaceOps(
        LayoutRect chartBounds,
        SeriesLayout series,
        List<PdfDrawOp> ops,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        foreach (var cell in series.SurfaceCells)
        {
            if (cell.Rect.Width <= 0 || cell.Rect.Height <= 0)
                continue;

            AddSeriesFillRect(ops, chartBounds, cell.Rect, ToPdfColor(cell.FillColor), pageHeightPoints, scaleX, scaleY);
        }
    }

    // ── Series geometry helpers ──────────────────────────────────────────────
    // Shared choke point every Add-Chart*Ops method above routes through: converts chart-local
    // layout-space geometry (relative to chartBlock.Bounds) into PDF user-space draw ops, the same
    // transform AddChartBarOps/AddChartLineOps already apply inline.

    private static PdfPathPoint ToSeriesPathPoint(
        LayoutRect chartBounds, LayoutPoint local, double scaleX, double scaleY, double pageHeightPoints) =>
        new(
            ToPdfX(chartBounds.Left + local.X, scaleX),
            ToPdfY(chartBounds.Top + local.Y, pageHeightPoints, scaleY));

    private static PdfPathContour BuildSeriesContour(
        LayoutRect chartBounds, IReadOnlyList<LayoutPoint> points, double scaleX, double scaleY, double pageHeightPoints)
    {
        var pathPoints = points.Select(p => ToSeriesPathPoint(chartBounds, p, scaleX, scaleY, pageHeightPoints)).ToList();
        return new PdfPathContour(pathPoints[0], pathPoints.Skip(1).Select(PdfPathSegment.LineTo).ToList(), Closed: true);
    }

    private static void AddSeriesLine(
        List<PdfDrawOp> ops, LayoutRect chartBounds, LayoutPoint from, LayoutPoint to,
        PdfColor color, double lineWidth, double pageHeightPoints, double scaleX, double scaleY, double opacity = 1.0)
    {
        AddSeriesStrokeOp(ops, new PdfLine(
            ToPdfX(chartBounds.Left + from.X, scaleX),
            ToPdfY(chartBounds.Top + from.Y, pageHeightPoints, scaleY),
            ToPdfX(chartBounds.Left + to.X, scaleX),
            ToPdfY(chartBounds.Top + to.Y, pageHeightPoints, scaleY),
            color,
            Math.Max(0.25, lineWidth * Math.Min(scaleX, scaleY))), opacity);
    }

    private static void AddSeriesFillRect(
        List<PdfDrawOp> ops, LayoutRect chartBounds, LayoutRect rect, PdfColor color,
        double pageHeightPoints, double scaleX, double scaleY, double opacity = 1.0)
    {
        if (rect.Width <= 0 || rect.Height <= 0)
            return;

        AddSeriesFillOp(ops, new PdfFillRect(
            ToPdfX(chartBounds.Left + rect.Left, scaleX),
            ToPdfY(chartBounds.Top + rect.Bottom, pageHeightPoints, scaleY),
            rect.Width * scaleX,
            rect.Height * scaleY,
            color), opacity);
    }

    private static void AddSeriesStrokeRect(
        List<PdfDrawOp> ops, LayoutRect chartBounds, LayoutRect rect, PdfColor color, double lineWidth,
        double pageHeightPoints, double scaleX, double scaleY, double opacity = 1.0)
    {
        if (rect.Width <= 0 || rect.Height <= 0 || lineWidth <= 0)
            return;

        AddSeriesStrokeOp(ops, new PdfStrokeRect(
            ToPdfX(chartBounds.Left + rect.Left, scaleX),
            ToPdfY(chartBounds.Top + rect.Bottom, pageHeightPoints, scaleY),
            rect.Width * scaleX,
            rect.Height * scaleY,
            color,
            Math.Max(0.25, lineWidth * Math.Min(scaleX, scaleY))), opacity);
    }

    private static void AddSeriesFillEllipse(
        List<PdfDrawOp> ops, LayoutRect chartBounds, LayoutPoint center, double radius, PdfColor color,
        double pageHeightPoints, double scaleX, double scaleY, double opacity = 1.0)
    {
        if (radius <= 0)
            return;

        var ellipse = new PdfFillEllipse(
            ToPdfX(chartBounds.Left + center.X - radius, scaleX),
            ToPdfY(chartBounds.Top + center.Y + radius, pageHeightPoints, scaleY),
            radius * 2 * scaleX,
            radius * 2 * scaleY,
            color);
        ops.Add(opacity >= 0.999 ? ellipse : new PdfOpacityGroup(Math.Clamp(opacity, 0, 1), [ellipse]));
    }

    private static void AddSeriesStrokeEllipse(
        List<PdfDrawOp> ops, LayoutRect chartBounds, LayoutPoint center, double radius, PdfColor color, double lineWidth,
        double pageHeightPoints, double scaleX, double scaleY, double opacity = 1.0)
    {
        if (radius <= 0 || lineWidth <= 0)
            return;

        AddSeriesStrokeOp(ops, new PdfStrokeEllipse(
            ToPdfX(chartBounds.Left + center.X - radius, scaleX),
            ToPdfY(chartBounds.Top + center.Y + radius, pageHeightPoints, scaleY),
            radius * 2 * scaleX,
            radius * 2 * scaleY,
            color,
            Math.Max(0.25, lineWidth * Math.Min(scaleX, scaleY))), opacity);
    }

    private static void AddSeriesStrokeOp(List<PdfDrawOp> ops, PdfDrawOp op, double opacity)
    {
        opacity = Math.Clamp(opacity, 0, 1);
        ops.Add(opacity >= 0.999 ? op : new PdfOpacityGroup(opacity, [op]));
    }

    private static void AddSeriesFillOp(List<PdfDrawOp> ops, PdfDrawOp op, double opacity)
    {
        opacity = Math.Clamp(opacity, 0, 1);
        ops.Add(opacity >= 0.999 ? op : new PdfOpacityGroup(opacity, [op]));
    }

    private static void AddSeriesStrokeOp(
        List<PdfDrawOp> ops, PdfDrawOp op, ChartModel chart, int seriesIndex, WorkbookTheme theme) =>
        AddSeriesStrokeOp(ops, op, ResolveSeriesStrokeOpacity(chart, seriesIndex, theme));

    private static double ResolveSeriesStrokeOpacity(ChartModel chart, int seriesIndex, WorkbookTheme theme)
    {
        var format = ChartStylePlanner.FindSeriesFormat(chart, seriesIndex);
        var opacity = format?.StrokeAlpha
            ?? (format?.ResolveStrokeColor(theme) is null && format?.ResolveFillColor(theme) is not null
                ? format.FillAlpha
                : null);
        return opacity is { } value ? Math.Clamp(value, 0, 1) : 1;
    }

    private static double ResolveSeriesFillOpacity(ChartModel chart, int seriesIndex, double fallback = 1)
    {
        var opacity = ChartStylePlanner.FindSeriesFormat(chart, seriesIndex)?.FillAlpha;
        return opacity is { } value ? Math.Clamp(value, 0, 1) : Math.Clamp(fallback, 0, 1);
    }

    private static double ResolvePointStrokeOpacity(ChartPointFillFormat? format) =>
        format?.StrokeAlpha is { } value && double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 1;

    private static double ResolvePointFillOpacity(ChartPointFillFormat? format) =>
        format?.FillAlpha is { } value && double.IsFinite(value)
            ? Math.Clamp(value, 0, 1)
            : 1;

    private static PdfPathPoint PieSeriesPoint(
        LayoutRect chartBounds, LayoutArc arc, double angleDegrees, double radius,
        double scaleX, double scaleY, double pageHeightPoints) =>
        ToSeriesPathPoint(chartBounds, arc.Project(angleDegrees, radius), scaleX, scaleY, pageHeightPoints);

    private static PdfPathContour BuildPieWallContour(
        LayoutRect chartBounds, LayoutArc arc, double start, double end,
        double scaleX, double scaleY, double pageHeightPoints)
    {
        var steps = Math.Max(1, (int)Math.Ceiling((end - start) / 4));
        var first = arc.Project(start, arc.OuterRadius);
        var segments = new List<PdfPathSegment>();
        for (var i = 1; i <= steps; i++)
            segments.Add(PdfPathSegment.LineTo(PieSeriesPoint(chartBounds, arc, start + (end - start) * i / steps,
                arc.OuterRadius, scaleX, scaleY, pageHeightPoints)));
        for (var i = steps; i >= 0; i--)
        {
            var point = arc.Project(start + (end - start) * i / steps, arc.OuterRadius);
            segments.Add(PdfPathSegment.LineTo(ToSeriesPathPoint(chartBounds, point with { Y = point.Y + arc.Depth },
                scaleX, scaleY, pageHeightPoints)));
        }
        return new PdfPathContour(ToSeriesPathPoint(chartBounds, first, scaleX, scaleY, pageHeightPoints), segments, Closed: true);
    }

    /// <summary>
    /// Approximates a pie/doughnut wedge as a closed polygon (a line segment every ~4 degrees along
    /// the outer -- and, for a doughnut, inner -- arc). Visually indistinguishable from a true
    /// elliptical-arc path at chart sizes, and every portable PDF backend already supports
    /// <see cref="PdfPathSegmentKind.Line"/> contours without needing an arc primitive.
    /// </summary>
    private static PdfPathContour BuildPieCircleContour(
        LayoutRect chartBounds, LayoutArc arc, double radius, double scaleX, double scaleY, double pageHeightPoints)
    {
        const int steps = 90;
        var start = PieSeriesPoint(chartBounds, arc, arc.StartAngleDegrees, radius, scaleX, scaleY, pageHeightPoints);
        var segments = new List<PdfPathSegment>(steps - 1);
        for (var i = 1; i < steps; i++)
        {
            var angle = arc.StartAngleDegrees + 360.0 * i / steps;
            segments.Add(PdfPathSegment.LineTo(PieSeriesPoint(chartBounds, arc, angle, radius, scaleX, scaleY, pageHeightPoints)));
        }
        return new PdfPathContour(start, segments, Closed: true);
    }

    private static PdfPathContour BuildPieSliceContour(
        LayoutRect chartBounds, LayoutArc arc, double scaleX, double scaleY, double pageHeightPoints)
    {
        const double maxStepDegrees = 4.0;
        var steps = Math.Max(1, (int)Math.Ceiling(arc.SweepAngleDegrees / maxStepDegrees));
        var segments = new List<PdfPathSegment>();

        if (arc.InnerRadius > 0)
        {
            // Doughnut: outer arc, then straight across to the inner arc, then back to the start.
            var start = PieSeriesPoint(chartBounds, arc, arc.StartAngleDegrees, arc.OuterRadius, scaleX, scaleY, pageHeightPoints);
            for (var i = 1; i <= steps; i++)
            {
                var angle = arc.StartAngleDegrees + (arc.SweepAngleDegrees * i / steps);
                segments.Add(PdfPathSegment.LineTo(PieSeriesPoint(chartBounds, arc, angle, arc.OuterRadius, scaleX, scaleY, pageHeightPoints)));
            }
            segments.Add(PdfPathSegment.LineTo(PieSeriesPoint(chartBounds, arc, arc.EndAngleDegrees, arc.InnerRadius, scaleX, scaleY, pageHeightPoints)));
            for (var i = steps - 1; i >= 0; i--)
            {
                var angle = arc.StartAngleDegrees + (arc.SweepAngleDegrees * i / steps);
                segments.Add(PdfPathSegment.LineTo(PieSeriesPoint(chartBounds, arc, angle, arc.InnerRadius, scaleX, scaleY, pageHeightPoints)));
            }
            return new PdfPathContour(start, segments, Closed: true);
        }

        // Pie wedge: center -> outer start -> arc -> back to center (closed).
        var wedgeStart = ToSeriesPathPoint(chartBounds, arc.Center, scaleX, scaleY, pageHeightPoints);
        segments.Add(PdfPathSegment.LineTo(PieSeriesPoint(chartBounds, arc, arc.StartAngleDegrees, arc.OuterRadius, scaleX, scaleY, pageHeightPoints)));
        for (var i = 1; i <= steps; i++)
        {
            var angle = arc.StartAngleDegrees + (arc.SweepAngleDegrees * i / steps);
            segments.Add(PdfPathSegment.LineTo(PieSeriesPoint(chartBounds, arc, angle, arc.OuterRadius, scaleX, scaleY, pageHeightPoints)));
        }
        return new PdfPathContour(wedgeStart, segments, Closed: true);
    }

    private static ChartLayoutRequestBuilder.ChartCellValueAccessor BuildChartCellAccessor(
        Workbook workbook,
        ChartModel chart)
    {
        var readCell = ViewportService.CreateChartDataCellReader(workbook, chart, includeHiddenCells: true);
        return (uint row, uint col, out ScalarValue? rawValue, out double value, out string displayText) =>
        {
            (rawValue, var text) = readCell(row, col);
            displayText = text;
            return ChartRenderPolicyPlanner.TryGetNumericValue(rawValue, displayText, out value);
        };
    }

    private static double ToPdfX(double layoutX, double scaleX) => layoutX * scaleX;

    private static double ToPdfY(double layoutY, double pageHeightPoints, double scaleY) =>
        pageHeightPoints - (layoutY * scaleY);

    private static PageContentLayout? BuildPageContentLayout(
        Workbook workbook,
        Sheet sheet,
        PortablePdfExportPlan exportPlan,
        PortablePdfExportPageRequest request,
        ITextMeasurer textMeasurer)
    {
        if (request.SheetIndex < 0 || request.SheetIndex >= exportPlan.ExportPrintPlan.SheetPlans.Count)
            return null;

        var sheetPlan = exportPlan.ExportPrintPlan.SheetPlans[request.SheetIndex];
        var pagePlan = new PagePaginationResult(
            PagePaginationPlanner.BuildSegments(sheetPlan.RowPagePlans),
            PagePaginationPlanner.BuildSegments(sheetPlan.ColumnPagePlans),
            PagePaginationPlanner.CalculateEffectiveScalePercent(
                sheet.ScaleToFit,
                sheetPlan.RowPageCount,
                sheetPlan.ColumnPageCount));
        var pageIndex = ResolvePageIndex(request, pagePlan);
        return pageIndex < 0
            ? null
            : PageContentRenderModelBuilder.Build(
                workbook,
                sheet,
                pagePlan,
                pageIndex,
                textMeasurer,
                sheetPageNumber: ResolvePhysicalSheetPageNumber(exportPlan, request));
    }

    private static int ResolvePhysicalSheetPageNumber(
        PortablePdfExportPlan exportPlan, PortablePdfExportPageRequest request)
    {
        if (request.OriginalSheetPagination is { } original)
            return original.PageIndex + 1;

        // A sheet can have multiple print areas, each with its own local grid numbering.
        // Export requests remain in sheet order, so count back to the first physical sheet page.
        var index = request.ExportPageNumber - 1;
        var first = index;
        while (first > 0 && exportPlan.PageRequests[first - 1].PrintRange.Start.Sheet == request.PrintRange.Start.Sheet)
            first--;
        return index - first + 1;
    }

    private static int ResolvePageIndex(PortablePdfExportPageRequest request, PagePaginationResult pagePlan)
    {
        return PrintPageGridPlanner.TryGetPageIndex(pagePlan.RowPageCount, pagePlan.ColumnPageCount,
            request.PageOrder, request.RowPageIndex, request.ColumnPageIndex, out var index) ? index : -1;
    }

    private static void AddFillRect(
        List<PdfDrawOp> ops,
        LayoutRect bounds,
        PresentationRgb color,
        double pageHeightPoints,
        double scaleX,
        double scaleY,
        double opacity = 1.0)
    {
        var rect = new PdfFillRect(
            bounds.Left * scaleX,
            pageHeightPoints - (bounds.Bottom * scaleY),
            bounds.Width * scaleX,
            bounds.Height * scaleY,
            ToPdfColor(color));

        ops.Add(opacity >= 0.999
            ? rect
            : new PdfOpacityGroup(Math.Clamp(opacity, 0, 1), [rect]));
    }

    private static void AddStrokeRect(
        List<PdfDrawOp> ops,
        LayoutRect bounds,
        PresentationRgb color,
        double lineWidth,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        if (lineWidth <= 0)
            return;

        ops.Add(new PdfStrokeRect(
            bounds.Left * scaleX,
            pageHeightPoints - (bounds.Bottom * scaleY),
            bounds.Width * scaleX,
            bounds.Height * scaleY,
            ToPdfColor(color),
            Math.Max(0.25, lineWidth * Math.Min(scaleX, scaleY))));
    }

    /// <summary>
    /// Emits one <see cref="PdfImage"/> op for a resolved picture block, converting its layout-space
    /// bounds to PDF points/bottom-up Y the same way <see cref="AddFillRect"/> does for a chart/text-box
    /// rectangle, and forwarding the picture's crop fractions as-is -- <see cref="PdfImageSourceCrop"/>
    /// uses the identical 0.0-1.0-cut-from-each-edge convention as <c>PictureCropRatios</c>
    /// (see <see cref="Free.Shared.Pdf.PdfRenderGeometry.TryGetImageSourceRect"/>), so no re-derivation
    /// is needed. Rotation is intentionally not forwarded, matching the printed text-box block's own
    /// established scope (see <see cref="FreeX.App.Presentation.PageLayout.PagePictureLayoutPlanner"/>).
    /// An unsupported <see cref="PagePictureBlock.ContentType"/> is safely skipped by the shared PDF
    /// writer rather than emitting a corrupt image stream, so no gate is needed here.
    /// </summary>
    private static void AddPictureImage(
        List<PdfDrawOp> ops,
        PagePictureBlock picture,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        ops.Add(new PdfImage(
            picture.Bounds.Left * scaleX,
            pageHeightPoints - (picture.Bounds.Bottom * scaleY),
            picture.Bounds.Width * scaleX,
            picture.Bounds.Height * scaleY,
            picture.ImageBytes,
            picture.ContentType,
            SourceCrop: new PdfImageSourceCrop(
                picture.Crop.Left,
                picture.Crop.Top,
                picture.Crop.Right,
                picture.Crop.Bottom)));
    }

    private static void AddPictureCellRangeSnapshot(
        List<PdfDrawOp> ops,
        PagePictureBlock picture,
        DrawingPictureGrid grid,
        double pageHeightPoints,
        double scaleX,
        double scaleY,
        WorkbookTheme theme,
        ITextMeasurer textMeasurer)
    {
        if (grid.RowCount == 0 || grid.ColumnCount == 0)
            return;

        var cellWidth = picture.Bounds.Width / grid.ColumnCount;
        var cellHeight = picture.Bounds.Height / grid.RowCount;
        var cells = new Dictionary<(uint Row, uint Column), PictureCellSnapshot>();
        foreach (var cell in grid.Cells)
        {
            if (cell.RowOffset < grid.RowCount && cell.ColumnOffset < grid.ColumnCount)
                cells[(cell.RowOffset, cell.ColumnOffset)] = cell;
        }

        for (uint row = 0; row < grid.RowCount; row++)
        for (uint column = 0; column < grid.ColumnCount; column++)
        {
            if (!cells.TryGetValue((row, column), out var cell))
                continue;

            var left = picture.Bounds.Left + column * cellWidth;
            var top = picture.Bounds.Top + row * cellHeight;
            var pdfX = left * scaleX;
            var pdfY = pageHeightPoints - ((top + cellHeight) * scaleY);
            var pdfWidth = cellWidth * scaleX;
            var pdfHeight = cellHeight * scaleY;
            var style = cell.Style ?? CellStyle.Default;
            var fill = style.ResolveFillColor(theme);
            // Camera cells use the same gradient-first background and pattern overlay
            // policy as the live Avalonia worksheet and camera visual.
            var hasGradient = AddCellGradientFill(ops, style, pdfX, pdfY, pdfWidth, pdfHeight);
            if (!hasGradient && fill is { } solidFill)
                ops.Add(new PdfFillRect(pdfX, pdfY, pdfWidth, pdfHeight, ToPdfColor(solidFill)));
            AddCellPatternFill(ops, style, fill, pdfX, pdfY, pdfWidth, pdfHeight, scaleX, scaleY, theme, hasGradient);
            DrawCellBorders(ops, style, null, pdfX, pdfY, pdfWidth, pdfHeight, blackAndWhite: false, theme: theme);

            if (cell.ConditionalDataBar is { } bar)
            {
                var layout = new DataBarLayout(bar.StartFraction, bar.EndFraction, bar.AxisFraction, bar.IsNegative,
                    PresentationRgb.FromRgbColor(bar.FillColor), bar.Gradient, bar.Border, bar.ShowValue,
                    bar.AxisColor is { } axis ? PresentationRgb.FromRgbColor(axis) : null,
                    bar.BorderColor is { } border ? PresentationRgb.FromRgbColor(border) : null, bar.IsRightToLeft);
                DrawConditionalDataBar(ops, layout, pdfX, pdfY, pdfWidth, pdfHeight,
                    fill is { } background ? ToPdfColor(background) : new PdfColor(255, 255, 255));
            }
            var gutter = 0d;
            if (cell.ConditionalIcon is { } icon)
                gutter = DrawConditionalIconSet(ops, new IconSetResult(icon.Style, icon.IconIndex, icon.IconCount, icon.ShowValue),
                    pdfX, pdfY, pdfWidth, pdfHeight, picture.IsRightToLeft);

            if (string.IsNullOrEmpty(cell.Text) || cell.ConditionalDataBar is { ShowValue: false } ||
                cell.ConditionalIcon is { ShowValue: false })
                continue;

            var fontSize = style.FontSize > 0 ? style.FontSize : CellStyle.Default.FontSize;
            var fontFamily = style.ResolveEffectiveFontName(theme);
            var displayText = PdfWinAnsiTextCapability.Truncate(cell.Text, 128);
            var textWidth = textMeasurer.Measure(displayText, fontFamily, fontSize, style.Bold, style.Italic).Width * scaleX;
            var padding = 3 * scaleX;
            var contentX = pdfX + (picture.IsRightToLeft ? 0 : gutter);
            var contentWidth = Math.Max(0, pdfWidth - gutter);
            var alignment = style.HorizontalAlignment switch
            {
                HorizontalAlignment.Center or HorizontalAlignment.CenterAcrossSelection => PageTextAlignment.Center,
                HorizontalAlignment.Right => PageTextAlignment.Right,
                HorizontalAlignment.General when cell.IsNumericOrDate => PageTextAlignment.Right,
                _ => PageTextAlignment.Left,
            };
            var baseline = pdfY + Math.Max(0, (pdfHeight - (fontSize * scaleY)) / 2) + (fontSize * scaleY * 0.25);
            var isRightToLeft = CellTextOrientationLayoutPlanner.ResolveIsEffectivelyRightToLeft(
                style.ReadingOrder, picture.IsRightToLeft);
            var text = new PdfText(0, baseline, fontSize * scaleY, ToPdfFontFace(style.Bold, style.Italic),
                ToPdfColor(style.ResolveFontColor(theme)), displayText, fontFamily);
            var visualRuns = new List<PdfDrawOp>();
            var hasVisualRuns = TryAddBidiCellText(visualRuns, text, isRightToLeft, textMeasurer, out var shapedWidth);
            if (hasVisualRuns)
                textWidth = shapedWidth;
            var textX = alignment switch
            {
                PageTextAlignment.Center => contentX + Math.Max(0, (contentWidth - textWidth) / 2),
                PageTextAlignment.Right => contentX + Math.Max(padding, contentWidth - textWidth - padding),
                _ => contentX + padding,
            };
            if (isRightToLeft && alignment == PageTextAlignment.Left)
                textX = contentX + Math.Max(padding, contentWidth - textWidth - padding);
            IReadOnlyList<PdfDrawOp> textOps;
            if (hasVisualRuns)
                textOps = visualRuns.Cast<PdfText>().Select(run => (PdfDrawOp)(run with { X = run.X + textX })).ToArray();
            else
            {
                text = text with { X = textX };
                if (TextDirection.IsRightToLeftOnly(displayText))
                    text = ShapePdfText(text, fontSize * scaleY, 1, textMeasurer);
                textOps = [text];
            }
            ops.Add(new PdfClipGroup(contentX, pdfY, contentWidth, pdfHeight, textOps));
        }

        var gridColor = new PdfColor(215, 222, 230);
        for (uint row = 1; row < grid.RowCount; row++)
        {
            var y = pageHeightPoints - ((picture.Bounds.Top + row * cellHeight) * scaleY);
            ops.Add(new PdfLine(
                picture.Bounds.Left * scaleX,
                y,
                picture.Bounds.Right * scaleX,
                y,
                gridColor,
                0.5));
        }
        for (uint column = 1; column < grid.ColumnCount; column++)
        {
            var x = (picture.Bounds.Left + column * cellWidth) * scaleX;
            ops.Add(new PdfLine(
                x,
                pageHeightPoints - (picture.Bounds.Bottom * scaleY),
                x,
                pageHeightPoints - (picture.Bounds.Top * scaleY),
                gridColor,
                0.5));
        }
    }

    private static bool AddCellGradientFill(List<PdfDrawOp> ops, CellStyle style,
        double x, double y, double width, double height)
    {
        var plan = CellFillMaterializationPlanner.PlanGradient(style.GradientFill, EmptyCellGradientBehavior.UseFallback);
        if (plan is null || width <= 0 || height <= 0)
            return false;

        var stops = plan.Stops.Select(stop => new PdfGradientStop(stop.Offset, ToPdfColor(stop.Color))).ToArray();
        var fallback = stops[0].Color;
        double X(double fraction) => x + width * fraction;
        double Y(double fraction) => y + height * (1 - fraction);
        if (plan.Kind == CellFillBackgroundKind.RadialGradient)
            ops.Add(new PdfFillRectRadialGradient(x, y, width, height,
                new PdfRadialGradient(X(plan.Center.X), Y(plan.Center.Y), width * plan.RadiusX, height * plan.RadiusY, stops), fallback));
        else
            ops.Add(new PdfFillRectLinearGradient(x, y, width, height,
                new PdfLinearGradient(X(plan.Start.X), Y(plan.Start.Y), X(plan.End.X), Y(plan.End.Y), stops), fallback));
        return true;
    }

    private static void AddCellPatternFill(
        List<PdfDrawOp> ops,
        CellStyle style,
        CellColor? background,
        double x,
        double y,
        double width,
        double height,
        double scaleX,
        double scaleY,
        WorkbookTheme theme,
        bool overlayGradient = false)
    {
        if (style.FillPatternStyle is CellFillPatternStyle.None or CellFillPatternStyle.Solid)
            return;

        var fill = CellFillMaterializationPlanner.Plan(
            style,
            theme,
            CellFillMaterializationProfile.PatternOverlay,
            CellFillFallbackKind.White);
        if (fill.Pattern.Kind == CellFillPatternPlanKind.None || fill.PatternColor is not { } foreground)
            return;

        if (fill.Pattern.Kind == CellFillPatternPlanKind.Opacity)
        {
            if (overlayGradient)
            {
                ops.Add(new PdfOpacityGroup(fill.Pattern.Opacity,
                    [new PdfFillRect(x, y, width, height, ToPdfColor(foreground))]));
                return;
            }

            var baseColor = background ?? CellColor.White;
            var blended = CellFillPatternPlanner.Blend(baseColor, foreground, fill.Pattern.Opacity);
            ops.Add(new PdfFillRect(x, y, width, height, ToPdfColor(blended)));
            return;
        }

        var tileWidth = fill.Pattern.TileSize * scaleX;
        var tileHeight = fill.Pattern.TileSize * scaleY;
        var strokeWidth = fill.Pattern.StrokeThickness * Math.Min(scaleX, scaleY);
        if (tileWidth <= 0 || tileHeight <= 0 || strokeWidth <= 0)
            return;

        var lines = new List<PdfDrawOp>();
        for (var row = 0d; row * tileHeight < height; row++)
        for (var column = 0d; column * tileWidth < width; column++)
        {
            var tileLeft = x + column * tileWidth;
            var tileRight = tileLeft + tileWidth;
            var tileBottom = y + height - ((row + 1) * tileHeight);
            var tileTop = y + height - (row * tileHeight);
            foreach (var primitive in fill.Pattern.Lines)
            {
                switch (primitive)
                {
                    case CellFillPatternLinePrimitive.Horizontal:
                        lines.Add(new PdfLine(tileLeft, tileBottom, tileRight, tileBottom, ToPdfColor(foreground), strokeWidth));
                        break;
                    case CellFillPatternLinePrimitive.Vertical:
                        lines.Add(new PdfLine(tileRight, tileBottom, tileRight, tileTop, ToPdfColor(foreground), strokeWidth));
                        break;
                    case CellFillPatternLinePrimitive.DescendingDiagonal:
                        lines.Add(new PdfLine(tileLeft, tileTop, tileRight, tileBottom, ToPdfColor(foreground), strokeWidth));
                        break;
                    case CellFillPatternLinePrimitive.AscendingDiagonal:
                        lines.Add(new PdfLine(tileLeft, tileBottom, tileRight, tileTop, ToPdfColor(foreground), strokeWidth));
                        break;
                }
            }
        }

        if (lines.Count > 0)
            ops.Add(new PdfClipGroup(x, y, width, height, lines));

    }

    private static IReadOnlyList<IReadOnlyList<ChartAxisTitleRuns.TitleRun>> SplitChartTitleRuns(
        IReadOnlyList<ChartAxisTitleRuns.TitleRun> runs)
    {
        var lines = new List<List<ChartAxisTitleRuns.TitleRun>> { new() };
        foreach (var run in runs)
        {
            var parts = ChartDataLabelTextPlanner.SplitLines(run.Text);
            for (var index = 0; index < parts.Length; index++)
            {
                if (index > 0) lines.Add(new());
                if (parts[index].Length > 0) lines[^1].Add(run with { Text = parts[index] });
            }
        }

        // The overlay planner trims each line and omits blank lines while retaining their
        // vertical space. Trim across run boundaries so its text still matches the source.
        var result = new List<IReadOnlyList<ChartAxisTitleRuns.TitleRun>>();
        foreach (var line in lines)
        {
            while (line.Count > 0)
            {
                var text = line[0].Text.TrimStart();
                if (text.Length == 0) { line.RemoveAt(0); continue; }
                line[0] = line[0] with { Text = text };
                break;
            }
            while (line.Count > 0)
            {
                var last = line.Count - 1;
                var text = line[last].Text.TrimEnd();
                if (text.Length == 0) { line.RemoveAt(last); continue; }
                line[last] = line[last] with { Text = text };
                break;
            }
            if (line.Count > 0) result.Add(line);
        }
        return result;
    }

    private static IReadOnlyList<ChartAxisTitleRuns.TitleRun>? FitRichChartTitleLine(
        IReadOnlyList<ChartAxisTitleRuns.TitleRun> runs, string displayed)
    {
        var source = string.Concat(runs.Select(run => run.Text));
        if (source == displayed) return runs;
        if (!displayed.EndsWith(PrintChartTextOverlayPlanner.Ellipsis, StringComparison.Ordinal)) return null;

        var prefix = displayed[..^PrintChartTextOverlayPlanner.Ellipsis.Length];
        if (!source.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var result = new List<ChartAxisTitleRuns.TitleRun>();
        var remaining = prefix.Length;
        foreach (var run in runs)
        {
            if (remaining == 0) break;
            var count = Math.Min(remaining, run.Text.Length);
            result.Add(run with { Text = run.Text[..count] });
            remaining -= count;
        }
        var style = result.Count > 0 ? result[^1] : runs[0];
        result.Add(style with { Text = PrintChartTextOverlayPlanner.Ellipsis });
        return result;
    }

    private static void AddRichChartTitleOverlay(List<PdfDrawOp> ops, PrintChartTextOverlayPlan overlay,
        IReadOnlyList<ChartAxisTitleRuns.TitleRun> runs, ITextMeasurer measurer,
        double pageHeightPoints, double scaleX, double scaleY)
    {
        double Size(ChartAxisTitleRuns.TitleRun run) => run.FontSize ?? overlay.FontSize;
        double Width(ChartAxisTitleRuns.TitleRun run) => measurer.Measure(run.Text,
            run.FontFamily ?? PrintChartTextOverlayPlanner.FontFamily, Size(run), run.Bold ?? overlay.Bold, run.Italic == true).Width;
        var originalWidth = measurer.Measure(overlay.Text, PrintChartTextOverlayPlanner.FontFamily,
            overlay.FontSize, overlay.Bold, overlay.Italic).Width;
        var width = runs.Sum(Width);
        var x = overlay.X + (originalWidth - width) / 2;
        foreach (var run in runs)
        {
            var size = Size(run);
            var baseline = run.Baseline / 100000d * size;
            var px = x * scaleX;
            var py = pageHeightPoints - (overlay.Y + overlay.FontSize - baseline) * scaleY;
            var color = run.Color is { } c ? ToPdfColor(c) : ToPdfColor(overlay.Color);
            var runOps = new List<PdfDrawOp>();
            var runWidth = Width(run);
            runOps.Add(new PdfText(px, py, size * scaleY, ToPdfFontFace(run.Bold ?? overlay.Bold, run.Italic ?? overlay.Italic),
                color, run.Text, run.FontFamily ?? PrintChartTextOverlayPlanner.FontFamily));
            if (run.Underline == true)
                runOps.Add(new PdfLine(px, py - size * scaleY * .12, px + runWidth * scaleX,
                    py - size * scaleY * .12, color, Math.Max(.5, size * scaleY / 16)));
            if (run.Strike)
                runOps.Add(new PdfLine(px, py + size * scaleY * .3, px + runWidth * scaleX,
                    py + size * scaleY * .3, color, Math.Max(.5, size * scaleY / 16)));
            if (run.Opacity >= 1) ops.AddRange(runOps);
            else if (run.Opacity > 0) ops.Add(new PdfOpacityGroup(run.Opacity, runOps));
            x += runWidth;
        }
    }

    private static void AddTextOverlay(
        List<PdfDrawOp> ops,
        PrintChartTextOverlayPlan overlay,
        double pageHeightPoints,
        double scaleX,
        double scaleY)
    {
        if (string.IsNullOrWhiteSpace(overlay.Text))
            return;

        var fontSize = Math.Max(1, overlay.FontSize * scaleY);
        var text = new PdfText(
            overlay.X * scaleX,
            pageHeightPoints - ((overlay.Y * scaleY) + fontSize),
            fontSize,
            ToPdfFontFace(overlay.Bold, overlay.Italic),
            ToPdfColor(overlay.Color),
            PdfWinAnsiTextCapability.Truncate(overlay.Text, 128),
            PrintChartTextOverlayPlanner.FontFamily);

        if (Math.Abs(overlay.RotationDegrees) < 0.01)
        {
            ops.Add(text);
            return;
        }

        ops.Add(new PdfRotationGroup(
            overlay.X * scaleX,
            pageHeightPoints - (overlay.Y * scaleY),
            overlay.RotationDegrees,
            [text]));
    }

    private static PdfFontFace ToPdfFontFace(bool bold, bool italic) =>
        (bold, italic) switch
        {
            (true, true) => PdfFontFace.BoldItalic,
            (true, false) => PdfFontFace.Bold,
            (false, true) => PdfFontFace.Italic,
            _ => PdfFontFace.Regular
        };

    // R111-services-multiline-header-footer-1: per-line row height for a header/footer text band, in
    // PDF points -- mirrors PrintRenderer.HeaderFooterPictures.cs's HeaderFooterSingleLineHeight (the
    // WPF path's analogous constant) but scaled down for this tier's fixed 8pt header/footer font
    // instead of WPF's ~11pt default cell font.
    private const double HeaderFooterLineHeightPt = 10.0;

    /// <summary>
    /// The largest number of printed lines any of a header/footer's Left/Center/Right sections
    /// produces (see <see cref="PagePrintTextPlanner.CountSectionLines"/>) -- the band must be tall
    /// enough, and every section's lines aligned row-for-row, to fit whichever section has the most
    /// embedded line breaks.
    /// </summary>
    private static int ResolveMaxSectionLines(WorksheetHeaderFooter section) =>
        Math.Max(1, Math.Max(
            PagePrintTextPlanner.CountSectionLines(section.Left),
            Math.Max(PagePrintTextPlanner.CountSectionLines(section.Center), PagePrintTextPlanner.CountSectionLines(section.Right))));

    /// <summary>
    /// R167-services-avalonia-headerfooter-picture-band-1: grows a text-derived header/footer band
    /// height to fit a configured <c>&amp;G</c> picture that is taller than the text alone would
    /// need, mirroring <see cref="WorksheetPrintHeaderFooterGeometryPlanner.ResolveLineHeight"/>'s
    /// picture-growth half (the WPF-shared planner that already does this for print/preview/WPF PDF
    /// export). Bounded to <see cref="MaxHeaderFooterBandHeightFraction"/> of the page height, for
    /// the identical reason that planner's own <c>MaxBandHeightFraction</c> bound exists: an
    /// oversized picture must shrink to fit the band rather than the band ballooning to swallow the
    /// page (see <see cref="RenderHeaderFooterSection"/>'s uniform-scale picture clamp immediately
    /// below, which fits the picture into whatever band height this method returns).
    ///
    /// <b>Why this doesn't just call the shared planner:</b> <see
    /// cref="WorksheetPrintHeaderFooterGeometryPlanner"/> lives in FreeX.App.Presentation and is
    /// built around <c>LayoutRect</c>/<c>WorksheetPrintHeaderFooterBandGeometry</c> -- a full page
    /// geometry model (band position AND size, section rects for all three columns, alignment-aware
    /// picture/text placement) driven by WPF-only inputs this builder doesn't have in the same shape
    /// here (<c>alignWithMargins</c>, <c>bandMargin</c>, a single fixed <c>baseLineHeight</c> rather
    /// than this per-scale-ratio <c>headerFooterLineHeightPt</c>). Adopting it wholesale would mean
    /// re-deriving this method's every geometry input (headerY/footerY, contentTop/contentBottom,
    /// sectionWidth) to match the planner's shape instead of this file's already-established
    /// page-setup math, which is a bigger, riskier change than this finding's gesture calls for.
    /// What CAN and should be shared -- and now is -- is the arithmetic RULE, not the geometry
    /// model: this method's grow-then-cap step and the shared planner's
    /// <c>ResolveLineHeight</c>/<c>BuildBand</c> both call the one
    /// <see cref="PageGeometryRules.ResolveHeaderFooterBandHeight"/>
    /// (R168-shared-headerfooter-band-cap-1), and the picture-fitting clamp in
    /// <see cref="RenderHeaderFooterSection"/> calls the same
    /// <see cref="PageGeometryRules.ResolveContainScale"/> the shared planner's
    /// <c>ResolvePictureBounds</c> calls (R168-shared-picture-contain-scale-1). Round 167 declared this file's own 0.25 constant instead,
    /// on the mistaken premise that the two could not share a definition across the
    /// FreeX.App.Services -&gt; FreeX.App.Presentation reference direction -- this file already
    /// referenced <c>PageGeometryRules</c> for its fit-to-N-pages scaling, so the shared home was
    /// there all along, and keeping the bound in step is now a compile-time fact rather than a
    /// "remember to change both" code-review concern (which had already failed across rounds
    /// 166/167).
    /// </summary>
    private static double GrowHeaderFooterBandHeightForPictures(
        double baseHeightPt, WorksheetHeaderFooter band, WorksheetHeaderFooterPictureSet pictures, double pageHeightPt)
    {
        const double ptPerPx = 72.0 / 96.0;
        var tallestPicturePt = 0.0;
        if (HasHeaderFooterPictureToken(band.Left) && pictures.Left is { } left)
            tallestPicturePt = Math.Max(tallestPicturePt, Math.Max(1.0, left.Height * ptPerPx));
        if (HasHeaderFooterPictureToken(band.Center) && pictures.Center is { } center)
            tallestPicturePt = Math.Max(tallestPicturePt, Math.Max(1.0, center.Height * ptPerPx));
        if (HasHeaderFooterPictureToken(band.Right) && pictures.Right is { } right)
            tallestPicturePt = Math.Max(tallestPicturePt, Math.Max(1.0, right.Height * ptPerPx));
        return PageGeometryRules.ResolveHeaderFooterBandHeight(baseHeightPt, tallestPicturePt, pageHeightPt);
    }

    private static void RenderHeaderFooterBand(
        List<PdfDrawOp> ops,
        WorksheetHeaderFooter band,
        WorksheetHeaderFooterPictureSet pictures,
        double pageW,
        double pageH,
        double mL,
        double mR,
        double baselineY,
        int bandLineCount,
        double bandHeightPt,
        double fontSize,
        double headerFooterFontScale,
        string workbookName,
        string workbookDirectory,
        string sheetName,
        int pageNumber,
        int totalPages,
        PdfColor color,
        Func<int, double> lineBaselineY,
        ITextMeasurer textMeasurer,
        WorkbookTheme theme)
    {
        var now = DateTime.Now;
        var sectionWidth = Math.Max(1, (pageW - mL - mR) / 3.0);

        // R168-services-avalonia-headerfooter-picture-band-centre-1: a section's picture is centred on
        // the band's own vertical middle, NOT on the single baselineY this method is handed. That
        // baseline is the band's outermost line -- the LAST line for a header (whose lines stack
        // upward from it) and the FIRST for a footer -- so with more than one line the picture used to
        // sit a whole line below (header) or above (footer) the text it belongs beside, hanging out of
        // its own band and into the grid. The midpoint of the outermost and innermost line baselines
        // is the band's middle, and collapses to baselineY itself for an ordinary one-line band, so
        // this is a no-op for every single-line header/footer. The WPF-shared planner already centres
        // a picture within the band rect it resolves (ResolvePictureBounds); this is the same rule in
        // this path's own baseline-anchored geometry.
        var pictureAnchorY = (lineBaselineY(0) + lineBaselineY(Math.Max(0, bandLineCount - 1))) / 2.0;

        RenderHeaderFooterSection(
            ops, band.Left, pictures.Left, HeaderFooterSectionAlign.Left,
            mL, mL + sectionWidth, pageH, baselineY, pictureAnchorY, bandHeightPt, fontSize, headerFooterFontScale,
            workbookName, workbookDirectory, sheetName, pageNumber, totalPages, now, color, lineBaselineY, textMeasurer, theme);

        RenderHeaderFooterSection(
            ops, band.Center, pictures.Center, HeaderFooterSectionAlign.Center,
            mL + sectionWidth, mL + (2 * sectionWidth), pageH, baselineY, pictureAnchorY, bandHeightPt, fontSize, headerFooterFontScale,
            workbookName, workbookDirectory, sheetName, pageNumber, totalPages, now, color, lineBaselineY, textMeasurer, theme);

        RenderHeaderFooterSection(
            ops, band.Right, pictures.Right, HeaderFooterSectionAlign.Right,
            pageW - mR - sectionWidth, pageW - mR, pageH, baselineY, pictureAnchorY, bandHeightPt, fontSize, headerFooterFontScale,
            workbookName, workbookDirectory, sheetName, pageNumber, totalPages, now, color, lineBaselineY, textMeasurer, theme);
    }

    private enum HeaderFooterSectionAlign { Left, Center, Right }

    private const int HeaderFooterMaxChars = 128;

    /// <summary>
    /// Renders one left/center/right header-or-footer section: tokenizes its Excel format-code
    /// string via the shared portable <see cref="PagePrintTextPlanner.TokenizeSectionText"/> (the
    /// same tokenizer the WPF <c>PrintRenderer.HeaderFooterDrawing</c> path uses), splits the tokenized
    /// runs on any embedded line break (<see cref="PagePrintTextPlanner.SplitRunsIntoLines"/> --
    /// R111-services-multiline-header-footer-1) and draws each resulting line at its own
    /// <paramref name="lineBaselineY"/>-resolved baseline, draws each run with its own bold/italic/
    /// size/color (plus underline/strikethrough rules), measures every run with <see
    /// cref="PortablePdfTextMeasurer"/> so center/right text is actually centered/right-aligned within
    /// its section instead of flush-left, and draws the section's <c>&amp;G</c> header/footer picture
    /// (if configured) via a <see cref="PdfImage"/> op.
    /// <paramref name="headerFooterFontScale"/> is Sheet.HeaderFooterScaleWithDocument's resolved
    /// multiplier (R112-services-headerfooter-scale-with-document-1, via
    /// PageGeometryRules.ResolveHeaderFooterFontScale) -- 1.0 when the flag is off or the page's own
    /// scale is 100%. It scales the header/footer picture's own vertical anchor together with the
    /// text baseline it centers against, but never the picture's own width/height (matching the WPF
    /// path, where "Scale with document" only ever affects header/footer TEXT).
    /// </summary>
    private static void RenderHeaderFooterSection(
        List<PdfDrawOp> ops,
        string raw,
        WorksheetHeaderFooterPicture? picture,
        HeaderFooterSectionAlign align,
        double sectionLeft,
        double sectionRight,
        double pageHeightPt,
        double baselineY,
        double pictureAnchorY,
        double bandHeightPt,
        double fontSize,
        double headerFooterFontScale,
        string workbookName,
        string workbookDirectory,
        string sheetName,
        int pageNumber,
        int totalPages,
        DateTime now,
        PdfColor color,
        Func<int, double> lineBaselineY,
        ITextMeasurer textMeasurer,
        WorkbookTheme theme)
    {
        if (string.IsNullOrEmpty(raw))
            return;

        var sectionWidth = Math.Max(1, sectionRight - sectionLeft);
        var textLeft = sectionLeft;
        var textRight = sectionRight;

        // &G / &[Picture]: draw the section's configured header/footer picture and, for left/right
        // sections, reserve space so the text doesn't draw underneath it -- matching
        // PrintRenderer.HeaderFooterPictures.cs's CalculateHeaderFooterPictureRect/TextRect (center
        // sections there also leave the text rect unshifted, so we mirror that too).
        if (picture is not null && HasHeaderFooterPictureToken(raw))
        {
            // R167-services-avalonia-headerfooter-picture-aspect-1: fit the picture inside the
            // section by shrinking it, never by squashing it. This used to clamp width and height
            // with two independent Math.Min calls -- one against sectionWidth, the other against
            // Math.Max(bandHeightPt, imageWidth) (a height bound that folded the WIDTH clamp's own
            // result back in, compounding the distortion) -- so a picture whose aspect ratio was far
            // from the section's came out squashed onto whichever axis it overflowed more, exactly
            // the non-uniform-scale bug round 166/167 already removed from
            // WorksheetPrintHeaderFooterGeometryPlanner.ResolvePictureBounds (the shared planner
            // that serves the WPF print/preview/PDF paths) but never touched here, because this
            // Skia/Avalonia PDF path builds its own geometry rather than calling that planner (see
            // this type's doc comment and the "why not share" note on
            // MaxHeaderFooterBandHeightFraction below). Reuses
            // PageGeometryRules.ResolveContainScale -- the shrink-only form of the same uniform-scale
            // rule this file already applies to page-level fit-to-N-pages scaling (see uniformFitScale
            // above) -- so a picture that needs to shrink is scaled uniformly on both axes, and a
            // picture that already fits both axes is left at its original size (scale 1.0), matching
            // prior behavior for that common case. R168-shared-picture-contain-scale-1: round 167
            // shared only the innermost ResolveUniformScale step, leaving this file and the WPF-shared
            // planner's ResolvePictureBounds each spelling out their own identical
            // Math.Min(1, available / content) clamp pair around it; the whole contain rule is now one
            // call on both sides, which is what would have caught the original squash bug here a round
            // earlier.
            const double ptPerPx = 72.0 / 96.0;
            var rawWidth = Math.Max(1.0, picture.Width * ptPerPx);
            var rawHeight = Math.Max(1.0, picture.Height * ptPerPx);
            var pictureScale = PageGeometryRules.ResolveContainScale(
                rawWidth, rawHeight, sectionWidth, bandHeightPt);
            var imageWidth = rawWidth * pictureScale;
            var imageHeight = rawHeight * pictureScale;
            var imageX = align switch
            {
                HeaderFooterSectionAlign.Center => sectionLeft + ((sectionWidth - imageWidth) / 2.0),
                HeaderFooterSectionAlign.Right => sectionRight - imageWidth,
                _ => sectionLeft
            };
            // Vertically center the picture on the same line the text baseline sits on. Uses the
            // scaled font size (matching the text drawn at this baseline below) purely to anchor the
            // picture's own position -- the picture's imageWidth/imageHeight above are never scaled by
            // headerFooterFontScale, only their vertical placement follows the text baseline.
            //
            // R168-services-avalonia-headerfooter-picture-page-1: then hold the picture on the page.
            // A header/footer baseline sits only a few points inside its page edge, so centring a
            // picture on it puts half the picture past that edge -- invisible to the reader, silently
            // clipped by the PDF viewer. That was harmless while the band was a line of text tall,
            // but round 167 let the band grow to fit a picture (up to a quarter of the page), which
            // made "half the picture" up to an eighth of the page: a tall header picture ran off the
            // top and a tall footer picture off the bottom. The picture can never be taller than the
            // page (bandHeightPt is itself capped at a quarter of it), so clamping the anchor always
            // has room to seat it whole. This mirrors the WPF-shared planner's BuildBand, whose
            // header band has always been pinned inside the top edge and whose footer band got the
            // same page clamp this round (R168-presentation-headerfooter-footer-band-page-1): an
            // oversized band sits flush against its page edge and overlaps the grid instead.
            var imageY = Math.Clamp(
                pictureAnchorY - (imageHeight / 2.0) + ((fontSize * headerFooterFontScale) / 2.0),
                0,
                Math.Max(0, pageHeightPt - imageHeight));
            ops.Add(new PdfImage(imageX, imageY, imageWidth, imageHeight, picture.ImageBytes, picture.ContentType));

            const double gap = 4.0;
            if (align == HeaderFooterSectionAlign.Left)
                textLeft = Math.Min(sectionRight, sectionLeft + imageWidth + gap);
            else if (align == HeaderFooterSectionAlign.Right)
                textRight = Math.Max(sectionLeft, sectionRight - imageWidth - gap);
        }

        var runs = ClampRunsToTotalLength(
            PagePrintTextPlanner.TokenizeSectionText(
                raw, pageNumber, totalPages, workbookName, workbookDirectory, sheetName, now, theme),
            HeaderFooterMaxChars);
        if (runs.Count == 0)
            return;

        // R111-services-multiline-header-footer-1: split on any embedded line break (a literal
        // Alt+Enter the user typed into the Header/Footer editor, preserved verbatim by
        // TokenizeSectionText) and draw each resulting line at its own lineBaselineY(i) -- previously
        // every run was drawn at the single fixed baselineY regardless of embedded newlines, so a
        // multi-line section's later lines were silently overdrawn on top of (or invisible behind)
        // its first line instead of appearing on their own row.
        var lines = PagePrintTextPlanner.SplitRunsIntoLines(runs);
        for (var lineIndex = 0; lineIndex < lines.Count; lineIndex++)
        {
            var lineRuns = lines[lineIndex];
            if (lineRuns.Count == 0)
                continue;

            RenderHeaderFooterSectionLine(
                ops, lineRuns, align, textLeft, textRight, lineBaselineY(lineIndex), fontSize, headerFooterFontScale, color,
                textMeasurer);
        }
    }

    /// <summary>
    /// Renders one already-split line's worth of runs for a header/footer section: measures every run
    /// with <see cref="PortablePdfTextMeasurer"/> so center/right text is actually centered/right-
    /// aligned within its section, then draws each run's <see cref="PdfText"/> op (plus underline/
    /// strikethrough rules) at the given baseline. This is the single-line body previously inlined
    /// directly into <see cref="RenderHeaderFooterSection"/> before the R111 multi-line split was
    /// added there.
    /// <paramref name="headerFooterFontScale"/> multiplies every run's declared/default font size
    /// (R112-services-headerfooter-scale-with-document-1) -- 1.0 when Sheet.
    /// HeaderFooterScaleWithDocument is false or the page's own print scale is 100%, mirroring the
    /// WPF path's <c>fontSize = (run.FontSize ?? PrintFontSize) * fontScale</c>
    /// (PrintRenderer.HeaderFooterDrawing.DrawHeaderFooterFormattedRunsLine).
    /// </summary>
    private static void RenderHeaderFooterSectionLine(
        List<PdfDrawOp> ops,
        IReadOnlyList<HeaderFooterFormattedRun> runs,
        HeaderFooterSectionAlign align,
        double textLeft,
        double textRight,
        double baselineY,
        double fontSize,
        double headerFooterFontScale,
        PdfColor color,
        ITextMeasurer textMeasurer)
    {
        var runWidths = new double[runs.Count];
        var totalWidth = 0.0;
        for (var i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            var width = textMeasurer
                .Measure(run.Text, run.FontName, run.ResolveFontSize(fontSize) * headerFooterFontScale, run.Bold, run.Italic).Width;
            runWidths[i] = width;
            totalWidth += width;
        }

        var availableWidth = Math.Max(1.0, textRight - textLeft);
        var cursorX = align switch
        {
            HeaderFooterSectionAlign.Center => textLeft + Math.Max(0.0, (availableWidth - totalWidth) / 2.0),
            HeaderFooterSectionAlign.Right => Math.Max(textLeft, textRight - totalWidth),
            _ => textLeft
        };

        for (var i = 0; i < runs.Count; i++)
        {
            var run = runs[i];
            if (run.Text.Length == 0)
                continue;

            var runFontSize = run.ResolveFontSize(fontSize) * headerFooterFontScale;
            var runColor = run.Color is { } rgb ? new PdfColor(rgb.R, rgb.G, rgb.B) : color;
            var face = ToPdfFontFace(run.Bold, run.Italic);
            var runBaseline = baselineY + run.ResolveBaselineShift(fontSize) * headerFooterFontScale;
            ops.Add(new PdfText(cursorX, runBaseline, runFontSize, face, runColor, run.Text, run.FontName));

            if (run.Underline || run.DoubleUnderline)
            {
                var lineY = runBaseline - Math.Max(1.0, runFontSize * 0.12);
                ops.Add(new PdfLine(cursorX, lineY, cursorX + runWidths[i], lineY, runColor, 0.6));
                if (run.DoubleUnderline)
                    ops.Add(new PdfLine(cursorX, lineY - 2, cursorX + runWidths[i], lineY - 2, runColor, 0.6));
            }

            if (run.Strikethrough)
            {
                var lineY = runBaseline + (runFontSize * 0.3);
                ops.Add(new PdfLine(cursorX, lineY, cursorX + runWidths[i], lineY, runColor, 0.6));
            }

            cursorX += runWidths[i];
        }
    }

    /// <summary>
    /// Truncates a tokenized run sequence to a combined total of <paramref name="maxTotalChars"/>
    /// characters (matching the flat-string 128-char cap the previous single-PdfText-per-section
    /// path applied), dropping/shortening trailing runs rather than the whole section.
    /// </summary>
    private static List<HeaderFooterFormattedRun> ClampRunsToTotalLength(
        IReadOnlyList<HeaderFooterFormattedRun> runs, int maxTotalChars)
    {
        var result = new List<HeaderFooterFormattedRun>(runs.Count);
        var remaining = maxTotalChars;
        foreach (var run in runs)
        {
            if (remaining <= 0)
                break;

            var text = PdfWinAnsiTextCapability.Truncate(run.Text, remaining);
            if (text.Length == 0)
                continue;

            result.Add(run with { Text = text });
            remaining -= text.Length;
            if (text.EndsWith("...", StringComparison.Ordinal))
                break;
        }

        return result;
    }

    // R168-shared-headerfooter-picture-token-1: delegates to the single escape-aware implementation
    // that lives beside the tokenizer this file already uses for header/footer text
    // (PagePrintTextPlanner.TokenizeSectionText / CountSectionLines), instead of the Contains("&G")
    // substring test this file and the WPF-shared planner each carried their own copy of -- which
    // mistook an escaped literal ampersand followed by a G ("R&&G Ltd") for a picture token and grew
    // the band, inset the text, and drew a picture for a section that renders none.
    private static bool HasHeaderFooterPictureToken(string text) =>
        PagePrintTextPlanner.HasPictureToken(text);

    /// <summary>
    /// Expands placeholder tokens (&amp;P/&amp;N/&amp;D/&amp;T/&amp;F/&amp;Z/&amp;A and their
    /// bracketed forms) in a header/footer section string, stripping all font/style format codes.
    /// Delegates to the shared portable tokenizer (<see cref="PagePrintTextPlanner"/>) so this and
    /// the per-run rendering path in <see cref="RenderHeaderFooterSection"/> stay in sync; kept as a
    /// flat-string convenience for callers (and tests) that only need the plain expanded text.
    /// <paramref name="workbookDirectory"/> is the folder that contains the workbook file (with a
    /// trailing separator), substituted for &amp;Z / &amp;[Path]; pass an empty string when the
    /// workbook is unsaved, matching the WPF <c>PagePrintTextPlanner</c> path.
    /// </summary>
    internal static string ExpandHF(
        string raw,
        int pageNumber,
        int totalPages,
        string workbookName,
        string workbookDirectory,
        string sheetName,
        DateTime now) =>
        PagePrintTextPlanner.ExpandHeaderFooterText(
            raw, pageNumber, totalPages, workbookName, workbookDirectory, sheetName, now);

    private static (int PageNumber, int PageCount) ResolveHeaderFooterPagination(
        PortablePdfExportPlan exportPlan,
        PortablePdfExportPageRequest request,
        Sheet sheet)
    {
        var firstPageNumber = sheet.FirstPageNumber ?? 1;
        var intent = exportPlan.ExportPrintPlan.Intent;
        if (!intent.UseSheetPageNumbering &&
            intent.Scope is WorkbookExportPrintScope.VisibleWorkbook or WorkbookExportPrintScope.GroupedSheets)
        {
            // WPF applies the document offset to the sheet's configured starting number. The
            // total includes every page in the original job, including comment appendices.
            var (documentPageNumber, documentPageCount) =
                request.OriginalDocumentPagination ?? (request.ExportPageNumber, exportPlan.TotalPageCount);
            return (firstPageNumber + documentPageNumber - 1, documentPageCount);
        }

        if (request.OriginalSheetPagination is { } originalSheet)
            return (firstPageNumber + originalSheet.PageIndex, originalSheet.PageCount);

        var pageNumber = firstPageNumber + request.SheetPageNumber - 1;
        var sheetPageCount = 0;
        foreach (var candidate in exportPlan.PageRequests)
        {
            if (candidate.PrintRange.Start.Sheet != sheet.Id)
                continue;

            if (candidate.ExportPageNumber == request.ExportPageNumber)
                pageNumber = firstPageNumber + sheetPageCount;

            sheetPageCount++;
        }

        return (pageNumber, sheetPageCount == 0 ? exportPlan.TotalPageCount : sheetPageCount);
    }

    // -----------------------------------------------------------------------
    // Conditional-format data bar / icon set drawing — R96-render-cf-databar-iconset-1
    // -----------------------------------------------------------------------
    //
    // Reuses the exact portable geometry the Avalonia grid itself draws with
    // (ConditionalDataBarLayoutPlanner / ConditionalIconCellLayoutPlanner / ConditionalIconGlyphGeometry
    // / ConditionalIconGlyphResolver, all framework-free types in FreeX.App.Presentation), converting
    // their neutral primitives into PDF draw ops instead of reimplementing the layout math a second
    // time. Quarter wedges and partial stars use the shared geometry helpers.

    /// <summary>Draws one cell's data bar into its cell rect, or does nothing if it would be empty.</summary>
    private static void DrawConditionalDataBar(List<PdfDrawOp> ops, DataBarLayout dataBar, double x, double y, double w, double h, PdfColor background)
    {
        if (ConditionalDataBarLayoutPlanner.Plan(dataBar.StartFraction, dataBar.EndFraction) is not { } bar)
            return;

        var hInsetPt = bar.HorizontalInset * PixelToPointRatio;
        var vInsetPt = bar.VerticalInset * PixelToPointRatio;
        var innerWidth = Math.Max(0.0, w - (2 * hInsetPt));
        var innerHeight = Math.Max(0.0, h - (2 * vInsetPt));
        var barWidth = bar.FractionWidth * innerWidth;
        if (innerWidth <= 0 || innerHeight <= 0 || barWidth <= 0)
            return;

        var barX = x + hInsetPt + (bar.Start * innerWidth);
        var barY = y + vInsetPt;
        var fill = ToPdfColor(dataBar.FillColor);
        if (dataBar.Gradient)
        {
            // Composite the faded endpoint over the same cell fill painted beneath the bar.
            // A single linear gradient avoids visible seams between narrow rectangle strips.
            static byte Blend(byte foreground, byte behind) => (byte)((foreground * 90 + behind * 165 + 127) / 255);
            var faded = new PdfColor(Blend(fill.R, background.R), Blend(fill.G, background.G), Blend(fill.B, background.B));
            var reverse = dataBar.IsNegative ^ dataBar.IsRightToLeft;
            var gradient = new PdfLinearGradient(barX, barY, barX + barWidth, barY,
                [new PdfGradientStop(0, reverse ? fill : faded), new PdfGradientStop(1, reverse ? faded : fill)]);
            ops.Add(new PdfFillRectLinearGradient(barX, barY, barWidth, innerHeight, gradient, fill));
        }
        else
            ops.Add(new PdfFillRect(barX, barY, barWidth, innerHeight, fill));

        if (dataBar.Border)
            ops.Add(new PdfStrokeRect(barX, barY, barWidth, innerHeight,
                ToPdfColor(dataBar.BorderColor ?? dataBar.FillColor), 0.75 * PixelToPointRatio));
        if (dataBar.AxisFraction is > 0 and < 1)
        {
            var axisX = x + hInsetPt + dataBar.AxisFraction * innerWidth;
            ops.Add(new PdfLine(axisX, barY, axisX, barY + innerHeight,
                ToPdfColor(dataBar.AxisColor ?? new PresentationRgb(0, 0, 0)), PixelToPointRatio));
        }
    }

    /// <summary>
    /// Draws one cell's icon-set glyph into its cell rect, returning the point-space text gutter width
    /// the caller should reserve before the cell's own text (0 when the rule hides the value).
    /// </summary>
    private static double DrawConditionalIconSet(
        List<PdfDrawOp> ops, IconSetResult iconSet, double x, double y, double w, double h, bool isRightToLeft)
    {
        var layout = ConditionalIconCellLayoutPlanner.CalculateCellLayout(
            0, 0, w / PixelToPointRatio, h / PixelToPointRatio, iconSet.ShowValue, isRightToLeft);
        if (layout.IconSize <= 0)
            return 0.0;

        var iconSizePt = layout.IconSize * PixelToPointRatio;
        var iconLeftPt = x + (layout.IconLeft * PixelToPointRatio);
        // layout.IconTop is measured down from the cell's own top edge in pixel space; the cell's PDF
        // top edge (y-up) is y + h, so subtracting that pixel offset (converted to points) lands on
        // the glyph's PDF-space top edge.
        var iconTopPt = y + h - (layout.IconTop * PixelToPointRatio);

        var iconColor = ParseHexColor(ConditionalIconGlyphResolver.ResolveIconColor(iconSet.Style, iconSet.BucketIndex, iconSet.IconCount));
        var glyphKind = ConditionalIconGlyphResolver.ResolveGlyphKind(iconSet.Style);
        var isAlternateVariant = ConditionalIconGlyphResolver.IsAlternateGlyphVariant(iconSet.Style);
        var glyphOps = ConditionalIconGlyphGeometry.Build(
            glyphKind, iconSet.BucketIndex, iconSet.IconCount, 0, 0, iconSizePt, iconSizePt, isAlternateVariant);

        AddIconGlyphOps(ops, glyphOps, iconColor, iconLeftPt, iconTopPt);

        return iconSet.ShowValue ? ConditionalIconCellLayoutPlanner.GutterWidth * PixelToPointRatio : 0.0;
    }

    /// <summary>
    /// Converts one glyph's neutral <see cref="CfGlyphOp"/> primitives (local space: origin top-left,
    /// y grows downward, matching <see cref="LayoutPoint"/>'s convention) into PDF draw ops anchored at
    /// (<paramref name="originLeftPt"/>, <paramref name="originTopPt"/>) in PDF's bottom-left/y-up space.
    /// </summary>
    private static void AddIconGlyphOps(
        List<PdfDrawOp> ops, IReadOnlyList<CfGlyphOp> glyphOps, PdfColor iconColor, double originLeftPt, double originTopPt)
    {
        const double outlineWidth = 0.5;
        const double whiteThinWidth = 0.75;
        const double whiteMediumWidth = 0.9;
        var whiteColor = new PdfColor(255, 255, 255);

        PdfPathPoint ToPdfPoint(LayoutPoint p) => new(originLeftPt + p.X, originTopPt - p.Y);

        PdfColor? ResolveFill(CfGlyphFill fill) => fill switch
        {
            CfGlyphFill.Icon => iconColor,
            CfGlyphFill.White => whiteColor,
            _ => null,
        };

        (PdfColor? Color, double Width) ResolveStroke(CfGlyphStroke stroke) => stroke switch
        {
            CfGlyphStroke.Outline => (CfIconOutlineColor, outlineWidth),
            CfGlyphStroke.WhiteThin => (whiteColor, whiteThinWidth),
            CfGlyphStroke.WhiteMedium => (whiteColor, whiteMediumWidth),
            _ => (null, 0.0),
        };

        foreach (var op in glyphOps)
        {
            switch (op.Kind)
            {
                case CfGlyphPrimitiveKind.Ellipse:
                {
                    var fillColor = ResolveFill(op.Fill);
                    var (strokeColor, strokeWidth) = ResolveStroke(op.Stroke);
                    var boundsX = originLeftPt + op.Center.X - op.RadiusX;
                    var boundsY = originTopPt - op.Center.Y - op.RadiusY;
                    var width = op.RadiusX * 2;
                    var height = op.RadiusY * 2;
                    if (fillColor is { } fc)
                        ops.Add(new PdfFillEllipse(boundsX, boundsY, width, height, fc));
                    if (strokeColor is { } sc)
                        ops.Add(new PdfStrokeEllipse(boundsX, boundsY, width, height, sc, strokeWidth));
                    break;
                }
                case CfGlyphPrimitiveKind.Line:
                {
                    var (strokeColor, strokeWidth) = ResolveStroke(op.Stroke);
                    if (strokeColor is { } sc && op.Points.Count >= 2)
                    {
                        var a = ToPdfPoint(op.Points[0]);
                        var b = ToPdfPoint(op.Points[1]);
                        ops.Add(new PdfLine(a.X, a.Y, b.X, b.Y, sc, strokeWidth));
                    }
                    break;
                }
                case CfGlyphPrimitiveKind.Box:
                {
                    var fillColor = ResolveFill(op.Fill);
                    var (strokeColor, strokeWidth) = ResolveStroke(op.Stroke);
                    var boundsX = originLeftPt + op.Rect.Left;
                    var boundsY = originTopPt - op.Rect.Bottom;
                    if (fillColor is { } fc)
                        ops.Add(new PdfFillRect(boundsX, boundsY, op.Rect.Width, op.Rect.Height, fc));
                    if (strokeColor is { } sc)
                        ops.Add(new PdfStrokeRect(boundsX, boundsY, op.Rect.Width, op.Rect.Height, sc, strokeWidth));
                    break;
                }
                case CfGlyphPrimitiveKind.Polygon:
                case CfGlyphPrimitiveKind.Polyline:
                {
                    if (op.Points.Count < 2)
                        break;
                    var fillColor = op.Kind == CfGlyphPrimitiveKind.Polygon ? ResolveFill(op.Fill) : null;
                    var (strokeColor, strokeWidth) = ResolveStroke(op.Stroke);
                    AddPolyPath(ops, op.Points, fillColor, strokeColor, strokeWidth, closed: op.Kind == CfGlyphPrimitiveKind.Polygon, ToPdfPoint);
                    break;
                }
                case CfGlyphPrimitiveKind.Pie:
                    AddIconPiePath(ops, op, iconColor, ToPdfPoint);
                    break;
                case CfGlyphPrimitiveKind.StarFillFraction:
                {
                    var fill = ConditionalIconGlyphGeometry.ClipStarFill(op);
                    if (fill.Count >= 3)
                        AddPolyPath(ops, fill, iconColor, null, 0, closed: true, ToPdfPoint);
                    AddPolyPath(ops, op.Points, null, CfIconOutlineColor, outlineWidth, closed: true, ToPdfPoint);
                    break;
                }
            }
        }
    }

    private static void AddIconPiePath(
        List<PdfDrawOp> ops, CfGlyphOp op, PdfColor color, Func<LayoutPoint, PdfPathPoint> toPdfPoint)
    {
        if (op.Points.Count < 2 || op.RadiusX <= 0 || op.RadiusY <= 0)
            return;

        var start = Math.Atan2((op.Points[0].Y - op.Center.Y) / op.RadiusY,
            (op.Points[0].X - op.Center.X) / op.RadiusX);
        var end = Math.Atan2((op.Points[1].Y - op.Center.Y) / op.RadiusY,
            (op.Points[1].X - op.Center.X) / op.RadiusX);
        var sweep = (end - start + 2 * Math.PI) % (2 * Math.PI);
        if (sweep < 1e-10 || 2 * Math.PI - sweep < 1e-10)
            sweep = op.LargeArc ? 2 * Math.PI : 0;
        if (sweep == 0)
            return;

        LayoutPoint Point(double angle) => new(
            op.Center.X + op.RadiusX * Math.Cos(angle),
            op.Center.Y + op.RadiusY * Math.Sin(angle));
        LayoutPoint Control(double angle, double factor)
        {
            var point = Point(angle);
            return new(point.X - factor * op.RadiusX * Math.Sin(angle),
                point.Y + factor * op.RadiusY * Math.Cos(angle));
        }

        // Cubic arcs remain smooth at high PDF zoom and on printed pages.
        var count = (int)Math.Ceiling(sweep / (Math.PI / 2));
        var step = sweep / count;
        var factor = 4d / 3 * Math.Tan(step / 4);
        var segments = new List<PdfPathSegment> { PdfPathSegment.LineTo(toPdfPoint(Point(start))) };
        for (var index = 0; index < count; index++)
        {
            var a = start + index * step;
            var b = a + step;
            segments.Add(PdfPathSegment.BezierTo(toPdfPoint(Control(a, factor)),
                toPdfPoint(Control(b, -factor)), toPdfPoint(Point(b))));
        }
        ops.Add(new PdfPath([new PdfPathContour(toPdfPoint(op.Center), segments, true)], color, null, 0));
    }

    private static void AddPolyPath(
        List<PdfDrawOp> ops,
        IReadOnlyList<LayoutPoint> points,
        PdfColor? fillColor,
        PdfColor? strokeColor,
        double strokeWidth,
        bool closed,
        Func<LayoutPoint, PdfPathPoint> toPdfPoint)
    {
        if (points.Count < 2)
            return;

        var start = toPdfPoint(points[0]);
        var segments = new List<PdfPathSegment>(points.Count - 1);
        for (var i = 1; i < points.Count; i++)
            segments.Add(PdfPathSegment.LineTo(toPdfPoint(points[i])));

        var contour = new PdfPathContour(start, segments, closed);
        ops.Add(new PdfPath([contour], fillColor, strokeColor, strokeColor is null ? 0.0 : strokeWidth));
    }

    private static PdfColor ParseHexColor(string hex)
    {
        var span = hex.AsSpan();
        if (span.Length > 0 && span[0] == '#')
            span = span[1..];

        if (span.Length < 6 ||
            !byte.TryParse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r) ||
            !byte.TryParse(span.Slice(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g) ||
            !byte.TryParse(span.Slice(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            return CfIconOutlineColor;
        }

        return new PdfColor(r, g, b);
    }

    // -----------------------------------------------------------------------
    // Sparkline drawing — R96-render-sparkline-pdf-1
    // -----------------------------------------------------------------------
    //
    // Reuses the portable sparkline geometry, axis-scale, axis-line, and column-color planners shared
    // with the Avalonia print-preview instructions and interactive grid.

    private static readonly IReadOnlyDictionary<Guid, IReadOnlyList<double>> EmptySparklineValues =
        new Dictionary<Guid, IReadOnlyList<double>>();

    private static Dictionary<(uint Row, uint Col), SparklineModel> BuildSparklinesByCell(Sheet sheet)
    {
        var lookup = new Dictionary<(uint, uint), SparklineModel>();
        foreach (var sparkline in sheet.Sparklines)
            lookup[(sparkline.Location.Row, sparkline.Location.Col)] = sparkline;
        return lookup;
    }

    /// <summary>
    /// Draws one sparkline's line/column/win-loss body into its cell rect, using the same 3px inset
    /// the interactive grid and WPF print path use.
    /// </summary>
    private static void DrawSparklineIntoCell(
        List<PdfDrawOp> ops,
        SparklineModel sparkline,
        IReadOnlyList<double> values,
        IReadOnlyList<double>? dateAxisPositions,
        double x,
        double y,
        double w,
        double h,
        SparklineAxisScalePlan axisScalePlan,
        bool blackAndWhite)
    {
        PdfColor PrintColor(CellColor color) => blackAndWhite ? PdfColor.Black : ToPdfColor(color);

        var insetPt = 3.0 * PixelToPointRatio;
        var innerWidth = Math.Max(1.0, w - (2 * insetPt));
        var innerHeight = Math.Max(1.0, h - (2 * insetPt));
        var originLeftPt = x + insetPt;
        var originTopPt = y + h - insetPt;

        var rect = new LayoutRect(0, 0, innerWidth, innerHeight);
        var axisScale = axisScalePlan.Resolve(sparkline);
        var seriesColor = PrintColor(sparkline.SeriesColor ?? SparklineDefaultSeriesCellColor);
        var sparklineOps = new List<PdfDrawOp>();

        if (sparkline.ShowAxis && SparklineAxisLinePlanner.ResolveY(
                sparkline.Kind, values, rect, axisScale.Minimum, axisScale.Maximum) is { } axisY)
        {
            var axisColor = sparkline.AxisColor is { } authoredAxisColor
                ? PrintColor(authoredAxisColor)
                : PrintColor(SparklineDefaultAxisCellColor);
            var pdfAxisY = originTopPt - axisY;
            sparklineOps.Add(new PdfLine(
                originLeftPt,
                pdfAxisY,
                originLeftPt + innerWidth,
                pdfAxisY,
                axisColor,
                0.75 * PixelToPointRatio));
        }

        if (sparkline.Kind == SparklineKind.Line)
        {
            var layout = SparklineLayoutEngine.CalculateLineLayout(
                sparkline,
                values,
                rect,
                axisScale.Minimum,
                axisScale.Maximum,
                dateAxisPositions);

            foreach (var segment in layout.Segments)
            {
                sparklineOps.Add(new PdfLine(
                    originLeftPt + segment.Start.X, originTopPt - segment.Start.Y,
                    originLeftPt + segment.End.X, originTopPt - segment.End.Y,
                    seriesColor, sparkline.LineWeight ?? 0.75));
            }

            if (layout.SinglePoint is { } single)
            {
                var dotRadius = 1.5 * PixelToPointRatio;
                sparklineOps.Add(new PdfFillEllipse(
                    originLeftPt + single.X - dotRadius, originTopPt - single.Y - dotRadius,
                    dotRadius * 2, dotRadius * 2, seriesColor));
            }

            var points = SparklineLayoutEngine.GetLinePoints(
                sparkline, values, rect, axisScale.Minimum, axisScale.Maximum, dateAxisPositions);
            var markerColors = SparklineLineMarkerColorPlanner.Resolve(sparkline, values);
            foreach (var (index, point) in points)
            {
                if (markerColors[index] is not { } marker)
                    continue;

                var radius = 2 * PixelToPointRatio;
                var pdfY = originTopPt - point.Y;
                sparklineOps.Add(new PdfFillEllipse(
                    originLeftPt + point.X - radius,
                    pdfY - radius,
                    radius * 2,
                    radius * 2,
                    PrintColor(marker)));
            }
        }
        else
        {
            var layout = SparklineLayoutEngine.CalculateColumnLayout(
                sparkline,
                values,
                rect,
                axisScale.MaximumAbsolute,
                dateAxisPositions,
                axisScale.Minimum,
                axisScale.Maximum);
            var colors = SparklineColumnColorPlanner.ResolveBarColors(
                sparkline,
                values,
                sparkline.SeriesColor ?? SparklineDefaultSeriesCellColor,
                sparkline.NegativeColor ?? SparklineDefaultNegativeCellColor,
                sparkline.HighPointColor ?? SparklineDefaultHighCellColor,
                sparkline.LowPointColor ?? SparklineDefaultLowCellColor,
                sparkline.FirstPointColor ?? SparklineDefaultFirstCellColor,
                sparkline.LastPointColor ?? SparklineDefaultLastCellColor);

            for (var index = 0; index < Math.Min(layout.Bars.Count, colors.Count); index++)
            {
                var bar = layout.Bars[index];
                if (bar.Rect.Width <= 0 || bar.Rect.Height <= 0)
                    continue;

                sparklineOps.Add(new PdfFillRect(
                    originLeftPt + bar.Rect.Left, originTopPt - bar.Rect.Bottom,
                    bar.Rect.Width, bar.Rect.Height, PrintColor(colors[index])));
            }
        }

        ops.Add(new PdfClipGroup(x, y, w, h, sparklineOps));
    }

    // -----------------------------------------------------------------------
    // Cell borders (R127-services-pdf-cell-borders-1)
    // -----------------------------------------------------------------------

    /// <summary>
    /// Draws a cell's four explicit Format Cells > Border edges (diagonal borders are a screen-only
    /// concept not yet modeled by the print-preview <c>PageCellBorders</c> this mirrors, so they are
    /// intentionally out of scope here too). <paramref name="x"/>/<paramref name="y"/> is the cell's
    /// bottom-left corner in PDF y-up space, matching every other per-cell draw call in this loop.
    /// </summary>
    private static void DrawMergedCellBorders(List<PdfDrawOp> ops, CellStyle style,
        ConditionalFormatStylePlan? cfStyle, GridRange merge, uint row, uint column, bool rightToLeft,
        double x, double y, double w, double h, bool blackAndWhite, WorkbookTheme theme)
    {
        var top = y + h;
        if (row == merge.Start.Row)
            DrawBorderEdge(ops, ResolveConditionalBorder(style.BorderTop, cfStyle?.BorderTop), x, top, x + w, top, blackAndWhite, theme);
        if (row == merge.End.Row)
            DrawBorderEdge(ops, ResolveConditionalBorder(style.BorderBottom, cfStyle?.BorderBottom), x, y, x + w, y, blackAndWhite, theme);
        if (column == (rightToLeft ? merge.End.Col : merge.Start.Col))
            DrawBorderEdge(ops, ResolveConditionalBorder(style.BorderLeft, cfStyle?.BorderLeft), x, y, x, top, blackAndWhite, theme);
        if (column == (rightToLeft ? merge.Start.Col : merge.End.Col))
            DrawBorderEdge(ops, ResolveConditionalBorder(style.BorderRight, cfStyle?.BorderRight), x + w, y, x + w, top, blackAndWhite, theme);
    }

    private static void DrawCellBorders(
        List<PdfDrawOp> ops,
        CellStyle style,
        ConditionalFormatStylePlan? cfStyle,
        double x, double y, double w, double h, bool blackAndWhite, WorkbookTheme theme,
        bool includeDiagonals = true)
    {
        var top = y + h;
        var bottom = y;
        var left = x;
        var right = x + w;

        DrawBorderEdge(ops, ResolveConditionalBorder(style.BorderTop, cfStyle?.BorderTop), left, top, right, top, blackAndWhite, theme);
        DrawBorderEdge(ops, ResolveConditionalBorder(style.BorderBottom, cfStyle?.BorderBottom), left, bottom, right, bottom, blackAndWhite, theme);
        DrawBorderEdge(ops, ResolveConditionalBorder(style.BorderLeft, cfStyle?.BorderLeft), left, bottom, left, top, blackAndWhite, theme);
        DrawBorderEdge(ops, ResolveConditionalBorder(style.BorderRight, cfStyle?.BorderRight), right, bottom, right, top, blackAndWhite, theme);
        if (includeDiagonals)
            DrawCellDiagonals(ops, style, x, y, w, h, blackAndWhite, theme);
    }

    private static void DrawCellDiagonals(List<PdfDrawOp> ops, CellStyle style,
        double x, double y, double w, double h, bool blackAndWhite, WorkbookTheme theme)
    {
        DrawBorderEdge(ops, style.BorderDiagonalDown, x, y + h, x + w, y, blackAndWhite, theme);
        DrawBorderEdge(ops, style.BorderDiagonalUp, x, y, x + w, y + h, blackAndWhite, theme);
    }

    /// <summary>
    /// freex-conditional-format-F1: a matched CF rule's border on this edge overrides the raw style's
    /// border, matching <c>ViewportConditionalFormatEvaluator.MergeStyles</c>'s "dxf borders: apply
    /// each edge from the CF when the CF dxf has a visible border on that edge" rule for the on-screen
    /// grid. <paramref name="conditionalBorder"/> is only ever non-null-and-visible here --
    /// <c>ConditionalFormatRenderEvaluator.ExtractStyle/StackStyle</c> already resolve "no border on
    /// this edge" down to <see cref="BorderStyle.None"/>/left untouched -- so a plain <c>??</c>-style
    /// fallback would be wrong whenever the CF struct carries a present-but-None edge.
    /// </summary>
    private static CellBorder ResolveConditionalBorder(CellBorder rawBorder, CellBorder? conditionalBorder) =>
        conditionalBorder is { Style: not BorderStyle.None } cfBorder ? cfBorder : rawBorder;

    /// <summary>Draws a cell border using the same dash patterns as the worksheet renderer.</summary>
    private static void DrawBorderEdge(
        List<PdfDrawOp> ops, CellBorder border, double x1, double y1, double x2, double y2, bool blackAndWhite,
        WorkbookTheme theme)
    {
        if (border.Style == BorderStyle.None)
            return;

        var thickness = BorderStyleThicknessPt(border.Style);
        var color = blackAndWhite ? PdfColor.Black : ToPdfColor(border.ResolveColor(theme));
        if (border.Style == BorderStyle.Double)
        {
            DrawDoubleBorderLines(ops, color, thickness, x1, y1, x2, y2);
            return;
        }

        var dash = CellBorderVisualPlanner.Plan(border.Style).DashArray;
        if (dash is not null)
        {
            var contour = new PdfPathContour(new(x1, y1), [PdfPathSegment.LineTo(new(x2, y2))], false);
            ops.Add(new PdfPath([contour], null, color, thickness,
                new PdfDashPattern(dash.Select(length => length * thickness).ToArray())));
        }
        else
            ops.Add(new PdfLine(x1, y1, x2, y2, color, thickness));
    }

    /// <summary>Matches <c>PrintRenderer.GridCells.cs</c>'s <c>DrawPrintedBorderEdge</c> thickness table (points).</summary>
    private static double BorderStyleThicknessPt(BorderStyle style) =>
        style switch
        {
            BorderStyle.Hair => 0.25,
            BorderStyle.Thin => 0.5,
            BorderStyle.Medium or BorderStyle.MediumDashed or BorderStyle.MediumDashDot
                or BorderStyle.MediumDashDotDot or BorderStyle.SlantDashDot => 1.5,
            BorderStyle.Thick => 2.5,
            _ => 0.5,
        };

    /// <summary>
    /// Draws a Double border as two parallel lines offset perpendicular to the edge by a fixed 1pt
    /// gap, matching <c>PrintRenderer.GridCells.cs</c>'s <c>DrawPrintedDoubleBorderLines</c>.
    /// </summary>
    private static void DrawDoubleBorderLines(
        List<PdfDrawOp> ops, PdfColor color, double thickness, double x1, double y1, double x2, double y2)
    {
        const double gap = 1.0;

        var dx = x2 - x1;
        var dy = y2 - y1;
        var length = Math.Sqrt((dx * dx) + (dy * dy));
        if (length < 1e-6)
        {
            ops.Add(new PdfLine(x1, y1, x2, y2, color, thickness));
            return;
        }

        var offsetX = -dy / length * (gap / 2.0);
        var offsetY = dx / length * (gap / 2.0);

        ops.Add(new PdfLine(x1 + offsetX, y1 + offsetY, x2 + offsetX, y2 + offsetY, color, thickness));
        ops.Add(new PdfLine(x1 - offsetX, y1 - offsetY, x2 - offsetX, y2 - offsetY, color, thickness));
    }

    // -----------------------------------------------------------------------
    // Shared helpers
    // -----------------------------------------------------------------------

    private static PdfColor? ToPdfColor(CellColor? color) =>
        color is { } c ? new PdfColor(c.R, c.G, c.B) : null;

    private static PdfColor ToPdfColor(CellColor color) =>
        new(color.R, color.G, color.B);

    private static PdfColor ToPdfColor(PresentationRgb color) =>
        new(color.R, color.G, color.B);

    private static int FindRowIndex(IReadOnlyList<PortablePdfPageRow> rows, uint row)
    {
        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index].Row == row)
                return index;
        }

        return -1;
    }

    private static int FindColumnIndex(IReadOnlyList<PortablePdfPageColumn> columns, uint column)
    {
        for (var index = 0; index < columns.Count; index++)
        {
            if (columns[index].Column == column)
                return index;
        }

        return -1;
    }

    private static double ResolveColumnWidth(
        double availableWidth,
        int columnCount,
        PortablePdfDocumentOptions options)
    {
        var equalWidth = availableWidth / columnCount;
        var bounded = Math.Clamp(equalWidth, options.MinimumColumnWidthPoints, options.MaximumColumnWidthPoints);
        return bounded * columnCount > availableWidth
            ? equalWidth
            : bounded;
    }

    private sealed class PortablePdfTextMeasurer : ITextMeasurer
    {
        public static readonly PortablePdfTextMeasurer Instance = new();

        public TextSize Measure(string? text, string? fontFamily, double fontSize, bool bold, bool italic)
        {
            if (string.IsNullOrEmpty(text))
                return TextSize.Empty;

            var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n');
            var widthFactor = bold ? 0.58 : 0.54;
            var maxWidth = lines.Max(line => line.Length * fontSize * widthFactor);
            return new TextSize(maxWidth, lines.Length * fontSize * 1.2);
        }
    }
}
