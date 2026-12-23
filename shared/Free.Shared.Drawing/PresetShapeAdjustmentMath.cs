namespace Free.Shared.Drawing;

/// <summary>
/// Shared DrawingML preset-adjustment formulas used by geometry and editing surfaces.
/// </summary>
public static class PresetShapeAdjustmentMath
{
    private const double DrawingMlAdjustmentScale = 100000.0;
    private const double MaximumRoundedRectangleAdjustment = 50000.0;

    /// <summary>
    /// Resolves a rounded rectangle's corner radius from the shorter side and optional authored
    /// DrawingML adjustment. A null adjustment retains the established fixed fallback band.
    /// </summary>
    public static double RoundedRectangleCornerRadius(
        double minimumDimension,
        double? adjustment)
    {
        if (adjustment is null)
            return Math.Clamp(minimumDimension * 0.18, 2, 18);

        return minimumDimension *
            Math.Clamp(adjustment.Value, 0, MaximumRoundedRectangleAdjustment) /
            DrawingMlAdjustmentScale;
    }

    /// <summary>
    /// Resolves the normalized top edge of an authored ribbon's center band.
    /// </summary>
    public static double RibbonBandTop(double foldAdjustment) =>
        Math.Clamp(foldAdjustment / DrawingMlAdjustmentScale, 0.04, 0.45);

    /// <summary>
    /// hexagon: maxAdj = 50000*w/ss, where ss = min(w,h).
    /// The x1 guide is ss*pin(0,adj,maxAdj)/100000.
    /// </summary>
    public static double HexagonMaximum(double width, double height) =>
        50000 * width / Math.Min(width, height);

    /// <summary>
    /// hexagon and octagon use x1 = ss*pin(0,adj,maxAdj)/100000.
    /// For octagon maxAdj is 50000 and the same x1 is used as the y inset.
    /// </summary>
    public static double PolygonInset(double width, double height, double adjustment, double maximum) =>
        Math.Min(width, height) * Math.Clamp(adjustment, 0, maximum) / DrawingMlAdjustmentScale;

    /// <summary>
    /// hexagon: shd2 = (h/2)*vf/100000; dy1 = sin(shd2,60 degrees).
    /// The upper and lower edges lie at h/2 - dy1 and h/2 + dy1.
    /// Defaults are adj=25000 and vf=115470.
    /// </summary>
    public static double HexagonVerticalOffset(double height, double verticalFactor) =>
        height / 2 * (verticalFactor / DrawingMlAdjustmentScale) * Math.Sin(Math.PI / 3);

    /// <summary>
    /// DrawingML hexagon and octagon cxnLst positions, in authored index order.
    /// Coordinates use the same guides as the outline, not bounding-box midpoints.
    /// </summary>
    public static IReadOnlyList<LayoutPoint> PolygonConnectionSites(
        DrawingShapeKind kind, LayoutRect bounds, IReadOnlyDictionary<string, double>? adjustments)
    {
        double Guide(string name, double fallback) =>
            adjustments is not null && adjustments.TryGetValue(name, out var value) && double.IsFinite(value)
                ? value : fallback;
        var (l, t, w, h) = (bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        if (w <= 0 || h <= 0)
            return [];
        var r = l + w;
        var b = t + h;
        var vc = t + h / 2;
        if (kind == DrawingShapeKind.Hexagon)
        {
            var x = PolygonInset(w, h, Guide("adj", 25000), HexagonMaximum(w, h));
            var dy = HexagonVerticalOffset(h, Guide("vf", 115470));
            var y1 = vc - dy;
            var y2 = vc + dy;
            return [new(r, vc), new(r - x, y2), new(l + x, y2),
                new(l, vc), new(l + x, y1), new(r - x, y1)];
        }
        if (kind == DrawingShapeKind.Octagon)
        {
            var x = PolygonInset(w, h, Guide("adj", 29289), 50000);
            return [new(r, t + x), new(r, b - x), new(r - x, b), new(l + x, b),
                new(l, b - x), new(l, t + x), new(l + x, t), new(r - x, t)];
        }
        return [];
    }
}
