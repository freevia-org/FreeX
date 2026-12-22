using FluentAssertions;
using FreeX.App.Avalonia;
using FreeX.App.Presentation.GridInteraction;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class SplitPaneWheelRoutingTests
{
    [Theory]
    [InlineData(true, false, 2)]
    [InlineData(true, true, -2)]
    [InlineData(false, true, 2)]
    [InlineData(false, false, -2)]
    public void ScrollbarWheel_UsesHitScrollbarAxis(bool horizontalScrollbar, bool requestedHorizontal, int notches)
    {
        var viewport = CreateViewport();
        var chrome = SplitPanePointerPlanner.CalculateScrollbarChrome(viewport, 640, 420, 44, 20);
        var track = horizontalScrollbar ? chrome.HorizontalTopRight!.Value.Track : chrome.VerticalBottomLeft!.Value.Track;
        var point = new GridPoint(track.Left + track.Width / 2, track.Top + track.Height / 2);
        var target = SplitPanePointerPlanner.ResolveWheelTarget(viewport, point, 640, 420, 44, 20, requestedHorizontal);

        target.Horizontal.Should().Be(horizontalScrollbar);
        SplitPanePointerPlanner.CanScroll(target.Region, target.Horizontal).Should().BeTrue();
        var deltas = MainWindow.ResolveWorksheetWheelDeltas(notches, requestedHorizontal, target);
        deltas.Should().Be(horizontalScrollbar ? (0, -notches) : (-notches, 0));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OrdinaryCellWheel_PreservesRequestedAxis(bool horizontal)
    {
        var target = SplitPanePointerPlanner.ResolveWheelTarget(
            CreateViewport(), new GridPoint(300, 200), 640, 420, 44, 20, horizontal);
        target.Region.Should().Be(SplitPanePointerRegion.BottomRight);
        MainWindow.ResolveWorksheetWheelDeltas(3, horizontal, target)
            .Should().Be(horizontal ? (0, -3) : (-3, 0));
        MainWindow.ResolveWorksheetWheelDeltas(3, horizontal, null)
            .Should().Be(horizontal ? (0, -3) : (-3, 0));
    }

    [Theory]
    [InlineData(300, 50, false)]
    [InlineData(100, 200, true)]
    [InlineData(100, 50, false)]
    [InlineData(100, 50, true)]
    public void PinnedCellWheel_CannotScrollUnavailableAxis(double x, double y, bool horizontal)
    {
        var target = SplitPanePointerPlanner.ResolveWheelTarget(
            CreateViewport(), new GridPoint(x, y), 640, 420, 44, 20, horizontal);
        SplitPanePointerPlanner.CanScroll(target.Region, target.Horizontal).Should().BeFalse();
    }

    [Fact]
    public void WorksheetWheelHandler_UsesResolvedTargetForDeltasAndNotchAccumulation()
    {
        var source = File.ReadAllText(TestWorkspaceFileLocator.ResolveFromDirectoryContainingFile(
            "FreeX.slnx", "src", "FreeX.App.Avalonia", "MainWindow.cs"));
        var start = source.IndexOf("var effectiveHorizontal = splitTarget?.Horizontal ?? horizontalScroll;", StringComparison.Ordinal);
        start.Should().BeGreaterThanOrEqualTo(0);
        var handler = source[start..];
        handler.Should().Contain("ResolveWorksheetWheelNotches(scroll, effectiveHorizontal, zoom: false)");
        handler.Should().Contain("ResolveWorksheetWheelDeltas(notches, horizontalScroll, splitTarget)");
    }

    private static ViewportModel CreateViewport() => new(
        [],
        [new RowMetric(6, 20, 0), new RowMetric(7, 20, 20)],
        [new ColMetric(5, 64, 0), new ColMetric(6, 64, 64)],
        SplitPanes: new SplitPaneState(
            5, 3,
            [new RowMetric(1, 20, 0), new RowMetric(2, 20, 20), new RowMetric(3, 20, 40), new RowMetric(4, 20, 60)],
            [new ColMetric(1, 64, 0), new ColMetric(2, 64, 64)],
            TopRightColumns: [new ColMetric(3, 64, 0), new ColMetric(4, 64, 64)],
            BottomLeftRows: [new RowMetric(5, 20, 0), new RowMetric(6, 20, 20)]));
}
