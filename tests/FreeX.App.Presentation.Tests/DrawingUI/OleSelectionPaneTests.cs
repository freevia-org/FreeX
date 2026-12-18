using FluentAssertions;
using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.DrawingUI;

public sealed class OleSelectionPaneTests
{
    [Fact]
    public void VisibilityChangesOnlyForSupportedOleObjects()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        var supported = new OleObjectModel { CanSetVisibility = true };
        var unsupported = new OleObjectModel();
        sheet.OleObjects.Add(supported);
        sheet.OleObjects.Add(unsupported);
        var session = SelectionPaneSession.Create(sheet, SelectionPanePlannerText.Default);
        session.Select(supported.Id);
        session.CanToggleVisibility.Should().BeTrue();
        session.SetAllVisibility(false).StateChanged.Should().BeTrue();
        session.FindItem(supported.Id)!.IsVisible.Should().BeFalse();
        session.FindItem(unsupported.Id)!.IsVisible.Should().BeTrue();
        session.Select(unsupported.Id);
        session.CanToggleVisibility.Should().BeFalse();
        session.ToggleSelectedVisibility().StateChanged.Should().BeFalse();
    }

    [Fact]
    public void OleObjectsAreListedAndCanBeDeletedWithoutUnsupportedEdits()
    {
        var workbook = new Workbook("Test");
        var sheet = workbook.AddSheet("Sheet1");
        var item = new OleObjectModel { FileName = "Example.bin" };
        sheet.OleObjects.Add(item);
        var session = SelectionPaneSession.Create(sheet, SelectionPanePlannerText.Default);
        session.Select(item.Id);
        session.SelectedItem!.Name.Should().Be("Example.bin");
        session.CanRename.Should().BeFalse();
        session.CanToggleVisibility.Should().BeFalse();
        session.CanMoveUp.Should().BeFalse();
        session.CanMoveDown.Should().BeFalse();
        session.SetName(item.Id, "Changed").StateChanged.Should().BeFalse();
        session.SetVisibility(item.Id, false).StateChanged.Should().BeFalse();
        session.SetAllVisibility(false);
        session.SelectedItem!.IsVisible.Should().BeTrue();
        session.DeleteSelected().StateChanged.Should().BeTrue();
        session.DeleteChanges.Should().ContainSingle(x => x.Kind == SelectionPaneObjectKind.OleObject && x.Id == item.Id);
    }
}
