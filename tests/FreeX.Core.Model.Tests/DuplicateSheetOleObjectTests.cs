using FluentAssertions;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.Core.Model.Tests;

public sealed class DuplicateSheetOleObjectTests
{
    [Fact]
    public void DuplicateSheet_ClonesOleIdentityPayloadAndStackPosition()
    {
        var workbook = new Workbook("Book");
        var sheet = workbook.AddSheet("Sheet");
        var shape = new DrawingShapeModel();
        var ole = new OleObjectModel
        {
            IsSourceLoaded = true,
            ShapeId = 1025,
            ShapeName = "Object",
            FileName = "sample.dat",
            CanReorder = true,
            Anchor = new DrawingAnchorRange(new DrawingAnchorPoint(0, 0, 0, 0), new DrawingAnchorPoint(2, 0, 3, 0)),
            PreviewImageBytes = [1, 2],
            SourceCapsule = new OleObjectSourceCapsule([3], [4], "application/octet-stream", [5], "image/png")
        };
        sheet.DrawingShapes.Add(shape);
        sheet.OleObjects.Add(ole);
        sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.OleObject, ole.Id));
        sheet.DrawingObjectZOrder.Add(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Shape, shape.Id));

        new DuplicateSheetCommand(sheet.Id).Apply(new TestCommandContext(workbook)).Success.Should().BeTrue();
        var copy = workbook.Sheets[1];
        var cloned = copy.OleObjects.Should().ContainSingle().Subject;
        cloned.Id.Should().NotBe(ole.Id);
        cloned.IsSourceLoaded.Should().BeFalse();
        cloned.SourceObjectForClone.Should().BeSameAs(ole);
        cloned.ShapeId.Should().Be(ole.ShapeId);
        cloned.Anchor.Should().Be(ole.Anchor);
        cloned.SourceCapsule!.PayloadBytes.Should().Equal(ole.SourceCapsule!.PayloadBytes!);
        cloned.SourceCapsule.PayloadBytes.Should().NotBeSameAs(ole.SourceCapsule.PayloadBytes);
        cloned.PreviewImageBytes.Should().NotBeSameAs(ole.PreviewImageBytes);
        copy.DrawingObjectZOrder[0].Should().Be(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.OleObject, cloned.Id));
        copy.DrawingObjectZOrder[1].Should().Be(new DrawingObjectZOrderEntry(SelectionPaneObjectKind.Shape, copy.DrawingShapes.Single().Id));
    }
}
