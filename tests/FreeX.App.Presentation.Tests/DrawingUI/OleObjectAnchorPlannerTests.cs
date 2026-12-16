using Free.Shared.Drawing;
using FreeX.App.Presentation.DrawingUI;
using FreeX.App.Presentation.Rendering;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.DrawingUI;

public sealed class OleObjectAnchorPlannerTests
{
    private static ViewportModel Viewport() => new(
        [],
        [new RowMetric(3, 20, 0), new RowMetric(4, 30, 20), new RowMetric(5, 20, 50)],
        [new ColMetric(2, 80, 0), new ColMetric(3, 60, 80), new ColMetric(4, 80, 140)]);

    [Fact]
    public void TryCreateRange_ConvertsViewportCoordinatesAndZoomToEmuOffsets()
    {
        var settings = new ViewportGeometrySettings(30, 18, 2);
        var ok = OleObjectAnchorPlanner.TryCreateRange(
            Viewport(), SheetId.New(), new LayoutRect(50, 28, 180, 60), settings, out var anchor);

        Assert.True(ok);
        Assert.Equal(new DrawingAnchorPoint(1, 95250, 2, 47625), anchor!.From);
        Assert.Equal(new DrawingAnchorPoint(2, 190500, 3, 142875), anchor.To);
    }

    [Fact]
    public void TryCreateRange_UsesPrecedingCellAtTrailingBoundary()
    {
        var ok = OleObjectAnchorPlanner.TryCreateRange(
            Viewport(), SheetId.New(), new LayoutRect(30, 18, 80, 20),
            new ViewportGeometrySettings(30, 18), out var anchor);

        Assert.True(ok);
        Assert.Equal(new DrawingAnchorPoint(1, 0, 2, 0), anchor!.From);
        Assert.Equal(new DrawingAnchorPoint(1, 762000, 2, 190500), anchor.To);
    }

    [Fact]
    public void TryCreateRange_RejectsUnresolvedOrNonFiniteBounds()
    {
        var settings = new ViewportGeometrySettings(30, 18);
        Assert.False(OleObjectAnchorPlanner.TryCreateRange(
            Viewport(), SheetId.New(), new LayoutRect(20, 18, 80, 20), settings, out _));
        Assert.False(OleObjectAnchorPlanner.TryCreateRange(
            Viewport(), SheetId.New(), new LayoutRect(30, 18, double.NaN, 20), settings, out _));
        Assert.False(OleObjectAnchorPlanner.TryCreateRange(
            Viewport(), SheetId.New(), new LayoutRect(30, 18, 800, 20), settings, out _));
    }
}
