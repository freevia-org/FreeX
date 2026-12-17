using FluentAssertions;
using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.DrawingUI;

public sealed class OleDrawingOverlayOrderTests
{
    [Fact]
    public void OverlayOrder_PreservesOleBetweenOtherDrawingKinds()
    {
        var shape = new DrawingShapeModel();
        var ole = new OleObjectModel();
        var chart = new ChartModel();
        DrawingObjectZOrderEntry[] order =
        [
            new(SelectionPaneObjectKind.Shape, shape.Id),
            new(SelectionPaneObjectKind.OleObject, ole.Id),
            new(SelectionPaneObjectKind.Chart, chart.Id)
        ];
        var bottom = DrawingObjectRenderMetadataPlanner.GetOverlayZIndex(order, SelectionPaneObjectKind.Shape, shape.Id);
        var middle = DrawingObjectRenderMetadataPlanner.GetOverlayZIndex(order, SelectionPaneObjectKind.OleObject, ole.Id);
        var top = DrawingObjectRenderMetadataPlanner.GetOverlayZIndex(order, SelectionPaneObjectKind.Chart, chart.Id);
        bottom.Should().BeLessThan(middle);
        middle.Should().BeLessThan(top);
        top.Should().BeLessThan(0);
    }
}
