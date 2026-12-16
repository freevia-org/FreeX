using FreeX.Core.Commands;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Model.Tests;

public sealed class OleObjectZOrderCommandTests
{
    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId id) => Workbook.GetSheet(id) ?? throw new KeyNotFoundException();
    }

    [Fact]
    public void MoveOleAcrossShape_UndoRestoresOriginalOrder()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet");
        var shape = new DrawingShapeModel();
        var ole = new OleObjectModel { CanReorder = true };
        sheet.DrawingShapes.Add(shape);
        sheet.OleObjects.Add(ole);
        var context = new Context(workbook);
        var original = DrawingObjectZOrder.GetNormalizedOrder(sheet).ToArray();
        var command = new MoveSelectionPaneObjectCommand(sheet.Id, SelectionPaneObjectKind.OleObject, ole.Id, false);
        command.Apply(context).Success.Should().BeTrue();
        DrawingObjectZOrder.GetNormalizedOrder(sheet).Should().Equal(original.Reverse());
        command.Revert(context);
        DrawingObjectZOrder.GetNormalizedOrder(sheet).Should().Equal(original);
    }

    [Fact]
    public void FixedOleBlocksCrossingInBothDirections()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet");
        var shape = new DrawingShapeModel();
        var ole = new OleObjectModel();
        sheet.DrawingShapes.Add(shape);
        sheet.OleObjects.Add(ole);
        var context = new Context(workbook);
        new MoveSelectionPaneObjectCommand(sheet.Id, SelectionPaneObjectKind.Shape, shape.Id, true)
            .Apply(context).Success.Should().BeFalse();
        new MoveSelectionPaneObjectCommand(sheet.Id, SelectionPaneObjectKind.OleObject, ole.Id, false)
            .Apply(context).Success.Should().BeFalse();
        new BringDrawingShapeForwardCommand(sheet.Id, shape.Id).Apply(context).Success.Should().BeFalse();
        sheet.DrawingObjectZOrder.Should().BeEmpty();
    }
}
