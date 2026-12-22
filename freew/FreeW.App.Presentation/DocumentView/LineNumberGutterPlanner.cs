namespace FreeW.App.Presentation.DocumentView;

public static class LineNumberGutterPlanner
{
    // Keep the existing automatic placement when the document omits w:distance.
    private const int AutomaticDistanceTwips = 120;

    public static double RightEdgeDip(double textLeft, double pageLeft, int? distanceTwips)
    {
        var distance = distanceTwips is >= 0 ? distanceTwips.Value : AutomaticDistanceTwips;
        return Math.Max(pageLeft, textLeft - distance / 15.0);
    }
}
