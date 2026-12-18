using FreeX.Core.Commands;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Model.Tests;

public sealed class OleObjectAnchorCommandTests
{
    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId id) => Workbook.GetSheet(id) ?? throw new KeyNotFoundException();
    }

    private static DrawingAnchorRange Range(uint offset) => new(
        new DrawingAnchorPoint(offset, 0, offset, 0),
        new DrawingAnchorPoint(offset + 2, 0, offset + 3, 0));

    [Fact]
    public void ApplyUndoRedo_UpdatesAnchorAndMarksSourceDirty()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet");
        var item = new OleObjectModel { Anchor = Range(1), IsSourceLoaded = true };
        sheet.OleObjects.Add(item);
        var context = new Context(workbook);
        var command = new SetOleObjectAnchorCommand(sheet.Id, item.Id, Range(4));

        command.Apply(context).Success.Should().BeTrue();
        item.Anchor.Should().Be(Range(4));
        item.IsAnchorDirty.Should().BeTrue();
        item.IsAnchorDirty = false; // A successful save can clear the flag before undo.
        command.Revert(context);
        item.Anchor.Should().Be(Range(1));
        item.IsAnchorDirty.Should().BeTrue();
        command.Apply(context).Success.Should().BeTrue();
        item.Anchor.Should().Be(Range(4));
    }

    [Fact]
    public void InvalidProtectedAndUnchangedAnchors_DoNotModifyObject()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet");
        var original = Range(1);
        var item = new OleObjectModel { Anchor = original };
        sheet.OleObjects.Add(item);
        var context = new Context(workbook);

        new SetOleObjectAnchorCommand(sheet.Id, item.Id, original).Apply(context).IsNoOp.Should().BeTrue();
        new SetOleObjectAnchorCommand(sheet.Id, item.Id, new DrawingAnchorRange(original.To, original.From))
            .Apply(context).Success.Should().BeFalse();
        new SetOleObjectAnchorCommand(sheet.Id, item.Id, new DrawingAnchorRange(
            new DrawingAnchorPoint(CellAddress.MaxCol, 0, 0, 0), original.To))
            .Apply(context).Success.Should().BeFalse();
        sheet.IsProtected = true;
        new SetOleObjectAnchorCommand(sheet.Id, item.Id, Range(4)).Apply(context).Success.Should().BeFalse();
        item.Anchor.Should().Be(original);
        item.IsAnchorDirty.Should().BeFalse();
    }
}
