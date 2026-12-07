using FluentAssertions;
using FreeX.Core.Model;

namespace FreeX.App.Services.Tests;

public sealed class ScreenPictureViewportPlannerTests
{
    [Fact]
    public void TryPlan_RejectsHugeCellRangesBeforeAskingForMetrics()
    {
        var sheetId = SheetId.New();
        var range = new GridRange(
            new CellAddress(sheetId, 1, 1),
            new CellAddress(sheetId, CellAddress.MaxRow, 1));
        var measured = false;

        var accepted = ScreenPictureViewportPlanner.TryPlan(
            _ =>
            {
                measured = true;
                return (80, 20, 1, 1);
            },
            range,
            zoomFactor: 1,
            minimumColumnWidthDip: 0,
            minimumRowHeightDip: 0,
            out _);

        accepted.Should().BeFalse();
        measured.Should().BeFalse("the raw cell-slot guard runs before any viewport work");
    }

    [Fact]
    public void TryPlan_UsesMetricExtentsZoomAndAvaloniaMinimums()
    {
        var sheetId = SheetId.New();
        var range = new GridRange(new CellAddress(sheetId, 4, 3), new CellAddress(sheetId, 7, 5));

        var accepted = ScreenPictureViewportPlanner.TryPlan(
            _ => (Width: 90.25, Height: 40.1, VisibleRows: 4, VisibleColumns: 3),
            range,
            zoomFactor: 1.5,
            minimumColumnWidthDip: 0,
            minimumRowHeightDip: 0,
            out var plan);

        accepted.Should().BeTrue();
        plan.WidthDip.Should().Be(90.25);
        plan.HeightDip.Should().Be(40.1);
        plan.PixelWidth.Should().Be(136);
        plan.PixelHeight.Should().Be(61);

        ScreenPictureViewportPlanner.TryPlan(
                _ => (Width: 0.1, Height: 0.1, VisibleRows: 4, VisibleColumns: 3),
                range,
                zoomFactor: 1,
                minimumColumnWidthDip: 2,
                minimumRowHeightDip: 2,
                out var minimumPlan)
            .Should().BeTrue();
        minimumPlan.PixelWidth.Should().Be(6);
        minimumPlan.PixelHeight.Should().Be(8);
    }

    [Fact]
    public void TryPlan_RejectsOutputDimensionsAndCellSlotsAboveBounds()
    {
        var sheetId = SheetId.New();
        var range = new GridRange(new CellAddress(sheetId, 1, 1), new CellAddress(sheetId, 10, 10));

        ScreenPictureViewportPlanner.TryPlan(
                _ => (Width: 9_000, Height: 20, VisibleRows: 10, VisibleColumns: 10),
                range,
                zoomFactor: 1,
                minimumColumnWidthDip: 0,
                minimumRowHeightDip: 0,
                out _)
            .Should().BeFalse("the longest bitmap axis is bounded before rasterization");

        ScreenPictureViewportPlanner.TryPlan(
                _ => (Width: 800, Height: 800, VisibleRows: 501, VisibleColumns: 500),
                range,
                zoomFactor: 1,
                minimumColumnWidthDip: 0,
                minimumRowHeightDip: 0,
                out _)
            .Should().BeFalse("metric slot count is bounded even when the source range is smaller");
    }

    [Fact]
    public void BuildRequest_UsesBoundedRangeMetricsAndDisablesViewportChrome()
    {
        var sheetId = SheetId.New();
        var range = new GridRange(new CellAddress(sheetId, 10, 5), new CellAddress(sheetId, 12, 8));
        var plan = new ScreenPictureViewportPlan(range, 180, 60, 180, 60, 3, 4);

        var request = ScreenPictureViewportPlanner.BuildRequest(plan);

        request.TopRow.Should().Be(10);
        request.LeftCol.Should().Be(5);
        request.AvailableHeight.Should().Be(59.99);
        request.AvailableWidth.Should().Be(179.99);
        request.IncludeObjects.Should().BeTrue("screen copies retain chart source cells and drawing layers");
        request.FrozenRowsOverride.Should().Be(0);
        request.FrozenColsOverride.Should().Be(0);
        request.SplitOverride.Should().Be(new SplitPaneStateOverride(null, null));
        request.ShowOutlineSymbolsOverride.Should().BeFalse();
        request.IncludeDrawingObjectBounds.Should().BeTrue();
    }

    [Fact]
    public void TrimToRange_KeepsAnchoredObjectsInsideRangeAndChartSourcesOutsideIt()
    {
        var sheetId = SheetId.New();
        var range = new GridRange(new CellAddress(sheetId, 10, 5), new CellAddress(sheetId, 12, 8));
        var inside = new DrawingObjectBounds(SelectionPaneObjectKind.Shape, Guid.NewGuid(), "inside", 10, 5, 0, 0, 20, 20);
        var trailingRow = new DrawingObjectBounds(SelectionPaneObjectKind.Picture, Guid.NewGuid(), "trailing-row", 13, 5, 0, 0, 20, 20);
        var trailingColumn = new DrawingObjectBounds(SelectionPaneObjectKind.TextBox, Guid.NewGuid(), "trailing-column", 10, 9, 0, 0, 20, 20);
        var chartSource = new ChartDataCell(sheetId, 200, 3, "source");
        var viewport = new ViewportModel(
            Cells: [],
            RowMetrics: [new RowMetric(10, 20, 0), new RowMetric(13, 20, 20)],
            ColMetrics: [new ColMetric(5, 40, 0), new ColMetric(9, 40, 40)],
            ChartDataCells: [chartSource],
            DrawingObjects: [inside, trailingRow, trailingColumn]);

        var trimmed = ScreenPictureViewportPlanner.TrimToRange(viewport, range);

        trimmed.DrawingObjects.Should().ContainSingle().Which.Should().BeSameAs(inside);
        trimmed.ChartDataCells.Should().ContainSingle().Which.Should().BeSameAs(chartSource,
            "charts may draw over the selected range while sourcing cells elsewhere in the workbook");
    }
}
