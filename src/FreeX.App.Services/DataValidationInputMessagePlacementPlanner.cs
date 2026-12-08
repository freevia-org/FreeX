namespace FreeX.App.Services;

/// <summary>
/// The on-screen placement of a Data Validation input-message tooltip. WPF and Avalonia use
/// the same fixed tooltip dimensions and flip above the active cell whenever the below-cell
/// placement would overflow the visible worksheet viewport.
/// </summary>
public readonly record struct DataValidationInputMessagePlacement(double Left, double Top);

public static class DataValidationInputMessagePlacementPlanner
{
    public const double BoxWidth = 160;
    public const double MaximumBoxHeight = 120;
    public const double Gap = 2;

    public static DataValidationInputMessagePlacement Plan(
        double cellLeft,
        double cellTop,
        double cellBottom,
        double viewportWidth,
        double viewportHeight)
    {
        var left = Math.Max(0, Math.Min(cellLeft, Math.Max(0, viewportWidth - BoxWidth)));
        var top = cellBottom + Gap;
        if (top + MaximumBoxHeight > viewportHeight)
            top = Math.Max(0, cellTop - MaximumBoxHeight - Gap);

        return new DataValidationInputMessagePlacement(left, top);
    }
}
