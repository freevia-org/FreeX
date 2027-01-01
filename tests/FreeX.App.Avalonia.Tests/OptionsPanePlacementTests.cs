using FreeX.App.Avalonia;
using FreeX.Core.Model;
using Avalonia;

namespace FreeX.App.Avalonia.Tests;

public sealed class OptionsPanePlacementTests
{
    [Theory]
    [InlineData(490, 380, 460, 380, 40, 20, 434, 376)]
    [InlineData(100, 50, 100, 50, 40, 20, 142, 50)]
    [InlineData(10, 10, 10, 10, 40, 20, 52, 10)]
    public void QuickAnalysisAvoidsAdjacentOptionsAfterClamping(
        double x, double y, double occupiedX, double occupiedY,
        double occupiedWidth, double occupiedHeight, double expectedX, double expectedY)
    {
        var position = MainWindow.PlaceOptionsBeside(new Point(x, y), new Size(24, 24),
            new Size(500, 400), new Rect(occupiedX, occupiedY, occupiedWidth, occupiedHeight));
        position.Should().Be(new Point(expectedX, expectedY));
    }

    [Fact]
    public void QuickAnalysisCanMoveBelowOptionsInANarrowViewport()
    {
        var position = MainWindow.PlaceOptionsBeside(new Point(5, 5), new Size(24, 24),
            new Size(45, 100), new Rect(0, 5, 40, 20));
        position.Should().Be(new Point(5, 27));
    }

    [Theory]
    [InlineData(520, 425, 500, 400, 500, 400)]
    [InlineData(520, 425, 600, 500, 520, 425)]
    [InlineData(520, 425, 0, 0, 520, 425)]
    public void OptionsUseVisibleHostSizeWhenSheetExtendsBeyondIt(
        double projectedWidth, double projectedHeight, double hostWidth, double hostHeight,
        double expectedWidth, double expectedHeight)
    {
        var size = MainWindow.GetVisibleOptionsSize(
            new Size(projectedWidth, projectedHeight), new Size(hostWidth, hostHeight));
        size.Should().Be(new Size(expectedWidth, expectedHeight));
        if (hostWidth > 0 && hostHeight > 0)
        {
            var position = MainWindow.ClampPasteOptionsButtonPosition(510, 420, 40, size.Width, size.Height);
            position.Should().Be((Math.Min(510, size.Width - 40), Math.Min(420, size.Height - 20)));
        }
    }

    [Fact]
    public void OptionsUseTrailingDisplayedCellInSplitPanes()
    {
        var address = new CellAddress(SheetId.New(), 2, 2);
        RowMetric[] rows = [new(1, 20, 0), new(2, 20, 20), new(2, 30, 60)];
        ColMetric[] columns = [new(1, 50, 0), new(2, 50, 50), new(2, 75, 150)];

        MainWindow.TryGetOptionsCellBounds(rows, columns, address, 40, 25,
            out var left, out var top, out var width, out var height).Should().BeTrue();
        (left, top, width, height).Should().Be((190d, 85d, 75d, 30d));
    }

    [Fact]
    public void OptionsAreHiddenWhenCellIsNotDisplayed()
    {
        var address = new CellAddress(SheetId.New(), 3, 2);
        MainWindow.TryGetOptionsCellBounds([new RowMetric(2, 20, 0)], [new ColMetric(2, 50, 0)],
            address, 40, 25, out _, out _, out _, out _).Should().BeFalse();
    }
}
