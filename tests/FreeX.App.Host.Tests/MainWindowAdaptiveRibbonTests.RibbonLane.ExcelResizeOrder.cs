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
    private static readonly string[] ExcelHomeCollapseOrder =
        ["Editing", "Cells", "Number", "Alignment", "Font", "Clipboard"];

    [Fact]
    [Trait("Category", "RibbonUiLane")]
    public void RibbonLane_HomeTab_CollapsesGroupsInExcelOrder()
    {
        StaTestRunner.Run(() =>
        {
            using var harness = MainWindowHarness.Create();
            var firstCollapsed = new List<string>();
            for (var width = 1500d; width >= 640d; width -= 10)
            {
                harness.SelectRibbonTab("Home", width);
                if (!harness.CanUseRequestedRibbonWidth(width))
                    continue;

                var states = harness.SelectedTabGroupStates;
                foreach (var (group, state) in states)
                {
                    if (state == RibbonAdaptiveGroupState.Collapsed && !firstCollapsed.Contains(group))
                        firstCollapsed.Add(group);
                }

                states.Where(entry => entry.Value == RibbonAdaptiveGroupState.Collapsed)
                    .Select(entry => entry.Key)
                    .Should().BeEquivalentTo(
                        ExcelHomeCollapseOrder.Take(states.Count(entry => entry.Value == RibbonAdaptiveGroupState.Collapsed)),
                        $"Home at {width}px should collapse groups in Excel's order; {harness.DescribeSelectedTabGroupStates()}");
            }

            firstCollapsed.Should().Equal(ExcelHomeCollapseOrder,
                "narrowing the window should collapse every Home group but Styles, in Excel's order");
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
