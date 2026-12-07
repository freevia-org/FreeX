using FluentAssertions;
using FreeX.App.Presentation.FormatCells;

namespace FreeX.App.Presentation.Tests.FormatCells;

public sealed class FormatCellsTabRoutePlannerTests
{
    [Fact]
    public void GenericFormatCellsCommand_ReopensOnLastUsedTab()
    {
        // Excel: Ctrl+1 / Format Cells... reopens on the tab used last (QA iteration 54).
        FormatCellsTabRoutePlanner.GetRequestedTabIndex(FormatCellsEntryPoint.FormatCellsCommand)
            .Should().BeNull();
        FormatCellsTabRoutePlanner.ResolveInitialTabIndex(null, FormatCellsTabRoutePlanner.FontTabIndex)
            .Should().Be(FormatCellsTabRoutePlanner.FontTabIndex);
    }

    [Theory]
    [InlineData(FormatCellsEntryPoint.NumberGroupLauncher, FormatCellsTabRoutePlanner.NumberTabIndex)]
    [InlineData(FormatCellsEntryPoint.MoreNumberFormats, FormatCellsTabRoutePlanner.NumberTabIndex)]
    [InlineData(FormatCellsEntryPoint.MoreAccountingFormats, FormatCellsTabRoutePlanner.NumberTabIndex)]
    [InlineData(FormatCellsEntryPoint.PivotValueNumberFormat, FormatCellsTabRoutePlanner.NumberTabIndex)]
    [InlineData(FormatCellsEntryPoint.AlignmentGroupLauncher, FormatCellsTabRoutePlanner.AlignmentTabIndex)]
    [InlineData(FormatCellsEntryPoint.FontGroupLauncher, FormatCellsTabRoutePlanner.FontTabIndex)]
    [InlineData(FormatCellsEntryPoint.FontShortcut, FormatCellsTabRoutePlanner.FontTabIndex)]
    [InlineData(FormatCellsEntryPoint.FindReplaceFormat, FormatCellsTabRoutePlanner.FontTabIndex)]
    [InlineData(FormatCellsEntryPoint.MoreBorders, FormatCellsTabRoutePlanner.BorderTabIndex)]
    public void LaunchersAndMoreItems_OpenTheirOwnTab_EvenWhenAnotherTabWasUsedLast(
        FormatCellsEntryPoint entryPoint,
        int expectedTab)
    {
        var requested = FormatCellsTabRoutePlanner.GetRequestedTabIndex(entryPoint);

        requested.Should().Be(expectedTab);
        FormatCellsTabRoutePlanner.ResolveInitialTabIndex(requested, FormatCellsTabRoutePlanner.FillTabIndex)
            .Should().Be(expectedTab);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void ResolveInitialTabIndex_FallsBackToNumberForOutOfRangeTabs(int lastUsed)
    {
        FormatCellsTabRoutePlanner.ResolveInitialTabIndex(null, lastUsed)
            .Should().Be(FormatCellsTabRoutePlanner.NumberTabIndex);
    }

    [Fact]
    public void EveryEntryPoint_HasARoute()
    {
        foreach (var entryPoint in Enum.GetValues<FormatCellsEntryPoint>())
            FluentActions.Invoking(() => FormatCellsTabRoutePlanner.GetRequestedTabIndex(entryPoint))
                .Should().NotThrow();
    }
}
