using FreeX.App.Presentation.Text;

namespace FreeX.App.Presentation.Charts;

/// <summary>
/// Shared label-fit rule for Sunburst rings. Hosts pass measurements from their own text stack so
/// the same slice geometry is used in WPF, Avalonia, and PDF rendering.
/// </summary>
public static class SunburstLabelFitPlanner
{
    /// <summary>
    /// Returns whether an unrotated, axis-aligned label can fit inside a ring slice with a small
    /// visual inset. The measured rectangle is projected onto the ring and slice boundaries.
    /// </summary>
    public static bool Fits(
        double sweepAngleDegrees,
        double midpointAngleDegrees,
        double innerRadius,
        double outerRadius,
        TextSize labelSize,
        double textRotationDegrees = 0)
    {
        if (!(sweepAngleDegrees > 0) || !(outerRadius > innerRadius) ||
            !(labelSize.Width > 0) || !(labelSize.Height > 0))
        {
            return false;
        }

        var ringThickness = outerRadius - innerRadius;
        var labelRadius = (outerRadius + innerRadius) / 2;
        var midpointAngle = midpointAngleDegrees * Math.PI / 180;
        var textRotation = textRotationDegrees * Math.PI / 180;
        var halfWidth = labelSize.Width / 2;
        var halfHeight = labelSize.Height / 2;
        var radialRelativeAngle = midpointAngle - textRotation;
        var radialExtent = halfWidth * Math.Abs(Math.Cos(radialRelativeAngle))
            + halfHeight * Math.Abs(Math.Sin(radialRelativeAngle));
        if (radialExtent > ringThickness * 0.425)
            return false;

        if (sweepAngleDegrees < 180)
        {
            var halfSweep = sweepAngleDegrees * Math.PI / 360;
            var firstBoundary = midpointAngle - halfSweep;
            var secondBoundary = midpointAngle + halfSweep;
            var firstRelativeAngle = firstBoundary - textRotation;
            var secondRelativeAngle = secondBoundary - textRotation;
            var firstExtent = halfWidth * Math.Abs(Math.Sin(firstRelativeAngle))
                + halfHeight * Math.Abs(Math.Cos(firstRelativeAngle));
            var secondExtent = halfWidth * Math.Abs(Math.Sin(secondRelativeAngle))
                + halfHeight * Math.Abs(Math.Cos(secondRelativeAngle));
            var available = labelRadius * Math.Sin(halfSweep) * 0.9;
            if (firstExtent > available || secondExtent > available)
                return false;
        }

        return true;
    }
}
