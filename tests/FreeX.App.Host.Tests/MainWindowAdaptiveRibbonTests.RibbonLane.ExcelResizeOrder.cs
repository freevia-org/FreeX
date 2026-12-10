using Free.Shared.Ribbon;
using FluentAssertions;
using Xunit;

namespace FreeX.App.Host.Tests;

// Ribbon UI lane — the Home tab reduces in desktop Excel's order.
// Ground truth (Microsoft 365, measured with UI Automation while narrowing the Excel window from 1707 to
// 700 DIP): Clipboard compacts first, then Alignment/Cells/Editing, Number/Styles, Font; groups then
// collapse Editing -> Cells -> Number -> Alignment -> Font -> Clipboard, and Styles stays expanded.
// At 1067 DIP (the Excel/FreeX e2e harness window) Excel collapses only Editing.
public sealed partial class MainWindowAdaptiveRibbonTests
{
    // Excel's collapse rank per Home group (Excel collapses Cells a little before Number).
    private static readonly Dictionary<string, int> ExcelHomeCollapseRank = new()
    {
        ["Editing"] = 0, ["Cells"] = 1, ["Number"] = 2, ["Alignment"] = 3,
        ["Font"] = 4, ["Clipboard"] = 5, ["Styles"] = 6
    };

    [Fact]
    [Trait("Category", "RibbonUiLane")]
    public void RibbonLane_HomeTab_CollapsesGroupsInExcelOrder()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            var collapsedAnywhere = new HashSet<string>();
            for (var width = 1500d; width >= 600d; width -= 10)
            {
                harness.SelectRibbonTab("Home", width);
                if (!harness.CanUseRequestedRibbonWidth(width))
                    continue;

                var states = harness.SelectedTabGroupStates;
                var collapsed = states.Where(entry => entry.Value == RibbonAdaptiveGroupState.Collapsed).Select(entry => entry.Key).ToList();
                collapsedAnywhere.UnionWith(collapsed);
                var latestCollapsed = collapsed.Select(name => ExcelHomeCollapseRank[name]).DefaultIfEmpty(-1).Max();
                var earliestExpanded = states.Keys.Except(collapsed).Select(name => ExcelHomeCollapseRank[name]).DefaultIfEmpty(int.MaxValue).Min();
                latestCollapsed.Should().BeLessThan(earliestExpanded,
                    $"Home at {width}px should collapse groups in Excel's order; {harness.DescribeSelectedTabGroupStates()}");
            }

            collapsedAnywhere.Should().Contain(["Editing", "Cells", "Number", "Alignment", "Font", "Clipboard"],
                "narrowing the window should collapse every Home group but Styles");
        });
    }

    [Fact]
    [Trait("Category", "RibbonUiLane")]
    public void RibbonLane_HomeTab_AtHarnessWidthCollapsesOnlyEditingLikeExcel()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            harness.SelectRibbonTab("Home", 1067);
            if (!harness.CanUseRequestedRibbonWidth(1067))
                return;

            var states = harness.SelectedTabGroupStates;
            states.Where(entry => entry.Value == RibbonAdaptiveGroupState.Collapsed)
                .Select(entry => entry.Key)
                .Should().Equal(["Editing"], harness.DescribeSelectedTabGroupStates());
            harness.SelectedTabRibbonRightOverflowPx.Should().BeLessThanOrEqualTo(0.5, harness.DescribeSelectedTabGroupStates());
        });
    }
}
