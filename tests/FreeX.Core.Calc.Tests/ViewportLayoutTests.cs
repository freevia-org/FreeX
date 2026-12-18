using FreeX.Core.Calc;
using FreeX.Core.Commands;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Calc.Tests;

public class ViewportLayoutTests
{
    [Fact]
    public void GetViewport_SkipsHiddenColumns()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.HiddenCols.Add(2);

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 100, 300));

        viewport.ColMetrics.Select(c => c.Col).Should().StartWith([1u, 3u, 4u]);
    }

    [Fact]
    public void GetViewport_IncludesVisibleRowAndColumnOutlineGroups()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.RowOutlineLevels[2] = 1;
        sheet.RowOutlineLevels[3] = 1;
        sheet.RowOutlineLevels[4] = 2;
        sheet.RowOutlineLevels[5] = 2;
        sheet.ColOutlineLevels[2] = 1;
        sheet.ColOutlineLevels[3] = 1;
        sheet.OutlineSummaryRight = false;

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 160, 400));

        viewport.RowOutlineGroups.Should().Contain(new OutlineGroupRange(1, 2, 5, 6, IsCollapsed: false));
        viewport.RowOutlineGroups.Should().Contain(new OutlineGroupRange(2, 4, 5, 6, IsCollapsed: false));
        viewport.ColumnOutlineGroups.Should().ContainSingle()
            .Which.Should().Be(new OutlineGroupRange(1, 2, 3, 1, IsCollapsed: false));
    }

    [Fact]
    public void GetViewport_GroupingAcrossExistingSiblingGroupsPreservesSubgroupBrackets()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var ctx = new TestCommandContext(workbook);
        new GroupRowsCommand(sheet.Id, 2, 3, 1).Apply(ctx);
        new GroupRowsCommand(sheet.Id, 5, 6, 1).Apply(ctx);
        new GroupRowsCommand(sheet.Id, 2, 6, 2, preserveExistingHierarchy: true).Apply(ctx);
        new GroupColumnsCommand(sheet.Id, 2, 3, 1).Apply(ctx);
        new GroupColumnsCommand(sheet.Id, 5, 6, 1).Apply(ctx);
        new GroupColumnsCommand(sheet.Id, 2, 6, 2, preserveExistingHierarchy: true).Apply(ctx);

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 180, 500));

        viewport.RowOutlineGroups.Should().Equal(
            new OutlineGroupRange(1, 2, 6, 7, IsCollapsed: false),
            new OutlineGroupRange(2, 2, 3, 4, IsCollapsed: false),
            new OutlineGroupRange(2, 5, 6, 7, IsCollapsed: false));
        viewport.ColumnOutlineGroups.Should().Equal(
            new OutlineGroupRange(1, 2, 6, 7, IsCollapsed: false),
            new OutlineGroupRange(2, 2, 3, 4, IsCollapsed: false),
            new OutlineGroupRange(2, 5, 6, 7, IsCollapsed: false));
    }

    [Fact]
    public void GetViewport_OuterFirstThenSubgroupsKeepsNestedBrackets()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var ctx = new TestCommandContext(workbook);
        new GroupRowsCommand(sheet.Id, 2, 6, 1, preserveExistingHierarchy: true).Apply(ctx);
        new GroupRowsCommand(sheet.Id, 3, 4, 2, preserveExistingHierarchy: true).Apply(ctx);
        new GroupColumnsCommand(sheet.Id, 2, 6, 1, preserveExistingHierarchy: true).Apply(ctx);
        new GroupColumnsCommand(sheet.Id, 3, 4, 2, preserveExistingHierarchy: true).Apply(ctx);

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 180, 500));

        viewport.RowOutlineGroups.Should().Equal(
            new OutlineGroupRange(1, 2, 6, 7, IsCollapsed: false),
            new OutlineGroupRange(2, 3, 4, 5, IsCollapsed: false));
        viewport.ColumnOutlineGroups.Should().Equal(
            new OutlineGroupRange(1, 2, 6, 7, IsCollapsed: false),
            new OutlineGroupRange(2, 3, 4, 5, IsCollapsed: false));
    }

    [Fact]
    public void GetViewport_KeepsCollapsedOutlineGroupMetadataWhenRowsAreHidden()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.RowOutlineLevels[2] = 1;
        sheet.RowOutlineLevels[3] = 1;
        sheet.GroupHiddenRows.Add(2);
        sheet.GroupHiddenRows.Add(3);

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 120, 300));

        viewport.RowMetrics.Select(row => row.Row).Should().StartWith([1u, 4u, 5u]);
        viewport.RowOutlineGroups.Should().ContainSingle()
            .Which.Should().Be(new OutlineGroupRange(1, 2, 3, 4, IsCollapsed: true));
    }

    [Fact]
    public void GetViewport_RespectsHiddenOutlineSymbolsOption()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.RowOutlineLevels[2] = 1;
        sheet.ColOutlineLevels[2] = 1;
        sheet.ShowOutlineSymbols = false;

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 120, 300));

        viewport.RowOutlineGroups.Should().BeEmpty();
        viewport.ColumnOutlineGroups.Should().BeEmpty();
    }

    [Fact]
    public void GetViewport_NearLastRowAlignsBottomEdgeToWorksheetBoundary()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DefaultRowHeight = 20;

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(CellAddress.MaxRow - 3, 1, 60, 300));

        viewport.RowMetrics.Select(r => r.Row)
            .Should().Equal(CellAddress.MaxRow - 2, CellAddress.MaxRow - 1, CellAddress.MaxRow);
        viewport.RowMetrics[^1].TopOffset.Should().Be(40);
        (viewport.RowMetrics[^1].TopOffset + viewport.RowMetrics[^1].Height).Should().Be(60);
    }

    [Fact]
    public void GetViewport_NearLastRowKeepsLastRowFullyVisibleWhenHeightsDoNotFitExactly()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DefaultRowHeight = 25;

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(CellAddress.MaxRow - 3, 1, 60, 300));

        viewport.RowMetrics.Select(r => r.Row)
            .Should().Equal(CellAddress.MaxRow - 2, CellAddress.MaxRow - 1, CellAddress.MaxRow);
        viewport.RowMetrics[0].TopOffset.Should().Be(-15);
        (viewport.RowMetrics[^1].TopOffset + viewport.RowMetrics[^1].Height).Should().Be(60);
    }

    [Fact]
    public void GetViewport_NearLastColumnAlignsRightEdgeToWorksheetBoundary()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DefaultColumnWidth = 10.75;

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, CellAddress.MaxCol - 2, 100, 160));

        viewport.ColMetrics.Select(c => c.Col)
            .Should().Equal(CellAddress.MaxCol - 1, CellAddress.MaxCol);
        viewport.ColMetrics[^1].LeftOffset.Should().Be(80);
        (viewport.ColMetrics[^1].LeftOffset + viewport.ColMetrics[^1].Width).Should().Be(160);
    }

    [Fact]
    public void GetViewport_NearLastColumnKeepsLastColumnFullyVisibleWhenWidthsDoNotFitExactly()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DefaultColumnWidth = 9.3;

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, CellAddress.MaxCol - 3, 100, 160));

        viewport.ColMetrics.Select(c => c.Col)
            .Should().Equal(CellAddress.MaxCol - 2, CellAddress.MaxCol - 1, CellAddress.MaxCol);
        viewport.ColMetrics[0].LeftOffset.Should().Be(-50);
        (viewport.ColMetrics[^1].LeftOffset + viewport.ColMetrics[^1].Width).Should().Be(160);
    }

    [Fact]
    public void GetViewport_WithFrozenRowsKeepsFrozenRowsFixedWhileBodyScrolls()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DefaultRowHeight = 20;
        sheet.FrozenRows = 1;

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(20, 1, 60, 300));

        viewport.RowMetrics.Select(r => r.Row).Should().StartWith([1u, 20u, 21u]);
        viewport.RowMetrics[0].TopOffset.Should().Be(0);
        viewport.RowMetrics[1].TopOffset.Should().Be(20);
        viewport.FrozenPanes.Should().Be(new FrozenPaneState(1, 0));
    }

    [Fact]
    public void GetViewport_WithFrozenColumnsKeepsFrozenColumnsFixedWhileBodyScrolls()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DefaultColumnWidth = 10.75;
        sheet.FrozenCols = 1;

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 20, 100, 240));

        viewport.ColMetrics.Select(c => c.Col).Should().StartWith([1u, 20u, 21u]);
        viewport.ColMetrics[0].LeftOffset.Should().Be(0);
        viewport.ColMetrics[1].LeftOffset.Should().Be(80);
        viewport.FrozenPanes.Should().Be(new FrozenPaneState(0, 1));
    }

    [Fact]
    public void HitTest_SkipsHiddenRowsAndColumns()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.HiddenRows.Add(1);
        sheet.HiddenCols.Add(2);

        var address = new ViewportService().HitTest(
            workbook,
            sheet.Id,
            x: 65,
            y: 1,
            zoom: 1);

        address.Should().NotBeNull();
        address!.Value.Row.Should().Be(2);
        address.Value.Col.Should().Be(3);
    }

    [Fact]
    public void HitTest_UsesCustomRowHeightsAndColumnWidths()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.RowHeights[1] = 40;
        sheet.ColumnWidths[1] = 20;

        var address = new ViewportService().HitTest(
            workbook,
            sheet.Id,
            x: 170,
            y: 45,
            zoom: 1);

        address.Should().NotBeNull();
        address!.Value.Row.Should().Be(2);
        address.Value.Col.Should().Be(2);
    }

    [Fact]
    public void GetViewport_ConvertsExcelColumnWidthsToPixels()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DefaultColumnWidth = 8.43;
        sheet.ColumnWidths[2] = 14.5703125;

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 100, 300));

        viewport.ColMetrics[0].Width.Should().Be(64);
        viewport.ColMetrics[1].Width.Should().Be(107);
    }

    [Fact]
    public void GetViewport_ReportsSplitPaneState()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SplitRow = 12;
        sheet.SplitColumn = 4;

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(5, 2, 500, 500));

        viewport.SplitPanes.Should().NotBeNull();
        viewport.SplitPanes!.Row.Should().Be(12);
        viewport.SplitPanes.Column.Should().Be(4);
    }

    [Fact]
    public void GetViewport_WithSplitPaneIncludesPinnedPaneMetrics()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.HiddenRows.Add(2);
        sheet.HiddenCols.Add(2);
        sheet.SplitRow = 4;
        sheet.SplitColumn = 4;

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(20, 10, 500, 500));

        viewport.RowMetrics.Select(r => r.Row).Should().StartWith([20u]);
        viewport.ColMetrics.Select(c => c.Col).Should().StartWith([10u]);
        viewport.SplitPanes.Should().NotBeNull();
        viewport.SplitPanes!.TopRows.Select(r => r.Row).Should().Equal(1u, 3u);
        viewport.SplitPanes.LeftColumns.Select(c => c.Col).Should().Equal(1u, 3u);
    }

    [Fact]
    public void GetViewport_WithSplitPaneIncludesPinnedPaneCells()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SplitRow = 4;
        sheet.SplitColumn = 4;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("top-left"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 10), new TextValue("top"));
        sheet.SetCell(new CellAddress(sheet.Id, 20, 1), new TextValue("left"));
        sheet.SetCell(new CellAddress(sheet.Id, 20, 10), new TextValue("main"));

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(20, 10, 120, 160));

        viewport.Cells.Select(cell => (cell.Row, cell.Col, cell.DisplayText))
            .Should().Contain((20u, 10u, "main"));
        viewport.SplitPanes.Should().NotBeNull();
        viewport.SplitPanes!.Cells.Select(cell => (cell.Row, cell.Col, cell.DisplayText))
            .Should().Equal(
                (1u, 1u, "top-left"),
                (1u, 10u, "top"),
                (20u, 1u, "left"));
    }

    [Fact]
    public void GetViewport_WithSplitPaneIncludesCommentOnlyPinnedPaneCells()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SplitRow = 4;
        sheet.SplitColumn = 4;
        var commentAddress = new CellAddress(sheet.Id, 1, 10);
        sheet.Comments[commentAddress] = "Review header";

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(20, 10, 120, 160));

        viewport.SplitPanes.Should().NotBeNull();
        var commentCell = viewport.SplitPanes!.Cells
            .Should().ContainSingle(cell => cell.Row == 1 && cell.Col == 10)
            .Subject;
        commentCell.DisplayText.Should().BeEmpty();
        commentCell.RawValue.Should().Be(BlankValue.Instance);
        commentCell.HasComment.Should().BeTrue();
    }

    [Fact]
    public void GetViewport_WithSplitPaneIncludesThreadedCommentOnlyPinnedPaneCells()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SplitRow = 4;
        sheet.SplitColumn = 4;
        var commentAddress = new CellAddress(sheet.Id, 20, 1);
        sheet.ThreadedComments[commentAddress] = new ThreadedComment("Discuss row");

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(20, 10, 120, 160));

        viewport.SplitPanes.Should().NotBeNull();
        var commentCell = viewport.SplitPanes!.Cells
            .Should().ContainSingle(cell => cell.Row == 20 && cell.Col == 1)
            .Subject;
        commentCell.DisplayText.Should().BeEmpty();
        commentCell.RawValue.Should().Be(BlankValue.Instance);
        commentCell.HasComment.Should().BeTrue();
    }

    [Fact]
    public void GetViewport_SplitPaneOffsetsNeverDivergeTopRightOrBottomLeftFromMainPane()
    {
        // Excel's split model gives the bottom row-band (bottom-left + bottom-right) and the
        // right column-band (top-right + bottom-right) exactly ONE shared scrollbar each -- the
        // same main TopRow/LeftCol that already drives the main (bottom-right) pane. A stale
        // SplitPaneOffsets value (e.g. left over from an earlier wheel-scroll or Go To) must never
        // pull TopRightColumns/BottomLeftRows away from the current main position -- there is no
        // such thing as an independent scroll offset for either of these two panes (r56 fix: they
        // used to desync from the main pane permanently, with no way to ever resync).
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SplitRow = 4;
        sheet.SplitColumn = 4;
        // Stale offsets far outside the default (main-mirrored) window, so there is no ambiguity
        // about whether a cell near col 10 / row 20 might incidentally fall in both windows.
        sheet.SetCell(new CellAddress(sheet.Id, 1, 500), new TextValue("stale-top-offset"));
        sheet.SetCell(new CellAddress(sheet.Id, 8000, 1), new TextValue("stale-left-offset"));
        sheet.SetCell(new CellAddress(sheet.Id, 1, 10), new TextValue("top-right-at-main-col"));
        sheet.SetCell(new CellAddress(sheet.Id, 20, 1), new TextValue("bottom-left-at-main-row"));
        sheet.SetCell(new CellAddress(sheet.Id, 20, 10), new TextValue("main"));

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(
                20,
                10,
                120,
                160,
                SplitPaneOffsets: new SplitPaneViewportOffsets(TopRightLeftCol: 500, BottomLeftTopRow: 8000)));

        viewport.Cells.Select(cell => (cell.Row, cell.Col, cell.DisplayText))
            .Should().Contain((20u, 10u, "main"));
        viewport.SplitPanes.Should().NotBeNull();
        viewport.SplitPanes!.TopRightColumns.Select(column => column.Col).Should().StartWith([10u]);
        viewport.SplitPanes.BottomLeftRows.Select(row => row.Row).Should().StartWith([20u]);
        viewport.SplitPanes.Cells.Select(cell => (cell.Row, cell.Col, cell.DisplayText))
            .Should().Contain((1u, 10u, "top-right-at-main-col"))
            .And.Contain((20u, 1u, "bottom-left-at-main-row"))
            .And.NotContain((1u, 500u, "stale-top-offset"))
            .And.NotContain((8000u, 1u, "stale-left-offset"));
    }

    [Fact]
    public void GetViewport_WithoutSplitPaneOffsetsTopRightAndBottomLeftTrackMainPositionByDefault()
    {
        // Sibling no-regression coverage: the ordinary (no stale offset supplied) case must keep
        // behaving exactly as before -- TopRight/BottomLeft simply mirror the main TopRow/LeftCol.
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SplitRow = 4;
        sheet.SplitColumn = 4;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 10), new TextValue("top-right-at-main-col"));
        sheet.SetCell(new CellAddress(sheet.Id, 20, 1), new TextValue("bottom-left-at-main-row"));

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(20, 10, 120, 160));

        viewport.SplitPanes.Should().NotBeNull();
        viewport.SplitPanes!.TopRightColumns.Select(column => column.Col).Should().StartWith([10u]);
        viewport.SplitPanes.BottomLeftRows.Select(row => row.Row).Should().StartWith([20u]);
        viewport.SplitPanes.Cells.Select(cell => (cell.Row, cell.Col, cell.DisplayText))
            .Should().Contain((1u, 10u, "top-right-at-main-col"))
            .And.Contain((20u, 1u, "bottom-left-at-main-row"));
    }

    [Fact]
    public void GetViewport_WithOverlappingSplitPaneOffsetsDeduplicatesPaneCells()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SplitRow = 4;
        sheet.SplitColumn = 4;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new TextValue("overlap"));

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(
                1,
                1,
                120,
                160,
                SplitPaneOffsets: new SplitPaneViewportOffsets(TopRightLeftCol: 1, BottomLeftTopRow: 1)));

        viewport.SplitPanes.Should().NotBeNull();
        viewport.SplitPanes!.Cells
            .Where(cell => cell.Row == 1 && cell.Col == 1)
            .Should().ContainSingle()
            .Which.DisplayText.Should().Be("overlap");
    }

    [Fact]
    public void GetViewport_ShowFormulasDisplaysFormulaTextWithEqualsPrefix()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var formulaCell = Cell.FromFormula("A1+1");
        formulaCell.Value = new NumberValue(3);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), formulaCell);
        sheet.ShowFormulas = true;

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 100, 300));

        viewport.Cells.Should().ContainSingle()
            .Which.DisplayText.Should().Be("=A1+1");
    }

    [Fact]
    public void GetViewport_ShowFormulasOffDisplaysFormattedValue()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var formulaCell = Cell.FromFormula("A1+1");
        formulaCell.Value = new NumberValue(3);
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), formulaCell);
        sheet.ShowFormulas = false;

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 100, 300));

        viewport.Cells.Should().ContainSingle()
            .Which.DisplayText.Should().Be("3");
    }

    [Fact]
    public void GetViewport_ChartDataCellsCarryRawValues()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var styleId = workbook.RegisterStyle(new CellStyle { NumberFormat = "$#,##0.00" });
        var valueCell = Cell.FromValue(new NumberValue(1234.5));
        valueCell.StyleId = styleId;
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), valueCell);
        // Wide enough that "$1,234.50" (9 chars) fits -- this test is about chart data cells
        // carrying raw values, not the round-41 width-overflow-to-'#' behavior (the sheet's
        // default column width is too narrow to hold 9 characters and would otherwise show
        // "#" fill).
        sheet.ColumnWidths[1] = 20;
        sheet.Charts.Add(new ChartModel
        {
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 1, 1))
        });

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 100, 300));

        var chartCell = viewport.ChartDataCells.Should().ContainSingle().Subject;
        chartCell.DisplayText.Should().Be("$1,234.50");
        chartCell.RawValue.Should().Be(new NumberValue(1234.5));
    }

    [Fact]
    public void GetViewport_ChartDataCellsSkipHiddenRowsAndColumnsUnlessChartOptsIn()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(10));
        sheet.SetCell(new CellAddress(sheet.Id, 2, 1), new NumberValue(20));
        sheet.SetCell(new CellAddress(sheet.Id, 3, 1), new NumberValue(30));
        sheet.HiddenRows.Add(2);
        sheet.Charts.Add(new ChartModel
        {
            DataRange = new GridRange(new CellAddress(sheet.Id, 1, 1), new CellAddress(sheet.Id, 3, 1))
        });

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 100, 300));

        viewport.ChartDataCells.Select(cell => cell.Row).Should().Equal(1u, 3u);

        sheet.Charts[0].ShowDataInHiddenRowsAndColumns = true;
        var includeHiddenViewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 100, 300));

        includeHiddenViewport.ChartDataCells.Select(cell => cell.Row).Should().Equal(1u, 2u, 3u);
    }

    [Fact]
    public void GetViewport_ChartDataCellsCapsHugeRanges()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.Charts.Add(new ChartModel
        {
            DataRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, CellAddress.MaxRow, 1))
        });

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 100, 300));

        viewport.ChartDataCells.Should().HaveCount(10_000);
    }

    [Fact]
    public void GetViewport_DrawingObjectsRespectIncludeObjectsFlag()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            Name = "Shape 1"
        });

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 100, 300, IncludeObjects: false));

        viewport.DrawingObjects.Should().BeEmpty();
    }

    [Fact]
    public void GetViewport_CanKeepChartDataWithoutProjectingDrawingObjectBounds()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.SetCell(new CellAddress(sheet.Id, 1, 1), new NumberValue(42));
        sheet.Charts.Add(new ChartModel
        {
            DataRange = new GridRange(
                new CellAddress(sheet.Id, 1, 1),
                new CellAddress(sheet.Id, 1, 1))
        });
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            Name = "Shape 1"
        });

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(
                1,
                1,
                100,
                300,
                IncludeObjects: true,
                IncludeDrawingObjectBounds: false));

        viewport.ChartDataCells.Should().ContainSingle()
            .Which.RawValue.Should().Be(new NumberValue(42));
        viewport.DrawingObjects.Should().BeEmpty();
    }

    [Fact]
    public void GetViewport_DrawingObjectsExposeVisibleBoundsInZOrder()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var shape = new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            Name = "Status Box",
            Width = 90,
            Height = 44,
            RotationDegrees = 15
        };
        var hiddenPicture = new PictureModel
        {
            Anchor = new CellAddress(sheet.Id, 2, 2),
            Name = "Hidden Picture",
            IsVisible = false
        };
        var textBox = new TextBoxModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 2),
            Name = "Notes",
            Width = 120,
            Height = 48
        };
        sheet.DrawingShapes.Add(shape);
        sheet.Pictures.Add(hiddenPicture);
        sheet.TextBoxes.Add(textBox);
        sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.TextBox, textBox.Id));
        sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Shape, shape.Id));

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 100, 300));

        viewport.DrawingObjects.Select(drawing => drawing.DisplayName)
            .Should().Equal("Notes", "Status Box");
        var notes = viewport.DrawingObjects[0];
        notes.Kind.Should().Be(SelectionPaneObjectKind.TextBox);
        notes.AnchorRow.Should().Be(3);
        notes.AnchorCol.Should().Be(2);
        notes.Left.Should().Be(64);
        notes.Top.Should().Be(40);
        notes.Width.Should().Be(120);
        notes.Height.Should().Be(48);

        var statusBox = viewport.DrawingObjects[1];
        statusBox.Kind.Should().Be(SelectionPaneObjectKind.Shape);
        statusBox.AnchorRow.Should().Be(1);
        statusBox.AnchorCol.Should().Be(1);
        statusBox.Left.Should().Be(0);
        statusBox.Top.Should().Be(0);
        statusBox.Width.Should().Be(90);
        statusBox.Height.Should().Be(44);
        statusBox.RotationDegrees.Should().Be(15);
    }

    [Fact]
    public void GetViewport_AnchoredObjectsAddSubCellOffsetsToBounds()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");

        // Two shapes authored side-by-side within the SAME anchor cell (col 1) via their sub-cell
        // offsets. Without consuming the offsets they would both snap to the cell's left edge and
        // overlap; with the offsets they sit at distinct left positions.
        var first = new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            Name = "First",
            Width = 20,
            Height = 12,
            AnchorOffsetX = 5,
            AnchorOffsetY = 7
        };
        var second = new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            Name = "Second",
            Width = 20,
            Height = 12,
            AnchorOffsetX = 30,
            AnchorOffsetY = 7
        };
        sheet.DrawingShapes.Add(first);
        sheet.DrawingShapes.Add(second);
        sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Shape, first.Id));
        sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Shape, second.Id));

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 100, 300));

        var firstBounds = viewport.DrawingObjects.Single(d => d.DisplayName == "First");
        var secondBounds = viewport.DrawingObjects.Single(d => d.DisplayName == "Second");

        // Column 1 left edge is 0, so Left == AnchorOffsetX and Top == AnchorOffsetY.
        firstBounds.Left.Should().Be(5);
        firstBounds.Top.Should().Be(7);
        secondBounds.Left.Should().Be(30);
        secondBounds.Top.Should().Be(7);
        secondBounds.Left.Should().NotBe(firstBounds.Left, "the offsets keep same-cell objects side-by-side");
    }

    [Fact]
    public void GetViewport_DrawingObjectsExposeRenderablePayloads()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var imageBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47 };
        var shape = new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            Name = "Decision",
            Kind = DrawingShapeKind.Ellipse,
            ShapeTextDocument = new DrawingShapeTextDocument(
            [
                new DrawingShapeTextParagraph(
                [
                    new DrawingShapeTextInline(DrawingShapeTextInlineKind.Run, "Important",
                        style: new DrawingShapeTextRunStyle(FontFamily: "Cambria", Bold: true))
                ])
            ]),
            FillColor = new CellColor(0x22, 0x66, 0xAA),
            OutlineColor = new CellColor(0x11, 0x22, 0x33)
        };
        var picture = new PictureModel
        {
            Anchor = new CellAddress(sheet.Id, 2, 1),
            Name = "Logo",
            Kind = PictureKind.Image,
            ImageBytes = imageBytes,
            ContentType = "image/png"
        };
        var textBox = new TextBoxModel
        {
            Anchor = new CellAddress(sheet.Id, 3, 1),
            Name = "Callout",
            Text = "Quarterly result",
            TextFontFamily = "Cambria",
            TextFontSizePoints = 18,
            TextBold = true,
            TextItalic = true,
            TextColor = new CellColor(12, 34, 56),
            TextHAlign = DrawingShapeTextHAlign.Right,
            TextVAnchor = DrawingShapeTextVAnchor.Bottom,
            FillColor = new CellColor(0xFF, 0xFF, 0xCC),
            OutlineColor = new CellColor(0xAA, 0x88, 0x00)
        };
        sheet.DrawingShapes.Add(shape);
        sheet.Pictures.Add(picture);
        sheet.TextBoxes.Add(textBox);

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 120, 300));

        var shapeBounds = viewport.DrawingObjects.Single(bounds => bounds.Kind == SelectionPaneObjectKind.Shape);
        shapeBounds.ShapeKind.Should().Be(DrawingShapeKind.Ellipse);
        shapeBounds.ShapeTextDocument.Should().BeSameAs(shape.ShapeTextDocument);
        shapeBounds.ShapeText.Should().Be("Important");
        shapeBounds.FillColor.Should().Be(new CellColor(0x22, 0x66, 0xAA));
        shapeBounds.OutlineColor.Should().Be(new CellColor(0x11, 0x22, 0x33));

        var pictureBounds = viewport.DrawingObjects.Single(bounds => bounds.Kind == SelectionPaneObjectKind.Picture);
        pictureBounds.PictureKind.Should().Be(PictureKind.Image);
        pictureBounds.ImageBytes.Should().Equal(imageBytes);
        pictureBounds.ImageBytes.Should().NotBeSameAs(imageBytes);
        pictureBounds.ImageContentType.Should().Be("image/png");

        var textBounds = viewport.DrawingObjects.Single(bounds => bounds.Kind == SelectionPaneObjectKind.TextBox);
        textBounds.Text.Should().Be("Quarterly result");
        textBounds.TextBoxStyle.Should().Be(new DrawingTextBoxStyle("Cambria", 18, true, true,
            new CellColor(12, 34, 56), DrawingShapeTextHAlign.Right, DrawingShapeTextVAnchor.Bottom));
        textBounds.FillColor.Should().Be(new CellColor(0xFF, 0xFF, 0xCC));
        textBounds.OutlineColor.Should().Be(new CellColor(0xAA, 0x88, 0x00));
    }

    [Fact]
    public void GetViewport_DrawingShapeWithoutAuthoredColorsExposesEffectiveDefaults()
    {
        var workbook = new Workbook("test");
        workbook.Theme = WorkbookTheme.Office.WithSupplementalMetadata(
            alternateColorSchemes: null,
            hasObjectDefaults: true,
            objectDefaults: new WorkbookThemeObjectDefaults(
                Shape: new WorkbookThemeShapeObjectDefault(
                    FillColor: new CellColor(0xEE, 0xDD, 0xCC),
                    OutlineColor: new CellColor(0x11, 0x22, 0x33))));
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DrawingShapes.Add(new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 1, 1),
            Kind = DrawingShapeKind.Rectangle
        });

        var viewport = new ViewportService().GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, 120, 300));

        var shapeBounds = viewport.DrawingObjects.Should().ContainSingle().Subject;
        shapeBounds.FillColor.Should().Be(new CellColor(0xEE, 0xDD, 0xCC));
        shapeBounds.OutlineColor.Should().Be(new CellColor(0x11, 0x22, 0x33));
    }

    [Fact]
    public void HitTest_UniformRowAndColumnSizes_FastPathMatchesExpectedCell()
    {
        // DefaultRowHeight = 20.0 px, DefaultColumnWidth = 8.43 chars → 8.43*8 = 67.44 px.
        // No custom heights/widths or hidden rows/cols → fast path is taken.
        // y = 199.0 → row = floor(199/20)+1 = 9+1 = 10
        // x = 135.0 → col = floor(135/67.44)+1 = 2+1 = 3  (2*67.44=134.88 < 135 < 3*67.44=202.32)
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("S");

        var address = new ViewportService().HitTest(
            workbook,
            sheet.Id,
            x: 135.0,
            y: 199.0,
            zoom: 1.0);

        address.Should().NotBeNull();
        address!.Value.Row.Should().Be(10);
        address.Value.Col.Should().Be(3);
    }

    [Fact]
    public void HitTest_UniformSizes_FastPathAgreesWithSlowPath()
    {
        // Verify fast and slow paths return the same row/col at many coordinates.
        // Fast sheet: no custom heights/widths → fast path.
        // Slow sheet: custom height/width at a far-away row/col (999) equal to the
        // default → slow path, but same layout as the fast sheet for all reachable cells.
        var workbook = new Workbook("test");
        var fastSheet = workbook.AddSheet("Fast");
        var slowSheet = workbook.AddSheet("Slow");
        slowSheet.RowHeights[999] = slowSheet.DefaultRowHeight;
        slowSheet.ColumnWidths[999] = slowSheet.DefaultColumnWidth;

        var svc = new ViewportService();

        for (double y = 0; y <= 400; y += 19.5)
        {
            for (double x = 0; x <= 400; x += 33.7)
            {
                var fast = svc.HitTest(workbook, fastSheet.Id, x, y, zoom: 1.0);
                var slow = svc.HitTest(workbook, slowSheet.Id, x, y, zoom: 1.0);

                // Compare only row/col (not sheet ID, which differs between the two sheets).
                fast.HasValue.Should().Be(slow.HasValue,
                    $"fast and slow paths should agree (null vs non-null) at x={x}, y={y}");
                if (fast.HasValue && slow.HasValue)
                {
                    fast.Value.Row.Should().Be(slow.Value.Row,
                        $"rows should agree at x={x}, y={y}");
                    fast.Value.Col.Should().Be(slow.Value.Col,
                        $"cols should agree at x={x}, y={y}");
                }
            }
        }
    }

    // ── ComputeRowMetricsSummary (viewport single-build fix) ─────────────────

    [Fact]
    public void ComputeRowMetricsSummary_ReturnsLastVisibleRowMatchingFullViewport()
    {
        // Verifies that the cheap summary call agrees with the full viewport build
        // for the last-visible-row, which determines the row-header width digit tier.
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        var svc = new ViewportService();
        var request = new ViewportRequest(TopRow: 1, LeftCol: 1, AvailableHeight: 400, AvailableWidth: 800);

        var (lastVisibleRow, _) = svc.ComputeRowMetricsSummary(workbook, sheet.Id, request);
        var fullViewport = svc.GetViewport(workbook, sheet.Id, request);

        lastVisibleRow.Should().Be(fullViewport.RowMetrics[^1].Row,
            "the cheap summary and the full viewport must agree on the last visible row");
    }

    [Fact]
    public void ComputeRangeMetrics_MatchesVisibleSizingWithoutMaterializingCells()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.DefaultRowHeight = 19;
        sheet.RowHeights[2] = 31;
        sheet.HiddenRows.Add(3);
        sheet.DefaultColumnWidth = 9;
        sheet.ColumnWidths[2] = 14;
        sheet.HiddenCols.Add(3);
        var service = new ViewportService();
        var range = new GridRange(
            new CellAddress(sheet.Id, 1, 1),
            new CellAddress(sheet.Id, 4, 4));

        var metrics = service.ComputeRangeMetrics(workbook, range);

        metrics.VisibleRows.Should().Be(3);
        metrics.VisibleColumns.Should().Be(3);
        var viewport = service.GetViewport(
            workbook,
            sheet.Id,
            new ViewportRequest(1, 1, metrics.Height - 0.01, metrics.Width - 0.01));
        metrics.Width.Should().BeApproximately(
            viewport.ColMetrics[^1].LeftOffset + viewport.ColMetrics[^1].Width,
            0.001);
        metrics.Height.Should().BeApproximately(
            viewport.RowMetrics[^1].TopOffset + viewport.RowMetrics[^1].Height,
            0.001);
    }

    [Fact]
    public void ComputeRowMetricsSummary_AgreesAcrossDigitBoundary_999to1000()
    {
        // The row-header width changes at rows 999→1000. Without the pre-compute fix
        // the viewport was built twice on every scroll across this boundary.
        // This test verifies that ComputeRowMetricsSummary already returns the correct
        // last row so the width is known before the full build.
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        // Set a small row height so we can fit many rows in a small area.
        sheet.DefaultRowHeight = 4;
        var svc = new ViewportService();

        foreach (var topRow in new uint[] { 990, 995, 999, 1000, 1001, 1005 })
        {
            var request = new ViewportRequest(TopRow: topRow, LeftCol: 1, AvailableHeight: 40, AvailableWidth: 200);
            var (lastVisibleRow, outlineGroups) = svc.ComputeRowMetricsSummary(workbook, sheet.Id, request);
            var fullViewport = svc.GetViewport(workbook, sheet.Id, request);

            var expectedLastRow = fullViewport.RowMetrics.Count > 0
                ? fullViewport.RowMetrics[^1].Row
                : 0u;

            lastVisibleRow.Should().Be(expectedLastRow,
                $"summary and full viewport should agree on last row when topRow={topRow}");

            // Confirm outline groups also match (both empty when no row outline levels set).
            outlineGroups.Count.Should().Be(fullViewport.RowOutlineGroups.Count,
                $"outline group count should match when topRow={topRow}");
        }
    }

    [Fact]
    public void ComputeRowMetricsSummary_ReturnsOutlineGroupsMatchingFullViewport()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        sheet.RowOutlineLevels[2] = 1;
        sheet.RowOutlineLevels[3] = 1;
        var svc = new ViewportService();
        var request = new ViewportRequest(TopRow: 1, LeftCol: 1, AvailableHeight: 200, AvailableWidth: 400);

        var (_, outlineGroups) = svc.ComputeRowMetricsSummary(workbook, sheet.Id, request);
        var fullViewport = svc.GetViewport(workbook, sheet.Id, request);

        outlineGroups.Should().BeEquivalentTo(fullViewport.RowOutlineGroups,
            "ComputeRowMetricsSummary row outline groups must match the full viewport");
    }

    [Fact]
    public void ComputeRowMetricsSummary_ReturnsZeroLastRowForMissingSheet()
    {
        var workbook = new Workbook("test");
        var svc = new ViewportService();
        var bogusId = new SheetId(Guid.NewGuid());
        var request = new ViewportRequest(TopRow: 1, LeftCol: 1, AvailableHeight: 200, AvailableWidth: 400);

        var (lastVisibleRow, outlineGroups) = svc.ComputeRowMetricsSummary(workbook, bogusId, request);

        lastVisibleRow.Should().Be(0u);
        outlineGroups.Should().BeEmpty();
    }
}
