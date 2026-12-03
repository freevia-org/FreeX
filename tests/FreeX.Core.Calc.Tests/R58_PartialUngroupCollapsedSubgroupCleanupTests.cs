using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Calc.Tests;

/// <summary>
/// R58-commands-outline-group-6-1: a partial Ungroup that decrements a nested subgroup down to a
/// NONZERO level (e.g. level 2 -> 1) previously skipped the GroupHiddenRows/CollapsedAnchorRows
/// cleanup entirely -- that cleanup was gated exclusively on `_level == 0` (a full ungroup).
/// Rows that were hidden by collapsing the now-removed inner subgroup stayed hidden forever, and
/// the stale collapsed anchor below them was never cleared. GroupRowsCommand.Apply now runs the
/// same cleanup regardless of the target level, un-hiding a row whenever its own outline level
/// actually decreased. Mirrored in GroupColumnsCommand for column groups.
/// </summary>
public sealed class R58_PartialUngroupCollapsedSubgroupCleanupTests
{
    private static (Sheet sheet, ICommandContext ctx) Setup()
    {
        var wb = new Workbook("test");
        var sheet = wb.AddSheet("Sheet1");
        return (sheet, new TestCommandContext(wb));
    }

    [Fact]
    public void Ungroup_PartialDecrementOfCollapsedNestedSubgroup_UnhidesRowsAndClearsStaleAnchor()
    {
        var (sheet, ctx) = Setup();

        // Outer group rows 5-15 @ level 1; inner nested subgroup rows 8-12 @ level 2.
        new GroupRowsCommand(sheet.Id, 5, 15, 1, preserveExistingHierarchy: true).Apply(ctx);
        new GroupRowsCommand(sheet.Id, 8, 12, 2, preserveExistingHierarchy: true).Apply(ctx);
        sheet.RowOutlineLevels[10].Should().Be(2, "sanity: the inner selection nested to level 2");

        // Collapse just the inner level-2 subgroup: rows 8-12 hidden, anchor stamped on row 13
        // (end+1, default summaryBelow).
        new CollapseRowGroupCommand(sheet.Id, 2, selectionStart: 10).Apply(ctx);
        for (uint r = 8; r <= 12; r++)
            sheet.GroupHiddenRows.Should().Contain(r, "sanity: the inner collapse hid rows 8-12");
        sheet.CollapsedAnchorRows.Should().Contain(13u, "sanity: the inner collapse anchored on row 13");

        // Partial Ungroup on rows 8-12: decrements level 2 -> 1 (nonzero), exactly as
        // CreateUngroupCommand computes for a single-level Ungroup on the innermost nested group.
        var outcome = new GroupRowsCommand(sheet.Id, 8, 12, 1).Apply(ctx);
        outcome.Success.Should().BeTrue();

        for (uint r = 8; r <= 12; r++)
            sheet.RowOutlineLevels[r].Should().Be(1, "rows 8-12 merge into the surviving outer level-1 group");

        // The bug: these rows stayed in GroupHiddenRows forever with no subgroup left to justify
        // hiding them, and row 13 kept a stale collapsed-anchor flag even though it is now a plain
        // detail row, not a group boundary.
        for (uint r = 8; r <= 12; r++)
            sheet.GroupHiddenRows.Should().NotContain(r, "the subgroup that justified hiding this row no longer exists");
        sheet.CollapsedAnchorRows.Should().NotContain(13u, "row 13 is no longer a group boundary after the inner subgroup was ungrouped");
    }

    [Fact]
    public void Ungroup_PartialDecrementOfCollapsedNestedSubgroup_Columns_UnhidesColumnsAndClearsStaleAnchor()
    {
        var (sheet, ctx) = Setup();

        new GroupColumnsCommand(sheet.Id, 5, 15, 1, preserveExistingHierarchy: true).Apply(ctx);
        new GroupColumnsCommand(sheet.Id, 8, 12, 2, preserveExistingHierarchy: true).Apply(ctx);
        sheet.ColOutlineLevels[10].Should().Be(2);

        new CollapseColGroupCommand(sheet.Id, 2, selectionStart: 10).Apply(ctx);
        for (uint c = 8; c <= 12; c++)
            sheet.GroupHiddenCols.Should().Contain(c);
        sheet.CollapsedAnchorCols.Should().Contain(13u);

        var outcome = new GroupColumnsCommand(sheet.Id, 8, 12, 1).Apply(ctx);
        outcome.Success.Should().BeTrue();

        for (uint c = 8; c <= 12; c++)
            sheet.ColOutlineLevels[c].Should().Be(1);
        for (uint c = 8; c <= 12; c++)
            sheet.GroupHiddenCols.Should().NotContain(c);
        sheet.CollapsedAnchorCols.Should().NotContain(13u);
    }

    // Excel (COM-verified): a plain single-level Ungroup of a collapsed group leaves its rows hidden
    // (they become ordinarily hidden rows) and clears the group's anchor.
    [Fact]
    public void Ungroup_FullDecrementToZeroOfCollapsedGroup_KeepsRowsHiddenAndClearsAnchor()
    {
        var (sheet, ctx) = Setup();

        new GroupRowsCommand(sheet.Id, 2, 4, 1).Apply(ctx);
        new CollapseRowGroupCommand(sheet.Id, 1).Apply(ctx);
        sheet.IsRowEffectivelyHidden(3).Should().BeTrue();

        var outcome = new GroupRowsCommand(sheet.Id, 2, 4, 0).Apply(ctx);

        outcome.Success.Should().BeTrue();
        sheet.RowOutlineLevels.Should().NotContainKey(3);
        sheet.IsRowEffectivelyHidden(3).Should().BeTrue();
        sheet.GroupHiddenRows.Should().BeEmpty();
        sheet.HiddenRows.Should().Contain([2u, 3u, 4u]);
        sheet.CollapsedAnchorRows.Should().BeEmpty();
    }

    // Sibling no-regression: a Group (increase) that nests a still-visible selection deeper must
    // not disturb an unrelated, currently-collapsed group elsewhere on the sheet -- the fix only
    // un-hides rows whose OWN level decreased, never as a side effect of a Group call elsewhere.
    [Fact]
    public void Group_NestingDeeperElsewhere_DoesNotDisturbUnrelatedCollapsedGroup()
    {
        var (sheet, ctx) = Setup();

        new GroupRowsCommand(sheet.Id, 20, 25, 1).Apply(ctx);
        new CollapseRowGroupCommand(sheet.Id, 1, selectionStart: 20).Apply(ctx);
        for (uint r = 20; r <= 25; r++)
            sheet.GroupHiddenRows.Should().Contain(r, "sanity: the unrelated group is collapsed before the Group call under test");

        // A completely separate Group action (increase, not decrease) on rows 2-6.
        new GroupRowsCommand(sheet.Id, 2, 6, 1, preserveExistingHierarchy: true).Apply(ctx);
        new GroupRowsCommand(sheet.Id, 3, 4, 2, preserveExistingHierarchy: true).Apply(ctx);

        for (uint r = 20; r <= 25; r++)
            sheet.GroupHiddenRows.Should().Contain(r, "the unrelated collapsed group must remain hidden -- Group elsewhere must not un-hide it");
    }

    // Excel (COM-verified): the detail columns of a collapsed group also stay hidden after Ungroup, and
    // a partial (nested) ungroup keeps the still-collapsed inner rows hidden too.
    [Fact]
    public void Ungroup_CollapsedColumnGroup_KeepsColumnsHiddenAsOrdinaryHiddenColumns()
    {
        var (sheet, ctx) = Setup();
        new GroupColumnsCommand(sheet.Id, 2, 4, 1).Apply(ctx);
        new CollapseColGroupCommand(sheet.Id, 1).Apply(ctx);

        var command = new GroupColumnsCommand(sheet.Id, 2, 4, 0);
        command.Apply(ctx);

        sheet.ColOutlineLevels.Should().BeEmpty();
        sheet.GroupHiddenCols.Should().BeEmpty();
        sheet.HiddenCols.Should().Contain([2u, 3u, 4u]);

        command.Revert(ctx);
        sheet.HiddenCols.Should().BeEmpty();
        sheet.GroupHiddenCols.Should().Contain([2u, 3u, 4u]);
    }

    [Fact]
    public void Ungroup_PartialRowsOfCollapsedGroup_KeepAllRowsHidden()
    {
        var (sheet, ctx) = Setup();
        new GroupRowsCommand(sheet.Id, 2, 5, 1).Apply(ctx);
        new CollapseRowGroupCommand(sheet.Id, 1).Apply(ctx);

        new GroupRowsCommand(sheet.Id, 2, 3, 0).Apply(ctx);

        for (uint r = 2; r <= 5; r++)
            sheet.IsRowEffectivelyHidden(r).Should().BeTrue($"Excel keeps row {r} hidden");
        sheet.RowOutlineLevels.Should().NotContainKey(2u);
        sheet.RowOutlineLevels[4].Should().Be(1);
    }
}
