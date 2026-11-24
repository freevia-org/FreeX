using System.Globalization;
using FreeX.Core.Commands;
using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts.Editing;

public readonly record struct Chart3DViewInput(
    int RotationX,
    int RotationY,
    int HeightPercent,
    int DepthPercent,
    bool RightAngleAxes,
    int Perspective);

/// <summary>Shared Excel-style 3-D view settings policy for the WPF and Avalonia chart shells.</summary>
public static class Chart3DViewPlanner
{
    public const string TitleResourceKey = "Chart3DView_Title";

    public static bool Supports(ChartModel chart) => SetChart3DViewCommand.Supports(chart.Type);

    public static Chart3DViewInput Read(ChartModel chart)
    {
        var view = chart.ThreeDView;
        return new Chart3DViewInput(
            view?.RotationX ?? 15,
            view?.RotationY ?? 20,
            view?.HeightPercent ?? 100,
            view?.DepthPercent ?? 100,
            view?.RightAngleAxes ?? (chart.Type is ChartType.ThreeDColumn or ChartType.ThreeDBar),
            view?.Perspective ?? 0);
    }

    public static bool TryParse(
        string rotationX,
        string rotationY,
        string heightPercent,
        string depthPercent,
        bool rightAngleAxes,
        string perspective,
        out Chart3DViewInput input,
        out string? error)
    {
        input = default;
        error = null;
        if (!TryInt(rotationX, out var x) || x is < -90 or > 90)
            error = "Chart3DView_InvalidRotationX";
        else if (!TryInt(rotationY, out var y) || y is < 0 or > 360)
            error = "Chart3DView_InvalidRotationY";
        else if (!TryInt(heightPercent, out var height) || height is < 5 or > 500)
            error = "Chart3DView_InvalidHeight";
        else if (!TryInt(depthPercent, out var depth) || depth is < 20 or > 2000)
            error = "Chart3DView_InvalidDepth";
        else if (!TryInt(perspective, out var perspectiveValue) || perspectiveValue is < 0 or > 240)
            error = "Chart3DView_InvalidPerspective";
        else
        {
            input = new Chart3DViewInput(x, y, height, depth, rightAngleAxes, perspectiveValue);
            return true;
        }

        return false;
    }

    public static Chart3DViewModel ToModel(Chart3DViewInput input) => new()
    {
        RotationX = input.RotationX,
        RotationY = input.RotationY,
        HeightPercent = input.HeightPercent,
        DepthPercent = input.DepthPercent,
        RightAngleAxes = input.RightAngleAxes,
        Perspective = input.Perspective,
    };

    public static SetChart3DViewCommand BuildCommand(SheetId sheetId, ChartModel chart, Chart3DViewInput input) =>
        new(sheetId, chart.Id, ToModel(input));

    private static bool TryInt(string text, out int value) =>
        int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
}
