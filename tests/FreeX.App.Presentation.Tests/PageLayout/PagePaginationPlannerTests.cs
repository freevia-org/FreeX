using FluentAssertions;
using FreeX.App.Presentation.PageLayout;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.PageLayout;

public sealed class PagePaginationPlannerTests
{
    private static GridRange Range(uint startRow, uint startCol, uint endRow, uint endCol)
    {
        var sheetId = SheetId.New();
        return new GridRange(
            new CellAddress(sheetId, startRow, startCol),
            new CellAddress(sheetId, endRow, endCol));
    }

    [Fact]
    public void CalculatePageCapacity_DerivesRowsAndColumnsFromPrintableArea()
    {
        // A4 portrait, narrow (Excel: 0.25" left/right, 0.75" top/bottom) margins with 20 px rows and
        // 40 px columns. Measured in real Excel (HPageBreaks / VPageBreaks of a 100 x 100 range with
        // 15 pt rows and 30 pt columns): the first row break is at row 47 and the first column break
        // at column 19, i.e. 46 rows and 18 columns per page -- Excel lays rows out about 5% taller
        // than their nominal height, so an exact fit (48 rows) would over-fill the page.
        var capacity = PagePaginationPlanner.CalculatePageCapacity(
            Range(1, 1, 100, 100),
            WorksheetScaleToFit.Default,
            printTitleRows: null,
            printTitleColumns: null,
            WorksheetPaperSize.A4,
            WorksheetPageOrientation.Portrait,
            WorksheetPageMargins.Narrow);

        capacity.RowsPerPage.Should().Be(46);
        capacity.ColumnsPerPage.Should().Be(18);
    }

    [Fact]
    public void CalculatePageCapacity_OrientationSwapsPaperDimensions()
    {
        var portrait = PagePaginationPlanner.CalculatePageCapacity(
            Range(1, 1, 100, 100),
            WorksheetScaleToFit.Default,
            null,
            null,
            WorksheetPaperSize.Letter,
            WorksheetPageOrientation.Portrait,
            WorksheetPageMargins.Normal);
        var landscape = PagePaginationPlanner.CalculatePageCapacity(
            Range(1, 1, 100, 100),
            WorksheetScaleToFit.Default,
            null,
            null,
            WorksheetPaperSize.Letter,
            WorksheetPageOrientation.Landscape,
            WorksheetPageMargins.Normal);

        // Landscape is wider and shorter -> more columns, fewer rows than portrait.
        landscape.ColumnsPerPage.Should().BeGreaterThan(portrait.ColumnsPerPage);
        landscape.RowsPerPage.Should().BeLessThan(portrait.RowsPerPage);
    }

    [Fact]
    public void CalculatePageCapacity_HalfScaleDoublesCapacity()
    {
        var capacity = PagePaginationPlanner.CalculatePageCapacity(
            Range(1, 1, 100, 100),
            new WorksheetScaleToFit(ScalePercent: 50, FitToPagesWide: null, FitToPagesTall: null),
            null,
            null,
            WorksheetPaperSize.A4,
            WorksheetPageOrientation.Portrait,
            WorksheetPageMargins.Narrow);

        // Excel at 50%: 100 x 100 range breaks at row 93 and column 37, i.e. 92 rows / 36 columns per
        // page (each item is rounded to whole layout units after scaling, so rows are not an exact
        // doubling of the 46 at 100%).
        capacity.ColumnsPerPage.Should().Be(36);
        capacity.RowsPerPage.Should().Be(92);
    }

    [Fact]
    public void Paginate_SplitsRangeAcrossMultiplePages()
    {
        var result = PagePaginationPlanner.Paginate(
            Range(1, 1, 70, 20),
            WorksheetScaleToFit.Default,
            printTitleRows: null,
            printTitleColumns: null,
            WorksheetPaperSize.A4,
            WorksheetPageOrientation.Portrait,
            WorksheetPageMargins.Narrow);

        // Excel (70 x 20, A4 narrow, 15 pt rows / 30 pt columns): row break at 47, column break at 19.
        result.RowPageCount.Should().Be(2);
        result.ColumnPageCount.Should().Be(2);
        result.PageCount.Should().Be(4);
        result.RowSegments[0].Should().Be(new PageAxisSegment(1, 46));
        result.RowSegments[1].Should().Be(new PageAxisSegment(47, 70));
        result.ColumnSegments[0].Should().Be(new PageAxisSegment(1, 18));
        result.ColumnSegments[1].Should().Be(new PageAxisSegment(19, 20));
        result.EffectiveScalePercent.Should().Be(100.0);
    }

    [Fact]
    public void BuildPlan_ExposesRendererRowAndColumnPlansWithTitlesAndManualBreaks()
    {
        var plan = PagePaginationPlanner.BuildPlan(
            Range(1, 1, 8, 8),
            WorksheetScaleToFit.Default,
            printTitleRows: new WorksheetRepeatRange(1, 1),
            printTitleColumns: new WorksheetRepeatRange(1, 1),
            WorksheetPaperSize.A4,
            WorksheetPageOrientation.Portrait,
            WorksheetPageMargins.Narrow,
            rowPageBreaks: [5],
            columnPageBreaks: [5]);

        // Capacity reports the fullest page (title + 4 body items on page 2).
        plan.Capacity.Should().Be(new PageCapacity(RowsPerPage: 5, ColumnsPerPage: 5));
        plan.RowPageCount.Should().Be(2);
        plan.ColumnPageCount.Should().Be(2);
        plan.PageCount.Should().Be(4);
        plan.RowPlans[0].TitleRows.Should().Equal(1u);
        plan.RowPlans[1].TitleRows.Should().Equal(1u);
        plan.RowPlans[0].BodyRows.Should().Equal(2u, 3u, 4u);
        plan.RowPlans[1].BodyRows.Should().Equal(5u, 6u, 7u, 8u);
        plan.ColumnPlans[0].TitleColumns.Should().Equal(1u);
        plan.ColumnPlans[1].TitleColumns.Should().Equal(1u);
        plan.ColumnPlans[0].BodyColumns.Should().Equal(2u, 3u, 4u);
        plan.ColumnPlans[1].BodyColumns.Should().Equal(5u, 6u, 7u, 8u);
        plan.EffectiveScalePercent.Should().Be(100.0);
    }

    [Fact]
    public void Paginate_FitToOneWideCollapsesColumnsOntoASinglePage()
    {
        var result = PagePaginationPlanner.Paginate(
            Range(1, 1, 10, 100),
            new WorksheetScaleToFit(ScalePercent: null, FitToPagesWide: 1, FitToPagesTall: null),
            printTitleRows: null,
            printTitleColumns: null,
            WorksheetPaperSize.A4,
            WorksheetPageOrientation.Portrait,
            WorksheetPageMargins.Narrow);

        result.ColumnPageCount.Should().Be(1);
        result.ColumnSegments[0].Should().Be(new PageAxisSegment(1, 100));
        result.RowPageCount.Should().Be(1);
    }

    [Fact]
    public void Paginate_PrintAreaLimitsThePaginatedRange()
    {
        // Print area is only B2:D4 of a much larger sheet -> a single page covering exactly that range.
        var result = PagePaginationPlanner.Paginate(
            Range(2, 2, 4, 4),
            WorksheetScaleToFit.Default,
            printTitleRows: null,
            printTitleColumns: null,
            WorksheetPaperSize.A4,
            WorksheetPageOrientation.Portrait,
            WorksheetPageMargins.Narrow);

        result.PageCount.Should().Be(1);
        result.RowSegments[0].Should().Be(new PageAxisSegment(2, 4));
        result.ColumnSegments[0].Should().Be(new PageAxisSegment(2, 4));
    }

    [Fact]
    public void Paginate_RepeatRowsAreExcludedFromBodyAndCountAgainstEveryLaterPage()
    {
        // Measured in Excel: A4 narrow, 120 rows, row 1 as the print title, fit to 2 pages tall ->
        // a single row break at row 62 (page 1 holds rows 1..61 with the title row as its first row;
        // page 2 repeats row 1 and holds 62..120). Fit-to-pages never enlarges, so the zoom stays at
        // the largest whole percentage that still fits two pages.
        var withTitles = PagePaginationPlanner.Paginate(
            Range(1, 1, 120, 3),
            new WorksheetScaleToFit(ScalePercent: null, FitToPagesWide: null, FitToPagesTall: 2),
            printTitleRows: new WorksheetRepeatRange(1, 1),
            printTitleColumns: null,
            WorksheetPaperSize.A4,
            WorksheetPageOrientation.Portrait,
            WorksheetPageMargins.Narrow);

        withTitles.RowPageCount.Should().Be(2);
        withTitles.RowSegments[0].Should().Be(new PageAxisSegment(2, 61));
        withTitles.RowSegments[1].Should().Be(new PageAxisSegment(62, 120));
        withTitles.EffectiveScalePercent.Should().BeLessThan(100.0);
    }

    [Fact]
    public void Paginate_RepeatColumnsAreExcludedFromBodyAndCountAgainstEveryLaterPage()
    {
        // Measured in Excel: A4 narrow, 40 columns of 30 pt, column A as the print title, fit to 2 pages
        // wide -> one column break at column 22.
        var withTitles = PagePaginationPlanner.Paginate(
            Range(1, 1, 3, 40),
            new WorksheetScaleToFit(ScalePercent: null, FitToPagesWide: 2, FitToPagesTall: null),
            printTitleRows: null,
            printTitleColumns: new WorksheetRepeatRange(1, 1),
            WorksheetPaperSize.A4,
            WorksheetPageOrientation.Portrait,
            WorksheetPageMargins.Narrow);

        withTitles.ColumnPageCount.Should().Be(2);
        withTitles.ColumnSegments[0].Should().Be(new PageAxisSegment(2, 21));
        withTitles.ColumnSegments[1].Should().Be(new PageAxisSegment(22, 40));
    }

    [Fact]
    public void Paginate_ManualRowBreakForcesANewPage()
    {
        var result = PagePaginationPlanner.Paginate(
            Range(1, 1, 7, 3),
            new WorksheetScaleToFit(ScalePercent: 100, FitToPagesWide: null, FitToPagesTall: null),
            printTitleRows: null,
            printTitleColumns: null,
            WorksheetPaperSize.A4,
            WorksheetPageOrientation.Portrait,
            WorksheetPageMargins.Narrow,
            rowPageBreaks: [5]);

        result.RowPageCount.Should().Be(2);
        result.RowSegments[0].Should().Be(new PageAxisSegment(1, 4));
        result.RowSegments[1].Should().Be(new PageAxisSegment(5, 7));
    }

    [Theory]
    [InlineData(50, 50)]
    [InlineData(100, 100)]
    [InlineData(5, 10)]
    [InlineData(500, 400)]
    public void CalculateEffectiveScalePercent_ExplicitPercentIsClampedToSupportedRange(int requested, double expected)
    {
        var scale = PagePaginationPlanner.CalculateEffectiveScalePercent(
            new WorksheetScaleToFit(ScalePercent: requested, FitToPagesWide: null, FitToPagesTall: null),
            actualRowPages: 10,
            actualColumnPages: 10);

        scale.Should().Be(expected);
    }

    [Fact]
    public void CalculateEffectiveScalePercent_FitToPagesShrinksToTheTighterAxis()
    {
        // Want 1 wide x 1 tall but content needs 2 column pages and 4 row pages without scaling.
        // Horizontal ratio 1/2 = 0.5; vertical ratio 1/4 = 0.25; the tighter (smaller) wins.
        var scale = PagePaginationPlanner.CalculateEffectiveScalePercent(
            new WorksheetScaleToFit(ScalePercent: null, FitToPagesWide: 1, FitToPagesTall: 1),
            actualRowPages: 4,
            actualColumnPages: 2);

        scale.Should().Be(25.0);
    }

    [Fact]
    public void CalculateEffectiveScalePercent_FitToPagesDoesNotEnlargeWhenContentAlreadyFits()
    {
        var scale = PagePaginationPlanner.CalculateEffectiveScalePercent(
            new WorksheetScaleToFit(ScalePercent: null, FitToPagesWide: 4, FitToPagesTall: 4),
            actualRowPages: 1,
            actualColumnPages: 1);

        scale.Should().Be(100.0);
    }

    [Fact]
    public void CalculateEffectiveScalePercent_NoScaleSettingsDefaultsToOneHundred()
    {
        var scale = PagePaginationPlanner.CalculateEffectiveScalePercent(
            new WorksheetScaleToFit(ScalePercent: null, FitToPagesWide: null, FitToPagesTall: null),
            actualRowPages: 3,
            actualColumnPages: 3);

        scale.Should().Be(100.0);
    }

    [Fact]
    public void R102_FitToPagesWide_PrintTitleColumnsCoverEntireRange_LeavesBothAxesAtNaturalPagination()
    {
        // Print range A1:E100 with print title columns A:E covering the whole column extent: there is
        // no body column left for fit-to-1-wide to shrink, so the free row axis keeps its natural
        // pagination too. Measured in Excel (A4 narrow, 15 pt rows / 30 pt columns): row breaks at 47
        // and 93 (46 rows/page), no column break, and no shrink.
        var plan = PagePaginationPlanner.BuildPlan(
            Range(1, 1, 100, 5),
            new WorksheetScaleToFit(ScalePercent: null, FitToPagesWide: 1, FitToPagesTall: null),
            printTitleRows: null,
            printTitleColumns: new WorksheetRepeatRange(1, 5),
            WorksheetPaperSize.A4,
            WorksheetPageOrientation.Portrait,
            WorksheetPageMargins.Narrow);

        plan.ColumnPageCount.Should().Be(1);
        plan.RowPlans.Select(p => p.BodyRows[0]).Should().Equal(1u, 47u, 93u);
        plan.EffectiveScalePercent.Should().Be(100.0);
    }

    [Fact]
    public void R102_FitToPagesTall_PrintTitleRowsCoverEntireRange_LeavesBothAxesAtNaturalPagination()
    {
        // Symmetric row-axis case, measured in Excel: print range A1:CV5 with title rows 1:5 and
        // fit-to-1-tall keeps 100% and paginates the free column axis naturally (breaks at 19, 37,
        // 55, 73).
        var plan = PagePaginationPlanner.BuildPlan(
            Range(1, 1, 5, 100),
            new WorksheetScaleToFit(ScalePercent: null, FitToPagesWide: null, FitToPagesTall: 1),
            printTitleRows: new WorksheetRepeatRange(1, 5),
            printTitleColumns: null,
            WorksheetPaperSize.A4,
            WorksheetPageOrientation.Portrait,
            WorksheetPageMargins.Narrow);

        plan.RowPageCount.Should().Be(1);
        plan.ColumnPlans.Select(p => p.BodyColumns[0]).Should().Equal(1u, 19u, 37u, 55u, 73u, 91u);
        plan.EffectiveScalePercent.Should().Be(100.0);
    }

    [Fact]
    public void R102_FitToPagesWide_PartialPrintTitleColumnsOnContentThatAlreadyFitsStaysAtOneHundredPercent()
    {
        // Print range A1:J20, title columns A:B (partial), fit to 2 pages wide: the content already
        // fits one page at 100% in Excel (no breaks), and fit-to-pages never enlarges.
        var plan = PagePaginationPlanner.BuildPlan(
            Range(1, 1, 20, 10),
            new WorksheetScaleToFit(ScalePercent: null, FitToPagesWide: 2, FitToPagesTall: null),
            printTitleRows: null,
            printTitleColumns: new WorksheetRepeatRange(1, 2),
            WorksheetPaperSize.A4,
            WorksheetPageOrientation.Portrait,
            WorksheetPageMargins.Narrow);

        plan.ColumnPageCount.Should().Be(1);
        plan.RowPageCount.Should().Be(1);
        plan.EffectiveScalePercent.Should().Be(100.0);
    }
}
