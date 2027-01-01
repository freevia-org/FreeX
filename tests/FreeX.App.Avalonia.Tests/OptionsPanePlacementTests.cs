using FreeX.App.Avalonia;
using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class OptionsPanePlacementTests
{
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
