using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Services;

/// <summary>
/// Converts a sheet's OOXML page-setup fields into PDF-native geometry (points at 72 dpi) and into the
/// <see cref="PortablePdfDocumentOptions"/> the PDF content builder consumes. Also derives the
/// <see cref="WorkbookExportPrintPageCapacity"/> (rows/columns per page) from the same page setup so
/// <see cref="WorkbookExportPrintPlanner"/> can paginate correctly for each sheet.
///
/// <para>
/// All dimension math converts inches → PDF points (1 inch = 72 pt). Paper dimensions come from
/// <see cref="WorksheetPageLayout.GetPageSizeInches"/>, which already handles the landscape swap.
/// Margin math is inset-from-paper: the content body rect is further reduced by header/footer band
/// reservations (<see cref="Sheet.HeaderMargin"/> / <see cref="Sheet.FooterMargin"/>).
/// </para>
///
/// <para>
/// Row/column pagination capacity mirrors the shared <c>PagePaginationPlanner</c> math at 96 dpi so
/// the row-page / column-page counts computed here match what the print-preview planner would produce.
/// The per-sheet capacity is fed into <see cref="WorkbookExportPrintPlanner"/> so each sheet breaks
/// correctly rather than using the hardcoded 28 × 8 fallback.
/// </para>
/// </summary>
public static class SheetPdfPageSetupResolver
{
    /// <summary>Points per inch in PDF user space.</summary>
    public const double PdfPointsPerInch = 72.0;

    /// <summary>
    /// Fallback row height in pixels used when a row has no recorded height (matches
    /// <c>PagePaginationPlanner.NominalRowHeight</c>).
    /// </summary>
    private const double NominalRowHeightPx = 20.0;

    // -----------------------------------------------------------------------
    // Public API
    // -----------------------------------------------------------------------

    /// <summary>
    /// Returns per-page PDF dimensions (points) and margin/header-footer geometry for a sheet,
    /// driven by its page setup (paper size, orientation, margins, header/footer margins).
    /// The returned <see cref="PortablePdfDocumentOptions"/> uses <c>null</c> for
    /// <see cref="PortablePdfDocumentOptions.HeaderHeightPoints"/> / row/column width constraints;
    /// those fields retain their defaults so callers that do not need them are unaffected.
    /// </summary>
    public static PortablePdfDocumentOptions ResolveOptions(Sheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        var (pageWidthPt, pageHeightPt, marginLeftPt, marginRightPt, marginTopPt, marginBottomPt,
             headerBandPt, footerBandPt) = ComputePdfGeometry(sheet);

        _ = headerBandPt;  // acknowledged; header/footer band placement is handled by builder
        _ = footerBandPt;

        // The "margin" stored in PortablePdfDocumentOptions is used as a uniform inset for all
        // four sides in the old builder. We derive the true per-side values here; the new
        // page-setup-aware builder uses the individual values directly. For compat we pass the
        // smallest of the four margins so the fallback builder doesn't over-inset.
        var uniformMarginPt = Math.Min(Math.Min(marginLeftPt, marginRightPt),
                                        Math.Min(marginTopPt, marginBottomPt));

        // The header height is the top margin minus the top body margin, i.e. the gap from the
        // header text to the grid. For the PDF options struct we compute the combined top+header
        // reservation so the grid starts at the right Y.
        var headerHeightPt = marginTopPt - Math.Max(0, sheet.HeaderMargin * PdfPointsPerInch);
        var effectiveHeaderHeight = Math.Max(0, headerHeightPt);

        return new PortablePdfDocumentOptions(
            PageWidthPoints: pageWidthPt,
            PageHeightPoints: pageHeightPt,
            MarginPoints: uniformMarginPt,
            HeaderHeightPoints: effectiveHeaderHeight);
    }

    /// <summary>
    /// Derives the row/column page capacity for a sheet from its page setup: the item count of the
    /// fullest page of the Excel-calibrated pagination (<see cref="ResolvePagination"/>).
    /// </summary>
    public static WorkbookExportPrintPageCapacity ResolveCapacity(Sheet sheet, GridRange printRange)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        var (_, rowBreaks, columnBreaks, _) = ResolvePaginationWithZoom(sheet, printRange);
        var rowPlans = PrintLayoutPlanner.BuildRowPlans(
            printRange,
            sheet.PrintTitleRows,
            PageAxisPaginationRules.UnboundedAxisCapacity(printRange.Start.Row, printRange.End.Row),
            rowBreaks,
            sheet.IsRowEffectivelyHidden);
        var columnPlans = PrintLayoutPlanner.BuildColumnPlans(
            printRange,
            sheet.PrintTitleColumns,
            PageAxisPaginationRules.UnboundedAxisCapacity(printRange.Start.Col, printRange.End.Col),
            columnBreaks,
            sheet.IsColEffectivelyHidden);

        return new WorkbookExportPrintPageCapacity(
            (uint)Math.Max(1, rowPlans.Select(plan => plan.TitleRows.Count + plan.BodyRows.Count).DefaultIfEmpty(1).Max()),
            (uint)Math.Max(1, columnPlans.Select(plan => plan.TitleColumns.Count + plan.BodyColumns.Count).DefaultIfEmpty(1).Max()));
    }

    /// <summary>
    /// Page-break positions for export, computed by the shared Excel-calibrated paginator
    /// (<see cref="ExcelPrintPaginator"/>), the same rule the print and preview paths use. The returned
    /// capacity is deliberately unbounded (large enough that <see cref="PrintLayoutPlanner"/>'s own
    /// count-based slicing never forces a break of its own) so the returned breaks -- which already
    /// include the sheet's manual page breaks -- are the only thing that decides where pages split.
    /// </summary>
    public static (WorkbookExportPrintPageCapacity Capacity, IReadOnlyCollection<uint> RowBreaks, IReadOnlyCollection<uint> ColumnBreaks)
        ResolvePagination(Sheet sheet, GridRange printRange)
    {
        var (capacity, rowBreaks, columnBreaks, _) = ResolvePaginationWithZoom(sheet, printRange);
        return (capacity, rowBreaks, columnBreaks);
    }

    /// <summary>
    /// <see cref="ResolvePagination"/> plus the zoom percentage the breaks were computed at, so the
    /// export renderer can draw the pages at the scale the pagination assumed.
    /// </summary>
    public static (WorkbookExportPrintPageCapacity Capacity, IReadOnlyCollection<uint> RowBreaks, IReadOnlyCollection<uint> ColumnBreaks, int ZoomPercent)
        ResolvePaginationWithZoom(Sheet sheet, GridRange printRange)
    {
        ArgumentNullException.ThrowIfNull(sheet);

        var pageSize = WorksheetPageLayout.GetPageSizeInches(sheet.PaperSize, sheet.PageOrientation);
        var margins = sheet.PageMargins;
        var pagination = ExcelPrintPaginator.Paginate(
            printRange,
            sheet.ScaleToFit,
            sheet.PrintTitleRows,
            sheet.PrintTitleColumns,
            Math.Max(0.01, pageSize.Width - margins.Left - margins.Right),
            Math.Max(0.01, pageSize.Height - margins.Top - margins.Bottom),
            row => ResolveRowHeightPixels(sheet, row),
            col => ResolveColumnWidthPixels(sheet, col),
            sheet.RowPageBreaks,
            sheet.ColumnPageBreaks,
            sheet.IsRowEffectivelyHidden,
            sheet.IsColEffectivelyHidden);

        var unboundedCapacity = new WorkbookExportPrintPageCapacity(
            PageAxisPaginationRules.UnboundedAxisCapacity(printRange.Start.Row, printRange.End.Row),
            PageAxisPaginationRules.UnboundedAxisCapacity(printRange.Start.Col, printRange.End.Col));

        return (unboundedCapacity, pagination.RowBreaks, pagination.ColumnBreaks, pagination.ZoomPercent);
    }

    /// <summary>
    /// Returns the effective PDF page size (width, height) in points for a sheet, honoring the
    /// paper-size code and orientation.
    /// </summary>
    public static (double WidthPoints, double HeightPoints) ResolvePageSizePoints(Sheet sheet)
    {
        ArgumentNullException.ThrowIfNull(sheet);
        var size = WorksheetPageLayout.GetPageSizeInches(sheet.PaperSize, sheet.PageOrientation);
        return (size.Width * PdfPointsPerInch, size.Height * PdfPointsPerInch);
    }

    // -----------------------------------------------------------------------
    // Internal geometry helpers
    // -----------------------------------------------------------------------

    /// <summary>
    /// Computes all PDF-points geometry for a sheet's page setup in one pass.
    /// Returns (pageW, pageH, marginL, marginR, marginT, marginB, headerBand, footerBand).
    /// headerBand and footerBand are the additional space reserved inside the margins for the
    /// header and footer text bands (= margin − header/footer margin edge).
    /// </summary>
    internal static (
        double PageWidthPt,
        double PageHeightPt,
        double MarginLeftPt,
        double MarginRightPt,
        double MarginTopPt,
        double MarginBottomPt,
        double HeaderBandPt,
        double FooterBandPt) ComputePdfGeometry(Sheet sheet)
    {
        var size = WorksheetPageLayout.GetPageSizeInches(sheet.PaperSize, sheet.PageOrientation);
        var pageW = size.Width  * PdfPointsPerInch;
        var pageH = size.Height * PdfPointsPerInch;
        var margins = sheet.PageMargins;
        var mL = margins.Left   * PdfPointsPerInch;
        var mR = margins.Right  * PdfPointsPerInch;
        var mT = margins.Top    * PdfPointsPerInch;
        var mB = margins.Bottom * PdfPointsPerInch;

        // The header band is the distance from the top of the page to the start of the cell grid.
        // Excel defines HeaderMargin as the distance from the top edge of the paper to the header
        // text; the cell grid starts at the Top margin. So the header band height (above the grid)
        // is max(0, TopMargin - HeaderMargin).
        var headerEdgePt = sheet.HeaderMargin * PdfPointsPerInch;
        var footerEdgePt = sheet.FooterMargin * PdfPointsPerInch;
        var headerBand   = Math.Max(0.0, headerEdgePt);          // reservation for header text area
        var footerBand   = Math.Max(0.0, footerEdgePt);          // reservation for footer text area

        return (pageW, pageH, mL, mR, mT, mB, headerBand, footerBand);
    }

    /// <summary>Resolves a single row's real height in pixels, as the shared planner does.</summary>
    private static double ResolveRowHeightPixels(Sheet sheet, uint row)
    {
        var fallback = sheet.DefaultRowHeight > 0 ? sheet.DefaultRowHeight : NominalRowHeightPx;
        return sheet.RowHeights.TryGetValue(row, out var h) && h > 0 ? h : fallback;
    }

    /// <summary>Resolves a single column's real width in pixels, as the shared planner does.</summary>
    private static double ResolveColumnWidthPixels(Sheet sheet, uint col)
    {
        var fallbackChars = sheet.DefaultColumnWidth > 0 ? sheet.DefaultColumnWidth : 8.43;
        var chars = sheet.ColumnWidths.TryGetValue(col, out var w) && w > 0 ? w : fallbackChars;
        return ColumnWidthPixelMapper.ColumnWidthToPixels(chars);
    }

    // CountRepeatItems / CountBodyItems / IsWithinRepeatRange used to be maintained here as private
    // near-duplicates of PagePaginationPlanner's helpers of the same shape. R102 consolidated both
    // into PageGeometryRules.CountRepeatItems / PageGeometryRules.CountBodyItems /
    // PageGeometryRules.IsWithinRepeatRange (src/FreeX.App.Presentation/PageLayout/PageGeometryRules.cs)
    // after the hidden-row/column counting bug was found to have drifted between the two copies --
    // this file's copy was fixed alongside PagePaginationPlanner's, then both were merged into one
    // shared, tested implementation so the PDF-export and desktop-print pagination paths can no
    // longer independently regress on this rule.
}
