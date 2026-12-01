namespace FreeX.Core.Model;

internal static class WorkbookThemeTint
{
    private const double NeutralTintThreshold = 0.000001d;

    public static CellColor Apply(CellColor color, double tint, bool complement = false, bool complementBeforeTint = false)
    {
        if (Math.Abs(tint) < NeutralTintThreshold && !complement)
            return color;

        var transformed = ToSharedColor(color);
        if (complement && complementBeforeTint)
            transformed = DrawingMlColorTransform.ApplyComplement(transformed);

        if (Math.Abs(tint) >= NeutralTintThreshold)
        {
            // Excel resolves theme tint via HSL-luminance modulation (lumMod/lumOff), not the
            // DrawingML shape-fill <a:tint> linear-RGB-toward-white blend. This mirrors the values
            // XlsxDrawingColorTint.ApplyTo writes: positive tint -> lumMod=1-tint, lumOff=tint;
            // negative tint -> lumMod=1+tint. Keeping read/write symmetric round-trips correctly.
            transformed = tint < 0
                ? DrawingMlColorTransform.ApplyLuminance(transformed, 1.0 + tint, 0.0)
                : DrawingMlColorTransform.ApplyLuminance(transformed, 1.0 - tint, tint);
        }

        if (complement && !complementBeforeTint)
            transformed = DrawingMlColorTransform.ApplyComplement(transformed);

        return new CellColor(transformed.R, transformed.G, transformed.B);
    }

    private static DrawingMlRgbColor ToSharedColor(CellColor color) =>
        new(color.R, color.G, color.B);
}
