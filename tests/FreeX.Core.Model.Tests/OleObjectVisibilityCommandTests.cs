using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class OleObjectVisibilityCommandTests
{
    [Fact]
    public void VisibilityChangeAndUndoMarkSourceDirtyEvenAfterSave()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        var item = new OleObjectModel { CanSetVisibility = true, IsSourceLoaded = true };
        sheet.OleObjects.Add(item);
        var context = new TestCommandContext(workbook);
        var command = new SetSelectionPaneObjectVisibilityCommand(sheet.Id, SelectionPaneObjectKind.OleObject, item.Id, false);

        command.Apply(context).Success.Should().BeTrue();
        item.IsVisible.Should().BeFalse();
        item.IsVisibilityDirty.Should().BeTrue();
        item.IsSourceLoaded.Should().BeTrue();

        item.IsVisibilityDirty = false; // A successful save has consumed the change.
        command.Revert(context);
        item.IsVisible.Should().BeTrue();
        item.IsVisibilityDirty.Should().BeTrue();
        command.Apply(context).Success.Should().BeTrue();
        item.IsVisible.Should().BeFalse();
    }

    [Fact]
    public void UnsupportedOrProtectedOleObjectsRejectVisibilityChanges()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        var item = new OleObjectModel();
        sheet.OleObjects.Add(item);
        var context = new TestCommandContext(workbook);
        var command = new SetSelectionPaneObjectVisibilityCommand(sheet.Id, SelectionPaneObjectKind.OleObject, item.Id, false);

        command.Apply(context).Success.Should().BeFalse();
        item.IsVisible.Should().BeTrue();
        item.IsVisibilityDirty.Should().BeFalse();
        item.CanSetVisibility = true;
        sheet.IsProtected = true;
        command.Apply(context).Success.Should().BeFalse();
        item.IsVisible.Should().BeTrue();
    }
}
