using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.IO.Tests;

public sealed class DuplicateSheetChartZOrderTests
{
    private sealed class TestCommandContext(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) =>
            Workbook.GetSheet(sheetId) ?? throw new KeyNotFoundException($"Sheet {sheetId} not found");
    }

    [Fact]
    public void DuplicateSheet_PreservesChartsBetweenOtherDrawingObjects()
    {
        var workbook = new Workbook("Drawing order");
        var sheet = workbook.AddSheet("Sheet1");
        var chart = new ChartModel { Name = "Chart" };
        var shape = new DrawingShapeModel
        {
            Name = "Rectangle",
            Anchor = new CellAddress(sheet.Id, 1, 1),
            Kind = DrawingShapeKind.Rectangle,
            Width = 100,
            Height = 60
        };
        sheet.Charts.Add(chart);
        sheet.DrawingShapes.Add(shape);
        sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Chart, chart.Id));
        sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Shape, shape.Id));

        new DuplicateSheetCommand(sheet.Id).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();

        var copy = workbook.Sheets[1];
        var copiedChart = copy.Charts.Should().ContainSingle().Subject;
        var copiedShape = copy.DrawingShapes.Should().ContainSingle().Subject;
        DrawingObjectZOrder.GetNormalizedOrder(copy).Should().Equal(
            new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Chart, copiedChart.Id),
            new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Shape, copiedShape.Id));
        copiedChart.Id.Should().NotBe(chart.Id);
    }
}
