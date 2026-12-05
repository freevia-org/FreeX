using System.Text.Json;
using FreeW.App.Presentation.DocumentView;

namespace FreeW.App.Presentation.Tests;

public sealed class TableIntrinsicWidthRequirementsTests
{
    [Fact]
    public void ChildRequirementsDoNotResolveItsTablePercentageAgainstAnUnknownParentWidth()
    {
        var table = Create(); table.PreferredWidthPercent = 50; var before = JsonSerializer.Serialize(table);
        var widths = TableColumnLayoutPlanner.MeasureIntrinsicWidthRequirements(table,
            [new(0, 0, 10, 40), new(0, 1, 10, 120)])!.Value;
        widths.MinimumRequiredWidthDip.Should().Be(20);
        widths.NaturalWidthDip.Should().Be(160);
        widths.PreferredWidthDip.Should().Be(0, "a table percentage needs its assigned containing region");
        JsonSerializer.Serialize(table).Should().Be(before);
    }

    [Fact]
    public void ContainingRegionAndIndentReducedAvailableWidthAreIndependentInputs()
    {
        var table = Create(); table.PreferredWidthPercent = 50; var before = JsonSerializer.Serialize(table);
        var plan = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 300,
            [new(0, 0, 10, 10), new(0, 1, 10, 10)], containingWidthDip: 400)!;
        plan.ColumnWidthsDip.Should().Equal(50, 150);
        plan.PreferredWidthDip.Should().Be(200);
        JsonSerializer.Serialize(table).Should().Be(before);
    }

    [Fact]
    public void NaturalPercentageRequirementsGrowBeforeTheUsedWidthIsCapped()
    {
        var table = Create(); var before = JsonSerializer.Serialize(table);
        TableCellIntrinsicWidth[] cells = [new(0, 0, 10, 80), new(0, 1, 10, 40)];
        var widths = TableColumnLayoutPlanner.MeasureIntrinsicWidthRequirements(table, cells)!.Value;
        // 80/.25 = 320; no authored overall width is present. The other column can keep its 75% share.
        widths.NaturalWidthDip.Should().BeApproximately(320, 1e-8);
        var uncapped = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 600, cells)!;
        uncapped.ColumnWidthsDip[0].Should().BeApproximately(80, 1e-8);
        uncapped.ColumnWidthsDip[1].Should().BeApproximately(240, 1e-8);
        var capped = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 100, cells)!;
        capped.NaturalWidthDip.Should().BeApproximately(320, 1e-8);
        capped.ColumnWidthsDip.Should().Equal(25, 75);
        JsonSerializer.Serialize(table).Should().Be(before);
    }

    [Fact]
    public void ContradictoryPercentagesStaySoftRatherThanCreatingInfiniteNaturalRequirements()
    {
        var table = Create();
        foreach (var cell in table.Rows[0].Cells) cell.PreferredWidth = new(TableCellWidthKind.Percent, 90);
        var before = JsonSerializer.Serialize(table);
        TableCellIntrinsicWidth[] cells = [new(0, 0, 10, 40), new(0, 1, 10, 40)];
        var widths = TableColumnLayoutPlanner.MeasureIntrinsicWidthRequirements(table, cells)!.Value;
        double.IsFinite(widths.NaturalWidthDip).Should().BeTrue();
        widths.NaturalWidthDip.Should().BeGreaterThanOrEqualTo(widths.MinimumRequiredWidthDip);
        var plan = TableColumnLayoutPlanner.BuildIntrinsicAutoFitWidths(table, 100, cells)!;
        plan.ColumnWidthsDip.Should().OnlyContain(value => double.IsFinite(value) && value >= 10);
        plan.ColumnWidthsDip.Sum().Should().BeLessThanOrEqualTo(100);
        JsonSerializer.Serialize(table).Should().Be(before);
    }

    private static Table Create()
    {
        var table = Table.Create(1, 2); table.AutoFit = AutoFitMode.Contents;
        table.Rows[0].Cells[0].PreferredWidth = new(TableCellWidthKind.Percent, 25);
        table.Rows[0].Cells[1].PreferredWidth = new(TableCellWidthKind.Percent, 75);
        return table;
    }
}
