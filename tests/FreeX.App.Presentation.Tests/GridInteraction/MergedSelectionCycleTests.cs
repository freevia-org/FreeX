using FluentAssertions;
using FreeX.App.Presentation.GridInteraction;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.GridInteraction;

public sealed class MergedSelectionCycleTests
{
    [Theory]
    [InlineData(GridSelectionCycleKey.Tab, true, 2u, 2u, 2u, 4u)]
    [InlineData(GridSelectionCycleKey.Tab, false, 2u, 4u, 2u, 2u)]
    [InlineData(GridSelectionCycleKey.Enter, true, 2u, 2u, 4u, 2u)]
    [InlineData(GridSelectionCycleKey.Enter, false, 4u, 2u, 2u, 2u)]
    [InlineData(GridSelectionCycleKey.Tab, true, 3u, 1u, 3u, 4u)]
    [InlineData(GridSelectionCycleKey.Enter, true, 1u, 3u, 4u, 3u)]
    public void Cycle_VisitsMergedAnchorOnly(
        GridSelectionCycleKey key, bool forward, uint row, uint col, uint expectedRow, uint expectedCol)
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        CellAddress At(uint r, uint c) => new(sheet.Id, r, c);
        sheet.AddMergedRegion(new GridRange(At(2, 2), At(3, 3)));
        var selection = new GridRange(At(1, 1), At(4, 4));

        GridSelectionNavigationPlanner.PlanCycle(sheet, selection, null, At(row, col), key, forward)!
            .Value.Target.Should().Be(At(expectedRow, expectedCol));
    }

    [Fact]
    public void Cycle_SkipsLargeMergeAcrossEntireSelectionWidth()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Sheet1");
        CellAddress At(uint r, uint c) => new(sheet.Id, r, c);
        sheet.AddMergedRegion(new GridRange(At(2, 2), At(999999, 3)));
        var selection = new GridRange(At(2, 2), At(1000000, 3));

        GridSelectionNavigationPlanner.PlanCycle(sheet, selection, null, At(2, 2), GridSelectionCycleKey.Tab, true)!
            .Value.Target.Should().Be(At(1000000, 2));
        GridSelectionNavigationPlanner.PlanCycle(sheet, selection, null, At(1000000, 2), GridSelectionCycleKey.Tab, false)!
            .Value.Target.Should().Be(At(2, 2));
    }
}
