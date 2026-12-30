namespace FreeW.Core.Model;

/// <summary>A point in the OOXML wrap polygon's 21600 by 21600 coordinate space.</summary>
public readonly record struct FloatingWrapPoint(long X, long Y);

/// <summary>Optional OOXML wrap distances, in EMUs. Null preserves an absent attribute.</summary>
public sealed record FloatingWrapDistances(uint? Left = null, uint? Top = null, uint? Right = null, uint? Bottom = null);

/// <summary>Anchor distances and optional wrap-element overrides, retained separately for round trips.</summary>
public sealed record FloatingWrapSpacing(FloatingWrapDistances Anchor, FloatingWrapDistances? Wrap = null)
{
    public uint Left => Wrap?.Left ?? Anchor.Left ?? 0;
    public uint Top => Wrap?.Top ?? Anchor.Top ?? 0;
    public uint Right => Wrap?.Right ?? Anchor.Right ?? 0;
    public uint Bottom => Wrap?.Bottom ?? Anchor.Bottom ?? 0;
}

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
