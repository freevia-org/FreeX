using FluentAssertions;
using FreeX.App.Presentation.GridInteraction;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.GridInteraction;

public sealed class GridSelectionNavigationPlannerTests
{
    [Fact]
    public void ProtectedCycle_PreservesOriginalAreaAndWrapWhenSkippingOtherAreas()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Protected");
        var areas = new[]
        {
            Range(sheet, 1, 1, 1, 1), Range(sheet, 1, 3, 1, 3),
            Range(sheet, 1, 5, 1, 5), Range(sheet, 1, 7, 1, 7)
        };
        var unlocked = workbook.RegisterStyle(new CellStyle { Locked = false });
        sheet.SetStyleOnly(1, 3, unlocked);
        sheet.SetStyleOnly(1, 5, unlocked);
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Remove(SheetProtectionPermission.SelectUnlockedCells);

        var forward = GridSelectionNavigationPlanner.PlanSelectableCycle(
            workbook, sheet, areas[0], areas, areas[0].Start, GridSelectionCycleKey.Tab, true)!.Value;
        forward.Target.Should().Be(areas[3].Start);
        forward.SourceAreaIndex.Should().Be(0);
        forward.TargetAreaIndex.Should().Be(3);
        forward.MovedToAnotherArea.Should().BeTrue();
        forward.WrappedAcrossSelection.Should().BeFalse();

        var backward = GridSelectionNavigationPlanner.PlanSelectableCycle(
            workbook, sheet, areas[3], areas, areas[0].Start, GridSelectionCycleKey.Tab, false)!.Value;
        backward.Target.Should().Be(areas[3].Start);
        backward.SourceAreaIndex.Should().Be(0);
        backward.TargetAreaIndex.Should().Be(3);
        backward.WrappedAcrossSelection.Should().BeTrue();
    }

    [Fact]
    public void ProtectedCycle_SkipsLockedCellsAndWrapsAcrossAreas()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Protected");
        var first = Range(sheet, 1, 1, 1, 3);
        var second = Range(sheet, 3, 1, 3, 2);
        var a1 = first.Start;
        var c1 = first.End;
        var a3 = second.Start;
        var unlocked = workbook.RegisterStyle(new CellStyle { Locked = false });
        foreach (var address in new[] { a1, c1, a3 })
            sheet.SetStyleOnly(address.Row, address.Col, unlocked);
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Remove(SheetProtectionPermission.SelectLockedCells);
        GridRange[] areas = [first, second];

        CellAddress? Next(CellAddress current, bool forward) =>
            GridSelectionNavigationPlanner.PlanSelectableCycle(workbook, sheet, first, areas,
                current, GridSelectionCycleKey.Tab, forward)?.Target;

        Next(a1, true).Should().Be(c1);
        Next(c1, true).Should().Be(a3);
        Next(a3, true).Should().Be(a1);
        Next(a1, false).Should().Be(a3);
        Next(a3, false).Should().Be(c1);
    }

    [Fact]
    public void ProtectedCycle_WholeColumnFindsSparseUnlockedCells()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Protected");
        var range = Range(sheet, 1, 1, CellAddress.MaxRow, 1);
        var first = new CellAddress(sheet.Id, 1, 1);
        var last = new CellAddress(sheet.Id, CellAddress.MaxRow, 1);
        var unlocked = workbook.RegisterStyle(new CellStyle { Locked = false });
        sheet.SetStyleOnly(first.Row, first.Col, unlocked);
        sheet.SetStyleOnly(last.Row, last.Col, unlocked);
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Remove(SheetProtectionPermission.SelectLockedCells);
        GridSelectionNavigationPlanner.PlanSelectableCycle(workbook, sheet, range, null, first,
            GridSelectionCycleKey.Enter, true)!.Value.Target.Should().Be(last);
    }

    [Fact]
    public void ProtectedCycle_CompressedStyleRunsRespectTraversalOrder()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Protected");
        var unlocked = workbook.RegisterStyle(new CellStyle { Locked = false });
        sheet.SetStyleOnlyRuns([new StyleOnlyRun(2, 2, 1000, unlocked), new StyleOnlyRun(3, 5, 5, unlocked)]);
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Remove(SheetProtectionPermission.SelectLockedCells);
        var range = Range(sheet, 1, 1, 4, 1000);
        var current = new CellAddress(sheet.Id, 2, 5);
        GridSelectionNavigationPlanner.PlanSelectableCycle(workbook, sheet, range, null, current,
            GridSelectionCycleKey.Enter, true)!.Value.Target.Should().Be(new CellAddress(sheet.Id, 3, 5));
        GridSelectionNavigationPlanner.PlanSelectableCycle(workbook, sheet, range, null, current,
            GridSelectionCycleKey.Enter, false)!.Value.Target.Should().Be(new CellAddress(sheet.Id, 2, 4));
    }

    [Fact]
    public void ProtectedCycle_CompressedRunFindsVisibleUnlockedInterior()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Protected");
        var unlocked = workbook.RegisterStyle(new CellStyle { Locked = false });
        sheet.SetStyleOnlyRuns([new StyleOnlyRun(2, 2, 8, unlocked)]);
        sheet.HiddenCols.UnionWith([2, 8]);
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Remove(SheetProtectionPermission.SelectLockedCells);
        var range = Range(sheet, 1, 1, 3, 10);
        var current = new CellAddress(sheet.Id, 1, 5);

        GridSelectionNavigationPlanner.PlanSelectableCycle(workbook, sheet, range, null, current,
            GridSelectionCycleKey.Tab, true)!.Value.Target.Should().Be(new CellAddress(sheet.Id, 2, 3));
        GridSelectionNavigationPlanner.PlanSelectableCycle(workbook, sheet, range, null, current,
            GridSelectionCycleKey.Tab, false)!.Value.Target.Should().Be(new CellAddress(sheet.Id, 2, 7));
    }

    [Fact]
    public void ProtectedCycle_InheritedStylesRespectOverridesAndHiddenDimensions()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Protected");
        var unlocked = workbook.RegisterStyle(new CellStyle { Locked = false });
        var locked = workbook.RegisterStyle(new CellStyle { Locked = true, Bold = true });
        sheet.RowStyles[3] = unlocked;
        sheet.RowStyles[4] = locked;
        sheet.ColumnStyles[2] = unlocked;
        sheet.HiddenRows.Add(2);
        sheet.HiddenCols.Add(1);
        sheet.SetStyleOnly(3, 2, locked);
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Remove(SheetProtectionPermission.SelectLockedCells);
        var range = Range(sheet, 1, 1, 5, 4);

        foreach (var key in new[] { GridSelectionCycleKey.Tab, GridSelectionCycleKey.Enter })
        foreach (var forward in new[] { true, false })
        {
            var ordered = (key == GridSelectionCycleKey.Tab
                ? from row in Enumerable.Range(1, 5) from col in Enumerable.Range(1, 4) select (row, col)
                : from col in Enumerable.Range(1, 4) from row in Enumerable.Range(1, 5) select (row, col))
                .Where(p => p.row != 2 && p.col != 1)
                .Select(p => new CellAddress(sheet.Id, (uint)p.row, (uint)p.col))
                .ToArray();
            var selectable = ordered.Where(a => FreeX.Core.Commands.CommandGuards.CanSelectCell(workbook, sheet, a)).ToArray();
            foreach (var current in selectable)
            {
                var index = Array.IndexOf(ordered, current);
                var expected = (forward ? ordered.Skip(index + 1).Concat(ordered.Take(index + 1))
                                        : ordered.Take(index).Reverse().Concat(ordered.Skip(index).Reverse()))
                    .First(a => selectable.Contains(a));
                GridSelectionNavigationPlanner.PlanSelectableCycle(workbook, sheet, range, null, current, key, forward)!
                    .Value.Target.Should().Be(expected);
            }
        }
    }

    [Fact]
    public void ProtectedCycle_WholeColumnFindsInheritedStyleWithoutMaterializingCells()
    {
        var workbook = new Workbook();
        var sheet = workbook.AddSheet("Protected");
        var unlocked = workbook.RegisterStyle(new CellStyle { Locked = false });
        var locked = workbook.RegisterStyle(new CellStyle { Locked = true, Bold = true });
        sheet.ColumnStyles[2] = unlocked;
        sheet.RowStyles[1] = locked;
        sheet.HiddenRows.Add(2);
        sheet.IsProtected = true;
        sheet.ProtectionPermissions.Remove(SheetProtectionPermission.SelectLockedCells);
        var range = Range(sheet, 1, 1, CellAddress.MaxRow, 2);
        var current = new CellAddress(sheet.Id, 1, 1);

        GridSelectionNavigationPlanner.PlanSelectableCycle(workbook, sheet, range, null, current,
            GridSelectionCycleKey.Tab, true)!.Value.Target.Should().Be(new CellAddress(sheet.Id, 3, 2));
        GridSelectionNavigationPlanner.PlanSelectableCycle(workbook, sheet, range, null, current,
            GridSelectionCycleKey.Tab, false)!.Value.Target.Should().Be(new CellAddress(sheet.Id, CellAddress.MaxRow, 2));
    }

    [Fact]
    public void PlanCycle_TabAndEnter_AdvanceInTheirNativeTraversalOrder()
    {
        var sheet = CreateSheet();
        var range = Range(sheet, 2, 2, 3, 3);

        GridSelectionNavigationPlanner.PlanCycle(
                sheet,
                range,
                null,
                range.Start,
                GridSelectionCycleKey.Tab,
                forward: true)
            .Should().Be(new GridSelectionCyclePlan(
                new CellAddress(sheet.Id, 2, 3), 0, 0, false, false, false));

        GridSelectionNavigationPlanner.PlanCycle(
                sheet,
                range,
                null,
                range.Start,
                GridSelectionCycleKey.Enter,
                forward: true)
            .Should().Be(new GridSelectionCyclePlan(
                new CellAddress(sheet.Id, 3, 2), 0, 0, false, false, false));
    }

    [Fact]
    public void PlanCycle_MultiAreaForwardAndBackward_MoveInClickOrderAndReportWrap()
    {
        var sheet = CreateSheet();
        var first = Range(sheet, 1, 1, 1, 2);
        var second = Range(sheet, 1, 4, 1, 4);
        GridRange[] areas = [first, second];

        var forwardWrap = GridSelectionNavigationPlanner.PlanCycle(
            sheet,
            second,
            areas,
            second.End,
            GridSelectionCycleKey.Tab,
            forward: true);
        forwardWrap.Should().Be(new GridSelectionCyclePlan(first.Start, 1, 0, true, true, true));

        var forwardNext = GridSelectionNavigationPlanner.PlanCycle(
            sheet,
            first,
            areas,
            first.End,
            GridSelectionCycleKey.Tab,
            forward: true);
        forwardNext.Should().Be(new GridSelectionCyclePlan(second.Start, 0, 1, true, true, false));

        var backwardWrap = GridSelectionNavigationPlanner.PlanCycle(
            sheet,
            first,
            areas,
            first.Start,
            GridSelectionCycleKey.Enter,
            forward: false);
        backwardWrap.Should().Be(new GridSelectionCyclePlan(second.End, 0, 1, true, true, true));
    }

    [Fact]
    public void PlanCycle_SingleMergedCellIsExcluded_ButMergedAreasCanParticipateInMultiAreaCycle()
    {
        var sheet = CreateSheet();
        var merged = Range(sheet, 2, 2, 3, 3);
        sheet.AddMergedRegion(merged);

        GridSelectionNavigationPlanner.PlanCycle(
                sheet,
                merged,
                null,
                merged.Start,
                GridSelectionCycleKey.Tab,
                forward: true)
            .Should().BeNull();

        var other = Range(sheet, 5, 5, 5, 5);
        GridSelectionNavigationPlanner.PlanCycle(
                sheet,
                other,
                [merged, other],
                other.Start,
                GridSelectionCycleKey.Tab,
                forward: true)
            .Should().Be(new GridSelectionCyclePlan(merged.Start, 1, 0, true, true, true));
    }

    [Fact]
    public void PlanCycle_OutOfSyncActiveCellFallsBackToLastArea()
    {
        var sheet = CreateSheet();
        var first = Range(sheet, 1, 1, 1, 2);
        var second = Range(sheet, 4, 4, 4, 5);

        GridSelectionNavigationPlanner.PlanCycle(
                sheet,
                second,
                [first, second],
                new CellAddress(sheet.Id, 9, 9),
                GridSelectionCycleKey.Tab,
                forward: true)
            .Should().Be(new GridSelectionCyclePlan(first.Start, 1, 0, true, true, true));
    }

    [Fact]
    public void WholeRangeFactories_NormalizeAnchorsAndUseWorksheetBounds()
    {
        var sheet = CreateSheet();

        GridSelectionNavigationPlanner.CreateWholeRowsRange(sheet.Id, 7, 3)
            .Should().Be(Range(sheet, 3, 1, 7, CellAddress.MaxCol));
        GridSelectionNavigationPlanner.CreateWholeColumnsRange(sheet.Id, 7, 3)
            .Should().Be(Range(sheet, 1, 3, CellAddress.MaxRow, 7));
        GridSelectionNavigationPlanner.CreateWholeGridRange(sheet.Id)
            .Should().Be(Range(sheet, 1, 1, CellAddress.MaxRow, CellAddress.MaxCol));
    }

    [Fact]
    public void UpdateDisjointSelectionAreas_SeedsAppendsAndReplacesActiveDragArea()
    {
        var sheet = CreateSheet();
        var original = Range(sheet, 1, 1, 1, 1);
        var added = Range(sheet, 3, 3, 3, 3);
        var extended = Range(sheet, 3, 3, 5, 5);

        var areas = GridSelectionNavigationPlanner.AppendDisjointSelectionArea(null, original, added);
        areas.Should().Equal(original, added);

        var updated = GridSelectionNavigationPlanner.UpdateDisjointSelectionAreas(
            areas,
            added,
            extended,
            startNewArea: false);
        updated.Should().BeSameAs(areas);
        updated.Should().Equal(original, extended);
    }

    [Fact]
    public void FormatDragDimensionText_ProjectsRowsAndColumns()
    {
        var sheet = CreateSheet();

        GridSelectionNavigationPlanner.FormatDragDimensionText(Range(sheet, 2, 2, 5, 4))
            .Should().Be("4R x 3C");
    }

    private static Sheet CreateSheet() => new(SheetId.New(), "Sheet1");

    private static GridRange Range(
        Sheet sheet,
        uint startRow,
        uint startCol,
        uint endRow,
        uint endCol) =>
        new(
            new CellAddress(sheet.Id, startRow, startCol),
            new CellAddress(sheet.Id, endRow, endCol));
}
