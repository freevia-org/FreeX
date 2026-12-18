namespace FreeX.App.Presentation.Charts;

/// <summary>Converts Excel marker diameters in points to layout radii in DIPs.</summary>
public static class ChartMarkerSizing
{
    public const double DefaultSizePoints = 5;

    public static double RadiusInDips(double? sizePoints)
    {
        var size = sizePoints is { } value && double.IsFinite(value) ? value : DefaultSizePoints;
        return Math.Clamp(size, 1, 30) * 2.0 / 3.0;
    }
}
