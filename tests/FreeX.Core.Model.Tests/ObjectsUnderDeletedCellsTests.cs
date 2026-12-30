using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

/// <summary>
/// Checked in Excel, over a shape, a group, a button, a "move but don't size" shape, a check box and a
/// "don't move or size" shape, each on two columns of rows 2:4: deleting rows 2:4 (or each object's
/// columns) deletes the shape, the group and the button, and keeps the other three. Excel sized the
/// shapes to 43.5 pt (58 px) over rows it draws 19 px high, so their size ended a pixel past rows
/// 2:4, and FreeX kept them a pixel high instead of deleting them.
/// </summary>
public sealed class ObjectsUnderDeletedCellsTests
{
    [Theory]
    [InlineData(ChartDrawingAnchorKind.TwoCell, false)]
    [InlineData(ChartDrawingAnchorKind.OneCell, true)]
    [InlineData(ChartDrawingAnchorKind.Absolute, true)]
    public void DeletingEveryRowUnderAShapeExcelSized_DeletesItOnlyIfItSizesWithCells(ChartDrawingAnchorKind kind, bool kept)
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 6; row++)
            sheet.RowHeights[row] = 19;
        var shape = new DrawingShapeModel
        {
            Name = "Shape",
            Anchor = new CellAddress(sheet.Id, 2, 4),
            Kind = DrawingShapeKind.Rectangle,
            DrawingAnchorKind = kind,
            Width = 128,
            Height = 58,
        };
        sheet.DrawingShapes.Add(shape);
        var bus = new CommandBus(_ => new Context(workbook));

        bus.Execute(workbook.Id, new DeleteRowsCommand(sheet.Id, 2, 3)).Success.Should().BeTrue();
        sheet.DrawingShapes.Contains(shape).Should().Be(kept);
        if (kept)
            shape.Height.Should().Be(58);

        bus.Undo(workbook.Id).Success.Should().BeTrue();
        sheet.DrawingShapes.Should().ContainSingle().Which.Should().BeSameAs(shape);
        (shape.Anchor, shape.Height).Should().Be((new CellAddress(sheet.Id, 2, 4), 58.0));

        bus.Redo(workbook.Id).Success.Should().BeTrue();
        sheet.DrawingShapes.Contains(shape).Should().Be(kept);
    }

    [Fact]
    public void DeletingRowsThatLeaveTwoPixelsOfAShape_KeepsIt()
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        for (uint row = 1; row <= 6; row++)
            sheet.RowHeights[row] = 19;
        var shape = new DrawingShapeModel
        {
            Anchor = new CellAddress(sheet.Id, 2, 4),
            Kind = DrawingShapeKind.Rectangle,
            DrawingAnchorKind = ChartDrawingAnchorKind.TwoCell,
            Width = 128,
            Height = 59,
        };
        sheet.DrawingShapes.Add(shape);

        new DeleteRowsCommand(sheet.Id, 2, 3).Apply(new Context(workbook)).Success.Should().BeTrue();
        sheet.DrawingShapes.Should().ContainSingle();
        shape.Height.Should().BeApproximately(2, 0.01);
    }

    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;

        public Sheet GetSheet(SheetId sheetId) => Workbook.GetSheet(sheetId)!;
    }
}
