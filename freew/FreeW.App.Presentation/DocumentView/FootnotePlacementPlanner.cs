using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

public static class FootnotePlacementPlanner
{
    // Keep the entire measured band inside the usable page even when body geometry is incomplete.
    public static double BandTop(FootnotePlacement? placement, double pageTextTop, double pageTextBottom,
        double bandHeight, double? bodyBottom)
    {
        var bottomAligned = Math.Max(pageTextTop, pageTextBottom - Math.Max(0, bandHeight));
        if (placement != FootnotePlacement.BeneathText || bodyBottom is null)
            return bottomAligned;
        return Math.Clamp(bodyBottom.Value + 2, pageTextTop, bottomAligned);
    }
}
