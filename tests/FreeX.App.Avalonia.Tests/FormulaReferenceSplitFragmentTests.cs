using FreeX.Core.Model;

namespace FreeX.App.Avalonia.Tests;

public sealed class FormulaReferenceSplitFragmentTests
{
    [Theory]
    [InlineData(true, true, 4)]
    [InlineData(true, false, 2)]
    [InlineData(false, true, 2)]
    [InlineData(false, false, 1)]
    public void ReferenceRange_IsProjectedInEachVisiblePane(bool splitRows, bool splitColumns, int count)
    {
        var sheet = SheetId.New();
        RowMetric[] rows = [new(1, 30, 0), new(2, 30, 30), new(3, 30, 60)];
        ColMetric[] columns = [new(1, 60, 0), new(2, 60, 60), new(3, 60, 120)];
        var viewport = new ViewportModel([], rows, columns, SplitPanes: new SplitPaneState(
            splitRows ? 3u : null, splitColumns ? 3u : null,
            splitRows ? rows[..2] : [], splitColumns ? columns[..2] : []));
        var range = new GridRange(new CellAddress(sheet, 1, 1), new CellAddress(sheet, 2, 2));
        var fragments = MainWindow.ResolveFormulaReferenceFragments(viewport, range, false, 1).ToArray();
        Assert.Equal(count, fragments.Length);
        Assert.All(fragments, f =>
        {
            Assert.Equal(120, f.Width);
            Assert.Equal(60, f.Height);
            Assert.True(f.TopEdge && f.LeftEdge && f.BottomEdge && f.RightEdge);
        });
        if (splitRows && splitColumns)
            Assert.Contains(new MainWindow.FormulaReferenceFragment(120, 60, 120, 60, true, true, true, true), fragments);
    }

    [Fact]
    public void RangeCrossingDivider_ClipsEdgesAndOnlyExposesRealResizeCorner()
    {
        var sheet = SheetId.New();
        RowMetric[] rows = [new(1, 30, 0), new(2, 30, 30), new(3, 30, 60)];
        ColMetric[] columns = [new(1, 60, 0), new(2, 60, 60), new(3, 60, 120)];
        var viewport = new ViewportModel([], rows, columns, SplitPanes: new SplitPaneState(3, 3, rows[..2], columns[..2]));
        var range = new GridRange(new CellAddress(sheet, 2, 2), new CellAddress(sheet, 3, 3));
        var fragments = MainWindow.ResolveFormulaReferenceFragments(viewport, range, false, 1).ToArray();
        Assert.Equal(4, fragments.Length);
        Assert.Contains(new MainWindow.FormulaReferenceFragment(60, 30, 60, 30, true, true, false, false), fragments);
        Assert.Contains(new MainWindow.FormulaReferenceFragment(180, 90, 120, 60, true, true, true, true), fragments);
        Assert.Equal(1, fragments.Count(f => f.RightEdge && f.BottomEdge));
    }
}
