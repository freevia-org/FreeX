using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class TableColumnLayoutPlannerTests
{
    [Fact]
    public void AllocateColumnWidthsPreservesDeclarationsAndDistributesMissingWidth()
    {
        var table = Table.Create(1, 3);
        table.ColumnWidthsPt.AddRange([60, 0, 0]);

        TableColumnLayoutPlanner.AllocateColumnWidths(table, 3, availableWidthDip: 200)
            .Should().Equal(80, 60, 60);
    }

    [Fact]
    public void AllocateColumnWidthsScalesOversizedAuthoredGeometryToAvailableWidth()
    {
        var table = Table.Create(1, 2);
        table.ColumnWidthsPt.AddRange([150, 150]);

        TableColumnLayoutPlanner.AllocateColumnWidths(table, 2, availableWidthDip: 200)
            .Should().Equal(100, 100);
    }

    [Fact]
    public void ContentAutoFitAppliesMeasuredSingleAndSpanningRequirements()
    {
        var table = Table.Create(1, 3);
        table.AutoFit = AutoFitMode.Contents;
        table.Rows[0].Cells[0].GridSpan = 2;
        var measurements = new[]
        {
            new TableCellContentMeasurement(0, 0, 100),
            new TableCellContentMeasurement(0, 1, 30),
            new TableCellContentMeasurement(0, 2, 500)
        };

        var widths = TableColumnLayoutPlanner.BuildContentAutoFitWidths(
            table,
            availableWidthDip: 1000,
            measurements)!;

        widths.Should().HaveCount(4, "the first physical cell occupies two logical columns");
        widths.Take(2).Sum().Should().BeGreaterThanOrEqualTo(128);
        widths[2].Should().Be(44);
        widths[3].Should().Be(514, "the final physical cell's measurement must not be dropped");
        widths.Sum().Should().Be(686);
    }

    [Fact]
    public void ContentAutoFitPreservesOmittedGridAndSpanningCellRequirements()
    {
        var table = Table.Create(1, 2);
        table.AutoFit = AutoFitMode.Contents;
        var row = table.Rows.Single(); row.GridBefore = 1; row.Cells[0].GridSpan = 2;
        var cells = row.Cells.ToArray();
        var widths = TableColumnLayoutPlanner.BuildContentAutoFitWidths(
            table, 1000, [new(0, 0, 100), new(0, 1, 30)])!;

        widths.Should().Equal(14, 114, 14, 44);
        row.GridBefore.Should().Be(1); row.Cells.Should().Equal(cells);
        row.Cells[0].GridSpan.Should().Be(2);
    }

    [Fact]
    public void BothWidthAllocatorsBoundHostileLogicalGridCounts()
    {
        var table = Table.Create(1, 5); table.AutoFit = AutoFitMode.Contents;
        var row = table.Rows.Single(); row.GridBefore = int.MaxValue;
        foreach (var cell in row.Cells) cell.GridSpan = int.MaxValue;
        var limit = TableColumnLayoutPlanner.MaximumLaidOutColumns;
        TableGridProjection.TableWidth(table).Should().BeGreaterThan(limit);
        var fixedWidths = TableColumnLayoutPlanner.AllocateColumnWidths(table, int.MaxValue, 1000);
        var contentWidths = TableColumnLayoutPlanner.BuildContentAutoFitWidths(table, 1000, [])!;

        fixedWidths.Should().HaveCount(limit); contentWidths.Should().HaveCount(limit);
        fixedWidths.Should().OnlyContain(width => double.IsFinite(width) && width >= 0);
        contentWidths.Should().OnlyContain(width => double.IsFinite(width) && width >= 0);
        fixedWidths.Sum().Should().BeApproximately(1000, 0.001);
        contentWidths.Sum().Should().BeApproximately(1000, 0.001);
        row.GridBefore.Should().Be(int.MaxValue); row.Cells.Should().OnlyContain(cell => cell.GridSpan == int.MaxValue);
    }

    [Fact]
    public void ContentAutoFitRejectsVerticalTextAndHonorsPreferredTableWidth()
    {
        var table = Table.Create(1, 2);
        table.AutoFit = AutoFitMode.Contents;
        table.Rows[0].Cells[0].TextDirection = CellTextDirection.Rotate90;

        TableColumnLayoutPlanner.BuildContentAutoFitWidths(table, 400, [])
            .Should().BeNull();

        table.Rows[0].Cells[0].TextDirection = CellTextDirection.Horizontal;
        table.PreferredWidthPt = 150;
        var widths = TableColumnLayoutPlanner.BuildContentAutoFitWidths(
            table,
            availableWidthDip: 400,
            [new(0, 0, 100), new(0, 1, 50)])!;
        widths.Sum().Should().BeApproximately(200, 0.001);
        TableColumnLayoutPlanner.ResolveTableWidthDip(table).Should().BeApproximately(200, 0.001);
    }
}
