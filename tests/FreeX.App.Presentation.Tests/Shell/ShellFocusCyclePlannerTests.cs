using FluentAssertions;
using FreeX.App.Presentation.Shell;

namespace FreeX.App.Presentation.Tests.Shell;

public sealed class ShellFocusCyclePlannerTests
{
    [Theory]
    [InlineData(ShellFocusTarget.Worksheet, false, ShellFocusTarget.Ribbon)]
    [InlineData(ShellFocusTarget.Ribbon, false, ShellFocusTarget.TaskPane)]
    [InlineData(ShellFocusTarget.TaskPane, false, ShellFocusTarget.StatusBar)]
    [InlineData(ShellFocusTarget.StatusBar, false, ShellFocusTarget.Worksheet)]
    [InlineData(ShellFocusTarget.Worksheet, true, ShellFocusTarget.StatusBar)]
    [InlineData(ShellFocusTarget.StatusBar, true, ShellFocusTarget.TaskPane)]
    [InlineData(ShellFocusTarget.TaskPane, true, ShellFocusTarget.Ribbon)]
    [InlineData(ShellFocusTarget.Ribbon, true, ShellFocusTarget.Worksheet)]
    public void GetNext_CyclesThroughExcelShellRegions(
        ShellFocusTarget current,
        bool reverse,
        ShellFocusTarget expected)
    {
        var next = ShellFocusCyclePlanner.GetNext(current, reverse);

        next.Should().Be(expected);
    }

    [Theory]
    [InlineData(ShellFocusTarget.FormulaBar, false, ShellFocusTarget.Ribbon)]
    [InlineData(ShellFocusTarget.SheetTabs, false, ShellFocusTarget.Ribbon)]
    [InlineData(ShellFocusTarget.FormulaBar, true, ShellFocusTarget.StatusBar)]
    [InlineData(ShellFocusTarget.SheetTabs, true, ShellFocusTarget.StatusBar)]
    public void GetNext_DoesNotAddFormulaBarOrSheetTabsAsExcelF6Stops(
        ShellFocusTarget current,
        bool reverse,
        ShellFocusTarget expected)
    {
        ShellFocusCyclePlanner.GetNext(current, reverse).Should().Be(expected);
    }

    [Theory]
    [InlineData(ShellFocusTarget.Ribbon, false, ShellFocusTarget.StatusBar)]
    [InlineData(ShellFocusTarget.StatusBar, true, ShellFocusTarget.Ribbon)]
    public void GetNextAvailable_SkipsUnavailableTaskPane(
        ShellFocusTarget current,
        bool reverse,
        ShellFocusTarget expected)
    {
        var next = ShellFocusCyclePlanner.GetNextAvailable(
            current,
            reverse,
            target => target != ShellFocusTarget.TaskPane);

        next.Should().Be(expected);
    }

    [Theory]
    [InlineData(ShellFocusTarget.Ribbon, false, ShellFocusTarget.TaskPane)]
    [InlineData(ShellFocusTarget.StatusBar, true, ShellFocusTarget.TaskPane)]
    public void GetNextAvailable_IncludesVisibleContextualTaskPane(
        ShellFocusTarget current,
        bool reverse,
        ShellFocusTarget expected)
    {
        var next = ShellFocusCyclePlanner.GetNextAvailable(
            current,
            reverse,
            target => target is not ShellFocusTarget.TaskPane || IsContextualTaskPaneVisible(
                pivotFieldListVisible: true,
                slicerTimelineVisible: false));

        next.Should().Be(expected);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void GetNextAvailable_TreatsEitherContextualPaneAsTaskPaneAvailable(
        bool pivotFieldListVisible,
        bool slicerTimelineVisible)
    {
        var next = ShellFocusCyclePlanner.GetNextAvailable(
            ShellFocusTarget.Ribbon,
            reverse: false,
            target => target is not ShellFocusTarget.TaskPane ||
                      IsContextualTaskPaneVisible(pivotFieldListVisible, slicerTimelineVisible));

        next.Should().Be(ShellFocusTarget.TaskPane);
    }

    [Fact]
    public void GetNextAvailable_SkipsUnavailableIntermediateShellRegions()
    {
        var next = ShellFocusCyclePlanner.GetNextAvailable(
            ShellFocusTarget.Worksheet,
            reverse: false,
            target => target is ShellFocusTarget.Worksheet or ShellFocusTarget.StatusBar);

        next.Should().Be(ShellFocusTarget.StatusBar);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetNextAvailable_FallsBackToWorksheetWhenNoShellRegionIsAvailable(bool reverse)
    {
        var next = ShellFocusCyclePlanner.GetNextAvailable(
            ShellFocusTarget.FormulaBar,
            reverse,
            _ => false);

        next.Should().Be(
            ShellFocusTarget.Worksheet,
            "F6 routing should recover to the grid when transient shell state leaves no optional region focusable");
    }

    [Fact]
    public void TryFocusNextAvailable_SkipsUnavailableAndRejectedTargetsUntilFocusSucceeds()
    {
        var attempts = new List<ShellFocusTarget>();

        var focused = ShellFocusCyclePlanner.TryFocusNextAvailable(
            ShellFocusTarget.Worksheet,
            reverse: false,
            target => target != ShellFocusTarget.TaskPane,
            target =>
            {
                attempts.Add(target);
                return target == ShellFocusTarget.StatusBar;
            });

        focused.Should().BeTrue();
        attempts.Should().Equal(
            ShellFocusTarget.Ribbon,
            ShellFocusTarget.StatusBar);
    }

    [Fact]
    public void TryFocusNextAvailable_BoundsRejectedFocusAttemptsToTheSharedCycle()
    {
        var attempts = new List<ShellFocusTarget>();

        var focused = ShellFocusCyclePlanner.TryFocusNextAvailable(
            ShellFocusTarget.Worksheet,
            reverse: false,
            _ => true,
            target =>
            {
                attempts.Add(target);
                return false;
            });

        focused.Should().BeFalse();
        attempts.Should().Equal(
            ShellFocusTarget.Ribbon,
            ShellFocusTarget.TaskPane,
            ShellFocusTarget.StatusBar,
            ShellFocusTarget.Worksheet);
    }

    private static bool IsContextualTaskPaneVisible(
        bool pivotFieldListVisible,
        bool slicerTimelineVisible) =>
        pivotFieldListVisible || slicerTimelineVisible;
}
