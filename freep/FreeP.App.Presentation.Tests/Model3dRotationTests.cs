using System.Xml.Linq;
using Free.Shared.Drawing;
using FreeP.App.Compositor;
using FreeP.App.Localization;
using FreeP.Core.IO;
using FreeP.Core.Model;

namespace FreeP.App.Compositor.Tests;

public sealed class Model3dRotationTests
{
    private static readonly XNamespace M = "http://schemas.microsoft.com/office/drawing/2017/model3d";
    private const string Raw = """
        <p:graphicFrame xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
                        xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                        xmlns:m="http://schemas.microsoft.com/office/drawing/2017/model3d">
          <p:nvGraphicFramePr><p:cNvPr id="7" name="Model"/><p:cNvGraphicFramePr/><p:nvPr/></p:nvGraphicFramePr>
          <p:xfrm><a:off x="0" y="0"/><a:ext cx="3000000" cy="2000000"/></p:xfrm>
          <a:graphic><a:graphicData uri="http://schemas.microsoft.com/office/drawing/2017/model3d">
            <m:model3d><m:trans><m:scale/><m:rot ax="60000" ay="-120000" az="0"/><m:postTrans/></m:trans></m:model3d>
          </a:graphicData></a:graphic>
        </p:graphicFrame>
        """;

    private static (Presentation Presentation, EditingSession Editor, SlideShape Shape) Create(string raw = Raw)
    {
        var presentation = Presentation.CreateEmpty();
        var shape = new SlideShape
        {
            Id = 7, Kind = SlideShapeKind.Model3d, ExtentCxEmu = 3000000, ExtentCyEmu = 2000000,
            PreservedObject = new PreservedObjectInfo { ObjectKind = PreservedObjectKind.Model3d, RawXml = raw }
        };
        presentation.Slides[0].Shapes.Add(shape);
        var editor = new EditingSession(presentation, new PresentationCommandBus(presentation));
        editor.Select(7);
        return (presentation, editor, shape);
    }

    [Fact]
    public void RotationEditsNativeTransformAndSupportsUndoRedoAndReset()
    {
        var (_, editor, shape) = Create();
        var session = Model3dRotationSession.TryCreate(editor)!;
        session.TryApply("45", "-90", "180").Should().BeTrue();
        SetModel3dRotationCommand.TryRead(shape, out var rotation).Should().BeTrue();
        rotation.Should().Be(new Model3dRotation(2700000, -5400000, 10800000));
        shape.RotationDeg.Should().Be(0);
        XDocument.Parse(shape.PreservedObject!.RawXml).Descendants(M + "postTrans").Should().ContainSingle();
        editor.Undo();
        shape.PreservedObject.RawXml.Should().Be(Raw);
        editor.Redo();
        Model3dRotationSession.TryCreate(editor)!.TryApply("0", "0", "0").Should().BeTrue();
        SetModel3dRotationCommand.TryRead(shape, out rotation).Should().BeTrue();
        rotation.Should().Be(default(Model3dRotation));
        editor.Undo();
        SetModel3dRotationCommand.TryRead(shape, out rotation).Should().BeTrue();
        rotation.X.Should().Be(2700000);
    }

    [Fact]
    public void MissingRotationIsInsertedBeforePostTranslationAndSurvivesSave()
    {
        var raw = Raw.Replace("<m:rot ax=\"60000\" ay=\"-120000\" az=\"0\"/>", "");
        var (presentation, editor, shape) = Create(raw);
        Model3dRotationSession.TryCreate(editor)!.TryApply("12.5", "0", "0").Should().BeTrue();
        var transform = XDocument.Parse(shape.PreservedObject!.RawXml).Descendants(M + "trans").Single();
        transform.Elements().Select(e => e.Name.LocalName).Should().Equal("scale", "rot", "postTrans");
        using var stream = new MemoryStream();
        PptxPackageWriter.Write(presentation, stream);
        var reopened = PptxPackageReader.Read(new MemoryStream(stream.ToArray()));
        var model = reopened.Slides[0].Shapes.Single(s => s.Kind == SlideShapeKind.Model3d);
        SetModel3dRotationCommand.TryRead(model, out var rotation).Should().BeTrue();
        rotation.X.Should().Be(750000);
    }

    [Fact]
    public void InvalidInputAndUnsupportedPayloadDoNotMutateOrCreateUndo()
    {
        var (_, editor, shape) = Create();
        var session = Model3dRotationSession.TryCreate(editor)!;
        session.TryApply("361", "0", "0").Should().BeFalse();
        session.TryApply("NaN", "0", "0").Should().BeFalse();
        shape.PreservedObject!.RawXml.Should().Be(Raw);
        editor.Bus.CanUndo.Should().BeFalse();
        var (_, malformed, _) = Create("<broken");
        Model3dRotationSession.TryCreate(malformed).Should().BeNull();
        var (_, noTransform, _) = Create("<model3d xmlns=\"http://schemas.microsoft.com/office/drawing/2017/model3d\"/>");
        Model3dRotationSession.TryCreate(noTransform).Should().BeNull();
        var (_, dtd, _) = Create("<!DOCTYPE model3d [<!ENTITY x 'test'>]><model3d>&x;</model3d>");
        Model3dRotationSession.TryCreate(dtd).Should().BeNull();
    }

    [Fact]
    public void DialogTextResolvesFromTheResourceCatalog()
    {
        string[] keys =
        [
            "Model3d_Rotation_Title", "Model3d_Rotation_X", "Model3d_Rotation_Y",
            "Model3d_Rotation_Z", "Model3d_Rotation_PreviewNotice", "Model3d_Rotation_InvalidInput",
            "Model3d_Rotation_Reset", "Model3d_Rotation_Accept", "Model3d_Rotation_Cancel"
        ];
        foreach (var key in keys)
            Loc.GetNeutralResourceKeys().Should().Contain(key);
        Model3dRotationText.Accept.Should().Be(Loc.Get("Model3d_Rotation_Accept"));
        Model3dRotationText.PreviewNotice.Should().Be(Loc.Get("Model3d_Rotation_PreviewNotice"));
    }
}
