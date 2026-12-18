namespace FreeX.App.Presentation.Dialogs;

public static class DataValidationInputMessageLayoutPlanner
{
    public const double BoxWidth = 160;
    public const double MaxBoxHeight = 120;

    public static (double Left, double Top) Position(
        double cellLeft, double cellTop, double cellBottom, double viewportWidth, double viewportHeight)
    {
        var left = Math.Max(0, Math.Min(cellLeft, Math.Max(0, viewportWidth - BoxWidth)));
        var top = cellBottom + 2;
        if (top + MaxBoxHeight > viewportHeight)
            top = Math.Max(0, cellTop - MaxBoxHeight - 2);

        return (left, top);
    }
}
