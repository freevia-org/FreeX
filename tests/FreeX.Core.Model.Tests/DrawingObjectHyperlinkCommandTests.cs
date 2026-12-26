using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class DrawingObjectHyperlinkCommandTests
{
    [Theory]
    [InlineData(SelectionPaneObjectKind.Shape)]
    [InlineData(SelectionPaneObjectKind.TextBox)]
    [InlineData(SelectionPaneObjectKind.Picture)]
    public void LinkEditsRespectProtectionAndUndo(SelectionPaneObjectKind kind)
    {
        var workbook = new Workbook("Drawing links");
        var sheet = workbook.AddSheet("Data");
        var anchor = new CellAddress(sheet.Id, 1, 1);
        var shape = new DrawingShapeModel { Anchor = anchor };
        var textBox = new TextBoxModel { Anchor = anchor };
        var picture = new PictureModel { Anchor = anchor };
        sheet.DrawingShapes.Add(shape);
        sheet.TextBoxes.Add(textBox);
        sheet.Pictures.Add(picture);
        var id = kind switch
        {
            SelectionPaneObjectKind.Shape => shape.Id,
            SelectionPaneObjectKind.TextBox => textBox.Id,
            _ => picture.Id
        };
        DrawingObjectHyperlink? Read() => kind switch
        {
            SelectionPaneObjectKind.Shape => shape.Hyperlink,
            SelectionPaneObjectKind.TextBox => textBox.Hyperlink,
            _ => picture.Hyperlink
        };
        var context = new Context(workbook);
        var link = new DrawingObjectHyperlink("https://example.test", "External", "Tip");
        var command = new SetDrawingObjectHyperlinkCommand(sheet.Id, kind, id, link);
        sheet.IsProtected = true;
        Assert.False(command.Apply(context).Success);
        Assert.Null(Read());
        shape.Locked = textBox.Locked = picture.Locked = false;
        Assert.True(command.Apply(context).Success);
        Assert.Equal(link, Read());
        Assert.True(new SetDrawingObjectHyperlinkCommand(sheet.Id, kind, id, link).Apply(context).IsNoOp);
        var clear = new SetDrawingObjectHyperlinkCommand(sheet.Id, kind, id, null);
        Assert.True(clear.Apply(context).Success);
        Assert.Null(Read());
        clear.Revert(context);
        Assert.Equal(link, Read());
        command.Revert(context);
        Assert.Null(Read());
    }

    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook => workbook;
        public Sheet GetSheet(SheetId id) => workbook.GetSheet(id) ?? throw new KeyNotFoundException();
    }
}
