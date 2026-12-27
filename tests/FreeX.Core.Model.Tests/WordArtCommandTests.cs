using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class WordArtCommandTests
{
    private static readonly CellColor Start = new(0, 112, 192);
    private static readonly CellColor End = new(0, 176, 160);
    private static readonly CellColor Outline = new(0, 63, 105);

    private static (Sheet Sheet, TestCommandContext Context, AddWordArtCommand Command) Create(string text = "Hello")
    {
        var workbook = new Workbook("test");
        var sheet = workbook.AddSheet("Sheet1");
        return (sheet, new TestCommandContext(workbook),
            new AddWordArtCommand(sheet.Id, new CellAddress(sheet.Id, 4, 2), text, Start, End, Outline));
    }

    [Fact]
    public void Insert_AddsUnfilledGradientTextAndUndoRemovesIt()
    {
        var (sheet, context, command) = Create();

        command.Apply(context).Success.Should().BeTrue();

        var shape = sheet.DrawingShapes.Should().ContainSingle().Subject;
        shape.Id.Should().Be(command.ShapeId);
        shape.IsWordArt.Should().BeTrue();
        shape.ShapeText.Should().Be("Hello");
        shape.HasFill.Should().BeFalse();
        shape.OutlineHasNoFill.Should().BeTrue();
        shape.ShapeTextColor.Should().Be(Start);
        shape.ShapeTextGradientEndColor.Should().Be(End);
        shape.ShapeTextOutlineColor.Should().Be(Outline);

        command.Revert(context);
        sheet.DrawingShapes.Should().BeEmpty();
    }

    [Fact]
    public void Insert_IsRejectedWhenObjectsAreProtected()
    {
        var (sheet, context, command) = Create();
        sheet.IsProtected = true;

        command.Apply(context).Success.Should().BeFalse();
        sheet.DrawingShapes.Should().BeEmpty();
    }

    [Fact]
    public void EditingText_GrowsUnresizedWordArtAndUndoRestoresItsSize()
    {
        var (sheet, context, command) = Create();
        command.Apply(context);
        var shape = sheet.DrawingShapes[0];
        var (width, height) = (shape.Width, shape.Height);

        var edit = new SetDrawingShapeTextCommand(sheet.Id, shape.Id, "A much longer line of text\nand another");
        edit.Apply(context).Success.Should().BeTrue();

        shape.Width.Should().BeGreaterThan(width);
        shape.Height.Should().BeGreaterThan(height);

        edit.Revert(context);
        shape.ShapeText.Should().Be("Hello");
        (shape.Width, shape.Height).Should().Be((width, height));
    }

    [Fact]
    public void EditingText_KeepsASizeTheUserChose()
    {
        var (sheet, context, command) = Create();
        command.Apply(context);
        var shape = sheet.DrawingShapes[0];
        (shape.Width, shape.Height) = (300, 150);

        new SetDrawingShapeTextCommand(sheet.Id, shape.Id, "A much longer line of text").Apply(context);

        (shape.Width, shape.Height).Should().Be((300d, 150d));
    }
}
