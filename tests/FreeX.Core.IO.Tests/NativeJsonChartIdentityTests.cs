using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class NativeJsonChartIdentityTests
{
    [Fact]
    public void NativeRoundTripPreservesChartIdentityAndMixedDrawingOrder()
    {
        var workbook = new Workbook("Drawing order");
        var sheet = workbook.AddSheet("Data");
        var firstChart = new ChartModel { DataRange = GridRange.Parse("A1:B3", sheet.Id) };
        var secondChart = new ChartModel { DataRange = GridRange.Parse("C1:D3", sheet.Id) };
        var shape = new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 2, 2),
            Kind = DrawingShapeKind.Ellipse
        };
        sheet.Charts.Add(firstChart);
        sheet.Charts.Add(secondChart);
        sheet.DrawingShapes.Add(shape);
        DrawingObjectZOrderEntry[] order =
        [
            new(SelectionPaneObjectKind.Chart, secondChart.Id),
            new(SelectionPaneObjectKind.Shape, shape.Id),
            new(SelectionPaneObjectKind.Chart, firstChart.Id)
        ];
        sheet.DrawingObjectZOrder.AddRange(order);

        var adapter = new NativeJsonAdapter();
        using var stream = new MemoryStream();
        adapter.Save(workbook, stream);
        stream.Position = 0;
        var loaded = adapter.Load(stream).GetSheetAt(0);

        Assert.Equal(new[] { firstChart.Id, secondChart.Id }, loaded.Charts.Select(chart => chart.Id));
        Assert.Equal(order, loaded.DrawingObjectZOrder);
        Assert.Equal(order, DrawingObjectZOrder.GetNormalizedOrder(loaded));
    }
}
