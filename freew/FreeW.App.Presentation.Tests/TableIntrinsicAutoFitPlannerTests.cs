using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class TableIntrinsicAutoFitPlannerTests
{
    [Fact]
    public void BreakableMaximumDoesNotBecomeANonbreakingMinimum()
    {
        var table = CreateTable(1, 2);
        table.PreferredWidthPt = 150;

        var plan = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 400,
            [new(0, 0, 50, 200), new(0, 1, 50, 50)])!;

        plan.ContentMinimaSatisfied.Should().BeTrue();
        plan.RequiresForcedWrapping.Should().BeFalse();
        plan.ColumnWidthsDip.Should().OnlyContain(width => width >= 50);
        plan.ColumnWidthsDip[0].Should().BeLessThan(200);
        plan.ColumnWidthsDip.Sum().Should().BeApproximately(200, 0.001);
        table.PreferredWidthPt.Should().Be(150);
        table.AutoFit.Should().Be(AutoFitMode.Contents);
    }

    [Fact]
    public void MergedOwnerInsetsAreAddedOnceRatherThanOncePerGridColumn()
    {
        var table = CreateTable(1, 1);
        var cell = table.Rows[0].Cells[0];
        cell.GridSpan = 2;
        var paragraph = cell.Paragraphs.Single();

        var plan = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 400,
            [new(0, 0, 80, 80, LeftInsetDip: 3, RightInsetDip: 7)])!;

        plan.ColumnWidthsDip.Count.Should().Be(2);
        plan.ColumnWidthsDip.Sum().Should().BeApproximately(90, 0.001);
        plan.RequiresForcedWrapping.Should().BeFalse();
        table.Rows[0].Cells.Should().ContainSingle().Which.Should().BeSameAs(cell);
        cell.GridSpan.Should().Be(2);
        cell.Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
        cell.Margins.Should().BeNull("measurement insets are not authored into the source");
    }

    [Fact]
    public void NaturalMergedDeficitStillGoesToTheWidestSpannedColumn()
    {
        var table = CreateTable(2, 3);
        table.Rows[0].Cells.RemoveAt(1);
        table.Rows[0].Cells[0].GridSpan = 2;

        var plan = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 400,
            [new(0, 0, 200, 200), new(0, 1, 40, 40),
             new(1, 0, 100, 100), new(1, 1, 40, 40), new(1, 2, 40, 40)])!;

        plan.ColumnWidthsDip.Should().Equal(160, 40, 40);
        plan.RequiresForcedWrapping.Should().BeFalse();
        table.ColumnWidthsPt.Should().BeEmpty();
        table.Rows[0].Cells[0].GridSpan.Should().Be(2);
    }

    [Fact]
    public void OverlappingMergedMinimaRedistributeBeforeDeclaringThePageInfeasible()
    {
        var table = CreateTable(2, 2);
        table.Rows[0].Cells[0].GridSpan = 2;
        table.Rows[1].Cells[1].GridSpan = 2;
        table.ColumnWidthsPt.AddRange([150, 0, 150]);
        table.PreferredWidthPt = 150;

        var plan = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 200,
            [new(0, 0, 200, 200), new(0, 1, 0, 0),
             new(1, 0, 0, 0), new(1, 1, 200, 200)])!;

        plan.ColumnWidthsDip.Count.Should().Be(3);
        plan.ColumnWidthsDip.Take(2).Sum().Should().BeGreaterThanOrEqualTo(200);
        plan.ColumnWidthsDip.Skip(1).Sum().Should().BeGreaterThanOrEqualTo(200);
        plan.ColumnWidthsDip.Sum().Should().BeLessThanOrEqualTo(200);
        plan.RequiresForcedWrapping.Should().BeFalse();
        table.ColumnWidthsPt.Should().Equal(150, 0, 150);
        table.PreferredWidthPt.Should().Be(150);
    }

    [Fact]
    public void PageCapReportsForcedWrappingWhenNonbreakingMinimaCannotFit()
    {
        var table = CreateTable(1, 2);
        table.PreferredWidthPt = 150;

        var plan = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 200,
            [new(0, 0, 200, 200), new(0, 1, 50, 50)])!;

        plan.RequiresForcedWrapping.Should().BeTrue();
        plan.ContentMinimaSatisfied.Should().BeFalse();
        plan.ColumnWidthsDip.Sum().Should().BeApproximately(200, 0.001);
        plan.ColumnWidthsDip.Should().OnlyContain(width => double.IsFinite(width) && width >= 0);
        plan.ColumnWidthsDip[0].Should().BeLessThan(200);
        table.PreferredWidthPt.Should().Be(150);
        table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Paragraphs)
            .Select(paragraph => paragraph.PlainText).Should().Equal("", "");
    }

    [Fact]
    public void GridBeforeUsesLogicalColumnsWithoutRetargetingThePhysicalMeasurement()
    {
        var table = CreateTable(1, 1);
        table.Rows[0].GridBefore = 1;
        table.ColumnWidthsPt.AddRange([30, 50]);

        var plan = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 400, [new(0, 0, 20, 20)])!;

        plan.ColumnWidthsDip.Count.Should().Be(2);
        plan.ColumnWidthsDip[0].Should().BeApproximately(PageLayout.PointsToDip(30), 0.001);
        plan.ColumnWidthsDip[1].Should().BeApproximately(PageLayout.PointsToDip(50), 0.001);
        plan.RequiresForcedWrapping.Should().BeFalse();
        table.Rows[0].GridBefore.Should().Be(1);
        table.Rows[0].Cells.Should().ContainSingle();
    }

    [Theory]
    [InlineData(-1d, 20d, 0d, 0d)]
    [InlineData(10d, -1d, 0d, 0d)]
    [InlineData(21d, 20d, 0d, 0d)]
    [InlineData(10d, 20d, -1d, 0d)]
    [InlineData(10d, 20d, 0d, -1d)]
    [InlineData(double.NaN, 20d, 0d, 0d)]
    [InlineData(10d, double.PositiveInfinity, 0d, 0d)]
    [InlineData(10d, 20d, double.NaN, 0d)]
    [InlineData(10d, 20d, 0d, double.PositiveInfinity)]
    [InlineData(double.MaxValue, double.MaxValue, double.MaxValue, 0d)]
    public void InvalidIntrinsicExtentsAreRejectedBeforeReturningGeometry(double minimum, double maximum, double left, double right)
    {
        var table = CreateTable(1, 1);
        var paragraph = table.Rows[0].Cells[0].Paragraphs.Single();
        Action allocate = () => TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 400,
            [new(0, 0, minimum, maximum, left, right)]);

        allocate.Should().Throw<ArgumentException>();
        table.Rows[0].Cells[0].Paragraphs.Should().ContainSingle().Which.Should().BeSameAs(paragraph);
        table.ColumnWidthsPt.Should().BeEmpty();
    }

    [Theory]
    [InlineData(-1d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void InvalidAvailableWidthIsRejected(double available)
    {
        Action allocate = () => TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(
            CreateTable(1, 1), available, [new(0, 0, 10, 20)]);

        allocate.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(1, 0)]
    [InlineData(0, 2)]
    public void MeasurementMustAddressAnActualPhysicalCell(int row, int cell)
    {
        Action allocate = () => TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(
            CreateTable(1, 2), 400, [new(row, cell, 10, 20)]);

        allocate.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void DuplicatePhysicalMeasurementsAreRejected()
    {
        Action allocate = () => TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(
            CreateTable(1, 1), 400, [new(0, 0, 10, 20), new(0, 0, 10, 20)]);

        allocate.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void MissingVisibleCellMeasurementIsNotSilentlyTreatedAsEmptyContent()
    {
        Action allocate = () => TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(
            CreateTable(1, 2), 400, [new(0, 0, 10, 20)]);

        allocate.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void LogicalGridAllocationKeepsTheExistingBound()
    {
        var table = CreateTable(1, 1);
        table.ColumnWidthsPt.AddRange(Enumerable.Repeat(1d, TableColumnLayoutPlanner.MaximumLaidOutColumns + 1));
        Action allocate = () => TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 400, [new(0, 0, 10, 20)]);

        allocate.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void NonContentsAndVerticalTextKeepTheExistingUnsupportedModeGate()
    {
        var table = CreateTable(1, 1);
        table.AutoFit = AutoFitMode.Fixed;
        TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 400, [new(0, 0, 10, 20)]).Should().BeNull();
        table.AutoFit = AutoFitMode.Contents;
        table.Rows[0].Cells[0].TextDirection = CellTextDirection.Rotate90;
        TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 400, [new(0, 0, 10, 20)]).Should().BeNull();
    }

    [Fact]
    public void EmptyGridHasNoContentMinimaToViolate()
    {
        var table = new Table { AutoFit = AutoFitMode.Contents };

        var plan = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 0, [])!;

        plan.ColumnWidthsDip.Should().BeEmpty();
        plan.RequiresForcedWrapping.Should().BeFalse();
    }

    [Fact]
    public void ParentCanReadChildRequirementsWithoutInferringThemFromCappedWidths()
    {
        var child = CreateTable(1, 1);
        child.PreferredWidthPt = 150;

        var plan = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(child, 100, [new(0, 0, 180, 300)])!;

        plan.RequiresForcedWrapping.Should().BeTrue();
        plan.ColumnWidthsDip.Sum().Should().BeApproximately(100, 0.001);
        plan.MinimumRequiredWidthDip.Should().Be(180);
        plan.NaturalWidthDip.Should().Be(300);
        plan.PreferredWidthDip.Should().BeApproximately(200, 0.001);
        child.PreferredWidthPt.Should().Be(150);
        child.AutoFit.Should().Be(AutoFitMode.Contents);
    }

    private static Table CreateTable(int rows, int columns)
    {
        var table = Table.Create(rows, columns);
        table.AutoFit = AutoFitMode.Contents;
        return table;
    }
}
