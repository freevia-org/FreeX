namespace FreeP.Core.Model;

/// <summary>DrawingML arc angles are rays from the ellipse center in path space.</summary>
public static class DrawingMlCustomArc
{
    public static double ParameterRadians(double radiusX, double radiusY, double degrees)
    {
        var angle = (degrees % 360) * Math.PI / 180;
        if (radiusX <= 0 || radiusY <= 0)
            return angle;
        return Math.Atan2(radiusX * Math.Sin(angle), radiusY * Math.Cos(angle));
    }

    public static (double X, double Y) Offset(double radiusX, double radiusY, double degrees)
    {
        var parameter = ParameterRadians(radiusX, radiusY, degrees);
        return (radiusX * Math.Cos(parameter), radiusY * Math.Sin(parameter));
    }

    public static bool IsFinite(CustomSegment segment) =>
        double.IsFinite(segment.WR) && double.IsFinite(segment.HR) &&
        double.IsFinite(segment.StAng) && double.IsFinite(segment.SwAng);

    // OOXML adjustment angles fit a signed 32-bit value in 1/60000 degrees.
    // Bound malformed model values before allocating segments.
    public static double BoundedSweep(double degrees)
    {
        if (!double.IsFinite(degrees))
            return 0;
        var magnitude = Math.Abs(degrees);
        return magnitude > 36000 ? Math.CopySign(360 + magnitude % 360, degrees) : degrees;
    }
}
