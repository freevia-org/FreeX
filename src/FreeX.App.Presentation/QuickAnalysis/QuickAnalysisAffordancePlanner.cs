namespace FreeX.App.Presentation.QuickAnalysis;

/// <summary>A framework-neutral rectangle used to place the selection-edge Quick Analysis button.</summary>
public readonly record struct QuickAnalysisAffordanceRect(
    double Left,
    double Top,
    double Width,
    double Height)
{
    public double Right => Left + Width;

    public double Bottom => Top + Height;
}

/// <summary>Plans the floating Quick Analysis button beside an eligible worksheet selection.</summary>
public static class QuickAnalysisAffordancePlanner
{
    public static QuickAnalysisAffordanceRect? Calculate(
        bool enabled,
        bool selectionEligible,
        bool hasVisibleRightEdge,
        bool hasVisibleBottomEdge,
        QuickAnalysisAffordanceRect selectionBounds,
        QuickAnalysisAffordanceRect viewportBounds,
        double buttonSize,
        double gap = 4)
    {
        if (!enabled ||
            !selectionEligible ||
            !hasVisibleRightEdge ||
            !hasVisibleBottomEdge ||
            !IsValid(selectionBounds) ||
            !IsValid(viewportBounds) ||
            !double.IsFinite(buttonSize) ||
            buttonSize <= 0 ||
            !double.IsFinite(gap) ||
            gap < 0 ||
            buttonSize > viewportBounds.Width ||
            buttonSize > viewportBounds.Height)
        {
            return null;
        }

        var left = PlaceAxis(
            selectionBounds.Left,
            selectionBounds.Right,
            viewportBounds.Left,
            viewportBounds.Right,
            buttonSize,
            gap);
        var top = PlaceAxis(
            selectionBounds.Top,
            selectionBounds.Bottom,
            viewportBounds.Top,
            viewportBounds.Bottom,
            buttonSize,
            gap);

        return new QuickAnalysisAffordanceRect(left, top, buttonSize, buttonSize);
    }

    private static double PlaceAxis(
        double selectionStart,
        double selectionEnd,
        double viewportStart,
        double viewportEnd,
        double buttonSize,
        double gap)
    {
        var maxStart = viewportEnd - buttonSize;
        var afterSelection = selectionEnd + gap;
        if (afterSelection <= maxStart)
            return Math.Max(viewportStart, afterSelection);

        var beforeSelection = selectionStart - gap - buttonSize;
        if (beforeSelection >= viewportStart)
            return Math.Min(maxStart, beforeSelection);

        // Very small viewports or selections that nearly fill the viewport leave no outside
        // placement. Keep the affordance visible at the closest in-bounds corner.
        return Math.Clamp(afterSelection, viewportStart, maxStart);
    }

    private static bool IsValid(QuickAnalysisAffordanceRect rect) =>
        double.IsFinite(rect.Left) &&
        double.IsFinite(rect.Top) &&
        double.IsFinite(rect.Width) &&
        double.IsFinite(rect.Height) &&
        rect.Width > 0 &&
        rect.Height > 0 &&
        double.IsFinite(rect.Right) &&
        double.IsFinite(rect.Bottom);
}
