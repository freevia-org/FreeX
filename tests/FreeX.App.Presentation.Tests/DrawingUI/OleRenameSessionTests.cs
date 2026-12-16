using FluentAssertions;
using FreeX.App.Presentation.DrawingUI;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Tests.DrawingUI;

public sealed class OleRenameSessionTests
{
    [Fact]
    public void Rename_RespectsPerObjectCapabilityAndShapeName()
    {
        var sheet = new Workbook("Book").AddSheet("Sheet");
        var supported = new OleObjectModel { ShapeName = "Shape", FileName = "file.dat", CanRename = true };
        var unsupported = new OleObjectModel { FileName = "other.dat" };
        sheet.OleObjects.Add(supported);
        sheet.OleObjects.Add(unsupported);
        var session = SelectionPaneSession.Create(sheet, SelectionPanePlannerText.Default);
        session.Select(supported.Id);
        session.CanRename.Should().BeTrue();
        session.SelectedItem!.Name.Should().Be("Shape");
        session.RenameSelected("Renamed").StateChanged.Should().BeTrue();
        session.Select(unsupported.Id);
        session.CanRename.Should().BeFalse();
        session.SetName(unsupported.Id, "Changed").StateChanged.Should().BeFalse();
        supported.FileName.Should().Be("file.dat");
    }
}
