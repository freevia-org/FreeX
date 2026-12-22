using FluentAssertions;
using FreeX.App.Presentation.Rendering;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.Rendering;

public sealed class SplitPaneOverlapGeometryTests
{
    [Fact]
    public void ProjectMetrics_OptionPreservesOverlappingMainBands()
    {
        var viewport = CreateViewport();

        ViewportGeometryPlanner.ProjectRows(viewport, includeOverlappingMainMetrics: true)
            .Select(metric => metric.Row).Should().Equal(1, 2, 1, 2, 3);
        ViewportGeometryPlanner.ProjectColumns(viewport, includeOverlappingMainMetrics: true)
            .Select(metric => metric.Col).Should().Equal(1, 2, 1, 2, 3);

        ViewportGeometryPlanner.ProjectRows(viewport).Select(metric => metric.Row).Should().Equal(1, 2, 3);
        ViewportGeometryPlanner.ProjectColumns(viewport).Select(metric => metric.Col).Should().Equal(1, 2, 3);
    }

    [Theory]
    [InlineData(55, 25, 1, 1)]
    [InlineData(125, 25, 1, 1)]
    [InlineData(55, 55, 1, 1)]
    [InlineData(125, 55, 1, 1)]
    [InlineData(175, 70, 2, 2)]
    [InlineData(215, 90, 3, 3)]
    public void SequentialHitTest_UsesTheBandUnderThePointer(
        double x, double y, uint row, uint column)
    {
        var sheet = SheetId.New();
        var settings = new ViewportGeometrySettings(
            40, 20,
            MetricPlacement: ViewportMetricPlacement.Sequential,
            IncludeOverlappingSplitMetrics: true);

        ViewportGeometryPlanner.HitTestCell(CreateViewport(), sheet, new LayoutPoint(x, y), settings)
            .Should().Be(new CellAddress(sheet, row, column));
    }

    [Fact]
    public void SequentialHitTest_DefaultKeepsExistingProjection()
    {
        var sheet = SheetId.New();
        var settings = new ViewportGeometrySettings(40, 20, MetricPlacement: ViewportMetricPlacement.Sequential);

        ViewportGeometryPlanner.HitTestCell(CreateViewport(), sheet, new LayoutPoint(125, 55), settings)
            .Should().Be(new CellAddress(sheet, 3, 3));
    }

    [Fact]
    public void VisibleRangeBounds_DoNotBridgeUnselectedSlotsBetweenBands()
    {
        var sheet = SheetId.New();
        var cell = new CellAddress(sheet, 2, 2);
        var settings = new ViewportGeometrySettings(
            40, 20, MetricPlacement: ViewportMetricPlacement.Sequential, IncludeOverlappingSplitMetrics: true);

        ViewportGeometryPlanner.TryGetVisibleRangeBounds(CreateViewport(), new GridRange(cell, cell), settings, out var bounds)
            .Should().BeTrue();
        bounds.Should().Be(new LayoutRect(70, 30, 40, 20));
    }

    private static ViewportModel CreateViewport() =>
        new(
            [],
            [new RowMetric(1, 10, 0), new RowMetric(2, 20, 10), new RowMetric(3, 20, 30)],
            [new ColMetric(1, 30, 0), new ColMetric(2, 40, 30), new ColMetric(3, 40, 70)],
            SplitPanes: new SplitPaneState(
                3, 3,
                [new RowMetric(1, 10, 0), new RowMetric(2, 20, 10)],
                [new ColMetric(1, 30, 0), new ColMetric(2, 40, 30)]));
}
