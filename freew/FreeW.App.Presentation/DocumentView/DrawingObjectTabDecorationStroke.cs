using FreeW.Core.Model;

namespace FreeW.App.Presentation.DocumentView;

/// <summary>Stroke metrics shared by the screen and PDF text-box renderers.</summary>
public static class DrawingObjectTabDecorationStroke
{
    public static double Thickness(DrawingObjectTabDecoration decoration) =>
        Math.Max(0.8, (decoration.Formatting.FontSizePt ?? 11) * (96.0 / 72) / 18)
        * (!decoration.IsBar && decoration.Leader == TabLeader.Heavy ? 2 : 1);

    // Dash lengths are relative to the stroke width, as in the screen pen APIs.
    public static IReadOnlyList<double>? DashPattern(DrawingObjectTabDecoration decoration) =>
        decoration.IsBar ? null : decoration.Leader switch
        {
            TabLeader.Dots or TabLeader.MiddleDot => [1, 3],
            TabLeader.Dashes => [4, 3],
            _ => null
        };
}
