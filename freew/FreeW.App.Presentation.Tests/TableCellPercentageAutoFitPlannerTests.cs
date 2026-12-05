using System.Text.Json;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class TableCellPercentageAutoFitPlannerTests
{
    [Fact]
    public void CellPercentagesUseTheReturnedTableWidthInsteadOfTheContainingWidth()
    {
        var table = Create(150); var before = Snapshot(table);
        var plan = Plan(table, 600, [new(0, 0, 10, 10), new(0, 1, 10, 10)]);
        plan.ColumnWidthsDip.Sum().Should().BeApproximately(200, 1e-8);
        Shares(plan, .25, .75); Snapshot(table).Should().Be(before);
    }

    [Fact]
    public void PhysicalCellInsetsAreIncludedOnceInsideThePercentagePreference()
    {
        var table = Create(150); var before = Snapshot(table);
        var plan = Plan(table, 600, [new(0, 0, 10, 10, 7, 3), new(0, 1, 10, 10, 4, 6)]);
        Shares(plan, .25, .75);
        plan.ColumnWidthsDip[0].Should().BeApproximately(50, 1e-8);
        Snapshot(table).Should().Be(before);
    }

    [Fact]
    public void MinimumDrivenGrowthKeepsFeasibleSharesAndEveryMeasuredMinimum()
    {
        var table = Create(30); var before = Snapshot(table);
        var plan = Plan(table, 600, [new(0, 0, 80, 80), new(0, 1, 240, 240)]);
        plan.ColumnWidthsDip.Sum().Should().BeGreaterThan(40);
        plan.ColumnWidthsDip[0].Should().BeGreaterThanOrEqualTo(80);
        plan.ColumnWidthsDip[1].Should().BeGreaterThanOrEqualTo(240);
        // Both independently supplied minima have the authored ratio; no conflict tie-break is assumed.
        Shares(plan, .25, .75); Snapshot(table).Should().Be(before);
    }

    [Fact]
    public void AvailableWidthCapReevaluatesPreferencesAgainstTheCappedUsedWidth()
    {
        var table = Create(600); var before = Snapshot(table);
        var plan = Plan(table, 400, [new(0, 0, 10, 10), new(0, 1, 10, 10)]);
        plan.ColumnWidthsDip.Sum().Should().BeApproximately(400, 1e-8);
        Shares(plan, .25, .75); Snapshot(table).Should().Be(before);
    }

    [Fact]
    public void CompatiblePointAndPercentagePreferencesKeepTheirOwnUnits()
    {
        var table = Create(300); table.Rows[0].Cells[0].PreferredWidth = new(TableCellWidthKind.Points, 75);
        var before = Snapshot(table);
        var plan = Plan(table, 600, [new(0, 0, 10, 10), new(0, 1, 10, 10)]);
        plan.ColumnWidthsDip.Should().Equal(100, 300);
        Snapshot(table).Should().Be(before);
    }

    [Fact]
    public void APercentageOnAMergedCellConstrainsTheCompleteLogicalSpan()
    {
        var table = Create(300); table.Rows[0].Cells[0].GridSpan = 2;
        var before = Snapshot(table);
        var plan = Plan(table, 600, [new(0, 0, 10, 10, 3, 7), new(0, 1, 10, 10)]);
        plan.ColumnWidthsDip.Count.Should().Be(3);
        plan.ColumnWidthsDip.Take(2).Sum().Should().BeApproximately(plan.ColumnWidthsDip.Sum() / 4, 1e-8);
        plan.ColumnWidthsDip[2].Should().BeApproximately(plan.ColumnWidthsDip.Sum() * .75, 1e-8);
        Snapshot(table).Should().Be(before);
    }

    [Fact]
    public void GridBeforeParticipatesInTheOverallTableBaseWithoutChangingPhysicalCellIdentity()
    {
        var table = Create(300); table.Rows[0].GridBefore = 1;
        table.ColumnWidthsPt.AddRange([75, 75, 150]);
        table.Rows[0].Cells[0].PreferredWidth = new(TableCellWidthKind.Percent, 25);
        table.Rows[0].Cells[1].PreferredWidth = new(TableCellWidthKind.Percent, 50);
        var owner = table.Rows[0].Cells[0]; var before = Snapshot(table);
        var plan = Plan(table, 600, [new(0, 0, 10, 10), new(0, 1, 10, 10)]);
        plan.ColumnWidthsDip.Count.Should().Be(3);
        plan.ColumnWidthsDip[1].Should().BeApproximately(plan.ColumnWidthsDip.Sum() * .25, 1e-8);
        plan.ColumnWidthsDip[2].Should().BeApproximately(plan.ColumnWidthsDip.Sum() * .5, 1e-8);
        table.Rows[0].Cells[0].Should().BeSameAs(owner); Snapshot(table).Should().Be(before);
    }

    [Fact]
    public void VerticalMergeContinuationsDoNotBecomeAnotherPercentageOwner()
    {
        var table = Create(150); var next = Table.Create(1, 2).Rows[0]; table.Rows.Add(next);
        table.Rows[0].Cells[0].VerticalMerge = VerticalMergeState.Restart;
        next.Cells[0].VerticalMerge = VerticalMergeState.Continue;
        next.Cells[0].PreferredWidth = new(TableCellWidthKind.Percent, 99);
        var before = Snapshot(table);
        var plan = Plan(table, 600, [new(0, 0, 10, 10), new(0, 1, 10, 10), new(1, 1, 10, 10)]);
        Shares(plan, .25, .75); Snapshot(table).Should().Be(before);
    }

    [Fact]
    public void ChildTableUsesItsOwnUsedBaseWithAnIndependentParentInnerWidth()
    {
        var parent = Table.Create(1, 1); parent.AutoFit = AutoFitMode.Contents; parent.PreferredWidthPt = 300;
        var child = Create(120); parent.Rows[0].Cells[0].NestedTables.Add(child);
        parent.Rows[0].Cells[0].NestedTableParagraphOffsets.Add(0);
        var before = Snapshot(parent);
        var parentPlan = Plan(parent, 700, [new(0, 0, 20, 40, 40, 40)]);
        var parentInner = parentPlan.ColumnWidthsDip.Sum() - 80;
        parentInner.Should().BeApproximately(320, 1e-8);
        var childPlan = Plan(child, parentInner, [new(0, 0, 10, 10), new(0, 1, 10, 10)]);
        childPlan.ColumnWidthsDip.Sum().Should().BeApproximately(160, 1e-8);
        Shares(childPlan, .25, .75); Snapshot(parent).Should().Be(before);
    }

    [Fact]
    public void AutoNilAndUnsetDoNotAcquireAnAuthoredPointWidth()
    {
        foreach (var preference in new TableCellPreferredWidth?[] { null, new(TableCellWidthKind.Auto), new(TableCellWidthKind.Nil), new(TableCellWidthKind.Percent, 0) })
        {
            var table = Create(150); table.Rows[0].Cells[0].PreferredWidth = preference;
            var before = Snapshot(table);
            var plan = Plan(table, 600, [new(0, 0, 20, 40), new(0, 1, 20, 40)]);
            plan.ColumnWidthsDip.Should().OnlyContain(value => double.IsFinite(value) && value >= 20);
            Snapshot(table).Should().Be(before); table.Rows[0].Cells[0].WidthPt.Should().BeNull();
        }
    }

    [Fact]
    public void ConflictingRowsAndMoreThanOneHundredPercentRemainFiniteSoftPreferences()
    {
        var table = Create(150); table.Rows[0].Cells[0].PreferredWidth = new(TableCellWidthKind.Percent, 90);
        table.Rows[0].Cells[1].PreferredWidth = new(TableCellWidthKind.Percent, 90);
        var row = Table.Create(1, 2).Rows[0]; table.Rows.Add(row);
        row.Cells[0].PreferredWidth = new(TableCellWidthKind.Points, 100);
        row.Cells[1].PreferredWidth = new(TableCellWidthKind.Percent, 25);
        var before = Snapshot(table);
        var plan = Plan(table, 400, [new(0, 0, 20, 40), new(0, 1, 20, 40), new(1, 0, 20, 40), new(1, 1, 20, 40)]);
        // Exact Word tie-breaking remains witness-pending. Impossible percentages are not hard minima.
        plan.ColumnWidthsDip.Should().OnlyContain(value => double.IsFinite(value) && value >= 20);
        plan.ColumnWidthsDip.Sum().Should().BeLessThanOrEqualTo(400);
        plan.ContentMinimaSatisfied.Should().BeTrue(); Snapshot(table).Should().Be(before);
    }

    [Fact]
    public void FiniteExtremePercentageCannotPublishNonfiniteGeometryOrMutateTheSource()
    {
        var table = Create(150); table.Rows[0].Cells[0].PreferredWidth = new(TableCellWidthKind.Percent, double.MaxValue);
        var before = Snapshot(table);
        var plan = Plan(table, 400, [new(0, 0, 20, 40), new(0, 1, 20, 40)]);
        plan.ColumnWidthsDip.Should().OnlyContain(value => double.IsFinite(value) && value >= 20);
        plan.ColumnWidthsDip.Sum().Should().BeLessThanOrEqualTo(400); Snapshot(table).Should().Be(before);
    }

    private static Table Create(double tablePoints)
    {
        var table = Table.Create(1, 2); table.AutoFit = AutoFitMode.Contents; table.PreferredWidthPt = tablePoints;
        table.Rows[0].Cells[0].PreferredWidth = new(TableCellWidthKind.Percent, 25);
        table.Rows[0].Cells[1].PreferredWidth = new(TableCellWidthKind.Percent, 75);
        return table;
    }
    private static TableIntrinsicAutoFitPlan Plan(Table table, double containingWidth, TableCellIntrinsicWidth[] cells)
        => TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, containingWidth, cells)!;
    private static void Shares(TableIntrinsicAutoFitPlan plan, double first, double second)
    {
        var usedWidth = plan.ColumnWidthsDip.Sum();
        plan.ContentMinimaSatisfied.Should().BeTrue();
        plan.ColumnWidthsDip[0].Should().BeApproximately(usedWidth * first, 1e-8);
        plan.ColumnWidthsDip[1].Should().BeApproximately(usedWidth * second, 1e-8);
    }
    private static string Snapshot(Table table) => JsonSerializer.Serialize(table);
}
