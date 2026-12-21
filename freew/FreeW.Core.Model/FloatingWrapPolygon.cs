namespace FreeW.Core.Model;

/// <summary>A point in the OOXML wrap polygon's 21600 by 21600 coordinate space.</summary>
public readonly record struct FloatingWrapPoint(long X, long Y);

/// <summary>Immutable authored drawing contour, including the OOXML edited flag.</summary>
public sealed class FloatingWrapPolygon
{
    public FloatingWrapPolygon(IEnumerable<FloatingWrapPoint> points, bool edited)
    {
        Points = Array.AsReadOnly(points.ToArray());
        Edited = edited;
    }

    public IReadOnlyList<FloatingWrapPoint> Points { get; }
    public bool Edited { get; }
}
