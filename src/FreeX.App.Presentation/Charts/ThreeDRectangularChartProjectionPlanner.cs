using FreeX.Core.Model;

namespace FreeX.App.Presentation.Charts;

/// <summary>Normalized depth extrusion for the host renderers' 3-D column and bar faces.</summary>
public readonly record struct ThreeDRectangularDepth(double HorizontalScale, double VerticalScale);

public static class ThreeDRectangularChartProjectionPlanner
{
    private const double DefaultRotationX = 15;
    private const double DefaultRotationY = 20;

    public static ThreeDRectangularDepth Build(Chart3DViewModel? view)
    {
        var rotationX = Math.Clamp(view?.RotationX ?? (int)DefaultRotationX, -90, 90) * Math.PI / 180;
        var rotationY = Math.Clamp(view?.RotationY ?? (int)DefaultRotationY, 0, 360) * Math.PI / 180;
        var heightScale = Math.Clamp(view?.HeightPercent ?? 100, 5, 500) / 100d;
        var depthScale = Math.Clamp(view?.DepthPercent ?? 100, 20, 2000) / 100d;
        var perspective = (view?.RightAngleAxes ?? true)
            ? 0
            : Math.Clamp(view?.Perspective ?? 0, 0, 240) / 240d * 0.35;
        var perspectiveScale = perspective == 0 ? 1 : 1 / Math.Max(0.55, 1 - perspective * 0.5);

        var defaultRotationY = DefaultRotationY * Math.PI / 180;
        var defaultRotationX = DefaultRotationX * Math.PI / 180;
        var horizontalScale = depthScale * Math.Sin(rotationY) / Math.Sin(defaultRotationY);
        var verticalScale = depthScale * heightScale * Math.Cos(rotationY) * Math.Sin(rotationX) /
                            (Math.Cos(defaultRotationY) * Math.Sin(defaultRotationX));
        return new ThreeDRectangularDepth(
            horizontalScale * perspectiveScale,
            verticalScale * perspectiveScale);
    }
}
