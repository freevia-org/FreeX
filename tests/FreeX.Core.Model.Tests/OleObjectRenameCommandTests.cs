using FreeX.Core.Commands;
using FreeX.Core.Model;
using FluentAssertions;

namespace FreeX.Core.Model.Tests;

public sealed class OleObjectRenameCommandTests
{
    private sealed class Context(Workbook workbook) : ICommandContext
    {
        public Workbook Workbook { get; } = workbook;
        public Sheet GetSheet(SheetId id) => Workbook.GetSheet(id) ?? throw new KeyNotFoundException();
    }

    [Fact]
    public void RenameUndoRedo_ChangesShapeNameWithoutChangingFileName()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet");
        var item = new OleObjectModel { ShapeName = "Original", FileName = "sample.dat", CanRename = true, IsSourceLoaded = true };
        sheet.OleObjects.Add(item);
        var context = new Context(workbook);
        var command = new RenameSelectionPaneObjectCommand(sheet.Id, SelectionPaneObjectKind.OleObject, item.Id, " New name ");
        command.Apply(context).Success.Should().BeTrue();
        item.ShapeName.Should().Be("New name");
        item.FileName.Should().Be("sample.dat");
        item.IsSourceLoaded.Should().BeTrue();
        item.IsNameDirty.Should().BeTrue();
        item.IsNameDirty = false;
        command.Revert(context);
        item.ShapeName.Should().Be("Original");
        item.IsNameDirty.Should().BeTrue();
        command.Apply(context).Success.Should().BeTrue();
        item.ShapeName.Should().Be("New name");
    }

    [Fact]
    public void Rename_RespectsCapabilityProtectionAndUnchangedName()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet");
        var item = new OleObjectModel { ShapeName = "Original" };
        sheet.OleObjects.Add(item);
        var context = new Context(workbook);
        RenameSelectionPaneObjectCommand Rename(string name) => new(sheet.Id, SelectionPaneObjectKind.OleObject, item.Id, name);
        Rename("New").Apply(context).Success.Should().BeFalse();
        item.CanRename = true;
        Rename("Original").Apply(context).IsNoOp.Should().BeTrue();
        sheet.IsProtected = true;
        Rename("New").Apply(context).Success.Should().BeFalse();
        item.ShapeName.Should().Be("Original");
        item.IsNameDirty.Should().BeFalse();
    }
}
