using System.Globalization;
using Free.Shared.Drawing;
using FreeP.App.Localization;
using FreeP.Core.Model;

namespace FreeP.App.Compositor;

/// <summary>Shared interaction for the native 3D model transform, independent of frame rotation.</summary>
public sealed class Model3dRotationSession
{
    private readonly EditingSession _editor;
    private readonly int _slideIndex;
    private readonly uint _shapeId;

    private Model3dRotationSession(EditingSession editor, uint shapeId, Model3dRotation rotation)
    {
        _editor = editor;
        _slideIndex = editor.CurrentSlideIndex;
        _shapeId = shapeId;
        InitialAngles = Format(rotation);
    }

    public (string X, string Y, string Z) InitialAngles { get; }
    public static string ResetAngle => Format(default).X;

    public static bool IsSelectedModel(EditingSession editor) =>
        editor.SelectedShapeIds.Count == 1 && editor.CurrentSlide is { } slide
        && SlideShapeTraversal.FindById(slide, editor.SelectedShapeIds[0])?.Kind == SlideShapeKind.Model3d;

    public static Model3dRotationSession? TryCreate(EditingSession editor)
    {
        if (!IsSelectedModel(editor) || editor.CurrentSlide is not { } slide)
            return null;
        var id = editor.SelectedShapeIds[0];
        var shape = SlideShapeTraversal.FindById(slide, id);
        return shape is not null && SetModel3dRotationCommand.TryRead(shape, out var rotation)
            ? new(editor, id, rotation) : null;
    }

    public static (string X, string Y, string Z) Format(Model3dRotation rotation) =>
        (FormatAngle(rotation.X), FormatAngle(rotation.Y), FormatAngle(rotation.Z));

    public bool TryApply(string? x, string? y, string? z)
    {
        if (!TryAngle(x, out var ax) || !TryAngle(y, out var ay) || !TryAngle(z, out var az)
            || _editor.CurrentSlideIndex != _slideIndex || _editor.SelectedShapeIds.Count != 1
            || _editor.SelectedShapeIds[0] != _shapeId)
            return false;
        var command = new SetModel3dRotationCommand(_slideIndex, _shapeId, new(ax, ay, az));
        if (TryCreate(_editor) is null)
            return false;
        _editor.Bus.Execute(command);
        return true;
    }

    private static string FormatAngle(int angle) =>
        ((decimal)angle / Model3dRotation.UnitsPerDegree).ToString("G", CultureInfo.CurrentCulture);

    private static bool TryAngle(string? text, out int angle)
    {
        angle = 0;
        if (!decimal.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var degrees)
            || degrees < -360 || degrees > 360)
            return false;
        angle = (int)decimal.Round(degrees * Model3dRotation.UnitsPerDegree, MidpointRounding.AwayFromZero);
        return true;
    }
}

/// <summary>Localized text shared by both native 3D rotation dialogs.</summary>
public static class Model3dRotationText
{
    public static string Title => Loc.Get("Model3d_Rotation_Title");
    public static string X => Loc.Get("Model3d_Rotation_X");
    public static string Y => Loc.Get("Model3d_Rotation_Y");
    public static string Z => Loc.Get("Model3d_Rotation_Z");
    public static string PreviewNotice => Loc.Get("Model3d_Rotation_PreviewNotice");
    public static string InvalidInput => Loc.Get("Model3d_Rotation_InvalidInput");
    public static string Reset => Loc.Get("Model3d_Rotation_Reset");
    public static string Accept => Loc.Get("Model3d_Rotation_Accept");
    public static string Cancel => Loc.Get("Model3d_Rotation_Cancel");
}
