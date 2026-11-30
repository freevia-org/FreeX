namespace FreeX.App.Presentation.FormatCells;

public readonly record struct TextRotationDialPoint(double X, double Y);

/// <summary>Maps the Alignment tab's interactive orientation dial to the existing -90..90 cell rotation.</summary>
public static class TextRotationDialPlanner
{
    public const int MinimumRotation = -90;
    public const int MaximumRotation = 90;

    public static TextRotationDialPoint GetNeedleEndpoint(
        int rotation,
        double centerX,
        double centerY,
        double radius)
    {
        var clamped = Math.Clamp(rotation, MinimumRotation, MaximumRotation);
        var radians = clamped * (Math.PI / 180d);
        return new TextRotationDialPoint(
            centerX + (Math.Cos(radians) * radius),
            centerY + (Math.Sin(radians) * radius));
    }

    public static int GetRotationFromPoint(double x, double y, double centerX, double centerY)
    {
        var radians = Math.Atan2(y - centerY, x - centerX);
        var degrees = (int)Math.Round(radians * (180d / Math.PI), MidpointRounding.AwayFromZero);
        return Math.Clamp(degrees, MinimumRotation, MaximumRotation);
    }
}
