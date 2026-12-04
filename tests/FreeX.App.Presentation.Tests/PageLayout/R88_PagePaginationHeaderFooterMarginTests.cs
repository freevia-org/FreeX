using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Calc;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

/// <summary>
/// R88-services-page-setup-margins-5-1 (revised against real Excel): the header/footer margin is the
/// distance from the page edge to the header/footer band. Excel's pagination (HPageBreaks and the
/// ExportAsFixedFormat page count) never reacts to it: not with Excel's defaults (0.3in under a 0.75in
/// top/bottom margin), and not when it exceeds the top/bottom margin (the header then overlaps the
/// body instead of pushing it down).
/// </summary>
public sealed class R88_PagePaginationHeaderFooterMarginTests
{
    private static readonly Dictionary<uint, double> EmptyDict = new();

    private static GridRange Range(uint startRow, uint startCol, uint endRow, uint endCol)
    {
        var sheetId = SheetId.New();
        return new GridRange(
            new CellAddress(sheetId, startRow, startCol),
            new CellAddress(sheetId, endRow, endCol));
    }

    /// <summary>
    /// Letter/Portrait with Excel's Normal margins (Top=Bottom=0.75in), 20 px (15 pt) rows and the
    /// default header/footer margins (0.3in each): Excel breaks at row 44, i.e. 43 rows per page
    /// (rows are laid out ~5% taller than their nominal height, so the geometric 45 does not fit).
    /// </summary>
    [Fact]
    public void CalculatePageCapacity_LetterNormalMarginsWithDefaultHeaderFooter_MatchesExcelRowsPerPage()
    {
        var range = Range(1, 1, 500, 5);
        var margins = WorksheetPageMargins.Normal; // Top = Bottom = 0.75in
        var noScale = WorksheetScaleToFit.Default;

        var capacity = PagePaginationPlanner.CalculatePageCapacity(
            range,
            noScale,
            printTitleRows: null,
            printTitleColumns: null,
            WorksheetPaperSize.Letter,
            WorksheetPageOrientation.Portrait,
            margins,
            rowHeights: EmptyDict,
            defaultRowHeight: 20.0,
            columnWidths: EmptyDict,
            defaultColumnWidth: 8.43,
            headerMarginInches: 0.3,
            footerMarginInches: 0.3);

        capacity.RowsPerPage.Should().Be(43,
            because: "measured in Excel: 15 pt rows on Letter with Normal margins break at row 44");
    }

    /// <summary>
    /// Measured in Excel: even a header/footer margin far larger than the top/bottom margin (3in against
    /// 0.5in, with header and footer text) leaves the page capacity untouched.
    /// </summary>
    [Fact]
    public void CalculatePageCapacity_OversizedHeaderFooterMargin_DoesNotChangeRowsPerPage()
    {
        var range = Range(1, 1, 500, 5);
        var margins = WorksheetPageMargins.Normal; // Top = Bottom = 0.75in
        var noScale = WorksheetScaleToFit.Default;

        var baseline = PagePaginationPlanner.CalculatePageCapacity(
            range,
            noScale,
            printTitleRows: null,
            printTitleColumns: null,
            WorksheetPaperSize.Letter,
            WorksheetPageOrientation.Portrait,
            margins,
            rowHeights: EmptyDict,
            defaultRowHeight: 20.0,
            columnWidths: EmptyDict,
            defaultColumnWidth: 8.43,
            headerMarginInches: 0.0,
            footerMarginInches: 0.0);

        var withOversizedHeaderFooter = PagePaginationPlanner.CalculatePageCapacity(
            range,
            noScale,
            printTitleRows: null,
            printTitleColumns: null,
            WorksheetPaperSize.Letter,
            WorksheetPageOrientation.Portrait,
            margins,
            rowHeights: EmptyDict,
            defaultRowHeight: 20.0,
            columnWidths: EmptyDict,
            defaultColumnWidth: 8.43,
            headerMarginInches: 1.0,
            footerMarginInches: 1.0);

        withOversizedHeaderFooter.RowsPerPage.Should().Be(baseline.RowsPerPage,
            because: "Excel lets an oversized header overlap the body; it never changes the pagination");
    }
}
